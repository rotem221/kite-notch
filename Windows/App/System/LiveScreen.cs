namespace Kitte.App;

/// <summary>A live video view of one display (up to 15 frames a second, Kitte's own windows
/// left out). Windows only delivers a new frame when something on the screen
/// changed, so the stream doubles as a change detector:
/// - the newest frame is handed to the model at once instead of taking a
///   fresh screenshot (no capture delay),
/// - after an action the agent waits for the screen to react and settle
///   instead of a fixed pause.</summary>
public sealed class LiveScreen
{
    /// <summary>Frames and changes, shared with the thread the frames come on.</summary>
    public sealed class FrameBox
    {
        private readonly object gate = new();
        /// <summary>The newest frame as it came (its memory serves the next one too); a
        /// picture is made of it only when one is needed.</summary>
        private byte[] pixels = [];
        private (int Width, int Height, int Stride) came;
        private (int Width, int Height) size;
        private ScreenImage? image;
        private DateTime imageTime = DateTime.MinValue;
        private LumaGrid? grid;
        private readonly ChangeLog log = new();

        internal void Put(byte[] pixels, int width, int height, int stride, (int Width, int Height) size, LumaGrid grid, DateTime at)
        {
            lock (gate)
            {
                var length = stride * height * 4;
                if (this.pixels.Length < length) this.pixels = new byte[length];
                Buffer.BlockCopy(pixels, 0, this.pixels, 0, length);
                came = (width, height, stride);
                this.size = size;
                image = null;
                imageTime = at;
                if (this.grid is { } previous)
                {
                    if (LumaGrid.ChangedRect(previous, grid) is { } rect) log.Add(rect, at);
                }
                else log.Add(new CGRect(0, 0, 1, 1), at);
                this.grid = grid;
            }
        }

        /// <summary>The newest picture. (Off the main thread: it is made here.)</summary>
        public (ScreenImage Image, DateTime Time)? Latest
        {
            get
            {
                lock (gate)
                {
                    if (came.Width == 0) return null;
                    image ??= new(size.Width, size.Height, ScreenImage.Shrink(pixels, came.Width, came.Height, came.Stride, size.Width, size.Height));
                    return (image, imageTime);
                }
            }
        }

        /// <summary>Latest change touching <paramref name="region"/> (normalized to the display), or anywhere.</summary>
        public DateTime LastChange(CGRect? region = null, double area = 0) { lock (gate) return log.LastChange(region, area); }

        public void Reset()
        {
            lock (gate)
            {
                image = null;
                pixels = [];
                came = default;
                imageTime = DateTime.MinValue;
                grid = null;
                log.Reset();
            }
        }
    }

    public FrameBox Box { get; } = new();
    public DisplayInfo? Display { get; private set; }
    private IDisposable? stream;
    /// <summary>Goes up with every start and stop: a view that opened too late is not wanted any more.</summary>
    private int turn;

    public bool IsRunning => stream is not null;

    /// <summary>The frame size the stream was started for (a new size restarts it).</summary>
    private ImageLimits? streamLimits;

    /// <summary>Starts (or moves) the live view to <paramref name="display"/>, sized like the model's screenshots.</summary>
    public async Task Start(DisplayInfo display, ImageLimits limits, double fps = 15)
    {
        // A running view that is at least as large serves as is (scaled down).
        if (Display == display && stream is not null && streamLimits is { } now && (now == limits || Width(display, now) >= Width(display, limits))) return;
        await Stop();
        streamLimits = limits;
        if (LockState.ScreenIsLocked || ScreenCapturer.Monitor(display) is not { } monitor) return;
        var size = ScreenshotSizing.Fit(display.PixelWidth, display.PixelHeight, limits);
        var mine = ++turn;
        void Put(byte[] pixels, int width, int height, int stride)
        {
            var at = DateTime.UtcNow;
            var grid = ScreenImage.Grid(pixels, width, height, stride, size.Width, size.Height);
            if (Volatile.Read(ref turn) == mine) Box.Put(pixels, width, height, stride, (size.Width, size.Height), grid, at);
        }
        void Ended() => MainActor.Post(() =>
        {
            if (turn != mine) return;
            stream?.Dispose();
            stream = null;
            Display = null;
        });
        Box.Reset();
        var made = await Task.Run<IDisposable?>(async () =>
        {
            if (await WindowCapture.Borderless.Value)
                try { return CaptureStream.Open(monitor, isWindow: false, fps, Put, Ended); }
                catch (Exception e) when (CaptureStream.IsRefusal(e)) { }
            return new Glances(display.Frame, fps, Put, Ended);
        });
        if (turn != mine) { made?.Dispose(); return; }
        stream = made;
        Display = display;
    }

    private static int Width(DisplayInfo d, ImageLimits limits) => ScreenshotSizing.Fit(d.PixelWidth, d.PixelHeight, limits).Width;

    public async Task Stop()
    {
        turn += 1;
        if (stream is not { } old) return;
        stream = null;
        Display = null;
        Box.Reset();
        await Task.Run(old.Dispose);
    }

    /// <summary>The newest frame of <paramref name="display"/>, if the screen has been quiet for at
    /// least <paramref name="quiet"/> seconds. The stream sends nothing while the screen is
    /// still, so an older frame is still the current picture while it runs.</summary>
    public async Task<ScreenImage?> Frame(DisplayInfo display, CGRect? focus = null, double quiet = 0.12)
    {
        if (!IsRunning || Display != display) return null;
        var region = focus is { } f ? ChangeLog.Normalize(f, display.Frame) : (CGRect?)null;
        if ((DateTime.UtcNow - Box.LastChange(region)).TotalSeconds < quiet) return null;
        return await Task.Run(() => Box.Latest?.Image);
    }

    /// <summary>Waits for the screen to react to an action that ran at <paramref name="since"/>:
    /// returns once it changed and then stayed quiet for <paramref name="quiet"/> seconds, or
    /// once nothing changed for <paramref name="idle"/> seconds, or after <paramref name="maximum"/>.
    /// Returns whether the screen changed.
    /// <paramref name="focus"/> (global points) limits this to changes there, so motion in
    /// other windows does not keep the agent waiting.</summary>
    public async Task<bool> Settle(DateTime since, CGRect? focus = null, double quiet = 0.2, double idle = 0.6, double maximum = 2.0)
    {
        if (!IsRunning || Display is not { } display) return false;
        var region = focus is { } f ? ChangeLog.Normalize(f, display.Frame) : (CGRect?)null;
        while (true)
        {
            var last = Box.LastChange(region);
            if (ScreenSettling.Settled(DateTime.UtcNow, since, last, quiet, idle, maximum) is { } done) return done;
            await MainActor.Sleep(Math.Min(0.04, quiet / 4));
        }
    }

    /// <summary>Looks at the display again and again, where Windows would draw a yellow frame
    /// around it for as long as a stream runs (Windows 10), or has no stream.</summary>
    private sealed class Glances : IDisposable
    {
        private volatile bool over;

        public Glances(CGRect place, double fps, WindowCapture.FrameHandler heard, Action ended)
        {
            _ = Task.Run(async () =>
            {
                ScreenImage? last = null;
                var failed = 0;
                while (!over)
                {
                    var began = DateTime.UtcNow;
                    var now = LockState.ScreenIsLocked ? null : WindowCapture.Copied(place);
                    if (over) return;
                    if (now is null)
                    {
                        if (++failed > 20) { ended(); return; }
                    }
                    else
                    {
                        failed = 0;
                        // The same picture is no news, as with a stream.
                        if (last is null || !now.Pixels.AsSpan().SequenceEqual(last.Pixels)) heard(now.Pixels, now.Width, now.Height, now.Width);
                        last = now;
                    }
                    // (Each look copies the whole screen: a slow PC gets twice as long to rest.)
                    var took = (DateTime.UtcNow - began).TotalSeconds;
                    var rest = TimeSpan.FromSeconds(Math.Max(1 / Math.Max(1, fps) - took, 2 * took));
                    if (rest > TimeSpan.Zero) await Task.Delay(rest).ConfigureAwait(false);
                }
            });
        }

        public void Dispose() => over = true;
    }
}
