namespace Kitte.Tests;

/// <summary>"Stop looking", whole sentences and all.</summary>
public sealed class LookingTests
{
    [Test] public void IsAskedFor()
    {
        foreach (var text in (string[])["תפסיק להסתכל", "תפסיקי להסתכל רגע", "קייט תפסיק להסתכל", "אל תסתכל עכשיו", "תפסיק רגע להסתכל", "תפסיק לראות את המסך", "אני מקליד עכשיו פרטי אשראי אז תפסיק להסתכל", "רגע תפסיק להסתכל אני מקליד את כרטיס האשראי שלי", "תפסיק להסתכל על המסך", "אל תסתכל על הסיסמה", "תעצום עיניים", "תעצמי את העיניים רגע", "תפסיק להסתכל ותחכה", "לא לראות את המסך", "אל תסתכל כשאני מקליד", "stop looking", "stop looking at my screen", "please don't look while I type my card number", "do not look at this", "look away", "close your eyes for a moment", "stop watching my screen"])
        {
            Expect(VoiceCommands.IsStopLooking(text), text);
            Expect(!VoiceCommands.IsLookAgain(text), text);
            Expect(!VoiceCommands.IsStop(text), text);
            Expect(VoiceCommands.HoldsHands(text) is null, text);
        }
    }

    [Test] public void IsNot()
    {
        foreach (var text in (string[])["אני רוצה להסתכל על התמונות", "תן לי לראות את המסך שלו", "אל תסתכל על הטאב הראשון, תפתח את השני", "תפסיק להסתכל על דירות בתל אביב", "אפשר להסתכל", "תסתכל על המסך", "תסתכל איך אני עושה את זה", "תפסיק", "תראה לי את המסך", "stop looking for cheap flights", "don't look at the first column", "look at my screen", "you can look", "stop watching the download"])
            Expect(!VoiceCommands.IsStopLooking(text), text);
    }

    /// <summary>In a call or among people only what nobody says to a person counts.</summary>
    [Test] public void InACall()
    {
        foreach (var t in (string[])["תפסיק להסתכל", "רגע תפסיק להסתכל אני מקליד אשראי", "אל תסתכל על המסך", "stop looking"]) Expect(VoiceCommands.IsStopLooking(t, plainly: true), t);
        foreach (var t in (string[])["אל תסתכל", "אל תסתכל עליי", "תעצום עיניים", "don't look"]) Expect(!VoiceCommands.IsStopLooking(t, plainly: true), t);
    }

    [Test] public void LookingAgain()
    {
        foreach (var t in (string[])["אפשר להסתכל", "עכשיו אפשר להסתכל", "את יכולה להסתכל", "תסתכל שוב", "תחזור להסתכל", "you can look now"])
        {
            Expect(VoiceCommands.IsLookAgainPlainly(t), t);
            Expect(VoiceCommands.IsLookAgain(t), t);
        }
        Expect(!VoiceCommands.IsLookAgainPlainly("אולי אפשר להסתכל על המסמך ששלחתי לך"));
        Expect(!VoiceCommands.IsLookAgainPlainly("תמשיך"));
    }

    /// <summary>A voice is heard and its words are not.</summary>
    [Test] public void IsSaidSoonOnlyToWhoeverSpeaksToKitte()
    {
        Expect(HearingTrouble.Later(voice: 3, toKitte: true, room: -30) is null);
        Expect(HearingTrouble.Later(voice: 4, toKitte: true, room: -30) == HearingTrouble.Noise);
        Expect(HearingTrouble.Later(voice: 4, toKitte: true, room: -55) == HearingTrouble.Faint);
        Expect(HearingTrouble.Later(voice: 8, toKitte: false, room: -30) is null);
        Expect(HearingTrouble.Later(voice: 15, toKitte: false, room: -30) == HearingTrouble.Noise);
    }
}
