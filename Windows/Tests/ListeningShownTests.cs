namespace Kitte.Tests;

/// <summary>"Listening" comes with the first word when Kitte is spoken to, and goes away
/// when it is not.</summary>
public sealed class ListeningShownTests
{
    private static bool Shows(string text, bool toKitte = false, bool running = false, bool withOthers = false, bool inCall = false) =>
        WorkState.ShowsListening(toKitte, running, withOthers, inCall, score: Addressee.Score(text), words: SpeechIntent.Words(text).Count());

    [Test] public void FromTheFirstWord()
    {
        foreach (var t in new[] { "תפתח", "אז", "תפתח לי את המחשבון בבקשה" })
        {
            Expect(Shows(t), t);
            Expect(Shows(t, running: true), t);
            Expect(Shows(t, toKitte: true, withOthers: true, inCall: true), t);
        }
        Same(WorkState.Now(running: true, hearing: true, step: 2, of: 3), WorkState.Listening.It);
    }

    [Test] public void ARequestInTheMiddleOfATalkShowsIt()
    {
        Expect(!Shows("אז", withOthers: true));
        Expect(Shows("תפתח לי את המחשבון בבקשה", withOthers: true));
        Expect(Shows("תפתח לי את המחשבון בבקשה", running: true, withOthers: true));
    }

    [Test] public void NotOverATalkWithSomeoneElse()
    {
        const string story = "היא הייתה אתמול אצל אמא והיה ממש נחמד";
        Expect(!Shows(story));
        Expect(!Shows(story, withOthers: true));
        Expect(!Shows(story, running: true, withOthers: true));
        Expect(!Shows("אני בשיחה אחזור אליך", running: true));
        Expect(!Shows("תפתח לי את המחשבון בבקשה", inCall: true));
    }

    [Test] public void OnlyCallAppsMeanACall()
    {
        foreach (var a in new[] { "Zoom.exe", "Microsoft Teams", "ms-teams.exe", "MSTeams_8wekyb3d8bbwe", "msedge.exe", "Google Chrome", "chrome.exe", "WhatsApp", "5319275A.WhatsAppDesktop_cv1g1gvanyjgm" }) Expect(CallApps.IsCall(a), a);
        foreach (var a in new[] { "Task Board", "soundrecorder.exe", "Superwhisper", "Research Notes" }) Expect(!CallApps.IsCall(a), a);
    }
}
