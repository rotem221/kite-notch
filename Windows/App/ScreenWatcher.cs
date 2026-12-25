namespace Kitte.App;

/// <summary>"תגיד לי כש…": looks at a place on the screen every couple of seconds, on
/// this PC, and asks the brain only about a picture that is new. The window
/// is captured by itself, so other windows may cover it. Nothing here runs
/// when nothing is being watched.</summary>
public sealed class ScreenWatcher
{
    public abstract record Ending
    {
        public sealed record Happened(string What) : Ending;
        public sealed record WindowClosed : Ending;
        public sealed record TimeUp : Ending;
    }

    /// <summary>Told when it is over (the watch is already gone).</summary>
    public Action<ScreenWatch, Ending>? OnEnd { get; set; }
    /// <summary>The thing itself is no longer shown there (said once).</summary>
    public Action<ScreenWatch>? OnOutOfSight { get; set; }
    /// <summary>Not looking now: a password field, a locked screen.</summary>
    public Func<bool>? MayLook { get; set; }
    public Func<ProviderConfig>? Config { get; set; }

    private readonly List<ScreenWatch> watches = [];
    public IReadOnlyList<ScreenWatch> Watches => watches;
    private readonly Dictionary<int, Job> tasks = [];
    private int count;

    /// <summary>Where to look: one window, or a place on a display (taskbar, desktop).</summary>
    /// <param name="Pid">Whose window it is: Windows may give its number to another one later.</param>
    /// <param name="Rect">In the pixels of the window or the display; null: all of it.</param>
    private sealed record Place(nint Window, int Pid, DisplayInfo? Display, CGRect? Rect);

    /// <summary>Null when it began, else why not.</summary>
    public async Task<string?> Start(string @event, string title, CGRect? region, double? minutes, nint? window = null)
    {
        if (watches.Count >= ScreenWatch.MaxAtOnce) return $"Already watching {ScreenWatch.MaxAtOnce.Plain()} things ({watches.Select(w => w.Title).Joined(", ")}): stop them first.";
        if (Find(region, window) is not { } place) return "There is no window there to watch.";
        LumaGrid grid;
        ImagePayload picture;
        try
        {
            (grid, var image) = await Look(place);
            picture = await Full(image);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return "Could not look at that place."; }
        count += 1;
        var watch = new ScreenWatch(count, @event, title.Length == 0 ? @event.First(40) : title, region, minutes);
        watches.Add(watch);
        VoiceLog.Write($"watching the screen ({watches.Count.Plain()} now)");
        tasks[watch.Id] = Job.Start(cancel => Run(watch, place, grid, picture, cancel));
        return null;
    }

    public void StopAll()
    {
        if (watches.Count == 0) return;
        VoiceLog.Write("stopped watching the screen");
        foreach (var task in tasks.Values) task.Cancel();
        tasks.Clear();
        watches.Clear();
    }

    private void End(ScreenWatch watch, Ending how)
    {
        if (watches.RemoveAll(w => w.Id == watch.Id) == 0) return;
        tasks.Remove(watch.Id);
        OnEnd?.Invoke(watch, how);
    }

    private async Task Run(ScreenWatch watch, Place place, LumaGrid grid, ImagePayload before, CancellationToken cancel)
    {
        var pace = new WatchPace(grid);
        int looks = 0, asks = 0, misses = 0;
        var toldGone = false;
        var began = DateTime.UtcNow;
        if (MayLook?.Invoke() != false && Config?.Invoke() is { } first)
        {
            var reply = await TextModel.Complete(first, ScreenWatch.System, watch.FirstPrompt(Languages.Current), images: [before], keepReady: false, timeout: 20);
            if (cancel.IsCancellationRequested) return;
            if (ScreenWatch.Parse(reply) is ScreenWatch.Answer.Happened(var already))
            {
                VoiceLog.Write("watched event had already happened");
                End(watch, new Ending.Happened(already));
                return;
            }
        }
        while (true)
        {
            // Every two seconds; after ten quiet minutes, every four.
            var slow = (DateTime.UtcNow - began).TotalSeconds > 600;
            if (!await MainActor.Sleep(slow ? 4 : 2, cancel) || cancel.IsCancellationRequested) return;
            if (DateTime.UtcNow >= watch.Until) { End(watch, new Ending.TimeUp()); return; }
            if (MayLook?.Invoke() == false) continue;
            if (place.Window != 0 && !(Native.IsWindow(place.Window) && Native.PidOf(place.Window) == place.Pid)) { End(watch, new Ending.WindowClosed()); return; }
            LumaGrid now;
            ScreenImage image;
            try { (now, image) = await Look(place); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Minimised, hidden, or its display is gone: it may come back.
                if (cancel.IsCancellationRequested) return;
                if (++misses > 150) { End(watch, new Ending.WindowClosed()); return; }
                continue;
            }
            if (cancel.IsCancellationRequested) return;
            misses = 0;
            looks += 1;
            if (!pace.Look(now) || Config?.Invoke() is not { } config) continue;
            asks += 1;
            ImagePayload picture;
            try { picture = await Full(image); } catch (CaptureError) { continue; }
            var reply = await TextModel.Complete(config, ScreenWatch.System, watch.Prompt(Languages.Current), images: [before, picture], keepReady: false, timeout: 40);
            if (cancel.IsCancellationRequested) return;
            if (reply is null) { pace.Failed(); continue; }
            pace.Asked(now);
            switch (ScreenWatch.Parse(reply))
            {
                case ScreenWatch.Answer.OutOfSight:
                    if (!toldGone) { toldGone = true; OnOutOfSight?.Invoke(watch); }
                    break;
                case ScreenWatch.Answer.Happened(var what):
                    VoiceLog.Write($"watched event happened after {((int)(DateTime.UtcNow - began).TotalSeconds).Plain()} s: {looks.Plain()} looks, {asks.Plain()} questions");
                    End(watch, new Ending.Happened(what));
                    return;
            }
        }
    }

    // MARK: Pictures

    private static Place? Find(CGRect? region, nint? known)
    {
        var area = region ?? WindowLookup.WindowInUse();
        var window = known ?? (area is { } a ? WindowLookup.Entry(a.Center)?.Id : null);
        if (window is { } id && Native.FrameOf(id) is { } frame)
        {
            // (The window may move later; the place in it does not.)
            var part = region is { } r ? r.OffsetBy(-frame.MinX, -frame.MinY).Intersection(new CGRect(0, 0, frame.Width, frame.Height)) : (CGRect?)null;
            return new(id, Native.PidOf(id), null, part is { Width: > 8, Height: > 8 } ? part : null);
        }
        if (known is not null || area is not { } place || ScreenCapturer.CurrentDisplays().FirstOrDefault(d => d.Frame.Contains(place.Center)) is not { } display) return null;
        return new(0, 0, display, place.Intersection(display.Frame).OffsetBy(-display.Frame.MinX, -display.Frame.MinY));
    }

    /// <summary>The place now, and a tiny picture of it for telling whether anything changed.</summary>
    private static async Task<(LumaGrid Grid, ScreenImage Image)> Look(Place place)
    {
        var whole = await Answered(() => place.Display is { } display
            ? WindowCapture.Monitor(ScreenCapturer.Monitor(display) ?? throw new CaptureError.DisplayNotFound())
            : WindowCapture.Window(place.Window));
        return await Task.Run(() =>
        {
            var image = place.Rect is { } rect ? whole.Crop(rect) : whole;
            return (Grid(image, cols: 96, rows: 60), image);
        });
    }

    /// <summary>Averages, so that a short new line of thin text still shows.</summary>
    internal static LumaGrid Grid(ScreenImage image, int cols, int rows) => image.Scaled(cols, rows).Grid(cols, rows);

    /// <summary>Windows sometimes never answers a request for a picture: after a few
    /// seconds it counts as failed, and nothing waits for it.</summary>
    public static async Task<T> Answered<T>(Func<Task<T>> work)
    {
        var asked = work();
        if (await Task.WhenAny(asked, Task.Delay(TimeSpan.FromSeconds(8))) == asked) return await asked;
        _ = asked.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        throw new CaptureError.EncodeFailed();
    }

    private static async Task<ImagePayload> Full(ScreenImage image)
    {
        var fit = Math.Min(1, 1100.0 / Math.Max(image.Width, image.Height));
        var small = await Task.Run(() => image.Scaled(Math.Max(1, (int)(image.Width * fit)), Math.Max(1, (int)(image.Height * fit))));
        return await ScreenCapturer.Encoded(small, 0.75);
    }
}
