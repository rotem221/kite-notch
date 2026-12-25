namespace Kitte.Core;

/// <summary>One clear voice out of a microphone with several channels. A microphone
/// array hands over its raw channels, quieter while another app has it in call
/// mode, and some may be silent: the speech recognizer gets no words from that.</summary>
public sealed class MicMix
{
    public int Channel { get; private set; }
    /// <summary>How loud the loudest lately was, dB. Falls very slowly, so the room
    /// stays as far below a voice as it was.</summary>
    private double loud = -48.0;
    private double[] levels = [];

    /// <summary>The channel to use for a buffer with these levels (dB), and how much
    /// louder to make it. One channel is left as it is.</summary>
    public (int Channel, float Gain) Next(IReadOnlyList<double> levels, double seconds)
    {
        var now = levels;
        if (now.Count <= 1) { Channel = 0; return (0, 1); }
        if (this.levels.Length != now.Count) { this.levels = [.. now]; Channel = Loudest(this.levels); }
        for (var i = 0; i < now.Count; i++) this.levels[i] += (now[i] - this.levels[i]) * 0.2;
        // Another one only when it is clearly better: a switch is a small click.
        var best = Loudest(this.levels);
        if (this.levels[best] > this.levels[Channel] + 6) Channel = best;
        loud = Math.Max(now[Channel], loud - 0.2 * seconds);
        var up = Math.Clamp(-28 - loud, 0, 20);
        return (Channel, (float)Math.Pow(10, up / 20));
    }

    private static int Loudest(double[] levels)
    {
        var best = 0;
        for (var i = 1; i < levels.Length; i++) if (levels[i] > levels[best]) best = i;
        return best;
    }
}

/// <summary>Why nothing is heard although the microphone is open.</summary>
public enum HearingTrouble
{
    /// <summary>Nothing at all comes from the microphone.</summary>
    Silent,
    /// <summary>A voice comes in and no words come out.</summary>
    NoWords,
    /// <summary>The microphone does not open: another app has it, or it is changing.</summary>
    NotOpening,
    /// <summary>Words came before; now there is a voice and no words, over a loud room.</summary>
    Noise,
    /// <summary>The same in a quiet room: far from the microphone, or another app in it.</summary>
    Faint,
}

public static class HearingTroubles
{
    extension(HearingTrouble)
    {
        /// <summary><paramref name="peak"/> is the loudest since the microphone opened (dB), <paramref name="voice"/> the
        /// seconds of voice since then, <paramref name="words"/> whether any words came.</summary>
        public static HearingTrouble? Now(double open, double peak, double voice, bool words)
        {
            if (words || open < 4) return null;
            if (peak < -90) return HearingTrouble.Silent;
            return voice >= 5 ? HearingTrouble.NoWords : null;
        }

        /// <summary>Later on. <paramref name="voice"/> is the seconds of voice since the last words,
        /// <paramref name="room"/> the level between words (dB). Said to Kitte it is told soon; a
        /// video or people in the room take much longer.</summary>
        public static HearingTrouble? Later(double voice, bool toKitte, double room) =>
            voice < (toKitte ? 4 : 15) ? null : HearingTrouble.IsLoud(room) ? HearingTrouble.Noise : HearingTrouble.Faint;

        /// <summary>Louder than a fan or a quiet street.</summary>
        public static bool IsLoud(double room) => room > -42;
    }
}
