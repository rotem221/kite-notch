namespace Kitte.Tests;

/// <summary>The capsule says what Kitte does, in a word, and never what it thinks.</summary>
public sealed class WorkStateTests
{
    [Test] public void TheOneThatMattersMost()
    {
        Expect(WorkState.Now(running: false) is null);
        Same(WorkState.Now(running: false, hearing: true), WorkState.Listening.It);
        Same(WorkState.Now(running: true), new WorkState.Working(0, 0));
        Same(WorkState.Now(running: true, hearing: true, correcting: true), WorkState.Listening.It);
        Same(WorkState.Now(running: true, handsHeld: true, hearing: true), WorkState.Stopping.It);
        Same(WorkState.Now(running: true, correcting: true), WorkState.Correcting.It);
        Same(WorkState.Now(running: true, paused: true, handsHeld: true), WorkState.Paused.It);
    }

    [Test] public void AFewWordsAtMost()
    {
        foreach (var s in new WorkState[] { WorkState.Stopping.It, WorkState.Listening.It, WorkState.Correcting.It, new WorkState.Working(2, 5) }) Expect(s.Text.CharCount() <= 16, s.Text);
        Expect(new WorkState.Working(2, 5).Text.Ends("2/5"));
        Expect(!new WorkState.Working(1, 1).Text.Has("/"));
    }

    [Test] public void TheBrainIsToldToWriteNoNotes()
    {
        var d = new DisplayInfo(id: 1, name: "Main", frame: new(0, 0, 100, 100), isMain: true, uiScale: 2);
        Expect(SystemPrompt.Build(contextNotes: [], displays: [d], activeIndex: 0).Has("not one word before or between actions"));
    }
}
