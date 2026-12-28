using System.Globalization;

namespace Kitte.Tests;

/// <summary>Corrections of a drawing with the real brain (KITTE_MEND=a folder): how
/// much of it stands after each, and how long it took. Made-up wishes, a
/// blank screen; pictures of what it drew are kept, also from the middle of the pen's way.</summary>
[Live("KITTE_MEND")]
public sealed class LiveMendTests
{
    private static readonly (string Name, string[] Wishes)[] sets =
    [
        ("cat", ["תצייר לי חתול יושב", "האוזניים קטנות מדי, תגדיל אותן", "תוסיף לו כובע אדום", "הזנב לא נראה טוב, תתקן אותו"]),
        ("house", ["תצייר לי בית כפרי עם עץ ושמש", "תעביר את השמש לצד השני", "תוריד את העץ", "הדלת צריכה להיות כחולה"]),
        ("diagram", ["תשרטט לי תרשים של הזמנה באתר: לקוח, אתר, תשלום, משלוח", "במקום תשלום תכתוב סליקה", "תוסיף חשבונית אחרי המשלוח"]),
    ];
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);
    private static bool Skipped(string name) => Env("KITTE_MEND_ONLY") is { } only && only != name;

    internal static AgentLoop Loop(string name, RequestTier tier, DisplayInfo display, IScreenProvider screen, IInputDriver input, IAgentDelegate user)
    {
        var c = Env("KITTE_MEND_CODEX") == "1" ? ProviderConfig.CodexDefault : new ProviderConfig(ProviderKind.ClaudeCode);
        var choice = tier.Choice(c);
        var dir = Path.Combine(Path.GetTempPath(), $"kitte-live-mend-{name}");
        Directory.CreateDirectory(dir);
        var session = SessionFactory.Make(c with { Model = choice.Model, Effort = choice.Effort }, SystemPrompt.Build(contextNotes: [], displays: [display], activeIndex: 0), KitteTools.All, dir);
        return new AgentLoop(session, screen, input, user, new SafetyPolicy(), new AgentOptions());
    }

    internal static async Task<(AgentOutcome Outcome, double Took)> Run(AgentLoop loop, string wish, double most)
    {
        var began = DateTime.UtcNow;
        using var end = new CancellationTokenSource();
        _ = Task.Delay(TimeSpan.FromSeconds(most), end.Token).ContinueWith(t => { if (!t.IsCanceled) MainActor.Post(loop.Stop); }, TaskScheduler.Default);
        var outcome = await loop.Run(wish);
        await end.CancelAsync();
        return (outcome, (DateTime.UtcNow - began).TotalSeconds);
    }

    [Test] public async Task KeepsTheRest()
    {
        await Task.WhenAll(sets.Where(s => !Skipped(s.Name)).Select(s => MainActor.Start(() => Play(s.Name, s.Wishes))));
    }

    private static async Task<bool> Play(string name, string[] wishes)
    {
        var sheet = new BlankScreen();
        var loop = Loop(name, RequestTiers.Classify(wishes[0]), BlankScreen.Display, sheet, new FakeInput(), sheet);
        Drawing? before = null;
        for (var i = 0; i < wishes.Length; i++)
        {
            var shown = sheet.Shown;
            var (outcome, took) = await Run(loop, wishes[i], 120);
            var now = sheet.Last?.Picture;
            static object Seen(Drawing.Element e) => (e.Path, e.Fill, e.Stroke, e.Words);
            var there = (now?.Elements ?? []).Select(Seen).ToHashSet();
            int had = before?.Elements.Count ?? 0, kept = before?.Elements.Count(e => there.Contains(Seen(e))) ?? 0;
            Console.WriteLine($"MEND {name} {i} {took.Plain("0.0"),5} s  stood {kept} of {had}, now {now?.Elements.Count ?? 0}, drawn by the pen {sheet.Last?.Pen?.Count.Plain() ?? "all"}, shown {sheet.Shown - shown} times | {wishes[i]} | {outcome}");
            if (now is not null && Env("KITTE_MEND") is { } folder)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, $"{name}-{i}.png"), BlankScreen.Picture(now).Png());
                // In the middle of the pen's way: what stands is whole, what is new is half there.
                double[] lengths = [.. now.Elements.Select(e => e.Length)];
                var plan = new PenPlan(lengths, sheet.Last?.Pen ?? Enumerable.Range(0, lengths.Length), now: 0);
                await File.WriteAllBytesAsync(Path.Combine(folder, $"{name}-{i}-half.png"), BlankScreen.Picture(now, plan, plan.End / 2).Png());
                if (before is not null && sheet.Last?.Pen is { } pen)
                {
                    // And when the correction came while the pen was still at the drawing before it.
                    var first = new PenPlan([.. before.Elements.Select(e => e.Length)], Enumerable.Range(0, before.Elements.Count), now: 0);
                    var came = first.End / 2;
                    await File.WriteAllBytesAsync(Path.Combine(folder, $"{name}-{i}-caught.png"),
                        BlankScreen.Picture(now, new PenPlan(lengths, pen, came, before: first, was: now.Was(before, pen)), came + 0.2).Png());
                }
            }
            if (i > 0 && Env("KITTE_MEND_OLD") is null) Expect(kept * 2 > had, wishes[i]);
            before = now;
        }
        return true;
    }
}

/// <summary>The same on a drawing board in an app, with the mouse (KITTE_MEND=…).</summary>
[Live("KITTE_MEND")]
public sealed class LiveMendBoardTests
{
    [Test] public async Task KeepsTheRest()
    {
        if (Environment.GetEnvironmentVariable("KITTE_MEND_ONLY") is { } only && only != "board") return;
        var board = new PretendBoard { Name = "board" };
        var loop = LiveMendTests.Loop("board", RequestTier.Standard, PretendBoard.Display, board, board, board);
        loop.Elements = board;
        string[] wishes = ["תשרטט כאן על הלוח תרשים של הזמנה: לקוח, אתר, משלוח, עם חצים ביניהם", "במקום משלוח צריך להיות איסוף", "תזיז את המלבן של האתר קצת למטה"];
        for (var i = 0; i < wishes.Length; i++)
        {
            var before = board.Shapes.Select(s => (s, s.A)).ToList();
            var acts = board.Acts;
            var (outcome, took) = await LiveMendTests.Run(loop, wishes[i], 90);
            var stood = before.Count(b => board.Shapes.Any(s => s.A == b.A));
            Console.WriteLine($"MEND board {i} {took.Plain("0.0"),5} s  {board.Acts - acts} steps, stood {stood} of {before.Count}, now {board.Shapes.Count} | {wishes[i]} | {outcome}");
            if (i > 0 && Environment.GetEnvironmentVariable("KITTE_MEND_OLD") is null) Expect(stood * 2 > before.Count, wishes[i]);
        }
    }
}

internal sealed class BlankScreen : IScreenProvider, IAgentDelegate
{
    public static readonly DisplayInfo Display = new(1, "Main", new CGRect(0, 0, 1440, 900), scaleFactor: 2, isMain: true);
    public ScreenCard? Last;
    public int Shown;

    public Task<IReadOnlyList<DisplayInfo>> Displays() => Task.FromResult<IReadOnlyList<DisplayInfo>>([Display]);
    public Task<ImagePayload> Capture(DisplayInfo display, ImageLimits limits, IReadOnlyList<Annotation> marks) => Task.FromResult(new Canvas(1440, 900).Image());
    public Task<ImagePayload> CaptureRegion(CGRect rect, DisplayInfo display, ImageLimits limits) => Capture(display, limits, []);

    public void ShowCard(ScreenCard card) { if (card.Picture?.Complete == true) { Last = card; Shown++; } }
    public ScreenCard? DrawnCard(string? id) => id is null || Last?.Id == id ? Last : null;
    public ImagePayload? LookAt(ScreenCard drawing) => drawing.Picture is { } picture ? Picture(picture).Image() : null;
    public IReadOnlyList<ScreenCardInfo> ScreenCards() =>
        Last is { } c ? [new ScreenCardInfo(c.Id, c.Text, new CGRect(new CGPoint(490, 220), c.PictureSize), IsDrawing: true)] : [];

    /// <summary>Plainly painted (gradients in their first colour): enough to look at.</summary>
    /// <param name="d">The drawing.</param>
    /// <param name="plan">When each stroke is drawn (null: all of it is there).</param>
    /// <param name="now">The time of the plan.</param>
    public static Canvas Picture(Drawing d, PenPlan? plan = null, double now = 0)
    {
        const int side = 600;
        var on = new Canvas(side, side);
        var k = Math.Min(side / d.Box.Width, side / d.Box.Height);
        CGPoint At(CGPoint p) => new((p.X - d.Box.MinX) * k, (p.Y - d.Box.MinY) * k);
        static (int Color, double Alpha) Ink(Drawing.Paint p)
        {
            var ink = p switch { Drawing.Paint.Ink(var i) => i, Drawing.Paint.Linear(var s, _, _) => s[0].Ink, Drawing.Paint.Radial(var s, _, _) => s[0].Ink, _ => new(null, 1) };
            return (int.Parse((ink.Hex ?? "#000000")[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture), ink.Alpha);
        }
        for (var i = 0; i < d.Elements.Count; i++)
        {
            var e = d.Elements[i];
            var progress = plan?.Progress(i, now) ?? 1;
            if (progress <= 0) continue;
            if (e.Words is { } w)
            {
                var wide = Canvas.WidthOf(w.Text, w.Size * k);
                var at = At(w.At);
                on.Text(w.Text, w.Anchor switch { Drawing.WordsAnchor.Start => at.X, Drawing.WordsAnchor.Middle => at.X - wide / 2, _ => at.X - wide }, at.Y - w.Size * k * 0.8, w.Size * k);
                continue;
            }
            var runs = Runs(e.Path).Select(r => r.Select(At).ToList()).ToList();
            // (The inside comes when the line is done.)
            if (e.Fill is { } fill && progress >= 1) { var (color, alpha) = Ink(fill); on.Area(runs, color, alpha * e.Opacity, e.EvenOdd); }
            if ((e.Stroke ?? (progress < 1 ? e.Fill : null)) is not { } stroke) continue;
            var left = e.Length * k * progress;
            foreach (var r in runs)
                for (var j = 1; j < r.Count && left > 0; j++)
                {
                    on.Line(r[j - 1], r[j], Math.Max(1, e.Width * k), Ink(stroke).Color);
                    left -= r[j - 1].DistanceTo(r[j]);
                }
        }
        return on;
    }

    private static List<List<CGPoint>> Runs(IEnumerable<Drawing.Step> steps)
    {
        List<List<CGPoint>> runs = [];
        foreach (var step in steps)
            switch (step)
            {
                case Drawing.Step.Move(var p): runs.Add([p]); break;
                case Drawing.Step.Line(var p): runs[^1].Add(p); break;
                case Drawing.Step.Curve(var a, var b, var p):
                    var from = runs[^1][^1];
                    for (var n = 1; n <= 12; n++)
                    {
                        double t = n / 12.0, u = 1 - t;
                        double w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t;
                        runs[^1].Add(new(w0 * from.X + w1 * a.X + w2 * b.X + w3 * p.X, w0 * from.Y + w1 * a.Y + w2 * b.Y + w3 * p.Y));
                    }
                    break;
                case Drawing.Step.Close: runs[^1].Add(runs[^1][0]); break;
            }
        return runs;
    }

    public void AgentEvent(AgentEvent e) { }
    public Task<ConfirmationDecision> Confirm(ConfirmationRequest request) => Task.FromResult<ConfirmationDecision>(ConfirmationDecision.Approve.It);
    public Task<string?> Ask(string question) => Task.FromResult<string?>(null);
    public void ShowAnnotations(IReadOnlyList<Annotation> annotations, bool clearPrevious, double seconds) { }
    public Task WillPerform(ComputerAction action, CGPoint? at, DisplayInfo display) => Task.CompletedTask;
    public RiskContext RiskContext() => new("explorer", "Explorer");
    public IReadOnlyList<Annotation> UserMarks() => [];
}
