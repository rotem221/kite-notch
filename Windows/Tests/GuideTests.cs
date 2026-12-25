namespace Kitte.Tests;

public sealed class GuideTests
{
    [Test] public void TheGuideIsAskedFor()
    {
        foreach (var t in new[] { "מה אתה יודע לעשות?", "קייט, מה אתה יכול לעשות", "תן לי הדרכה בבקשה", "אז איך משתמשים בך?", "תראה לי מה אתה יודע לעשות", "what can you do?", "Kitte, give me a tour", "show me how to use you please" })
        {
            Same(GuideTalk.Asks(t), GuideTalk.Request.All.It, t);
            Expect(Addressee.Score(t) >= 2, t);
        }
    }

    [Test] public void AboutOneThing()
    {
        Same(GuideTalk.Asks("תן לי הדרכה על טקסט מסומן"), new GuideTalk.Request.One(Ability.Text));
        Same(GuideTalk.Asks("תן לי הדרכה על אישורים"), new GuideTalk.Request.One(Ability.Approve));
        Same(GuideTalk.Asks("give me a tour of selected text"), new GuideTalk.Request.One(Ability.Text));
    }

    [Test] public void SomethingElse()
    {
        foreach (var t in new[] { "מה אתה יכול לעשות עם הקובץ הזה", "תן לי הדרכה איך עושים טבלה באקסל", "תראה לי דוגמאות של מצגות", "what can you do about this error", "תראה איך אני מכין דוח", "איך משתמשים במדפסת", "מה עושים היום" })
            Same(GuideTalk.Asks(t), null, t);
    }

    [Test] public void WordsWhileItRuns()
    {
        foreach (var t in new[] { "הבא", "הלאה בבקשה", "תמשיך", "next one" }) Same(GuideTalk.Move(t), GuideTalkMove.Next, t);
        foreach (var t in new[] { "תחזור", "אחורה", "go back" }) Same(GuideTalk.Move(t), GuideTalkMove.Back, t);
        foreach (var t in new[] { "שוב", "עוד פעם" }) Same(GuideTalk.Move(t), GuideTalkMove.Again, t);
        foreach (var t in new[] { "די", "תסגור את ההדרכה", "תודה רבה", "הבנתי", "got it", "stop" }) Same(GuideTalk.Move(t), GuideTalkMove.Close, t);
        // The example itself, tried at once.
        foreach (var t in new[] { "כמה זה 18 כפול 23", "תסגור את החלון של הדפדפן", "תקצר" }) Same(GuideTalk.Move(t), null, t);
    }

    [Test] public void EveryAbilityHasWordsInBothLanguages()
    {
        foreach (var a in Abilities.All)
        {
            foreach (var language in new[] { AppLanguage.English, AppLanguage.Hebrew })
            {
                Languages.Current = language;
                foreach (var text in new[] { a.Title(), a.Line(), a.Example() })
                {
                    Expect(text.Length > 0 && text.HasHebrew() == (language == AppLanguage.Hebrew), text);
                    // It speaks of this computer.
                    Expect(!new[] { "Mac", "במק ", "notch", "מגרעת", "menu bar", "שורת התפריטים", "⌘", "⌥" }.Any(text.Has), text);
                }
            }
            Same(GuideTalk.Asks("תן לי הדרכה על " + a.Words().First(w => w.HasHebrew())), new GuideTalk.Request.One(a));
            Same(Abilities.From(a.RawValue()), a);
        }
    }

    /// <summary>The guide's own sentence begins the work along with the talk.</summary>
    [Test] public void TheExampleOfTheTalkIsUnderstood() => Expect(FollowTalk.Asks("תצייר את מה שאני מסביר") && FollowTalk.Asks("Draw while I explain"));
}
