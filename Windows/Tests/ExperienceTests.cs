namespace Kitte.Tests;

public sealed class ExperienceTests
{
    [Test] public void EndOfConversationPhrases()
    {
        Expect(VoiceCommands.IsEndConversation("זהו"));
        Expect(VoiceCommands.IsEndConversation("תודה, זהו"));
        Expect(VoiceCommands.IsEndConversation("ביי"));
        Expect(VoiceCommands.IsEndConversation("That's all"));
        Expect(!VoiceCommands.IsEndConversation("תודה"));
        Expect(!VoiceCommands.IsEndConversation("זהו המסמך שאני צריך שתפתח עכשיו"));
        Expect(!VoiceCommands.IsEndConversation("פתח את המחשבון"));
    }

    [Test] public void OldSettingsFilesGetTheNewDefaults()
    {
        var s = JSONFileStore.Decode<AppSettings>("""{"authMode":"none","dryRun":true}""");
        Expect(s.DryRun);
        Expect(s.SoundsEnabled && s.ShowAgentCursor && s.ReturnCursor && s.ResultCallouts && s.ShowInScreenCapture);
        Expect(!s.HandsFree && !s.ShowPanelOnLaunch);
        Same(JSONFileStore.Decode<AppSettings>(JSONFileStore.Encode(s)), s);
    }

    [Test] public async Task ZoomReportsItsRegion()
    {
        // The zoom region (global points) is announced, so the app can place the reply there.
        var @delegate = new FakeDelegate();
        var session = new FakeSession([
            new ModelTurn(toolCalls: [new ToolCall("z", "zoom", "computer", JSONValue.Object(("region", [0, 0, 100, 50])))], stopReason: StopReason.ToolUse.It),
            new ModelTurn(text: ["84"]),
        ]);
        var loop = new AgentLoop(session, new FakeScreen(), new FakeInput(), @delegate, new SafetyPolicy(), new AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false));
        await loop.Run("x");
        var regions = @delegate.Events.OfType<AgentEvent.FocusRegion>().Select(e => e.Value).ToList();
        Same(regions.Count, 1);
        Same(regions[0].MinX, 100); // the fake display starts at x = 100
        Same(regions[0].Width, 200); // 100 screenshot px = 200 points (image is half size)
    }
}
