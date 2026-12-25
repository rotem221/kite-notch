using Kitte.Core.Support;

namespace Kitte.Tests;

/// <summary>An error that nothing caught: Kitte goes on, and only what never ends closes and opens it again.</summary>
public sealed class MishapTests
{
    [Test] public void SeveralDifferentOnesDoNotCloseIt()
    {
        var m = new Mishaps();
        for (var i = 0; i < 30; i++) Same(m.Took($"kind {i}", false, i * 0.1), Mishaps.Verdict.GoOn);
    }

    [Test] public void TheSameIsToldOnceAMinute()
    {
        var m = new Mishaps();
        Same(m.Took("a", false, 0), Mishaps.Verdict.GoOn);
        for (var t = 3; t <= 57; t += 3) Same(m.Took("a", false, t), Mishaps.Verdict.Quiet);
        Same(m.Took("a", false, 61), Mishaps.Verdict.GoOn);
    }

    [Test] public void WithEveryPictureItStartsAgain()
    {
        var m = new Mishaps();
        var last = Mishaps.Verdict.GoOn;
        for (var i = 0; i < 45; i++) last = m.Took("a", false, i / 30.0);
        Same(last, Mishaps.Verdict.StartAgain);
    }

    [Test] public void DrawingThatIsGoneStartsAgainAtOnce()
    {
        var lost = new System.Runtime.InteropServices.COMException("", unchecked((int)0x88980406));
        Expect(Mishaps.IsDrawingGone(lost) && Mishaps.IsDrawingGone(new InvalidOperationException("", lost)));
        Expect(!Mishaps.IsDrawingGone(new InvalidOperationException("")) && !Mishaps.IsDrawingGone(new OutOfMemoryException()));
        Same(new Mishaps().Took("a", true, 0), Mishaps.Verdict.StartAgain);
    }

    [Test] public void LastWordsArePlacesAndNoMessage()
    {
        const string told = "Stack overflow.\r\nRepeated 900 times:\n--------------------------------\n   at Kitte.App.Thing.Again(Int32)\n--------------------------------\n   at Kitte.App.Program.Main(System.String[])\n";
        Same(Mishaps.LastWords(told), "Stack overflow.\nRepeated 900 times:\nat Kitte.App.Thing.Again(Int32)\nat Kitte.App.Program.Main(System.String[])");
        Same(Mishaps.LastWords("Unhandled exception. System.IO.IOException: a private file name\n   at X.Y()"), "at X.Y()");
        Expect(Mishaps.LastWords("") is null && Mishaps.LastWords("a private word\n") is null);
    }

    [Test] public void ThreeTimesInTenMinutesAndNoMore()
    {
        Expect(Mishaps.MayOpenAgain([], 1000) && Mishaps.MayOpenAgain([900, 950], 1000));
        Expect(!Mishaps.MayOpenAgain([800, 900, 950], 1000));
        Expect(Mishaps.MayOpenAgain([100, 200, 950], 1000));
    }

    /// <summary>The window that went from one display to the other and back for ever.</summary>
    [Test] public void AWindowBetweenTwoDisplaysComesToRest()
    {
        var tries = new FewTries();
        var placed = 0;
        for (var i = 0; i < 1000; i++) if (tries.Begin(i * 0.0005)) { placed++; tries.Done(); }
        Same(placed, 3);
        Expect(tries.Begin(5), "later it may move again");
        Expect(!tries.Begin(5), "one at a time");
    }
}
