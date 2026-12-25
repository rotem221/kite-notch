namespace Kite.Tests;

/// <summary>When a voice is heard and its words are not.</summary>
public sealed class HardToHearTests
{
    [Test] public void IsSaidSoonOnlyToWhoeverSpeaksToKite()
    {
        Expect(HearingTrouble.Later(voice: 3, toKite: true, room: -30) is null);
        Expect(HearingTrouble.Later(voice: 4, toKite: true, room: -30) == HearingTrouble.Noise);
        Expect(HearingTrouble.Later(voice: 4, toKite: true, room: -55) == HearingTrouble.Faint);
        Expect(HearingTrouble.Later(voice: 8, toKite: false, room: -30) is null);
        Expect(HearingTrouble.Later(voice: 15, toKite: false, room: -30) == HearingTrouble.Noise);
    }
}
