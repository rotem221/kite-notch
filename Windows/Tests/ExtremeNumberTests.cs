namespace Kitte.Tests;

/// <summary>The brain writes the numbers. One that is too large, or no number at all, ends a wait, a
/// window or a clock with an error. Every tool gets such numbers in every place (but the web search,
/// and the one that waits for somebody to talk).</summary>
public sealed class ExtremeNumberTests
{
    private static readonly JSONValue[] Numbers = [1e300, -1e300, 1e19, -1e19, 1e12, "nan", "inf", "-inf", "1e400", 0, -5];

    /// <summary>An input as the schema describes it, with <paramref name="n"/> wherever there is a number.</summary>
    private static JSONValue Input(JSONValue schema, JSONValue n)
    {
        if (schema["enum"]?.ArrayValue is { Count: > 0 } choices) return choices[0];
        switch (schema["type"]?.StringValue ?? schema["type"]?.ArrayValue?.FirstOrDefault()?.StringValue)
        {
            case "object": return Obj([.. (schema["properties"]?.ObjectValue ?? new Dictionary<string, JSONValue>()).Select(p => (p.Key, (JSONValue?)Input(p.Value, n)))]);
            case "array":
                var count = schema["minItems"]?.IntValue ?? 4;
                return new JSONValue.Array([.. Enumerable.Range(0, count).Select(_ => Input(schema["items"] ?? Obj(("type", "number")), n))]);
            case "number" or "integer": return n;
            case "boolean": return true;
            default: return "a";
        }
    }

    private static async Task<int> Run(params ToolCall[] calls)
    {
        var session = new FakeSession([.. calls.Select(c => ToolTurn(c)), EndTurn("ok")]);
        var app = new FakeDelegate();
        await new AgentLoop(session, new FakeScreen(), new FakeInput(), app, new SafetyPolicy(), Quick).Run("go");
        // What the app does with them: a clock.
        foreach (var card in app.Cards) _ = TimeSpan.FromSeconds(card.Seconds);
        foreach (var s in app.ShownFor) _ = TimeSpan.FromSeconds(s);
        return session.Inputs.Sum(i => i.ToolResults.Count);
    }

    [Test] public async Task EveryToolTakesThem()
    {
        foreach (var tool in KitteTools.All.Where(t => t.Name is not (KitteTools.Research or KitteTools.FollowTalk)))
            foreach (var n in Numbers)
                Expect(await Run(Call("screenshot"), Tool(tool.Name, Input(tool.Schema, n))) >= 1, tool.Name);
    }

    [Test] public async Task EveryActionTakesThem()
    {
        foreach (var n in Numbers)
        {
            JSONValue two = new JSONValue.Array([n, n]), four = new JSONValue.Array([0, 0, n, n]);
            foreach (var name in new[] { "left_click", "right_click", "double_click", "mouse_move", "left_mouse_down", "left_mouse_up" })
            {
                await Run(Call("screenshot"), Call(name, Obj(("coordinate", two))));
                try { Expect(ComputerAction.Parse(name, Obj(("coordinate", two))).Summary.Length > 0); }
                catch (ComputerAction.ParseError) { }
            }
            await Run(Call("screenshot"), Call("left_click_drag", Obj(("start_coordinate", new JSONValue.Array([1, 1])), ("coordinate", two))));
            await Run(Call("screenshot"), Call("zoom", Obj(("region", four))));
            await Run(Call("screenshot"), Call("scroll", Obj(("coordinate", two), ("scroll_direction", "down"), ("scroll_amount", n))));
            await Run(Call("screenshot"), Call("key", Obj(("text", "a"), ("repeat", n))));
        }
    }

    [Test] public void AMomentInTimeIsStillANumber()
    {
        JSONValue now = 1_800_000_000.5;
        Expect(now.DoubleValue is null && now.AnyNumber is 1_800_000_000.5 && now.IntValue is (1_800_000_001 or 1_800_000_000));
        Expect(((JSONValue)"nan").DoubleValue is null && ((JSONValue)12.5).DoubleValue is 12.5);
    }
}
