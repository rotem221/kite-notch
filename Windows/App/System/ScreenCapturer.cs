using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;
using Imaging = Windows.Graphics.Imaging;

namespace Kitte.App;

/// <summary>Why there is no picture. (The cases of the Mac's enum are the nested types.)</summary>
public abstract class CaptureError(string message) : Exception(message)
{
    /// <summary>Windows needs no permission for it, but shows nobody a locked screen.</summary>
    public sealed class NoPermission() : CaptureError(Say("Windows נעול, או שואל עכשיו שאלה משלו על כל המסך, ואז אי אפשר לראות אותו.", "Windows is locked, or is asking something of its own over the whole screen, so the screen cannot be seen."));
    public sealed class DisplayNotFound() : CaptureError(Say("המסך לא נמצא (אולי נותק).", "The display was not found (maybe it was disconnected)."));
    public sealed class NotLooking() : CaptureError(Say("לא מסתכל על המסך", "Not looking at the screen"));
    public sealed class EncodeFailed() : CaptureError(Say("קידוד צילום המסך נכשל.", "Could not encode the screenshot."));
}

/// <summary>Screenshots. Kitte's own windows are left out of every capture by Windows
/// (<see cref="CaptureShield"/>), so the model sees the user's work, not the assistant.</summary>
public sealed class ScreenCapturer : IScreenProvider
{
    public double JpegQuality { get; set; } = 0.8;
    /// <summary>When set and running on the display, its newest frame is used instead
    /// of a new screenshot, and actions wait for the screen to settle.</summary>
    public LiveScreen? Live { get; set; }
    /// <summary>Frames served from the live view (for the self-test and logs).</summary>
    public int LiveFramesUsed { get; private set; }
    /// <summary>Where the latest action happened (global points): the window it hit,
    /// or null for the whole screen. Settling only watches this area.</summary>
    public CGRect? Focus { get; set; }

    /// <summary>The latest action, and until when the screen was watched after it.</summary>
    private DateTime? actionAt, watchedUntil;

    public Task<bool?> WaitForScreen(DateTime since, double minimum) => WaitForScreen(since, minimum, idle: 0.6);
    public Task<bool?> WaitForScreen(DateTime since, double minimum, double idle) => WaitForScreen(since, minimum, idle, quiet: 0.2);

    public async Task<bool?> WaitForScreen(DateTime since, double minimum, double idle, double quiet)
    {
        if (Live is not { IsRunning: true } live)
        {
            if (minimum > 0) await MainActor.Sleep(minimum);
            return null;
        }
        // A short floor so the event reaches the app before we look.
        await MainActor.Sleep(Math.Min(0.06, quiet));
        var changed = await live.Settle(since, Focus, quiet, idle);
        actionAt = since;
        watchedUntil = DateTime.UtcNow;
        return changed;
    }

    public async Task<bool> WaitUntilQuiet(double maximum)
    {
        if (Live is not { IsRunning: true } live)
        {
            if (maximum > 0) await MainActor.Sleep(maximum);
            return false;
        }
        // Still for half a second (or nothing moving at all): loaded.
        var from = ScreenSettling.WaitCounts(DateTime.UtcNow, maximum, actionAt, watchedUntil);
        var passed = (DateTime.UtcNow - from).TotalSeconds;
        await live.Settle(from, focus: null, quiet: 0.5, idle: 0.5, maximum: passed + maximum);
        if (from == actionAt) watchedUntil = DateTime.UtcNow;
        return true;
    }

    public Task<IReadOnlyList<DisplayInfo>> Displays() => Task.FromResult(CurrentDisplays());

    /// <summary>The displays now, the main one first.</summary>
    public static IReadOnlyList<DisplayInfo> CurrentDisplays()
    {
        var all = new List<(DisplayInfo Display, string Device)>();
        foreach (var monitor in Native.Monitors())
            if (Native.Monitor(monitor, out var whole, out _, out var main, out var device))
                all.Add((new(Id(monitor), "", whole, isMain: main, uiScale: Native.UiScaleOf(monitor)), device));
        var names = DisplayNames.For(all.Select(d => d.Device));
        return [.. all.Select((d, i) => d.Display with { Name = names.GetValueOrDefault(d.Device) ?? Say($"מסך {i + 1}", $"Display {i + 1}") }).OrderByDescending(d => d.IsMain)];
    }

    /// <summary>(Windows' handles have 32 bits that matter, also in a 64-bit program.)</summary>
    private static uint Id(nint monitor) => unchecked((uint)monitor);

    internal static nint? Monitor(DisplayInfo display)
    {
        foreach (var monitor in Native.Monitors()) if (Id(monitor) == display.Id) return monitor;
        // Displays that were set up anew have new handles: the one in the same place.
        foreach (var monitor in Native.Monitors()) if (Native.Monitor(monitor, out var whole, out _, out _, out _) && whole == display.Frame) return monitor;
        return null;
    }

    private static Task<ScreenImage> Whole(DisplayInfo display) => WindowCapture.Monitor(Monitor(display) ?? throw new CaptureError.DisplayNotFound());

    /// <summary>False while the user asked not to look: no picture is taken, and a task
    /// that needs one waits.</summary>
    public Func<bool> MayLook { get; set; } = () => true;
    /// <summary>The task that waited is no longer wanted.</summary>
    public Func<bool> StillWanted { get; set; } = () => true;

    /// <summary>A picture that is still wanted when it is ready; one taken just before
    /// the user asked not to look is thrown away.</summary>
    private async Task<ImagePayload> Looking(Func<Task<ImagePayload>> take)
    {
        while (true)
        {
            while (!MayLook())
            {
                if (!StillWanted()) throw new CaptureError.NotLooking();
                await MainActor.Sleep(0.2);
            }
            var picture = await take();
            if (MayLook()) return picture;
        }
    }

    public Task<ImagePayload> Capture(DisplayInfo display, ImageLimits limits, IReadOnlyList<Annotation> marks) => Looking(() => Take(display, limits, marks));

    private async Task<ImagePayload> Take(DisplayInfo display, ImageLimits limits, IReadOnlyList<Annotation> marks)
    {
        var size = ScreenshotSizing.Fit(display.PixelWidth, display.PixelHeight, limits);
        ScreenImage image;
        if (Live is { } live && await live.Frame(display, Focus) is { } full && full.Width >= size.Width && full.Height >= size.Height)
        {
            LiveFramesUsed += 1;
            image = await Task.Run(() => full.Scaled(size.Width, size.Height));
        }
        else
        {
            var whole = await Whole(display);
            image = await Task.Run(() => whole.Scaled(size.Width, size.Height));
        }
        if (marks.Count > 0) image = Draw(marks, image, display);
        return await Encoded(image, JpegQuality);
    }

    public Task<ImagePayload> CaptureRegion(CGRect rect, DisplayInfo display, ImageLimits limits) => Looking(() => TakeRegion(rect, display, limits));

    private async Task<ImagePayload> TakeRegion(CGRect rect, DisplayInfo display, ImageLimits limits)
    {
        var whole = await Whole(display);
        // In the display's own space.
        var part = whole.Crop(rect.OffsetBy(-display.Frame.MinX, -display.Frame.MinY));
        var size = ScreenshotSizing.Fit(part.Width, part.Height, limits);
        return await Encoded(await Task.Run(() => part.Scaled(size.Width, size.Height)), JpegQuality);
    }

    /// <summary>A screen area (global points) at full resolution, without Kitte's own windows.</summary>
    public async Task<ScreenImage> CaptureImage(CGRect rect)
    {
        if (!MayLook()) throw new CaptureError.NotLooking();
        var all = CurrentDisplays();
        var display = all.FirstOrDefault(d => d.Frame.Contains(rect.Center)) ?? all.FirstOrDefault() ?? throw new CaptureError.DisplayNotFound();
        var whole = await Whole(display);
        return whole.Crop(rect.Intersection(display.Frame).OffsetBy(-display.Frame.MinX, -display.Frame.MinY));
    }

    // MARK: Files

    public static ImagePayload Encode(ScreenImage image, double quality) => Task.Run(() => Encoded(image, quality)).GetAwaiter().GetResult();

    internal static async Task<ImagePayload> Encoded(ScreenImage image, double quality) =>
        new(Convert.ToBase64String(await FileOf(image, quality)), "image/jpeg", image.Width, image.Height);

    /// <summary>A picture of the screen back to its dots.</summary>
    internal static Task<PictureDots?> Dots(ImagePayload picture) => Task.Run(async () =>
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(Convert.FromBase64String(picture.Base64));
                await writer.StoreAsync();
                writer.DetachStream();
            }
            var frame = await Imaging.BitmapDecoder.CreateAsync(stream);
            var data = await frame.GetPixelDataAsync(Imaging.BitmapPixelFormat.Bgra8, Imaging.BitmapAlphaMode.Ignore, new Imaging.BitmapTransform(),
                Imaging.ExifOrientationMode.IgnoreExifOrientation, Imaging.ColorManagementMode.DoNotColorManage);
            var bgra = data.DetachPixelData();
            var rgb = new byte[bgra.Length / 4 * 3];
            for (int i = 0, k = 0; k < rgb.Length; i += 4, k += 3) (rgb[k], rgb[k + 1], rgb[k + 2]) = (bgra[i + 2], bgra[i + 1], bgra[i]);
            return new PictureDots((int)frame.PixelWidth, (int)frame.PixelHeight, rgb);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or FormatException) { return null; }
    });

    /// <summary>JPEG with a quality from 0 to 1; PNG without one. (WPF's own encoders would
    /// leave a window behind on every thread they ran on.)</summary>
    internal static Task<byte[]> FileOf(ScreenImage image, double? quality) => Task.Run(async () =>
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            var options = new Imaging.BitmapPropertySet();
            if (quality is { } q) options.Add("ImageQuality", new Imaging.BitmapTypedValue((float)Math.Clamp(q, 0.05, 1), Windows.Foundation.PropertyType.Single));
            var encoder = await Imaging.BitmapEncoder.CreateAsync(quality is null ? Imaging.BitmapEncoder.PngEncoderId : Imaging.BitmapEncoder.JpegEncoderId, stream, options);
            encoder.SetPixelData(Imaging.BitmapPixelFormat.Bgra8, Imaging.BitmapAlphaMode.Ignore, (uint)image.Width, (uint)image.Height, 96, 96, image.Pixels);
            await encoder.FlushAsync();
            var bytes = new byte[stream.Size];
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)bytes.Length);
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException) { throw new CaptureError.EncodeFailed(); }
    });

    /// <summary>Draws the user's on-screen marks into the screenshot so the model sees
    /// what the user circled or wrote. Main thread.</summary>
    internal static ScreenImage Draw(IReadOnlyList<Annotation> marks, ScreenImage on, DisplayInfo display)
    {
        double sx = on.Width / display.Frame.Width, sy = on.Height / display.Frame.Height, unit = sx * display.UiScale;
        Point P(CGPoint g) => new((g.X - display.Frame.MinX) * sx, (g.Y - display.Frame.MinY) * sy);
        var ink = new SolidColorBrush(Color.FromRgb(0xFF, 0x1A, 0x99));
        ink.Freeze();
        var pen = new Pen(ink, Math.Max(3, 3 * unit)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(BitmapSource.Create(on.Width, on.Height, 96, 96, PixelFormats.Bgr32, null, on.Pixels, on.Width * 4), new Rect(0, 0, on.Width, on.Height));
            foreach (var m in marks)
            {
                if (m.Points.Count == 0) continue;
                switch (m.Kind)
                {
                    case AnnotationKind.Freehand or AnnotationKind.Arrow:
                        var path = new StreamGeometry();
                        using (var g = path.Open())
                        {
                            g.BeginFigure(P(m.Points[0]), isFilled: false, isClosed: false);
                            foreach (var p in m.Points.Skip(1)) g.LineTo(P(p), isStroked: true, isSmoothJoin: true);
                        }
                        dc.DrawGeometry(null, pen, path);
                        break;
                    case AnnotationKind.Rect or AnnotationKind.Highlight when m.Points.Count >= 2:
                        dc.DrawRectangle(null, pen, new Rect(P(m.Points[0]), P(m.Points[1])));
                        break;
                    case AnnotationKind.Circle when m.Points.Count >= 2:
                        var r = new Rect(P(m.Points[0]), P(m.Points[1]));
                        dc.DrawEllipse(null, pen, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2);
                        break;
                    case AnnotationKind.Text when m.Text is { Length: > 0 } text:
                        var rtl = text.HasHebrew();
                        var words = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                            new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), Math.Max(6, 18 * unit), ink, 1);
                        var at = P(m.Points[0]);
                        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)), null, new Rect(at.X, at.Y, words.Width, words.Height));
                        // Right-to-left text is placed by its right end.
                        dc.DrawText(words, rtl ? new Point(at.X + words.Width, at.Y) : at);
                        break;
                }
            }
        }
        var drawn = new RenderTargetBitmap(on.Width, on.Height, 96, 96, PixelFormats.Pbgra32);
        drawn.Render(visual);
        var pixels = new byte[on.Width * on.Height * 4];
        drawn.CopyPixels(pixels, on.Width * 4, 0);
        return new(on.Width, on.Height, pixels);
    }
}

/// <summary>What displays are called ("DELL U2723QE"): their makers' names, which Windows keeps
/// apart from the display itself.</summary>
internal static class DisplayNames
{
    private static readonly object Gate = new();
    private static string known = "";
    private static Dictionary<string, string> names = [];

    /// <summary>By device name (<c>\\.\DISPLAY1</c>).</summary>
    public static Dictionary<string, string> For(IEnumerable<string> devices)
    {
        var now = devices.Joined("|");
        lock (Gate)
        {
            if (now != known) { names = Read(); known = now; }
            return names;
        }
    }

    private static unsafe Dictionary<string, string> Read()
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        const uint active = 2; // QDC_ONLY_ACTIVE_PATHS
        // DISPLAYCONFIG_PATH_INFO is 72 bytes, DISPLAYCONFIG_MODE_INFO 64.
        if (GetDisplayConfigBufferSizes(active, out var paths, out var modes) != 0 || paths == 0) return all;
        var path = new byte[paths * 72];
        var mode = new byte[Math.Max(1, modes) * 64];
        fixed (byte* p = path, m = mode)
        {
            if (QueryDisplayConfig(active, ref paths, p, ref modes, m, 0) != 0) return all;
            for (var i = 0; i < paths; i++)
            {
                var one = p + i * 72;
                // The source with its device name, then the target with its maker's name.
                if (Asked(1, 84, 20, 32, one) is { } device && Asked(2, 420, 36, 64, one + 20) is { } name) all.TryAdd(device, name);
            }
        }
        return all;
    }

    /// <param name="kind">1 for a source, 2 for a target.</param>
    /// <param name="size">Bytes of the whole answer: 20 of a header, then what was asked.</param>
    /// <param name="at">Where the name stands in it, of <paramref name="length"/> characters.</param>
    /// <param name="whose">The adapter (8 bytes) and the id (4).</param>
    private static unsafe string? Asked(uint kind, uint size, int at, int length, byte* whose)
    {
        var info = stackalloc byte[420];
        new Span<byte>(info, 420).Clear();
        *(uint*)info = kind;
        *(uint*)(info + 4) = size;
        new ReadOnlySpan<byte>(whose, 12).CopyTo(new Span<byte>(info + 8, 12));
        if (DisplayConfigGetDeviceInfo(info) != 0) return null;
        var text = new ReadOnlySpan<char>(info + at, length);
        var end = text.IndexOf('\0');
        var found = (end >= 0 ? text[..end] : text).ToString().Trim();
        return found.Length > 0 ? found : null;
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern unsafe int QueryDisplayConfig(uint flags, ref uint paths, byte* path, ref uint modes, byte* mode, nint topology);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern unsafe int DisplayConfigGetDeviceInfo(byte* info);
}
