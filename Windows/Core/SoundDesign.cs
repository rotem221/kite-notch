using System.Buffers.Binary;

namespace Kitte.Core;

/// <summary>Kitte's interface sounds, made in code (no audio files): one soft voice that
/// swells in instead of striking, a few notes of D major, and a small room
/// around them.</summary>
public enum InterfaceSound
{
    /// <summary>Kitte opens, or its bubble does.</summary>
    Open,
    Close,
    /// <summary>A request is finished: two notes going up, like a check mark.</summary>
    Done,
    Error,
    /// <summary>The microphone is on.</summary>
    Listen,
    /// <summary>Kitte waits for the user: an approval, or a question.</summary>
    Wait,
}

public static class SoundDesign
{
    public const int SampleRate = 44_100;

    /// <summary>(frequency Hz, start s, gain)</summary>
    internal static IReadOnlyList<(double Frequency, double Start, double Gain)> Notes(this InterfaceSound sound) => sound switch
    {
        InterfaceSound.Open => [(293.7, 0, 0.7), (440, 0.08, 0.7), (740, 0.2, 0.5)],
        InterfaceSound.Close => [(740, 0, 0.4), (440, 0.12, 0.7), (293.7, 0.24, 0.8)],
        InterfaceSound.Done => [(587.3, 0, 0.7), (880, 0.14, 0.8)],
        InterfaceSound.Error => [(293.7, 0, 0.9), (246.9, 0.22, 0.9)],
        InterfaceSound.Listen => [(587.3, 0, 1)],
        _ => [(440, 0, 0.8), (659.3, 0.25, 0.8)],
    };

    /// <summary>How loud the loudest tenth of a second is (RMS): the more a sound asks
    /// for attention, the louder.</summary>
    public static double Loudness(this InterfaceSound sound) => sound switch
    {
        InterfaceSound.Open or InterfaceSound.Error => 0.06,
        InterfaceSound.Close => 0.05,
        InterfaceSound.Done => 0.08,
        InterfaceSound.Listen => 0.032,
        _ => 0.075,
    };

    /// <summary>The voice: overtones (ratio, gain, decay per second), a slow attack.</summary>
    private static readonly (double Ratio, double Gain, double Decay)[] Partials = [(1, 1, 2.6), (2, 0.1, 4), (3, 0.02, 6)];
    private const double Attack = 0.09;
    private const double Detune = 0.0012;
    /// <summary>How long the last note rings, and how long the end fades.</summary>
    private const double Ring = 2.6;
    private const double Fade = 0.4;

    /// <summary>The sound as a player takes it: left, right, left, right…</summary>
    public static float[] Samples(InterfaceSound sound)
    {
        var (left, right) = Channels(sound);
        var both = new float[left.Length * 2];
        for (var i = 0; i < left.Length; i++)
        {
            both[2 * i] = (float)left[i];
            both[2 * i + 1] = (float)right[i];
        }
        return both;
    }

    /// <summary>Left and right, starting and ending in silence.</summary>
    internal static (double[] Left, double[] Right) Channels(InterfaceSound sound)
    {
        const double rate = SampleRate;
        var notes = sound.Notes();
        var count = (int)((notes.Max(n => n.Start) + Ring) * rate);
        double[] left = new double[count], right = new double[count];

        // Each overtone sounds twice, a hair apart in pitch and place: a wide, soft tone.
        for (var index = 0; index < notes.Count; index++)
        {
            var note = notes[index];
            var first = (int)(note.Start * rate);
            var pan = index % 2 == 1 ? 0.12 : -0.12;
            foreach (var partial in Partials)
                foreach (var side in (double[])[-1, 1])
                {
                    var step = 2 * Math.PI * note.Frequency * partial.Ratio * (1 + side * Detune) / rate;
                    var gain = note.Gain * partial.Gain * 0.5;
                    double toLeft = gain * (1 - side * 0.3 - pan), toRight = gain * (1 + side * 0.3 + pan);
                    for (var i = 0; i < count - first; i++)
                    {
                        var t = i / rate;
                        var rise = Math.Min(1, t / Attack);
                        var value = rise * rise * (3 - 2 * rise) * Math.Exp(-partial.Decay * t) * Math.Sin(step * i);
                        left[first + i] += toLeft * value;
                        right[first + i] += toRight * value;
                    }
                }
        }

        AddRoom(left, right);

        var loudest = LoudestRMS(left, right);
        var scale = loudest > 0 ? sound.Loudness() / loudest : 0;
        for (var i = 0; i < count; i++)
        {
            var end = Math.Min(1, (count - 1 - i) / (Fade * rate)) * scale;
            left[i] *= end;
            right[i] *= end;
        }
        return (left, right);
    }

    /// <summary>A small reverb: four delays that feed each other, darker with every pass.</summary>
    private static void AddRoom(double[] left, double[] right)
    {
        int[] lengths = [1557, 1867, 2203, 2533];
        const double feedback = 0.8, brightness = 0.32, wet = 0.5;
        var delays = lengths.Select(n => new double[n]).ToArray();
        double[] smooth = new double[4], heard = new double[4];
        for (var i = 0; i < left.Length; i++)
        {
            for (var j = 0; j < 4; j++) heard[j] = delays[j][i % lengths[j]];
            var half = (heard[0] + heard[1] + heard[2] + heard[3]) / 2;
            var input = (left[i] + right[i]) / 2;
            for (var j = 0; j < 4; j++)
            {
                smooth[j] += brightness * ((heard[j] - half) * feedback + input - smooth[j]);
                delays[j][i % lengths[j]] = smooth[j];
            }
            left[i] += wet * (heard[0] - heard[2]);
            right[i] += wet * (heard[1] - heard[3]);
        }
    }

    /// <summary>The RMS of the loudest tenth of a second.</summary>
    internal static double LoudestRMS(double[] left, double[] right)
    {
        const int window = SampleRate / 10;
        var loudest = 0.0;
        for (var start = 0; start < left.Length - window; start += window / 2)
        {
            var energy = 0.0;
            for (var i = start; i < start + window; i++) energy += (left[i] * left[i] + right[i] * right[i]) / 2;
            loudest = Math.Max(loudest, Math.Sqrt(energy / window));
        }
        return loudest;
    }

    /// <summary>A 16-bit stereo WAV file, in memory.</summary>
    public static byte[] Wav(InterfaceSound sound) => Wav(Samples(sound));

    /// <summary>The same for samples made elsewhere, in the order of <see cref="Samples"/> (left, right, left…).</summary>
    public static byte[] Wav(float[] samples)
    {
        var data = new byte[44 + samples.Length * 2];
        void Name(int at, ReadOnlySpan<byte> text) => text.CopyTo(data.AsSpan(at));
        void Put4(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);
        void Put2(int at, int value) => BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(at), (short)value);
        Name(0, "RIFF"u8); Put4(4, 36 + samples.Length * 2);
        Name(8, "WAVEfmt "u8);
        Put4(16, 16); Put2(20, 1); Put2(22, 2);
        Put4(24, SampleRate); Put4(28, SampleRate * 4);
        Put2(32, 4); Put2(34, 16);
        Name(36, "data"u8); Put4(40, samples.Length * 2);
        for (var i = 0; i < samples.Length; i++)
            Put2(44 + 2 * i, (int)(Math.Max(-1, Math.Min(1, (double)samples[i])) * short.MaxValue));
        return data;
    }
}
