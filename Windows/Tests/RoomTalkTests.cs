namespace Kitte.Tests;

public sealed class RoomTalkTests
{
    private static DateTime At(double s) => DateTime.UnixEpoch.AddSeconds(1_000_000 + s);

    [Test] public void TalkWithSomeoneElseIsRemembered()
    {
        var r = new RoomTalk();
        Expect(!r.WithOthers(At(0)));
        r.Add("כן אמא אני אגיע בערב", RoomTalkSide.Others, At(0));
        Expect(r.WithOthers(At(20)));
        // Words nobody can place, or a stray word, change nothing.
        r.Add("אולי כן אולי לא", RoomTalkSide.Unclear, At(21));
        r.Add("כן", RoomTalkSide.Others, At(22));
        Expect(r.WithOthers(At(23)));
        // It ends by itself.
        Expect(!r.WithOthers(At(100)));
    }

    [Test] public void ARequestToKitteEndsIt()
    {
        var r = new RoomTalk();
        r.Add("כן אמא אני אגיע בערב", RoomTalkSide.Others, At(0));
        r.Add("תפתח לי את היומן", RoomTalkSide.Kitte, At(10));
        Expect(!r.WithOthers(At(11)));
        // The brain found it was not for Kitte after all.
        r.Add("תפתח לי את היומן", RoomTalkSide.Others, At(14));
        Expect(r.WithOthers(At(15)));
        Same(r.Lines.Count, 2);
    }

    [Test] public void AStrayWordAloneIsNoTalk()
    {
        var r = new RoomTalk();
        r.Add("טוב", RoomTalkSide.Others, At(0));
        Expect(!r.WithOthers(At(1)));
    }

    [Test] public void OnlyAFewMinutesAreKept()
    {
        var r = new RoomTalk();
        for (var i = 0; i < 30; i++) r.Add($"משפט מספר {i} בשיחה", RoomTalkSide.Others, At(i));
        Same(r.Lines.Count, 10);
        r.Add("משפט חדש לגמרי עכשיו", RoomTalkSide.Others, At(400));
        Same(r.Lines.Count, 1);
    }

    [Test] public void TheQuestionCarriesTheTalkAround()
    {
        var r = new RoomTalk();
        r.Add("כן אמא אני אגיע בערב", RoomTalkSide.Others, At(0));
        r.Add("תבדוק את זה", RoomTalkSide.Unclear, At(5));
        var q = new AddresseeQuestion(sentence: "תבדוק את זה", withKitte: ["User: תפתח מייל"], secondsSinceKitte: 40,
                                      room: r.Described(At(6), except: "תבדוק את זה"), kitteAsked: "לשלוח?", inCall: true).Prompt;
        Expect(q.Has("6 s ago, to someone else: כן אמא"));
        Expect(q.Has("the last of it 40 s ago"));
        Expect(q.Has("waiting for an answer to: לשלוח?"));
        Expect(q.Has("on a call"));
        Same(q.Parts("תבדוק את זה").Length, 2);
        Same(AddresseeQuestion.Parse("KITE."), AddresseeQuestion.Answer.Kitte);
        Same(AddresseeQuestion.Parse("other"), AddresseeQuestion.Answer.Other);
        Same(AddresseeQuestion.Parse(null), AddresseeQuestion.Answer.Unsure);
    }

    /// <summary>Seen in real use: few "yes" words and many "no" words made every long
    /// sentence of new words come out as "for Kitte".</summary>
    [Test] public void NewWordsDoNotDecide()
    {
        var l = new AddressLearning();
        foreach (var t in new[] { "תפתח מחשבון", "תסגור חלון", "תציג יומן" }) l.Learn(t, new SpeechProfile(), addressed: true);
        for (var i = 0; i < 11; i++) l.Learn($"סיפור ארוך מאוד שסיפרתי לחבר ביום מספר {i} בעבודה אצלנו במשרד הראשי", new SpeechProfile(), addressed: false);
        Expect((l.LogOdds("אתמול הלכנו לים וראינו שקיעה יפה ואכלנו ארטיק קר עם הילדים והשכנים", new SpeechProfile()) ?? 1) < 0);
    }

    [Test] public void ALongAsideIsNotAnAnswer()
    {
        var waiting = new AddressContext(engaged: true, awaitingAnswer: true);
        Expect(Addressee.Decide("לא ראינו אותך היום בצהריים ואמרנו איפה דני", waiting) is AddressVerdict.Ignore, "taken as an answer");
        foreach (var t in new[] { "את השני מלמעלה", "כן תעביר את זה לתיקייה של הצוות ואז תמשיך" })
            Same(Addressee.Decide(t, waiting), new AddressVerdict.Addressed(t));
    }
}
