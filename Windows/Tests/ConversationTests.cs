namespace Kitte.Tests;

public sealed class ConversationTests
{
    [Test] public void HearingChecksGetAQuickYes()
    {
        foreach (var t in new[] { "אתה שומע אותי?", "שומע אותי", "Can you hear me?", "are you there" }) Same(SmallTalk.Kind(t), SmallTalkKind.HearingCheck, t);
        Same(SmallTalk.Reply("אתה שומע אותי?"), "כן, שומע אותך 👂");
        Same(SmallTalk.Reply("can you hear me"), "Yes, I hear you 👂");
    }

    [Test] public void GreetingsAndThanks()
    {
        foreach (var t in new[] { "היי", "שלום, מה נשמע?", "hey there" }) Same(SmallTalk.Kind(t), SmallTalkKind.Greeting, t);
        foreach (var t in new[] { "תודה רבה", "thank you" }) Same(SmallTalk.Kind(t), SmallTalkKind.Thanks, t);
    }

    [Test] public void RequestsAreNotSmallTalk()
    {
        foreach (var t in new[] { "שלום, תפתח את ספארי", "תפתח את המחשבון ותחשב 5 כפול 5", "אתה שומע את המוזיקה שמתנגנת בספוטיפיי עכשיו ברקע?", "טוב" })
            Expect(SmallTalk.Kind(t) is null, t);
        Expect(!SpeechIntent.IsActionable("אתה שומע אותי"));
    }

    [Test] public void SmallTalkFirstThenARequest()
    {
        var u = new UtteranceTracker();
        Same(u.Pause("אתה שומע אותי?"), new UtteranceTracker.Step.SmallTalk("כן, שומע אותך 👂"));
        Same(u.Pause("אתה שומע אותי? תפתח"), UtteranceTracker.Step.None.It); // too short yet
        Same(u.Pause("אתה שומע אותי? תפתח את המחשבון"), new UtteranceTracker.Step.StartTask("תפתח את המחשבון"));
        Same(u.Pause("אתה שומע אותי? תפתח את המחשבון ותחשב 5*5"), new UtteranceTracker.Step.StillSpeaking("תפתח את המחשבון ותחשב 5*5"));
        Same(u.End("אתה שומע אותי? תפתח את המחשבון ותחשב 5*5"), UtteranceTracker.Step.None.It); // nothing new at the end
        Expect(u.Sent is null); // reset
    }

    [Test] public void EndWithoutPausesIsHandledLikeTypedText()
    {
        Same(new UtteranceTracker().End("כן"), new UtteranceTracker.Step.Complete("כן"));
        Same(new UtteranceTracker().End("שומע אותי?"), new UtteranceTracker.Step.SmallTalk("כן, שומע אותך 👂"));
        var w = new UtteranceTracker();
        _ = w.Pause("פתח את ספארי");
        Same(w.End("פתח את ספארי ותיכנס לווינט"), new UtteranceTracker.Step.Finished("פתח את ספארי ותיכנס לווינט"));
    }

    [Test] public void NoEarlyStartWhenTurnedOff()
    {
        var u = new UtteranceTracker();
        Same(u.Pause("פתח את המחשבון", minWords: int.MaxValue), UtteranceTracker.Step.None.It);
        Same(u.Pause("אתה שומע אותי", minWords: int.MaxValue), new UtteranceTracker.Step.SmallTalk("כן, שומע אותך 👂"));
    }
}
