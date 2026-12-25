namespace Kitte.Tests;

/// <summary>Speech that comes in while it is said. (Named as on the Mac; no brain is asked, so these always run.)</summary>
public sealed class LiveSpeechTests
{
    [Test] public void ActsOnlyOnAClearStart()
    {
        Expect(SpeechIntent.IsActionable("פתח את המחשבון"));
        Expect(SpeechIntent.IsActionable("open the calculator app"));
        Expect(!SpeechIntent.IsActionable("פתח את"));            // too short
        Expect(!SpeechIntent.IsActionable("open Safari and"));   // hangs on "and"
        Expect(!SpeechIntent.IsActionable("תפתח את ספארי ואז"));  // hangs on "ואז"
        Expect(!SpeechIntent.IsActionable("stop"));
        Expect(!SpeechIntent.IsActionable("כן"));
    }

    [Test] public void NewsMeansMoreOrDifferentWords()
    {
        Expect(!SpeechIntent.HasNews("Open Safari.", "open safari"));
        Expect(SpeechIntent.HasNews("open safari", "open safari and go to ynet"));
        Expect(SpeechIntent.HasNews("פתח את ספארי", "פתח את כרום"));
        Expect(!SpeechIntent.HasNews("x", ""));
    }

    /// <summary>The step in progress finishes; what the brain wrote before it heard the
    /// new words is not carried out, and it decides again.</summary>
    [Test] public async Task SpokenNotesReachTheBrainBeforeTheNextStep()
    {
        var session = new FakeSession([ToolTurn(At("left_click", 10, 10, "a"), Typing("x", "b")), new ModelTurn(text: ["done"])]);
        var input = new FakeInput();
        var loop = new AgentLoop(session, new FakeScreen(), input, new FakeDelegate(), new SafetyPolicy(), Quick);
        var sent = false;
        input.OnPerform = _ =>
        {
            if (sent) return;
            sent = true;
            loop.Note(SpeechIntent.StillSpeaking("open safari"));
            loop.Note(SpeechIntent.StillSpeaking("open safari and go home"));
        };
        await loop.Run("x");
        Same(input.Ops.Count(o => o is InputOperation.Click), 1);
        var second = session.Inputs[1];
        Same(second.ToolResults.Select(r => r.IsError), [false, true]);
        // Only the newest note is passed on: it repeats everything said so far.
        Same(second.UserText, [SpeechIntent.StillSpeaking("open safari and go home")]);
    }

    [Test] public async Task AClickThatChangedNothingIsReported()
    {
        var session = new FakeSession([ToolTurn(At("left_click", 10, 10, "a")), new ModelTurn(text: ["ok"])]);
        var loop = new AgentLoop(session, new FakeScreen { ScreenChanges = false }, new FakeInput(), new FakeDelegate(), new SafetyPolicy(), Quick);
        await loop.Run("x");
        Expect(session.Inputs[1].ToolResults[0].Content.Any(c => c is ResultContent.Text(AgentLoop.NoChangeText)));
    }

    [Test] public void NewSettingsDefaults()
    {
        var s = JSONFileStore.Decode<AppSettings>("{}");
        Expect(s.AnswerStyle == AnswerStyle.Dark && s.ActWhileSpeaking && s.LiveScreen);
    }
}
