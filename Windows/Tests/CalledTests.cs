namespace Kitte.Tests;

/// <summary>The user turns listening on and talks: Kitte answers, and "do you hear me?"
/// in any wording gets a yes.</summary>
public sealed class CalledTests
{
    [Test] public void HearingCheckInOtherWords()
    {
        foreach (var t in new[] { "היי, אתה שומע אותי עכשיו?", "הלו הלו אתה שומע אותי?", "היי קייד אתה שומע אותי?", "אתה שומע אותי או לא?", "שומע אותי?",
                                   "תגיד אתה בכלל שומע אותי?", "אתה לא שומע אותי?", "hey there can you hear me now", "hello hello do you hear me" })
        {
            var mine = new AddressVerdict.Addressed(t);
            Same(SmallTalk.Kind(t), SmallTalkKind.HearingCheck, t);
            Same(Addressee.Decide(t, new AddressContext()), mine, t);
            Same(Addressee.Decide(t, new AddressContext(engaged: true)), mine, t);
            // On a call the question is for the person there.
            Expect(Addressee.Decide(t, new AddressContext(inCall: true)) != mine, t);
        }
    }

    [Test] public void NotOnlyAHearingCheck()
    {
        foreach (var t in new[] { "אתה שומע אותי תפתח את המחשבון בבקשה", "היא לא שומעת אותי", "דיברתי עם אמא והיא אמרה שהיא לא שומעת אותי", "hey can you hear me open the calculator please",
                                   "שמעתי שהוא לא שומע אותי טוב" }) Expect(SmallTalk.Kind(t) != SmallTalkKind.HearingCheck, t);
    }

    [Test] public void TheFirstWordsAfterThePressAreForKitte()
    {
        foreach (var t in new[] { "מה המצב איתך היום חבר", "יש לי פגישה מחר בבוקר", "what about the weather tomorrow" })
        {
            Same(Addressee.Decide(t, new AddressContext(engaged: true, justCalled: true)), new AddressVerdict.Addressed(t));
            Expect(Addressee.Decide(t, new AddressContext(engaged: true)) != new AddressVerdict.Addressed(t), t);
        }
    }

    [Test] public void ThePressDoesNotOpenEverything()
    {
        Same(Addressee.Decide("אממ", new AddressContext(engaged: true, justCalled: true)), new AddressVerdict.Ignore("filler"));
        // To someone else, on a call, or while an approval waits: as before.
        foreach (var (t, c) in new[]
        {
            ("אני בשיחה אחזור אליך", new AddressContext(engaged: true, justCalled: true)),
            ("יש לי פגישה מחר בבוקר", new AddressContext(inCall: true, justCalled: true)),
            ("יש לי פגישה מחר בבוקר", new AddressContext(engaged: true, awaitingAnswer: true, awaitingYesNo: true, justCalled: true)),
        }) Expect(Addressee.Decide(t, c) is not AddressVerdict.Addressed, "taken as a request: " + t);
    }
}
