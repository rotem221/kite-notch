using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

namespace Kitte.App;

/// <summary>One picture of the camera: four bytes for each dot.</summary>
public sealed record CameraFrame(byte[] Dots, int Width, int Height);

/// <summary>Keeps the camera's latest frame (called on the camera's threads).</summary>
public sealed class FrameGrabber
{
    private readonly Lock gate = new();
    private CameraFrame? latest;

    public void Arrived(MediaFrameReader reader)
    {
        try
        {
            using var frame = reader.TryAcquireLatestFrame();
            using var picture = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (picture is null) return;
            using var plain = SoftwareBitmap.Convert(picture, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
            var dots = new byte[plain.PixelWidth * plain.PixelHeight * 4];
            plain.CopyToBuffer(dots.AsBuffer());
            lock (gate) latest = new(dots, plain.PixelWidth, plain.PixelHeight);
        }
        // A frame that came while the camera was being closed.
        catch (Exception e) when (e is COMException or ObjectDisposedException or ArgumentException) { }
    }

    public CameraFrame? Take() { lock (gate) return latest; }
}

/// <summary>"Look at what I'm showing you": a camera window with a countdown at the
/// bottom of the screen, then one photo. The camera runs only for those seconds.</summary>
public static class CameraLook
{
    private static Outcome<ImagePayload, CameraError> Failure(string why) => Outcome<ImagePayload, CameraError>.Failure(new CameraError(why));
    private static Outcome<ImagePayload, CameraError> Refused => Failure("No camera permission. Tell the user: "
        + Say("הגדרות › פרטיות ואבטחה › מצלמה, גם לאפליקציות שולחן העבודה.", "Settings › Privacy & security › Camera, also for desktop apps."));

    public static async Task<Outcome<ImagePayload, CameraError>> Photo(double countdown)
    {
        if (Permissions.Camera != PermissionState.Granted) return Refused;
        MediaCapture? camera = null;
        MediaFrameReader? reader = null;
        CameraWindow? window = null;
        try
        {
            camera = new MediaCapture();
            // Sound is not touched: the microphone stays with whoever has it.
            await camera.InitializeAsync(new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl,
            });
            // The camera that sees colours, not the one for recognising faces.
            var source = camera.FrameSources.Values.Where(s => s.Info.SourceKind == MediaFrameSourceKind.Color)
                .OrderBy(s => s.Info.MediaStreamType == MediaStreamType.VideoPreview ? 0 : 1).FirstOrDefault();
            if (source is null) return Failure("No camera found on this PC.");
            reader = await camera.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            var grabber = new FrameGrabber();
            reader.FrameArrived += (sender, _) => grabber.Arrived(sender);

            window = new CameraWindow(grabber);
            window.Show();
            if (await reader.StartAsync() != MediaFrameReaderStartStatus.Success) return Failure("The camera is busy.");

            var left = (int)Math.Round(countdown, MidpointRounding.AwayFromZero);
            while (left > 0)
            {
                window.SetCount(left.Plain());
                await MainActor.Sleep(1);
                left--;
            }
            window.SetCount("📸");
            await MainActor.Sleep(0.15);
            if (grabber.Take() is not { } frame) return Failure("The camera gave no picture.");
            return await Task.Run(() => Encode(frame)) is { } payload ? Outcome<ImagePayload, CameraError>.Success(payload) : Failure("The camera gave no picture.");
        }
        // Closed by the privacy page.
        catch (UnauthorizedAccessException) { return Refused; }
        catch (COMException e)
        {
            VoiceLog.Write($"the camera did not open: 0x{e.HResult:X8}");
            return Failure(unchecked((uint)e.HResult) switch
            {
                0xC00DABE0 => "No camera found on this PC.",
                0xC00D3704 or 0xC00D3EA3 => "The camera is busy.",
                _ => "The camera did not open.",
            });
        }
        // Editions of Windows without the media parts, and a camera taken out in the middle.
        catch (Exception e) when (e is TypeLoadException or InvalidOperationException or IOException or ArgumentException) { return Failure("No camera found on this PC."); }
        finally
        {
            window?.Close();
            // The light goes off now, and not when .NET gets round to it.
            var (r, c) = (reader, camera);
            _ = Task.Run(async () =>
            {
                try { if (r is not null) await r.StopAsync(); }
                catch (Exception e) when (e is COMException or ObjectDisposedException or InvalidOperationException) { }
                r?.Dispose();
                c?.Dispose();
            });
        }
    }

    private static ImagePayload? Encode(CameraFrame frame)
    {
        var scale = Math.Min(1, 1280.0 / Math.Max(frame.Width, 1));
        BitmapSource picture = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Dots, frame.Width * 4);
        if (scale < 1) picture = new TransformedBitmap(picture, new ScaleTransform(scale, scale));
        var jpeg = new JpegBitmapEncoder { QualityLevel = 80 };
        jpeg.Frames.Add(BitmapFrame.Create(picture));
        using var memory = new MemoryStream();
        jpeg.Save(memory);
        return memory.Length == 0 ? null : new ImagePayload(Convert.ToBase64String(memory.ToArray()), "image/jpeg", picture.PixelWidth, picture.PixelHeight);
    }
}

/// <summary>A small mirrored camera view above the taskbar, with the countdown.</summary>
public sealed class CameraWindow : KitteWindow
{
    private const double Wide = 440, High = 300;
    private readonly FrameGrabber grabber;
    private readonly Image preview = new()
    {
        Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(-1, 1),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock label = new()
    {
        FontSize = 34, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 14),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Color = Colors.Black, Opacity = 1 },
    };
    private WriteableBitmap? screen;
    private CameraFrame? shown;

    public CameraWindow(FrameGrabber grabber)
    {
        this.grabber = grabber;
        ClickThrough = true;
        // A mirror is not turned round with the language.
        FlowDirection = FlowDirection.LeftToRight;
        Width = Wide;
        Height = High;
        // Above the place of the capsule, which goes on showing what Kitte does.
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Wide) / 2;
        Top = area.Bottom - High - 90;
        var view = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, Wide, High), 22, 22), Background = Brushes.Black };
        view.Children.Add(preview);
        view.Children.Add(label);
        Content = view;
        Opacity = 0;
        Loaded += (_, _) => BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(Theme.Moves ? 0.25 : 0)));
        CompositionTarget.Rendering += Draw;
        Closed += (_, _) => CompositionTarget.Rendering -= Draw;
    }

    /// <summary>With every redrawing of the screen, when the camera has something new.</summary>
    private void Draw(object? sender, EventArgs e) => Frames.Run(Picture, () => CompositionTarget.Rendering -= Draw);

    private void Picture()
    {
        if (grabber.Take() is not { } frame || ReferenceEquals(frame, shown)) return;
        shown = frame;
        if (screen is null || screen.PixelWidth != frame.Width || screen.PixelHeight != frame.Height)
            preview.Source = screen = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
        screen.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Dots, frame.Width * 4, 0);
    }

    public void SetCount(string text) => label.Text = text;
}
