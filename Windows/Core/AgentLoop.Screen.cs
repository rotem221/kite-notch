namespace Kitte.Core;

public sealed partial class AgentLoop
{
    // MARK: Computer actions

    /// <summary>The app in front when the model last looked, and whether Kitte has
    /// acted since: the first input after a look must land on what it saw.</summary>
    private string? frontAtLook;
    private bool actedSinceLook;
    /// <summary>The windows at that look, and the app Kitte has clicked in since: a
    /// window that jumps in front must not get the click or the keys.</summary>
    private IReadOnlyList<WindowOwner> ownersAtLook = [];
    private WindowOwner? clickedOwner;
    /// <summary>The app that got in the way: the rest of the steps planned from that
    /// look are not sent either.</summary>
    private string? inTheWay;

    /// <summary>A full screenshot of the active display plus the list of its controls.</summary>
    internal async Task<List<ResultContent>> ScreenContent(CancellationToken cancel = default)
    {
        try
        {
            var img = await CaptureActive(cancel);
            List<ResultContent> all = [new ResultContent.Image(img)];
            if (TakeDisplayNote() is { } note) all.Add(new ResultContent.Text(note));
            var snap = await ReadControls();
            if (ElementsText(snap) is { } list) all.Add(new ResultContent.Text(list));
            // (What Kitte itself selects as it works is no news.)
            if (await NewSelection() is { } marked) all.Add(new ResultContent.Text(marked));
            // Keys and typing go to this app: if it is not the one the work is
            // in (the user may be using another app), bring the right one forward first.
            if (Delegate?.RiskContext().FrontmostAppName is { } front)
                all.Add(new ResultContent.Text($"App in front (receives keys and typing): {front}"));
            return all;
        }
        finally { lastScreenContentAt = DateTime.UtcNow; }
    }

    internal async Task<string?> ElementsText() => ElementsText(await ReadControls());

    private async Task<UISnapshot?> ReadControls() => Elements is { } reader ? await reader.Snapshot() : null;

    private string? ElementsText(UISnapshot? snap)
    {
        if (Geometry is not { } geo) return null;
        var blocks = CardsText(geo);
        if (snap is null) return blocks.Length == 0 ? null : blocks;
        LastElementFrames = [.. snap.Elements.Select(e => e.Frame)];
        questionShown = SafetyPolicy.QuestionWaits([.. snap.Elements.Where(e => e.Role == "button").Select(e => e.Label)]);
        lastPage = (snap.App, SafetyPolicy.SettingsPage(snap));
        lastSwitches = [.. snap.Elements.Where(e => e.Role is "switch" or "checkbox").Select(e => e.Frame)];
        if (ElementText.Describe(snap, geo) is not { } described) return blocks.Length == 0 ? null : blocks;
        // (An API key that shows on the screen does not go on as text.)
        return SafetyPolicy.WithoutKeys(described) + blocks;
    }

    /// <summary>Pictures that go with the next request, before the screen's own.</summary>
    public IReadOnlyList<ImagePayload> Attachments { get; set; } = [];

    /// <summary>The selected text the brain knows of: told once, not with every look.</summary>
    private TextSelection? toldSelection;
    /// <summary>The user spoke while Kitte works: they may have selected another text.</summary>
    private bool selectionMayBeNew;

    private async Task<TextSelection?> ReadSelection() => Elements is { } reader ? await reader.Selection() : null;

    /// <summary>What the user selected as they said more.</summary>
    private async Task<string?> NewSelection()
    {
        if (!selectionMayBeNew) return null;
        selectionMayBeNew = false;
        return SelectionText(await ReadSelection());
    }

    private string? SelectionText(TextSelection? marked)
    {
        if (marked is null || marked == toldSelection) return null;
        var front = Delegate?.RiskContext();
        if (front is not null && Policy.IsBlocked(front)) return null;
        toldSelection = marked;
        return SafetyPolicy.WithoutKeys(marked.Described(front?.FrontmostAppName ?? "the app in front"));
    }

    /// <summary>Typed over by <see cref="Perform"/>, but in one go: line breaks stay line breaks (an
    /// Enter in a chat would send), and one Ctrl+Z brings the old text back.</summary>
    private TextSelection? pastingOver;

    private async Task<ToolResult> ReplaceSelection(ToolCall call, CancellationToken cancel)
    {
        var text = call.Input["text"]?.StringValue ?? "";
        if (text.Length == 0) throw new ActionFailed("Give the new text.");
        if (toldSelection is not { } known) throw new ActionFailed("Nothing is selected, as far as Kitte can tell. Select the text on the screen first, then type.");
        if (!known.Editable || known.Cut) throw new ActionFailed($"Not replaced: {(known.Cut ? "the selection is too long to be replaced in one go" : "this text cannot be edited where it is")}. Show the result to the user instead.");
        // The brain did not see all of it, so its new version would lose the key.
        if (SafetyPolicy.HoldsKey(known.Text)) throw new ActionFailed("Not replaced: the selected text holds an API key, which was left out of what you got. Show the result to the user instead.");
        if (await ReadSelection() != known)
            throw new ActionFailed("Not replaced: that text is no longer what is selected (the user or the app changed it). Look at the screen: select it again, or show the result to the user.");
        pastingOver = known;
        try
        {
            var result = await Perform(new ComputerAction.Type(text), call, cancel);
            if (result.IsError) return result;
            NoteWorkApp();
            // Web pages and heavy apps take a moment to show it.
            var sent = DateTime.UtcNow;
            while (text != known.Text && await ReadSelection() == known)
            {
                if (Since(sent) >= 1.5)
                    throw new ActionFailed("Sent, but the old text still seems to be there and selected. It may still arrive: take a screenshot before anything else, and if it really did not change, show the new text to the user.");
                await Nap(0.1, cancel);
                CheckStop(cancel);
            }
            toldSelection = null;
            if (call.Input["last"]?.BoolValue == true) endWith = Say("סיימתי", "Done");
            return ToolResult.Text(call, "OK, replaced.");
        }
        finally { pastingOver = null; }
    }

    /// <summary>Set by a step after which there is nothing left to think about: the run
    /// ends with these words, without another round of the brain.</summary>
    private string? endWith;
    /// <summary>The user shows something now, or the guide opens: silence is the end.</summary>
    private bool handedOver;
    /// <summary>The last run ended with the step itself ("Done"): no answer to read.</summary>
    public bool EndedWithStep { get; private set; }

    private bool MayEnd(IReadOnlyList<ToolResult> results) =>
        !results.Any(r => r.IsError) && !stopRequested && !IsPaused && pendingNotes.Count == 0 && pendingInterjections.Count == 0
            && Delegate?.UserIsSpeaking() != true && Delegate?.UserIsAddingWords() != true;

    /// <summary>Where Kitte's own blocks are: they are not in the screenshot, so the
    /// brain is told, to see whether one hides something.</summary>
    internal string CardsText(ScreenshotGeometry geo)
    {
        List<string> shown = [];
        foreach (var c in Delegate?.ScreenCards() ?? [])
        {
            var a = geo.ToScreenshot(new CGPoint(c.Frame.MinX, c.Frame.MinY));
            var b = geo.ToScreenshot(new CGPoint(c.Frame.MaxX, c.Frame.MaxY));
            if (b.X <= 0 || b.Y <= 0) continue;
            var first = c.Text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            shown.Add($"- \"{c.Id}\" at {N(a.X)},{N(a.Y)},{N(b.X)},{N(b.Y)}{(c.IsDrawing ? $" (a drawing: correct it with {KitteTools.ChangeDrawing})" : "")}: {first.First(60)}");
        }
        var dock = "";
        if (Delegate?.DockFrame() is { } d)
        {
            var a = geo.ToScreenshot(new CGPoint(d.MinX, d.MinY));
            var b = geo.ToScreenshot(new CGPoint(d.MaxX, d.MaxY));
            if (geo.Display.Frame.Intersects(d) && b.X > 0 && b.Y > 0 && a.Y < geo.ImageHeight)
                dock = $"\n\nThe taskbar (Start and app icons) is at {N(Math.Max(0, a.X))},{N(Math.Max(0, a.Y))},{N(b.X)},{N(b.Y)}: a click there opens an app; what a window shows under it cannot be clicked there (scroll it up first).";
        }
        if (shown.Count == 0) return dock;
        return dock + "\n\nYour blocks on the screen (drawn over it, not in the screenshot; move one with move_card if it hides something):\n" + shown.Joined("\n");
    }

    internal async Task<ImagePayload> CaptureActive(CancellationToken cancel = default)
    {
        frontAtLook = Delegate?.RiskContext().FrontmostAppId;
        actedSinceLook = false;
        ownersAtLook = Delegate?.WindowOwners() ?? [];
        clickedOwner = null;
        inTheWay = null;
        FollowDisplays(await RefreshDisplays());
        var display = Displays[ActiveIndex];
        IReadOnlyList<Annotation> marks = [.. (Delegate?.UserMarks() ?? []).Where(m => m.Bounds is { IsNull: false } b && display.Frame.Intersects(b.InsetBy(-1, -1)))];
        // The system now and then refuses one capture (a passing error of the
        // graphics driver, the lock screen); try again before failing the user's request.
        ImagePayload img;
        var attempt = 0;
        while (true)
        {
            Exception failed;
            try
            {
                img = await Screen.Capture(display, Options.Limits, marks);
                break;
            }
            catch (Exception e) when (e is not OperationCanceledException) { failed = e; }
            attempt += 1;
            // The screen it worked on may be gone (unplugged, lid closed):
            // carry on with one that is left. While none is there (they
            // are being rearranged) wait a little longer.
            var change = await RefreshDisplays();
            FollowDisplays(change);
            display = Displays[ActiveIndex];
            if (attempt >= (change == DisplayChange.NoneConnected ? 8 : 3)) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
            await Nap(Math.Min(attempt, 3) * 0.4, cancel);
        }
        Geometry = new ScreenshotGeometry(display, img.Width, img.Height);
        Emit(new AgentEvent.Screenshot(display.Name, img.Width, img.Height));
        return img;
    }

    /// <summary>The command Kitte is writing in a terminal, from the last Enter on.
    /// <c>Approved</c>: the user approved exactly this text, to be run.</summary>
    internal sealed record TypedCommand(string Text, bool Approved, string? App, DateTime At);
    private TypedCommand? typedCommand;
    /// <summary>How often typing did not reach its field in this run.</summary>
    private int missedTyping;

    /// <summary>The whole command this step writes or runs, or null when it is not a
    /// plain command in a terminal. <c>Approved</c>: this is the Enter right after
    /// the user approved that very command.</summary>
    private TypedCommand? CommandLine(ComputerAction action, RiskContext context)
    {
        if (!SafetyPolicy.IsTerminal(context) || SafetyPolicy.Place(context) is not { } id) return null;
        var before = typedCommand is { } t && t.App == id ? t : null;
        switch (action)
        {
            case ComputerAction.Type { Value: var text } when !SafetyPolicy.HasNewline(text) && !text.Has("\t"):
                return new TypedCommand((before?.Text ?? "") + text, false, id, DateTime.UtcNow);
            case ComputerAction.Key { Combo: var combo, Repeat: <= 1 } when combo.Modifiers == Modifiers.None && combo.CanonicalName == "return" && before is not null:
                return before with { Approved = before.Approved && Since(before.At) < 60 };
            default: return null;
        }
    }

    /// <summary>Follows the command being written. Anything else done in between (a
    /// click, another key, the user's own hands) ends the approval.</summary>
    private void NoteCommand(ComputerAction action, TypedCommand? line, bool asked)
    {
        if (action is not ComputerAction.Type || line is null) { typedCommand = null; return; }
        // Only what fits on the card was really read.
        typedCommand = line with { Approved = asked && line.Text.CharCount() <= 300, At = DateTime.UtcNow };
    }

    /// <summary>Said to the brain with the next screenshot, once.</summary>
    private string? displayNote;

    internal static string DisplayLostText(string name) =>
        $"The display you were working on is gone (unplugged or turned off). You now see {name}; windows from the other display moved here. Find your window (open_app brings it forward) and carry on; coordinates from earlier screenshots no longer apply.";

    private string? TakeDisplayNote()
    {
        var note = displayNote;
        displayNote = null;
        return note;
    }

    internal enum DisplayChange { Same, Resized, Lost, NoneConnected }

    /// <summary>Reads the connected displays again. Keeps the active one if it is
    /// still there, else picks the one with the pointer, or the main one.</summary>
    internal async Task<DisplayChange> RefreshDisplays()
    {
        var old = ActiveIndex >= 0 && ActiveIndex < Displays.Count ? Displays[ActiveIndex] : null;
        var now = await Screen.Displays();
        // None for a moment: keep what we know until they are back.
        if (now.Count == 0) return DisplayChange.NoneConnected;
        Displays = now;
        var all = now.ToList();
        if (old is not null && all.FindIndex(d => d.Id == old.Id) is >= 0 and var i)
        {
            ActiveIndex = i;
            return now[i].Frame == old.Frame ? DisplayChange.Same : DisplayChange.Resized;
        }
        var cursor = Input.CursorLocation();
        var with = all.FindIndex(d => d.Frame.Contains(cursor));
        if (with < 0) with = all.FindIndex(d => d.IsMain);
        ActiveIndex = Math.Max(0, with);
        return old is null ? DisplayChange.Same : DisplayChange.Lost;
    }

    private void FollowDisplays(DisplayChange change)
    {
        if (change is not (DisplayChange.Lost or DisplayChange.Resized)) return;
        if (change == DisplayChange.Lost) displayNote = DisplayLostText(Displays[ActiveIndex].Name);
        Emit(new AgentEvent.DisplaySwitched(Displays[ActiveIndex]));
    }
}
