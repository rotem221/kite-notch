namespace Kitte.Core;

public sealed partial class AgentLoop
{
    // MARK: Drawing with the mouse

    private ShapeCopy? copiedShape;

    private static CGRect Region(ToolCall call, ScreenshotGeometry geo)
    {
        var n = Numbers(call.Input["region"]);
        if (n.Count != 4) throw new ActionFailed("region = [x0, y0, x1, y1] in the latest screenshot.");
        var r = Between(n[0], n[1], n[2], n[3]);
        if (r.Width < 8 || r.Height < 8) throw new ActionFailed("The region is too small.");
        if (!geo.Contains(new CGPoint(r.MinX, r.MinY)) || !geo.Contains(new CGPoint(r.MaxX - 1, r.MaxY - 1)))
            throw new ActionFailed($"The region is outside the screenshot ({geo.ImageWidth}x{geo.ImageHeight}).");
        return r;
    }

    private async Task<ToolResult> Pen(ToolCall call, CancellationToken cancel)
    {
        if (Geometry is not { } geo) throw new ActionRefused("Take a screenshot first.");
        var region = Region(call, geo);
        var room = geo.GlobalRect(region);
        double? brush = call.Input["brush"]?.DoubleValue is { } b ? Math.Max(1.5, b * room.Width / region.Width) : null;
        List<List<CGPoint>> lines;
        if (call.Input["copied"]?.BoolValue == true)
            lines = (copiedShape ?? throw new ActionFailed("Nothing was copied yet: use copy_shape on a picture first.")).Lines(room, brush);
        else
        {
            if (call.Input["svg"]?.StringValue is not { } svg || MousePen.Read(svg) is not { } drawing) throw new ActionFailed("Give svg with a viewBox, or copied: true.");
            lines = MousePen.Lines(drawing, room, brush);
        }
        if (lines.Count == 0) throw new ActionFailed("There are no lines in it.");
        // The far edge of this display is the first point of the one beside it.
        CGPoint Inside(CGPoint p) => new(Math.Min(p.X, geo.Display.Frame.MaxX - 0.5), Math.Min(p.Y, geo.Display.Frame.MaxY - 0.5));
        lines = [.. lines.Select(l => l.Select(Inside).ToList())];
        var from = Math.Max(1, call.Input["from"]?.IntValue ?? 1) - 1;
        if (from >= lines.Count) throw new ActionFailed($"It has only {lines.Count} lines, and they are drawn.");
        var first = lines[from][0];
        if (OnButton(lines[from]) is { } button) throw new ActionFailed($"Nothing was drawn: \"{button}\" is there, not the canvas. Give the region of the canvas; to press that button, click it.");
        // The first line begins through every check a press of the button has
        // (the app in front, what covers the place, approvals).
        var began = await Perform(new ComputerAction.LeftMouseDown(geo.ToScreenshot(first)), call, cancel);
        if (began.IsError) return began;
        var canvas = Delegate?.WindowOwners().FirstOrDefault(w => w.Frame.Contains(first));
        var done = from;
        ActionFailed Off(string why) => new($"{why} {done} of {lines.Count} lines are drawn. Look at what is there and go on from it.");
        // What the user says meanwhile comes first: a drawing can take a while.
        ToolResult Heard() => ToolResult.Text(call, $"The user said something, so the mouse stopped: {done} of {lines.Count} lines are drawn. If the drawing goes on as it was, call pen again with the same values and from: {done + 1}.");
        try
        {
            for (var i = from; i < lines.Count; i++)
            {
                var line = lines[i];
                CheckStop(cancel);
                var lineBegan = DateTime.UtcNow;
                if (i > from)
                {
                    if (pendingInterjections.Count > 0) return Heard();
                    if (IsPaused) throw Off("The user took over.");
                    if (canvas is not null)
                    {
                        var there = Delegate?.WindowOwners().FirstOrDefault(w => w.Frame.Contains(line[0]));
                        if (there is null) throw Off("The next line would be outside the window.");
                        if (there.AppId != canvas.AppId || there.Frame != canvas.Frame) throw Off($"A window of {there.Name} is over the place now.");
                    }
                    if (OnButton(line) is { } at) throw Off($"\"{at}\" is there now, not the canvas.");
                    Delegate?.StrokeMoved(line[0]);
                    strokeHeld = true;
                    await Try(new InputOperation.LeftDown(line[0]));
                }
                CheckStop(cancel);
                if (IsPaused) throw Off("The user took over.");
                for (var n = 1; n < line.Count; n++)
                {
                    if (n % 4 == 1) Delegate?.StrokeMoved(line[n]);
                    await Try(new InputOperation.Move(line[n]));
                    CheckStop(cancel);
                    if (IsPaused) throw Off("The user took over.");
                    if (pendingInterjections.Count > 0 && Since(lineBegan) > 0.7)
                    {
                        await Try(new InputOperation.LeftUp(line[n]));
                        strokeHeld = false;
                        return Heard();
                    }
                }
                await Try(new InputOperation.LeftUp(line[^1]));
                strokeHeld = false;
                done++;
            }
        }
        finally
        {
            if (strokeHeld)
            {
                Input.ReleaseAll();
                strokeHeld = false;
            }
        }
        Delegate?.StrokeMoved(lines[^1][^1]);
        await Screen.WaitForScreen(DateTime.UtcNow, 0.05, 0.3, 0.12);
        return ToolResult.Text(call, $"OK: {done} lines drawn (ctrl+z takes back one at a time).");

        // A line this short is a click where it is: on a button that sends, pays
        // or deletes that is not drawing, and the click has its own approval.
        string? OnButton(List<CGPoint> line)
        {
            if (Policy.Mode == ConfirmationMode.Open || line.Max(p => p.X) - line.Min(p => p.X) > 40 || line.Max(p => p.Y) - line.Min(p => p.Y) > 40) return null;
            var context = Placed(Delegate?.RiskContext(line[0]) ?? new RiskContext());
            return context.TargetLabel is { } label && (Policy.LabelReason(label, context) is not null || SafetyPolicy.ReachesCredentials(label)) ? label : null;
        }

        async Task Try(InputOperation op)
        {
            try { await Input.Perform(op); }
            catch (Exception e) when (e is not (OperationCanceledException or StopRequested)) { throw Off(e.Message); }
        }
    }

    private async Task<ToolResult> CopyShape(ToolCall call, CancellationToken cancel)
    {
        if (Geometry is not { } geo) return ToolResult.Text(call, "Take a screenshot first.", isError: true);
        var place = geo.GlobalRect(Region(call, geo));
        Started(call, Say("מעתיק צורה מהתמונה", "Copying a shape from the picture"), "scribble.variable");
        var picture = await Screen.CaptureRegion(place, geo.Display, Options.Limits);
        CheckStop(cancel);
        var detail = call.Input["detail"]?.IntValue ?? 2;
        var dots = Delegate is { } app ? await app.Dots(picture) : null;
        var shape = dots is null ? null : await Task.Run(() => ShapeCopy.From(dots, detail), cancel);
        Finished(call, shape is not null);
        if (shape is null) return ToolResult.Text(call, "No clear shape there. It needs a picture that stands out from a plain ground: open a larger or clearer one.", isError: true);
        copiedShape = shape;
        var wide = (shape.Size.Width / Math.Max(shape.Size.Height, 0.0001)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        List<ResultContent> content = [new ResultContent.Text($"Copied: {shape.Outlines.Count} closed lines, {wide} times as wide as high. This is how they look; draw them with pen {{copied: true}}.")];
        if (Delegate?.LookAt(shape.Shown()) is { } image) content.Add(new ResultContent.Image(image) { OfDrawing = true });
        return new ToolResult(call.Id, null, [.. content]);
    }

    // MARK: The next place

    /// <summary>The calls of the reply being carried out, as they are written, and the
    /// one the hands are done with while the screen settles after it.</summary>
    private readonly List<ToolCall> written = [];
    private string? settling;

    /// <summary>The cursor sets out for the next place, over a wait in between. Nothing is
    /// clicked, and every check is made when the step's turn comes.</summary>
    private void HeadOn()
    {
        if (!Pace.HeadsOn || !Pace.Quick || Following || strokeHeld || settling is not { } id || stopRequested || IsPaused
            || pendingInterjections.Count > 0 || pendingNotes.Count > 0 || Geometry is not { } geo) return;
        var i = written.FindIndex(c => c.Id == id);
        if (i < 0) return;
        foreach (var next in written.Skip(i + 1).Take(2))
        {
            var at = ActionOf(next) switch
            {
                ComputerAction.Wait => null,
                ComputerAction.Click a => a.At,
                ComputerAction.Drag a => a.From,
                ComputerAction.Scroll a => a.At,
                _ => (CGPoint?)null,
            };
            if (at is { } p)
            {
                if (!geo.Contains(p)) return;
                settling = null;
                Delegate?.HeadOn(geo.Landing(p));
                return;
            }
            if (ActionOf(next) is not ComputerAction.Wait) return;
        }
    }
}
