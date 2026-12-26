namespace Kitte.Core;

/// <summary>How loud Windows makes the microphone (Settings › System › Sound › Input).
/// Apps for calls and dictation turn it down by themselves and leave it so;
/// then a voice comes in faint and the words are heard wrong.</summary>
public static class MicVolume
{
    /// <summary>What Kitte offers to raise it to.</summary>
    public const double Good = 0.8;

    /// <summary>Turned down so far that it is worth offering to raise it. <c>null</c> is a
    /// microphone whose loudness Windows does not control.</summary>
    public static bool IsLow(double? level) => level < 0.65;

    public static int Percent(double level) => (int)Math.Round(level * 100, MidpointRounding.AwayFromZero);

    /// <summary>From the percent the brain sent; null when it is not a loudness.</summary>
    public static double? Level(double percent) => percent is >= 1 and <= 100 ? percent / 100 : null;
}
