namespace Kitte.Tests;

/// <summary>The shown cursor sets out for the next place while the screen settles.</summary>
public sealed class HeadOnTests
{
    private static ToolCall Click(double x) => At("left_click", x, 50);
    private static async Task<(FakeDelegate, FakeInput)> Run(ModelTurn[] turns, int? fail = null, int? stopAt = null)
    {
        var (input, d, n) = (new FakeInput(), new FakeDelegate(), 0);
        var loop = new AgentLoop(new FollowTalkTests.Brain(turns), new FakeScreen(), input, d, new SafetyPolicy(), new AgentOptions(settleDelay: 0));
        input.OnPerform = op =>
        {
            if (op is not InputOperation.Click) return;
            n++;
            if (n == fail) input.FailNext = true;
            if (n == stopAt) loop.Stop();
        };
        await loop.Run("תעבור על הרשימה");
        return (d, input);
    }
    private static List<CGPoint> Places(FakeDelegate d) => [.. d.Performed.Select(p => p.At).OfType<CGPoint>()];

    [Test] public async Task ItSetsOutForThePlaceOfTheNextStep()
    {
        var (d, input) = await Run([ToolTurn(Click(10), Click(50), Click(90))]);
        Expect(Places(d).Count == 3 && input.Ops.Count == 3);
        Same(d.Heads.Select(h => h.To), Places(d).Skip(1)); // each next place, exactly where the click lands
        Same(d.Heads.Select(h => h.After), [1, 2]); // after the click before it, never before that one
    }

    [Test] public async Task AlsoOverAWait()
    {
        var (d, _) = await Run([ToolTurn(Click(10), Call("wait", Obj(("duration", 0.01))), Click(50))]);
        Expect(d.Heads.Count > 0 && d.Heads.All(h => h.After == 1 && h.To == Places(d)[1]));
    }

    [Test] public async Task NotOverOtherSteps()
    {
        var (d, _) = await Run([ToolTurn(Click(10), Key("Return"), Click(50))]);
        Same(d.Heads.Select(h => h.After), [2]);
        var (e, _) = await Run([ToolTurn(Click(10)), ToolTurn(Click(50))]);
        Same(e.Heads.Count, 0);
    }

    [Test] public async Task NotAfterAStopOrAStepThatFailed()
    {
        var (d, _) = await Run([ToolTurn(Click(10), Click(50), Click(90))], fail: 1);
        Same(d.Heads.Count, 0);
        var (e, _) = await Run([ToolTurn(Click(10), Click(50), Click(90))], stopAt: 1);
        Same(e.Heads.Count, 0);
    }
}
