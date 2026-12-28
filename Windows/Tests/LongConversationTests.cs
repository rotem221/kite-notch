namespace Kitte.Tests;

/// <summary>A long conversation goes on in a new one before Claude Code starts taking
/// old pictures out of it (each time, all of it is read again).</summary>
public sealed class LongConversationTests
{
    internal sealed class Brain : IClaudeCodeRunner
    {
        public List<string> Lines { get; } = [];
        public List<int> RenewedAt { get; } = [];
        public int Ready { get; private set; }
        public bool Notes { get; init; } = true;
        public bool Renews { get; init; } = true;
        /// <summary>What it answers each time (null: a click and a look).</summary>
        public string? Calls { get; init; }
        public bool KeepsPictures => Renews;
        public void GetReadyToRenew() => Ready++;
        public bool Renew()
        {
            if (!Renews) return false;
            RenewedAt.Add(Lines.Count + 1);
            return true;
        }
        public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default)
        {
            Lines.Add(line);
            var note = Notes && line.Has(KitteTools.Notes) ? "{\"tool\":\"keep_notes\",\"text\":\"row 7 of 12 is done; total 1480\"}," : "";
            return Task.FromResult(FakeClaudeRunner.Reply("```json\n{\"calls\":[" + note + (Calls ?? "{\"tool\":\"left_click\",\"coordinate\":[" + Lines.Count.Plain() + ",2]},{\"tool\":\"screenshot\"}") + "]}\n```"));
        }
    }

    private static readonly ImagePayload Picture = new("AQ==", "image/png", 10, 10);

    private static async Task<ClaudeCodeSession> Work(Brain brain, int rounds, params (int Round, string Words)[] said)
    {
        var s = new ClaudeCodeSession(ProviderConfig.ClaudeCodeDefault, [], brain);
        var next = new TurnInput(userText: ["fix the made-up list", ElementText.Opening + " Front app: Made-up"], images: [Picture]);
        for (var i = 1; i <= rounds; i++)
        {
            var turn = await s.Send(next);
            next = new TurnInput(
                toolResults: [.. turn.ToolCalls.Select(c => new ToolResult(c.Id, c.Toolset, c.Name == "screenshot" ? [new ResultContent.Text("OK"), new ResultContent.Image(Picture)] : [new ResultContent.Text("OK")]))],
                userText: [.. said.Where(w => w.Round == i).Select(w => w.Words)]);
        }
        return s;
    }

    [Test] public async Task ItGoesOnInANewOneWithTheNotes()
    {
        var brain = new Brain();
        var s = await Work(brain, 60, (20, "skip the last row"));
        Same(brain.Lines.FindIndex(l => l.Has(KitteTools.Notes)), ClaudeCodeSession.NotesFrom - 1);
        Same(brain.Lines.Count(l => l.Has("getting long")), 1);
        Same(brain.Ready, 1);
        Same(brain.RenewedAt, [ClaudeCodeSession.NotesFrom + 1]);
        var told = Require(s.SoFar);
        foreach (var part in new[] { "fix the made-up list", "skip the last row", "row 7 of 12 is done; total 1480" }) Expect(told.Has(part), part);
        Expect(!told.Has(ElementText.Opening));
    }

    [Test] public async Task WithoutNotesItStillDoesNotReachTheLimit()
    {
        var brain = new Brain { Notes = false };
        await Work(brain, 100);
        Same(brain.RenewedAt, [ClaudeCodeSession.RenewFrom + 1]);
    }

    [Test] public async Task ABrainThatLooksAfterItselfIsLeftAlone()
    {
        var brain = new Brain { Renews = false };
        await Work(brain, 100);
        Expect(brain.RenewedAt.Count == 0 && brain.Ready == 0 && !brain.Lines.Any(l => l.Has(KitteTools.Notes)));
    }

    [Test] public async Task ANewOneNeedsToSeeTheScreen()
    {
        var brain = new Brain();
        var s = await Work(brain, ClaudeCodeSession.NotesFrom);
        await s.Send(new TurnInput(userText: ["and what now?"]));
        Same(brain.RenewedAt.Count, 0);
        await s.Send(new TurnInput(userText: ["go on"], images: [Picture]));
        Same(brain.RenewedAt.Count, 1);
    }

    [Test] public async Task WhatTheUserSaidOutlastsWhatWasDone()
    {
        var s = await Work(new Brain(), 45, (2, "never touch the blue row"));
        for (var i = 0; i < 30; i++) await s.Send(new TurnInput(userText: ["[Kitte]: xxxxxxxxxx" + i.Plain()]));
        Expect(s.SoFar?.Has("never touch the blue row") == true);
    }

    /// <summary>The real runner: a new process, told everything, and once more if the
    /// first one does not start.</summary>
    [Test] public async Task TheProcessIsANewOneAndIsTold()
    {
        var folder = FakeBrain.NewFolder();
        var p = FakeBrain.Quick("second start fails", folder);
        var s = new ClaudeCodeSession(ProviderConfig.ClaudeCodeDefault, [], p);
        await s.Send(new TurnInput(userText: ["the made-up task"]));
        Expect(p.Renew());
        await s.Send(new TurnInput(userText: ["go on"]));
        await s.Send(new TurnInput(userText: ["and on"]));
        p.Stop();
        string[] starts = FakeBrain.Lines(folder, "starts"), heard = FakeBrain.Lines(folder, "heard");
        Expect(starts.Length == 3 && starts.Distinct().Count() == 3 && !starts.Any(l => l.Has("--resume")), starts.Joined("\n"));
        Expect(heard.Length == 3 && heard[1].Has("the made-up task") && heard[1].Has("go on") && !heard[2].Has("the made-up task"), heard.Joined("\n"));
        FakeBrain.Drop(folder);
    }
}
