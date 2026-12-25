using System.Runtime.InteropServices;
using Windows.Media.Devices;

namespace Kitte.App;

/// <summary>The microphone Windows is set to, as 16,000 numbers a second (Windows itself
/// brings any device to that), in two channels when the device has more than one.
/// It has a thread of its own: Windows only wakes it when a piece of sound is
/// full, and nothing is done inside Windows' own call.</summary>
public sealed partial class Microphone
{
    public const int Rate = 16_000;
    /// <summary>40 ms: soon enough for the light around the kite, seldom enough to cost nothing.</summary>
    private const int Samples = 640;
    /// <summary>A third of a second may pass before anything is lost.</summary>
    private const int Buffers = 8;

    /// <summary>Why it did not open.</summary>
    public enum Problem { None, Missing, Refused, Busy, Other }

    /// <summary>Called on the microphone's thread, in order: the channels, and the time at which the piece ended.</summary>
    private readonly Action<float[][], DateTime> heard;
    /// <summary>It stopped by itself (taken out, turned off). On the microphone's thread, once.</summary>
    private readonly Action lost;
    private volatile bool closing;
    private readonly AutoResetEvent wake = new(false);

    private Microphone(Action<float[][], DateTime> heard, Action lost) => (this.heard, this.lost) = (heard, lost);

    /// <summary>Opens the default device. Some take a second (Bluetooth), so it is
    /// never done on the main thread.</summary>
    public static Task<(Microphone? Open, Problem Problem, int Code)> Open(Action<float[][], DateTime> heard, Action lost)
    {
        var done = new TaskCompletionSource<(Microphone?, Problem, int)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mic = new Microphone(heard, lost);
        new Thread(() => mic.Run(done)) { IsBackground = true, Name = "Kitte microphone", Priority = ThreadPriority.AboveNormal }.Start();
        return done.Task;
    }

    /// <summary>Closes it. Its thread gives the memory back when Windows has let go of it.</summary>
    public void Close()
    {
        closing = true;
        // (It may have ended by itself a moment ago.)
        try { wake.Set(); } catch (ObjectDisposedException) { }
    }

    private unsafe void Run(TaskCompletionSource<(Microphone?, Problem, int)> opened)
    {
        if (waveInGetNumDevs() == 0) { opened.SetResult((null, Problem.Missing, 0)); return; }
        var channels = waveInGetDevCaps(DefaultDevice, out var about, (uint)sizeof(About)) == 0 && about.Channels > 1 ? 2 : 1;
        var code = OpenDevice(channels, out var device);
        if (code != 0 && channels > 1) code = OpenDevice(channels = 1, out device);
        if (code != 0) { opened.SetResult((null, Meaning(code), code)); return; }

        // Outside the memory .NET moves about: Windows writes there by itself.
        var headerSize = (uint)sizeof(Header);
        var headers = (Header*)NativeMemory.AllocZeroed(Buffers, headerSize);
        var sound = (short*)NativeMemory.AllocZeroed((nuint)(Buffers * Samples * channels), sizeof(short));
        var ready = 0;
        try
        {
            for (var i = 0; i < Buffers && code == 0; i++)
            {
                headers[i] = new Header { Data = (nint)(sound + i * Samples * channels), Length = (uint)(Samples * channels * 2) };
                if ((code = waveInPrepareHeader(device, &headers[i], headerSize)) != 0) break;
                ready++;
                code = waveInAddBuffer(device, &headers[i], headerSize);
            }
            if (code == 0) code = waveInStart(device);
            if (code != 0) { opened.SetResult((null, Meaning(code), code)); return; }
            opened.SetResult((this, Problem.None, 0));

            var next = 0;
            var quiet = false;
            while (!closing)
            {
                // A device that was taken out sends nothing any more, not even silence.
                if (!wake.WaitOne(2000)) { quiet = true; break; }
                while (!closing && (Volatile.Read(ref headers[next].Flags) & Done) != 0)
                {
                    var n = (int)headers[next].Recorded / 2 / channels;
                    var piece = new float[channels][];
                    for (var c = 0; c < channels; c++)
                    {
                        piece[c] = new float[n];
                        for (var i = 0; i < n; i++) piece[c][i] = sound[(next * Samples + i) * channels + c] / 32768f;
                    }
                    // Given back before the piece is used: Windows never waits for Kitte.
                    headers[next].Recorded = 0;
                    code = waveInAddBuffer(device, &headers[next], headerSize);
                    next = (next + 1) % Buffers;
                    if (n > 0)
                    {
                        // One piece that fails is lost; the microphone goes on.
                        try { heard(piece, DateTime.UtcNow); } catch (Exception e) { MainActor.Report(e); }
                    }
                    if (code != 0) break;
                }
                if (code != 0) { quiet = true; break; }
            }
            if (quiet && !closing) { try { lost(); } catch (Exception e) { MainActor.Report(e); } }
        }
        finally
        {
            // In this order: Windows gives all buffers back, forgets them, closes; only then the memory goes.
            waveInReset(device);
            var kept = false;
            for (var i = 0; i < ready; i++) kept |= waveInUnprepareHeader(device, &headers[i], headerSize) != 0;
            // (A driver that would not let go might still write there: a few kilobytes stay.)
            if (waveInClose(device) == 0 && !kept)
            {
                NativeMemory.Free(headers);
                NativeMemory.Free(sound);
            }
            wake.Dispose();
        }
    }

    private int OpenDevice(int channels, out nint device)
    {
        var format = new Format { Tag = 1, Channels = (ushort)channels, Rate = Rate, BytesPerSecond = (uint)(Rate * 2 * channels), Block = (ushort)(2 * channels), Bits = 16 };
        return waveInOpen(out device, DefaultDevice, in format, wake.SafeWaitHandle.DangerousGetHandle(), 0, CallbackEvent);
    }

    private static Problem Meaning(int code) => code switch
    {
        2 or 6 => Problem.Missing,     // no such device, no driver
        4 => Problem.Busy,             // another program holds it alone
        3 => Problem.Refused,          // not enabled: closed by the privacy page
        _ => Problem.Other,
    };

    // MARK: Another device

    /// <summary>The user connected a headset or chose another microphone. On a thread of Windows'.</summary>
    public static IDisposable? WhenDefaultChanges(Action changed)
    {
        void Heard(object? _, DefaultAudioCaptureDeviceChangedEventArgs e) { if (e.Role == AudioDeviceRole.Default) changed(); }
        try
        {
            MediaDevice.DefaultAudioCaptureDeviceChanged += Heard;
            return new Ending(() => MediaDevice.DefaultAudioCaptureDeviceChanged -= Heard);
        }
        // (Editions of Windows without the media parts.)
        catch (Exception e) when (e is COMException or TypeLoadException or InvalidOperationException) { return null; }
    }
    private sealed class Ending(Action end) : IDisposable { public void Dispose() => end(); }

    private const uint DefaultDevice = uint.MaxValue, CallbackEvent = 0x50000, Done = 1;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort Block, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public nint Data; public uint Length, Recorded; public nint User; public uint Flags, Loops; public nint Next, Reserved; }

    /// <summary>WAVEINCAPSW.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private unsafe struct About { public ushort Maker, Product; public uint Driver; public fixed char Name[32]; public uint Formats; public ushort Channels, Reserved; }

    [LibraryImport("winmm.dll")] private static partial uint waveInGetNumDevs();
    [LibraryImport("winmm.dll", EntryPoint = "waveInGetDevCapsW")] private static partial int waveInGetDevCaps(nuint id, out About about, uint size);
    [LibraryImport("winmm.dll")] private static partial int waveInOpen(out nint device, uint id, in Format format, nint callback, nint instance, uint flags);
    [LibraryImport("winmm.dll")] private static unsafe partial int waveInPrepareHeader(nint device, Header* header, uint size);
    [LibraryImport("winmm.dll")] private static unsafe partial int waveInUnprepareHeader(nint device, Header* header, uint size);
    [LibraryImport("winmm.dll")] private static unsafe partial int waveInAddBuffer(nint device, Header* header, uint size);
    [LibraryImport("winmm.dll")] private static partial int waveInStart(nint device);
    [LibraryImport("winmm.dll")] private static partial int waveInReset(nint device);
    [LibraryImport("winmm.dll")] private static partial int waveInClose(nint device);
}
