namespace Kitte.Tests;

public sealed class SpokenAnswerTests
{
    private static readonly AddressContext Approving = new(engaged: true, awaitingAnswer: true, awaitingYesNo: true);

    [Test] public void RefusalOrStopDoesNotApprove()
    {
        foreach (var t in new[] { "do not approve", "not ok", "don\u2019t approve it", "never go", "okay stop", "okay wait", "ok cancel it", "cancel go back",
                                  "אוקיי רגע", "בסדר תעצור", "כן? רגע חכה", "בטל אישור" })
            Expect(VoiceCommands.Confirmation(t) != true, t);
    }

    [Test] public void RoomTalkDoesNotApprove()
    {
        foreach (var t in new[] { "okay I'm coming", "let's go home", "Kate said yes", "אוקיי אני בא", "בסדר אמא" })
            if (Addressee.Decide(t, Approving) is AddressVerdict.Addressed(var x)) Expect(VoiceCommands.Confirmation(x) != true, t);
    }

    /// <summary>null here makes AppModel.HandleUserText deny the step.</summary>
    [Test] public void ClearYesApproves()
    {
        foreach (var t in new[] { "sure", "yep", "do it", "yes please send it now", "go ahead", "בטח", "כן תשלח את זה עכשיו", "yes", "כן", "אני מאשר", "אני מאשרת", "כן אני מאשר", "I approve",
                                  "yes run it", "כן תריץ", "yes close it", "כן תסגור", "yes click it", "כן תלחץ", "of course", "yes that\u2019s fine", "כן מעולה" })
            Expect(VoiceCommands.Confirmation(t) == true, t);
    }

    /// <summary>Words that change what is approved, or put it off, are no yes.</summary>
    [Test] public void AYesWithAChangeDoesNotApprove()
    {
        foreach (var t in new[] { "yes but to Dana", "כן אבל לדנה", "yes send it to Dana instead", "רגע", "wait" }) Expect(VoiceCommands.Confirmation(t) != true, t);
    }

    [Test] public void WaitWhileWorkingIsHeard()
    {
        foreach (var t in new[] { "stop", "wait", "hold on", "pause", "עצור", "רגע", "חכה", "תחכה", "שנייה" })
            Same(Addressee.Decide(t, new AddressContext(engaged: true, working: true)), new AddressVerdict.Addressed(t));
    }

    [Test] public void AnUnclearYesKeepsTheQuestionOpen()
    {
        foreach (var t in new[] { "כן אמא", "yes mom", "okay I'm coming" }) Expect(VoiceCommands.IsUnclearYes(t), t);
        foreach (var t in new[] { "yes but to Dana", "כן אבל לדנה", "כן תשלח לדנה", "no", "כן", "send it later" }) Expect(!VoiceCommands.IsUnclearYes(t), t);
    }
}
