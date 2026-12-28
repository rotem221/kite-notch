using System.Runtime.InteropServices;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Security.Authorization.AppCapabilityAccess;
using WinRT;

namespace Kitte.App;

/// <summary>A picture in memory: four bytes a pixel (blue, green, red, nothing), rows from
/// the top with nothing between them. (<c>CGImage</c> on the Mac.)</summary>
public sealed class ScreenImage(int width, int height, byte[] pixels)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    internal byte[] Pixels { get; } = pixels;

    /// <summary>A part of it, in its own pixels.</summary>
    public ScreenImage Crop(CGRect to)
    {
        int left = Math.Clamp((int)Math.Floor(to.MinX), 0, Width - 1), top = Math.Clamp((int)Math.Floor(to.MinY), 0, Height - 1);
        int right = Math.Clamp((int)Math.Ceiling(to.MaxX), left + 1, Width), bottom = Math.Clamp((int)Math.Ceiling(to.MaxY), top + 1, Height);
        if (left == 0 && top == 0 && right == Width && bottom == Height) return this;
        int w = right - left, h = bottom - top;
        var part = new byte[w * h * 4];
        for (var y = 0; y < h; y++) Buffer.BlockCopy(Pixels, ((top + y) * Width + left) * 4, part, y * w * 4, w * 4);
        return new(w, h, part);
    }

    /// <summary>Smaller: each pixel is the average of those it stands for, so thin letters
    /// stay readable.</summary>
    public ScreenImage Scaled(int width, int height) => width == Width && height == Height ? this : new(width, height, Shrink(Pixels, Width, Height, Width, width, height));

    /// <param name="stride">Pixels from one row to the next in <paramref name="from"/>.</param>
    internal static byte[] Shrink(byte[] from, int fromWidth, int fromHeight, int stride, int width, int height)
    {
        var to = new byte[width * height * 4];
        double sx = (double)fromWidth / width, sy = (double)fromHeight / height;
        // How much of each source column belongs to each new one, in 1/4096.
        var first = new int[width];
        var weights = new int[width][];
        for (var x = 0; x < width; x++) (first[x], weights[x]) = Shares(x * sx, (x + 1) * sx, fromWidth);
        Parallel.For(0, height, y =>
        {
            var (top, rows) = Shares(y * sy, (y + 1) * sy, fromHeight);
            Span<long> sum = stackalloc long[3];
            for (var x = 0; x < width; x++)
            {
                sum.Clear();
                var columns = weights[x];
                for (var r = 0; r < rows.Length; r++)
                {
                    var i = ((top + r) * stride + first[x]) * 4;
                    long b = 0, g = 0, d = 0;
                    foreach (var share in columns)
                    {
                        b += from[i] * share; g += from[i + 1] * share; d += from[i + 2] * share;
                        i += 4;
                    }
                    sum[0] += b * rows[r]; sum[1] += g * rows[r]; sum[2] += d * rows[r];
                }
                var o = (y * width + x) * 4;
                for (var c = 0; c < 3; c++) to[o + c] = (byte)Math.Min(255, (sum[c] + (1 << 23)) >> 24);
                to[o + 3] = 255;
            }
        });
        return to;
    }

    private static (int First, int[] Shares) Shares(double from, double to, int length)
    {
        int first = Math.Clamp((int)Math.Floor(from), 0, length - 1), last = Math.Clamp((int)Math.Ceiling(to), first + 1, length);
        var shares = new int[last - first];
        var left = 4096;
        for (var i = 0; i < shares.Length; i++)
        {
            var part = Math.Max(0, Math.Min(to, first + i + 1) - Math.Max(from, first + i)) / (to - from);
            shares[i] = i == shares.Length - 1 ? left : Math.Min(left, (int)Math.Round(part * 4096));
            left -= shares[i];
        }
        return (first, shares);
    }

    public LumaGrid Grid(int cols = 96, int rows = 60) => Grid(Pixels, Width, Height, Width, Width, Height, cols, rows);

    /// <summary>Brightness samples of a frame, one point for each cell. Each point is the
    /// average of what one pixel of a picture of <paramref name="seenWidth"/>×<paramref name="seenHeight"/>
    /// stands for, so thin letters count as they do in the picture.</summary>
    internal static LumaGrid Grid(byte[] pixels, int width, int height, int stride, int seenWidth, int seenHeight, int cols = 96, int rows = 60)
    {
        var values = new byte[cols * rows];
        int acrossOne = Math.Max(1, (int)Math.Round((double)width / Math.Max(1, seenWidth))), downOne = Math.Max(1, (int)Math.Round((double)height / Math.Max(1, seenHeight)));
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                int top = Math.Clamp((2 * r + 1) * height / (2 * rows), 0, Math.Max(0, height - downOne)), left = Math.Clamp((2 * c + 1) * width / (2 * cols), 0, Math.Max(0, width - acrossOne));
                int sum = 0, n = 0;
                for (var y = top; y < Math.Min(height, top + downOne); y++)
                    for (var x = left; x < Math.Min(width, left + acrossOne); x++, n++)
                    {
                        var i = (y * stride + x) * 4;
                        sum += (pixels[i + 2] * 77 + pixels[i + 1] * 150 + pixels[i] * 29) >> 8;
                    }
                values[r * cols + c] = (byte)(sum / Math.Max(1, n));
            }
        return new(cols, rows, values);
    }
}

/// <summary>Pictures of one display or one window, also of a window that others cover.
///
/// Windows.Graphics.Capture where it can work without the yellow frame it draws
/// around what is captured (Windows 11); on Windows 10, where the frame cannot
/// be left out, <c>BitBlt</c> and <c>PrintWindow</c> go first. Everything here runs off the
/// main thread. On an HDR display Windows turns the picture into the ordinary
/// range, and very bright parts may come out white.</summary>
internal static class WindowCapture
{
    /// <summary>Pixels are good only during the call.</summary>
    public delegate void FrameHandler(byte[] pixels, int width, int height, int stride);

    // MARK: One picture

    public static async Task<ScreenImage> Monitor(nint monitor)
    {
        if (LockState.ScreenIsLocked) throw new CaptureError.NoPermission();
        if (!Native.Monitor(monitor, out var whole, out _, out _, out _)) throw new CaptureError.DisplayNotFound();
        return await Task.Run(async () =>
        {
            if (await Borderless.Value && await Once(monitor, isWindow: false) is { } image) return image;
            return Copied(whole) ?? await Once(monitor, isWindow: false) ?? throw new CaptureError.EncodeFailed();
        });
    }

    /// <summary>The window by itself, without its shadow. One that is minimised has no picture.</summary>
    public static async Task<ScreenImage> Window(nint window)
    {
        if (LockState.ScreenIsLocked) throw new CaptureError.NoPermission();
        if (!Native.IsWindow(window) || Native.IsIconic(window) || !Native.IsWindowVisible(window)) throw new CaptureError.DisplayNotFound();
        return await Task.Run(async () =>
        {
            if (await Borderless.Value && await Once(window, isWindow: true) is { } image) return image;
            return Printed(window) ?? await Once(window, isWindow: true) ?? throw new CaptureError.EncodeFailed();
        });
    }

    private static async Task<ScreenImage?> Once(nint target, bool isWindow)
    {
        var first = new TaskCompletionSource<ScreenImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var stream = CaptureStream.Open(target, isWindow, fps: 60, (pixels, width, height, stride) =>
            {
                if (first.Task.IsCompleted) return;
                var own = new byte[width * height * 4];
                for (var y = 0; y < height; y++) Buffer.BlockCopy(pixels, y * stride * 4, own, y * width * 4, width * 4);
                first.TrySetResult(new(width, height, own));
            }, () => first.TrySetResult(null));
            return await Task.WhenAny(first.Task, Task.Delay(1000)) == first.Task ? await first.Task : null;
        }
        catch (Exception e) when (CaptureStream.IsRefusal(e)) { return null; }
    }

    /// <summary>Whether Windows lets a program capture without the yellow frame. Asked once
    /// (an ordinary desktop program is allowed without a question to the user).</summary>
    public static readonly Lazy<Task<bool>> Borderless = new(() => Task.Run(async () =>
    {
        try
        {
            if (!GraphicsCaptureSession.IsSupported() || !ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired")) return false;
            return await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless)
                is not (AppCapabilityAccessStatus.DeniedByUser or AppCapabilityAccessStatus.DeniedBySystem);
        }
        catch (Exception) { return false; }
    }));

    // MARK: The older ways

    /// <summary>A part of the desktop as it is shown. Windows leaves Kitte's own windows out here too.</summary>
    public static ScreenImage? Copied(CGRect place)
    {
        var screen = Native.GetDC(0);
        if (screen == 0) return null;
        try { return Drawn(screen, (int)place.Width, (int)place.Height, dc => Native.BitBlt(dc, 0, 0, (int)place.Width, (int)place.Height, screen, (int)place.MinX, (int)place.MinY, 0x00CC0020 /* SRCCOPY */)); }
        finally { _ = Native.ReleaseDC(0, screen); }
    }

    private static ScreenImage? Printed(nint window)
    {
        // The window draws itself: one that hangs would hold this up.
        if (Native.IsHungAppWindow(window) || !Native.GetWindowRect(window, out var r)) return null;
        var whole = r.Cg;
        var screen = Native.GetDC(0);
        if (screen == 0) return null;
        try
        {
            var image = Drawn(screen, (int)whole.Width, (int)whole.Height, dc => Native.PrintWindow(window, dc, 2 /* PW_RENDERFULLCONTENT */));
            // Without the invisible edges around it.
            return image is null || Native.FrameOf(window) is not { } seen ? image : image.Crop(seen.OffsetBy(-whole.MinX, -whole.MinY));
        }
        finally { _ = Native.ReleaseDC(0, screen); }
    }

    private static unsafe ScreenImage? Drawn(nint screen, int width, int height, Func<nint, bool> draw)
    {
        if (width <= 0 || height <= 0) return null;
        var dc = Native.CreateCompatibleDC(screen);
        if (dc == 0) return null;
        // A negative height: rows from the top.
        var header = new Native.BitmapInfoHeader { Size = (uint)sizeof(Native.BitmapInfoHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var bitmap = Native.CreateDIBSection(dc, &header, 0, out var bits, 0, 0);
        var before = bitmap == 0 ? 0 : Native.SelectObject(dc, bitmap);
        try
        {
            if (bitmap == 0 || bits == 0 || !draw(dc)) return null;
            Native.GdiFlush();
            var pixels = new byte[width * height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return new(width, height, pixels);
        }
        finally
        {
            if (before != 0) Native.SelectObject(dc, before);
            if (bitmap != 0) Native.DeleteObject(bitmap);
            Native.DeleteDC(dc);
        }
    }
}

/// <summary>A running capture of a display or a window. Windows sends a picture only when
/// something in it changed; the newest one is always handed on, at most
/// <c>fps</c> times a second. Opened off the main thread; disposed of from any.</summary>
internal sealed class CaptureStream : IDisposable
{
    private readonly object gate = new();
    private readonly WindowCapture.FrameHandler heard;
    private readonly Action ended;
    private readonly TimeSpan pause;
    private readonly GraphicsCaptureItem item;
    private readonly IDirect3DDevice device;
    private Direct3D11CaptureFramePool? pool;
    private GraphicsCaptureSession? session;
    private Windows.Graphics.SizeInt32 size;
    private Direct3D11CaptureFrame? waiting;
    private bool working;
    private DateTime last = DateTime.MinValue;
    private byte[] buffer = [];

    private const DirectXPixelFormat Format = DirectXPixelFormat.B8G8R8A8UIntNormalized;

    /// <summary>Windows would not capture this; nothing is wrong with Kitte.</summary>
    public static bool IsRefusal(Exception e) => e is COMException or InvalidOperationException or ArgumentException or InvalidCastException or UnauthorizedAccessException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException;

    public static CaptureStream Open(nint target, bool isWindow, double fps, WindowCapture.FrameHandler heard, Action ended)
    {
        try { return new(target, isWindow, fps, heard, ended); }
        // The graphics driver was restarted or changed: once more with a new device.
        catch (COMException) { Device.Forget(); return new(target, isWindow, fps, heard, ended); }
    }

    private CaptureStream(nint target, bool isWindow, double fps, WindowCapture.FrameHandler heard, Action ended)
    {
        this.heard = heard;
        this.ended = ended;
        pause = TimeSpan.FromSeconds(1 / Math.Max(1, fps));
        item = Item(target, isWindow);
        device = Device.Shared;
        size = item.Size;
        if (size.Width <= 0 || size.Height <= 0) throw new InvalidOperationException("nothing to capture");
        // One picture is held here while the next ones come.
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, Format, 3, size);
        try
        {
            pool.FrameArrived += Arrived;
            item.Closed += Closed;
            session = pool.CreateCaptureSession(item);
            // The user's pointer jumps back after every click: leave it out, so
            // a new frame means the content changed.
            session.IsCursorCaptureEnabled = false;
            const string type = "Windows.Graphics.Capture.GraphicsCaptureSession";
            if (ApiInformation.IsPropertyPresent(type, "IsBorderRequired"))
                try { session.IsBorderRequired = false; } catch (Exception e) when (IsRefusal(e)) { }
            if (ApiInformation.IsPropertyPresent(type, "MinUpdateInterval"))
                try { session.MinUpdateInterval = TimeSpan.FromMilliseconds(15); } catch (Exception e) when (IsRefusal(e)) { }
            session.StartCapture();
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        Direct3D11CaptureFramePool gone;
        GraphicsCaptureSession? stopped;
        lock (gate)
        {
            if (pool is null) return;
            (gone, pool) = (pool, null);
            (stopped, session) = (session, null);
            waiting?.Dispose();
            waiting = null;
        }
        // (Not under the lock: closing may wait for a picture that is just arriving, and that one waits for the lock.)
        gone.FrameArrived -= Arrived;
        item.Closed -= Closed;
        stopped?.Dispose();
        gone.Dispose();
    }

    private void Closed(GraphicsCaptureItem sender, object args) => ended();

    private void Arrived(Direct3D11CaptureFramePool sender, object args)
    {
        lock (gate)
        {
            if (pool is null) return;
            while (pool.TryGetNextFrame() is { } next) { waiting?.Dispose(); waiting = next; }
            if (waiting is null || working) return;
            working = true;
        }
        _ = Task.Run(Work);
    }

    private async Task Work()
    {
        while (true)
        {
            var rest = last + pause - DateTime.UtcNow;
            if (rest > TimeSpan.Zero) await Task.Delay(rest).ConfigureAwait(false);
            Direct3D11CaptureFrame frame;
            lock (gate)
            {
                if (pool is null || waiting is null) { working = false; return; }
                frame = waiting;
                waiting = null;
            }
            last = DateTime.UtcNow;
            try { await Read(frame).ConfigureAwait(false); }
            catch (Exception e) when (IsRefusal(e))
            {
                // The graphics device is gone (a driver update, another graphics card).
                Device.Forget();
                lock (gate) working = false;
                ended();
                return;
            }
            finally { frame.Dispose(); }
        }
    }

    private async Task Read(Direct3D11CaptureFrame frame)
    {
        var now = frame.ContentSize;
        // (Let go at once: it holds a picture as large as the screen in the graphics card's memory.)
        using (var surface = frame.Surface)
        using (var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface, BitmapAlphaMode.Ignore))
        {
            // The window grew: what is new stands outside this picture, and comes with the next.
            int width = Math.Min(bitmap.PixelWidth, now.Width), height = Math.Min(bitmap.PixelHeight, now.Height);
            if (width > 0 && height > 0)
            {
                var stride = Copy(bitmap, height);
                heard(buffer, width, height, stride);
            }
        }
        if (now.Width == size.Width && now.Height == size.Height || now.Width <= 0 || now.Height <= 0) return;
        lock (gate)
        {
            if (pool is null) return;
            size = now;
            waiting?.Dispose();
            waiting = null;
            pool.Recreate(device, Format, 3, size);
        }
    }

    /// <summary>Into <see cref="buffer"/>. Returns the pixels from one row to the next.</summary>
    private unsafe int Copy(SoftwareBitmap bitmap, int height)
    {
        using var locked = bitmap.LockBuffer(BitmapBufferAccessMode.Read);
        using var reference = locked.CreateReference();
        var plane = locked.GetPlaneDescription(0);
        var unknown = MarshalInspectable<object>.FromManaged(reference);
        nint access = 0;
        try
        {
            var iid = new Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"); // IMemoryBufferByteAccess
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out access));
            byte* from;
            uint length;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)(*(nint**)access)[3])(access, &from, &length));
            var count = Math.Min((long)plane.Stride * height, length - plane.StartIndex);
            if (buffer.Length < (long)plane.Stride * height) buffer = new byte[(long)plane.Stride * height];
            Marshal.Copy((nint)(from + plane.StartIndex), buffer, 0, (int)count);
            return plane.Stride / 4;
        }
        finally
        {
            if (access != 0) Marshal.Release(access);
            Marshal.Release(unknown);
        }
    }

    // MARK: From a handle

    private static unsafe GraphicsCaptureItem Item(nint target, bool isWindow)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(name, (uint)name.Length, out var text));
        nint factory = 0, made = 0;
        try
        {
            var interop = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"); // IGraphicsCaptureItemInterop
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text, &interop, &factory));
            var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"); // IGraphicsCaptureItem
            // After the three of IUnknown: CreateForWindow, CreateForMonitor.
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[isWindow ? 3 : 4])(factory, target, &iid, &made));
            return GraphicsCaptureItem.FromAbi(made);
        }
        finally
        {
            if (made != 0) Marshal.Release(made);
            if (factory != 0) Marshal.Release(factory);
            _ = WindowsDeleteString(text);
        }
    }

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, uint length, out nint made);
    [DllImport("combase.dll", ExactSpelling = true)] private static extern int WindowsDeleteString(nint text);
    [DllImport("combase.dll", ExactSpelling = true)] private static extern unsafe int RoGetActivationFactory(nint name, Guid* iid, nint* factory);

    /// <summary>The graphics device that all captures share.</summary>
    private static class Device
    {
        private static readonly object Gate = new();
        private static IDirect3DDevice? shared;

        public static IDirect3DDevice Shared { get { lock (Gate) return shared ??= Make(); } }
        public static void Forget() { lock (Gate) shared = null; }

        private static unsafe IDirect3DDevice Make()
        {
            nint d3d = 0, dxgi = 0, winrt = 0, threads = 0;
            try
            {
                // The graphics card, or Windows' own drawing where there is none (a virtual machine).
                var made = D3D11CreateDevice(0, 1 /* hardware */, 0, 0x20 /* BGRA */, 0, 0, 7, &d3d, null, null);
                if (made < 0) made = D3D11CreateDevice(0, 5 /* WARP */, 0, 0x20, 0, 0, 7, &d3d, null, null);
                Marshal.ThrowExceptionForHR(made);
                // Several captures may read at once.
                var multithread = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0"); // ID3D11Multithread
                if (Marshal.QueryInterface(d3d, in multithread, out threads) >= 0)
                    _ = ((delegate* unmanaged[Stdcall]<nint, int, int>)(*(nint**)threads)[5])(threads, 1); // SetMultithreadProtected
                var device = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C"); // IDXGIDevice
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in device, out dxgi));
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, &winrt));
                return MarshalInterface<IDirect3DDevice>.FromAbi(winrt);
            }
            finally { foreach (var p in new[] { threads, dxgi, d3d, winrt }) if (p != 0) Marshal.Release(p); }
        }

        [DllImport("d3d11.dll", ExactSpelling = true)] private static extern unsafe int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint count, uint sdk, nint* device, int* level, nint* context);
        [DllImport("d3d11.dll", ExactSpelling = true)] private static extern unsafe int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, nint* device);
    }
}
