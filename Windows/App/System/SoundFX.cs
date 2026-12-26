using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>Plays Kitte's interface sounds (<c>SoundDesign</c>). They are made once, in the
/// background, when Kitte starts. A small mixer on a thread of its own: Windows'
/// <c>PlaySound</c> would cut a sound that still rings with a click when the next one
/// comes, and cannot make one quieter.</summary>
public sealed partial class SoundFX
{
    public bool Enabled { get; set; } = true;
    public float Volume { get; set; } = 0.5f;

    /// <summary>Left and right in turn.</summary>
    private readonly Dictionary<InterfaceSound, short[]> sounds = [];
    /// <summary>Asked for before it was ready (the opening sound): played when it is.</summary>
    private (InterfaceSound Sound, DateTime At)? early;

    public SoundFX()
    {
        foreach (var sound in Enum.GetValues<InterfaceSound>())
            _ = MainActor.Start(async () =>
            {
                // A WAV file in memory: 44 bytes that describe it, then the sound.
                var samples = await Task.Run(() => MemoryMarshal.Cast<byte, short>(SoundDesign.Wav(sound).AsSpan(44)).ToArray());
                Ready(sound, samples);
            });
    }

    private void Ready(InterfaceSound sound, short[] samples)
    {
        sounds[sound] = samples;
        if (early is not { } e || e.Sound != sound) return;
        early = null;
        if ((DateTime.UtcNow - e.At).TotalSeconds < 1) Play(sound);
    }

    public void Play(InterfaceSound sound) => Start(sound, endsAfter: null);

    private bool Start(InterfaceSound sound, double? endsAfter)
    {
        if (!Enabled) return false;
        if (!sounds.TryGetValue(sound, out var samples)) { early = (sound, DateTime.UtcNow); return false; }
        lock (gate)
        {
            // When it comes again while it still rings, the first one fades and
            // the second one starts, without a click.
            foreach (var other in playing) if (ReferenceEquals(other.Samples, samples)) other.Fade(0.12);
            var voice = new Ringing(samples, Volume);
            if (endsAfter is { } s) voice.FadeAt(s, 0.6);
            playing.Add(voice);
            if (thread is null) { thread = new Thread(Mix) { IsBackground = true, Name = "Kitte sounds" }; thread.Start(); }
        }
        wake.Set();
        return true;
    }

    /// <summary>A sound that was made beforehand (stereo, <see cref="SoundDesign.SampleRate"/>). Returns
    /// what fades it out; null when the sounds are off.</summary>
    public Action? PlayRecorded(short[] samples)
    {
        if (!Enabled || samples.Length == 0) return null;
        var voice = new Ringing(samples, Volume);
        lock (gate)
        {
            playing.Add(voice);
            if (thread is null) { thread = new Thread(Mix) { IsBackground = true, Name = "Kitte sounds" }; thread.Start(); }
        }
        wake.Set();
        return () => { lock (gate) voice.Fade(0.2); };
    }

    /// <summary>The closing sound when Kitte quits: its ring fades early, so that
    /// quitting stays quick. Returns the seconds to wait for it.</summary>
    public double PlayGoodbye() => Start(InterfaceSound.Close, endsAfter: 0.55) ? 1.2 : 0;

    // MARK: The mixer

    /// <summary>One sound that is being heard.</summary>
    private sealed class Ringing(short[] samples, float volume)
    {
        public readonly short[] Samples = samples;
        private int at, fadeFrom = int.MaxValue, fadeLength = 1;
        public bool Over => at >= Samples.Length || at - fadeFrom >= fadeLength;

        public void Fade(double seconds) { if (fadeFrom > at) (fadeFrom, fadeLength) = (at, Count(seconds)); }
        public void FadeAt(double after, double seconds) => (fadeFrom, fadeLength) = (Count(after), Count(seconds));
        private static int Count(double seconds) => (int)(seconds * SoundDesign.SampleRate) * 2;

        public void AddTo(float[] mix)
        {
            for (var i = 0; i < mix.Length && !Over; i++, at++)
                mix[i] += Samples[at] * volume * (at < fadeFrom ? 1 : 1 - (float)(at - fadeFrom) / fadeLength);
        }
    }

    private readonly Lock gate = new();
    private readonly List<Ringing> playing = [];
    private readonly AutoResetEvent wake = new(false);
    private Thread? thread;

    /// <summary>25 ms each: a click is heard at once, and a busy moment does not break the sound.</summary>
    private const int Buffers = 4, Frames = 1102;

    private void Mix()
    {
        while (true)
        {
            bool any;
            lock (gate) any = playing.Count > 0;
            // The loudspeakers are held only while something sounds.
            if (!any) { wake.WaitOne(); continue; }
            try { Sound(); }
            // A sound that fails is not heard, and that is all.
            catch (Exception e) { MainActor.Report(e); lock (gate) playing.Clear(); }
        }
    }

    private unsafe void Sound()
    {
        var format = new Format { Tag = 1, Channels = 2, Rate = (uint)SoundDesign.SampleRate, BytesPerSecond = (uint)SoundDesign.SampleRate * 4, Block = 4, Bits = 16 };
        if (waveOutOpen(out var device, uint.MaxValue, in format, wake.SafeWaitHandle.DangerousGetHandle(), 0, CallbackEvent) != 0)
        {
            // A PC without loudspeakers: nothing to hear.
            lock (gate) playing.Clear();
            return;
        }
        var size = (uint)sizeof(Header);
        var headers = (Header*)NativeMemory.AllocZeroed(Buffers, size);
        var data = (short*)NativeMemory.AllocZeroed(Buffers * Frames * 2, sizeof(short));
        var mix = new float[Frames * 2];
        var ready = 0;
        for (var i = 0; i < Buffers; i++, ready++)
        {
            headers[i] = new Header { Data = (nint)(data + i * Frames * 2), Length = Frames * 4 };
            if (waveOutPrepareHeader(device, &headers[i], size) != 0) break;
            // As if it had been played: ready to be filled.
            headers[i].Flags |= Done;
        }
        // Some silence at the end: another sound right after it needs no new beginning.
        var idle = 0;
        var working = ready == Buffers;
        while (working && idle < 20)
        {
            for (var i = 0; i < Buffers && working; i++)
            {
                if ((Volatile.Read(ref headers[i].Flags) & Done) == 0) continue;
                Array.Clear(mix);
                lock (gate)
                {
                    idle = playing.Count == 0 ? idle + 1 : 0;
                    foreach (var voice in playing) voice.AddTo(mix);
                    playing.RemoveAll(v => v.Over);
                }
                for (var j = 0; j < mix.Length; j++) data[i * Frames * 2 + j] = (short)Math.Clamp(mix[j], short.MinValue, short.MaxValue);
                working = waveOutWrite(device, &headers[i], size) == 0;
            }
            // (Loudspeakers that were taken out play nothing and say nothing.)
            if (working && !wake.WaitOne(1000)) working = false;
        }
        if (!working) lock (gate) playing.Clear();
        waveOutReset(device);
        var kept = false;
        for (var i = 0; i < ready; i++) kept |= waveOutUnprepareHeader(device, &headers[i], size) != 0;
        if (waveOutClose(device) == 0 && !kept)
        {
            NativeMemory.Free(headers);
            NativeMemory.Free(data);
        }
    }

    private const uint CallbackEvent = 0x50000, Done = 1;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort Block, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public nint Data; public uint Length, Recorded; public nint User; public uint Flags, Loops; public nint Next, Reserved; }

    [LibraryImport("winmm.dll")] private static partial int waveOutOpen(out nint device, uint id, in Format format, nint callback, nint instance, uint flags);
    [LibraryImport("winmm.dll")] private static unsafe partial int waveOutPrepareHeader(nint device, Header* header, uint size);
    [LibraryImport("winmm.dll")] private static unsafe partial int waveOutUnprepareHeader(nint device, Header* header, uint size);
    [LibraryImport("winmm.dll")] private static unsafe partial int waveOutWrite(nint device, Header* header, uint size);
    [LibraryImport("winmm.dll")] private static partial int waveOutReset(nint device);
    [LibraryImport("winmm.dll")] private static partial int waveOutClose(nint device);
}
