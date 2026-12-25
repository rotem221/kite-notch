using System.Buffers.Binary;
using System.Text;

namespace Kitte.Tests;

public sealed class SoundTests
{
    [Test] public void EverySoundIsSoftFromStartToEnd()
    {
        foreach (var sound in Enum.GetValues<InterfaceSound>())
        {
            var name = sound.ToString();
            var (left, right) = SoundDesign.Channels(sound);
            Same(left.Length, right.Length, name);
            Expect(left[0] == 0 && right[0] == 0, name);
            Expect(left[^1] == 0 && right[^1] == 0, name);

            double peak = 0, step = 0;
            var finite = true;
            foreach (var channel in new[] { left, right })
                for (var i = 1; i < channel.Length; i++)
                {
                    finite = finite && double.IsFinite(channel[i]);
                    peak = Math.Max(peak, Math.Abs(channel[i]));
                    step = Math.Max(step, Math.Abs(channel[i] - channel[i - 1]));
                }
            Expect(finite, name);
            Expect(peak < 0.35, name);
            // A strike or a click is a jump between two samples.
            Expect(step < 0.03, name);
            // It swells in: a hundredth of a second after the start it is still quiet.
            Expect(left[..441].All(x => Math.Abs(x) < 0.02), name);
            Expect(Math.Abs(SoundDesign.LoudestRMS(left, right) - sound.Loudness()) < 0.002, name);

            // As the player gets it: left, right, left…
            var both = SoundDesign.Samples(sound);
            Expect(both.Length == 2 * left.Length && both[2 * 9999] == (float)left[9999] && both[2 * 9999 + 1] == (float)right[9999], name);
        }
    }

    [Test] public void WaitingForTheUserIsLouderThanTheMicrophone() =>
        Expect(InterfaceSound.Wait.Loudness() > 2 * InterfaceSound.Listen.Loudness());

    [Test] public void TheWAVFileIsWellFormed()
    {
        var wav = SoundDesign.Wav(InterfaceSound.Listen);
        int Four(int at) => BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(at));
        Same(Encoding.ASCII.GetString(wav, 0, 4), "RIFF");
        Same(Encoding.ASCII.GetString(wav, 8, 8), "WAVEfmt ");
        Same(Four(4), wav.Length - 8);
        Same(BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)), (short)2);
        Same(Four(24), 44_100);
        Same(Four(40), wav.Length - 44);
    }
}
