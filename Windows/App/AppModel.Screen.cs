namespace Kitte.App;

// The live view of the screen, and what Kitte shows on it.
public sealed partial class AppModel
{
    // MARK: Live screen and on-screen replies

    /// <summary>Starts the live view of the display the task works on.</summary>
    private async Task StartLive()
    {
        liveStopTask?.Cancel();
        if (!Settings.LiveScreen)
        {
            capturer.Live = null;
            await Live.Stop();
            return;
        }
        capturer.Live = Live;
        if (lookingAhead is { } ahead) await ahead;
        await Live.Start(WorkDisplay(), loopLimits ?? Settings.ImageLimits);
    }

    /// <summary>After sleep or a locked screen the view may send nothing any more, and its last
    /// picture would count as the current one: closed, and opened anew for a task.</summary>
    private void LookAgain() => _ = MainActor.Start(async () =>
    {
        await Live.Stop();
        if (IsRunning && !Blind && Settings.LiveScreen && !ScreenIsLocked) await Live.Start(WorkDisplay(), loopLimits ?? Settings.ImageLimits);
    });

    private Task? lookingAhead;

    /// <summary>The user is saying something to Kitte: open the live view now, so the
    /// task starts with a picture in hand. It stays in memory on this PC, and
    /// closes shortly if no task comes of it.</summary>
    private void LookAhead()
    {
        if (IsRunning || Blind || IsDryRun || !Settings.LiveScreen || MissingPermissions.Count > 0 || ScreenIsLocked) return;
        ScheduleLiveStop(after: 10);
        if (lookingAhead is not null) return;
        var limits = Settings.ImageLimits;
        if (Settings.SmartModel) limits = limits with { MaxLongEdge = Math.Min(limits.MaxLongEdge, RequestTier.Standard.Choice(Settings.Provider).ImageEdge) };
        axReader.LastChange = () => Live.IsRunning ? Live.Box.LastChange(area: EarlyLook.SmallChange) : null;
        var display = WorkDisplay();
        lookingAhead = MainActor.Start(async () =>
        {
            try { await Live.Start(display, limits); }
            finally { lookingAhead = null; }
            if (Blind) await Live.Stop();
        });
    }

    /// <summary>The display the agent works on (or the one with the user's pointer).</summary>
    private DisplayInfo WorkDisplay()
    {
        var displays = ScreenCapturer.CurrentDisplays();
        // (The one of the last task may have been taken out since.)
        if (loop is { } working && working.ActiveIndex >= 0 && working.ActiveIndex < working.Displays.Count
            && working.Displays[working.ActiveIndex] is var its && (displays.Count == 0 || displays.Any(d => d.Frame == its.Frame))) return its;
        var cursor = InputController.UserCursor();
        return displays.FirstOrDefault(d => d.Frame.Contains(cursor)) ?? displays.FirstOrDefault(d => d.IsMain) ?? displays.FirstOrDefault()
            // (Windows may report none for a moment: a locked PC, a display just taken out.)
            ?? new DisplayInfo(0, "", new CGRect(0, 0, 1920, 1080), isMain: true);
    }

    /// <summary>Pixels in one unit of 1/96 inch where the point is. The Mac's distances
    /// are in such units; here global points are pixels.</summary>
    private static double UiScaleAt(CGPoint point) =>
        ScreenCapturer.CurrentDisplays().FirstOrDefault(d => d.Frame.Contains(point))?.UiScale ?? 1;

    /// <summary>Keeps the stream for a short while (a follow-up is likely), then stops it.</summary>
    private void ScheduleLiveStop(double after = 30)
    {
        liveStopTask?.Cancel();
        liveStopTask = Job.Start(async cancel =>
        {
            if (!await MainActor.Sleep(after, cancel) || cancel.IsCancellationRequested || IsRunning) return;
            axReader.DropPrepared();
            await Live.Stop();
        });
    }

    /// <summary>The reply, as a card on the screen by the result (or at the top of
    /// the work display). A click elsewhere or Esc closes it unless the user
    /// pinned or moved it.</summary>
    private void ShowOnScreen(string text, CGRect? anchor, bool isError = false, double? seconds = null)
    {
        CardPlacement placement = anchor is { } a ? new CardPlacement.Near(a)
            : answerPlace is { } kept && kept.Until > DateTime.UtcNow ? kept.Placement
            : new CardPlacement.Place(ScreenCard.Place.Top);
        ShowCard(new ScreenCard("answer", text, placement, WorkDisplay().Frame,
            fontSize: anchor is null ? 21 : 19,
            maxWidth: anchor is null ? 480 : 420,
            seconds: seconds ?? ScreenCard.ReadingTime(text),
            isError: isError));
    }

    /// <summary>What the assistant is doing, in a small bubble by the capsule (the
    /// agent's own bubble "status": it moves away when the agent works there).</summary>
    private void ShowStatus(string text) => StatusLine = ShortStatus(text);

    /// <summary>The capsule is folded into a circle holding the kite (arriving or leaving).</summary>
    public bool PillAsKitte { get => pillAsKitte; set => Put(ref pillAsKitte, value); }
    private bool pillAsKitte;

    /// <summary>Plays minimise / restore.</summary>
    public Action<bool>? MinimizeAnimation { get; set; }

    public void DismissCallout()
    {
        Cards.CloseLoose();
        OverlayModel.DismissCallout();
    }

    // MARK: Drawing

    public void SetDrawing(bool on)
    {
        Overlay?.SetDrawing(on);
        if (!on && OverlayModel.UserMarks.Count > 0)
            Append(new(TranscriptEntryKind.Notice, Say($"סימנת {OverlayModel.UserMarks.Count} סימונים – הם יופיעו בצילומי המסך שהעוזר מקבל.", $"You made {OverlayModel.UserMarks.Count} marks. Kitte will see them on the screen.")));
    }

    public void ClearMarks()
    {
        OverlayModel.UserMarks = [];
        OverlayModel.AssistantMarks = [];
    }

    // MARK: Cards

    public void ShowCard(ScreenCard card)
    {
        // Kitte's own answer blocks stay short; a card the brain laid out itself
        // (a table, a list with its total) is shown as it chose, within reason.
        if (card.Id is "answer" or "brief") card = card with { Text = ScreenCard.Condense(card.Text, maxLines: 8, maxChars: 480) };
        else if (card.Id != "status") card = card with { Text = ScreenCard.Condense(card.Text, maxLines: 18, maxChars: 1400) };
        Cards.Style = Settings.AnswerStyle;
        Cards.DefaultBackground = Settings.CardBackground;
        Cards.DefaultText = Settings.CardText;
        Cards.IsBusy = () => IsRunning;
        Cards.OnClose = id => { if (ringCards.Remove(id)) OverlayModel.DismissCallout(); };
        if (card.Ring && card.Placement is CardPlacement.Near(var rect))
        {
            ringCards.Add(card.Id);
            OverlayModel.AnswerStyle = Settings.AnswerStyle;
            OverlayModel.ShowCallout("", at: rect, display: card.Display, seconds: card.Seconds > 0 ? card.Seconds : 3600);
        }
        VoiceLog.Write($"card {card.Id} size {card.FontSize.Plain()} bg {card.BackgroundHex ?? "-"} seconds {card.Seconds.Plain()} {card.Placement}: {VoiceLog.Said(card.Text)}");
        Cards.Show(card);
    }

    public Outcome<string, DrawingFile.SaveError> SaveDrawing(string? id, string? name, string? folder)
    {
        if (IsDryRun) return Outcome<string, DrawingFile.SaveError>.Failure(new("Nothing is saved in a simulation."));
        var result = Cards.Save(id: id, name: name, folder: folder);
        VoiceLog.Write($"save drawing: {(result.Ok ? "saved" : "failed")}");
        return result.Value is { } path
            ? Outcome<string, DrawingFile.SaveError>.Success(DrawingFile.Shown(path, home: Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))) : result;
    }

    public ScreenCard? DrawnCard(string? id) => Cards.Drawn(id);
    public ImagePayload? LookAt(ScreenCard drawing) => DrawingPicture.Look(drawing);

    public void ClearCards(string? id) => Cards.Close(id);

    public IReadOnlyList<ScreenCardInfo> ScreenCards() => Cards.Infos;

    /// <summary>Where the user wanted Kitte's blocks, for the next ones too: a question
    /// closes when it is answered, so "move it" often comes to a closed block.</summary>
    private (CardPlacement Placement, DateTime Until)? answerPlace;

    public bool MoveCard(string id, CardPlacement to)
    {
        var moved = Cards.Move(id, to);
        if (id == "answer") answerPlace = (to, DateTime.UtcNow.AddMinutes(15));
        VoiceLog.Write($"move card {id}: {(moved ? "moved" : id == "answer" ? "closed; the next ones go there" : "not found")}");
        return moved || id == "answer";
    }

    // MARK: Kitte's cursor

    private static bool IsKeyboard(ComputerAction action) => action is ComputerAction.Type or ComputerAction.Key or ComputerAction.HoldKey;

    /// <summary>Where Kitte's cursor lives between tasks: the kite in the capsule.</summary>
    public CGPoint CursorHome => Bubble?.HomeQuartzPoint() ?? InputController.UserCursor();

    /// <summary>Kitte's cursor flies to <paramref name="to"/> before a step that has no
    /// click (open, close, address), so the user always sees it at work.</summary>
    public async Task GlideCursor(CGPoint? to, string label)
    {
        if (!Settings.ShowAgentCursor || IsDryRun) return;
        OverlayModel.MoveCursor(to ?? ScreenMiddle(), from: CursorHome, label: label);
        await MainActor.Sleep(0.33);
    }

    private static CGPoint ScreenMiddle()
    {
        var displays = ScreenCapturer.CurrentDisplays();
        return (displays.FirstOrDefault(d => d.IsMain) ?? displays.FirstOrDefault()) is { } d ? new CGPoint(d.Frame.MidX, d.Frame.MidY) : default;
    }

    private Job? writingTask;

    /// <summary>While text is typed, the cursor becomes a dot that follows the caret
    /// (where the caret can be read), as if Kitte were writing.</summary>
    private void FollowWriting(int chars)
    {
        writingTask?.Cancel();
        var total = chars * (chars <= 200 ? InputController.CharDelay(count: chars, quick: Following) : 0.0006) + 0.35;
        writingTask = Job.Start(async cancel =>
        {
            var end = DateTime.UtcNow.AddSeconds(total);
            while (DateTime.UtcNow < end && !cancel.IsCancellationRequested)
            {
                await MainActor.Sleep(0.06, cancel);
                if (WindowLookup.CaretPoint() is not { } p || cancel.IsCancellationRequested) continue;
                OverlayModel.Writing = true;
                OverlayModel.AgentCursor = p;
            }
            OverlayModel.Writing = false;
        });
    }
}
