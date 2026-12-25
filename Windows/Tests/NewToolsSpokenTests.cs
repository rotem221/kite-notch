namespace Kitte.Tests;

/// <summary>What the user says for the new tools reaches Kitte, and the talk around does not.</summary>
public sealed class NewToolsSpokenTests
{
    [Test] public void IsARequest()
    {
        foreach (var text in new[] { "תקצר", "תקצר את זה", "תתרגם לאנגלית", "תתרגם את זה", "תענה לו", "תנסח את זה יותר יפה", "תתקן את השגיאות", "תגיד לי כשההורדה נגמרת", "תעדכן אותי כשהוא עונה", "תודיע לי כשזה מסתיים",
                                      "תראה איך אני מוציא חשבונית", "תפסיק לעקוב", "shorten this", "translate it to Hebrew", "tell me when the download is done", "watch how I do it" })
        {
            foreach (var c in new[] { new AddressContext(engaged: true), new AddressContext(justCalled: true) })
                Expect(Addressee.Decide(text, c) is AddressVerdict.Addressed, $"{text}: {Addressee.Decide(text, c)}, score {Addressee.Score(text)}");
            Same(SmallTalk.Kind(text), null, text);
        }
    }

    [Test] public void TalkIsNot()
    {
        foreach (var text in new[] { "תגיד לי כשאתה מגיע הביתה", "הוא אמר לי שהוא יענה מחר", "היא תרגמה את זה כבר" })
            Expect(Addressee.Decide(text, new AddressContext()) is not AddressVerdict.Addressed, text);
        Same(TeachingTalk.Begins("תראה איך אני נראה היום"), null);
    }
}
