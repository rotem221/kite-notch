namespace Kitte.Core;

public sealed partial class AgentLoop
{
    private static readonly string[] Silences = ["", "-", "—", "–", "…"];

    /// <summary><paramref name="said"/>: the user's own words, when Kitte's notes come with them.</summary>
    public async Task<AgentOutcome> Run(string userMessage, string? said = null, CancellationToken cancel = default)
    {
        if (IsRunning) { Interject(userMessage); return new AgentOutcome.Failed("already running"); }
        IsRunning = true;
        try
        {
            var outcome = await Work(userMessage, said ?? userMessage, cancel);
            // The hands let go before it is said to be over.
            if (inHand is { } last) await last.Worker;
            inHand = null;
            Follow(false);
            return outcome;
        }
        finally
        {
            IsRunning = false;
            Input.ReleaseAll();
            Emit(new AgentEvent.Phase(AgentPhase.Idle));
        }
    }

    private async Task<AgentOutcome> Work(string userMessage, string said, CancellationToken cancel)
    {
        userWords.Clear();
        userWords.Add(userMessage);
        toldSelection = null; selectionMayBeNew = false; endWith = null; handedOver = false; EndedWithStep = false;
        var extra = Attachments;
        Attachments = [];
        putOff = null; wordsGiven = 0; newestSaid = "";
        spokenStart = SpeechIntent.IsEarlyTask(userMessage); spokenEnd = BeganAfterItsEnd; BeganAfterItsEnd = false; didSomething = false; askedAgain = false;
        workTurns = 0; reviewedBeforeEnd = false; heldFinal = null;
        lastInput = ""; sameInputCount = 0;
        Following = false; pendingRules = false; rulesJustGiven = false; talk = new TalkFeed();
        if (TalkWords is { } enough) talk.Enough = enough;
        inHand = null; unseen = false; blind = 0; proven = false; talkLeft = null; talkTrouble = null;
        stopRequested = false;
        IsPaused = PauseOnStart;
        PauseOnStart = false;
        yieldedToUser = false;
        ShownCards = false;
        modelApproval = null;
        waitingApproval = null;
        admitted.Clear();
        questionShown = false;
        typedCommand = null;
        missedTyping = 0;
        BeginFollowing(said);
        try
        {
            // Screens come and go between requests: the list is read anew.
            await RefreshDisplays();
            if (Displays.Count == 0) return new AgentOutcome.Failed(Say("לא נמצא מסך לצילום", "No display to capture"));
            // The picture and the list of controls are read side by side.
            var controls = MainActor.Start(ReadControls);
            var selected = MainActor.Start(ReadSelection);
            ImagePayload shot;
            try { shot = await CaptureActive(cancel); }
            catch { await Task.WhenAll(controls, selected); throw; }
            displayNote = null; // the task message describes the display as it is now
            var snap = await controls;
            string? list = ElementsText(snap), marked = SelectionText(await selected);
            var next = new TurnInput(
                toolResults: outstanding,
                userText: [SystemPrompt.TaskMessage(userMessage, Geometry!), .. Those(list, marked, Policy.Mode == ConfirmationMode.Open ? SystemPrompt.OpenMode : null)],
                images: [.. extra, shot]);
            var steps = 0;
            while (steps < Options.MaxSteps)
            {
                // (A talk goes on as long as it goes on.)
                if (!Following) steps += 1;
                CheckStop(cancel);
                Emit(new AgentEvent.Phase(AgentPhase.Thinking));
                await MoreToGoOn(cancel);
                CheckStop(cancel);
                next = next with { UserText = next.UserText.Adding(DrainInterjections()) };
                if (talkLeft is { } words) { talkLeft = null; next = Telling(next, FollowTalk.Left(words)); }
                if (pendingRules && Following) { pendingRules = false; rulesJustGiven = true; next = Telling(next, "[Kitte]: " + FollowTalk.How); }
                if (await NewSelection() is { } newlyMarked) next = Telling(next, newlyMarked);
                outstanding = [.. next.ToolResults];
                if (nextBrain is { } b) { nextBrain = null; Session.Use(b.Model, b.Effort); }
                var (turn, done) = await Think(next, userMessage, cancel);
                outstanding = done is null ? [] : [.. done];
                if (turn.Usage is { } u)
                {
                    TotalUsage = new Usage(TotalUsage.InputTokens + u.InputTokens, TotalUsage.OutputTokens + u.OutputTokens, TotalUsage.CacheReadTokens + u.CacheReadTokens);
                    Emit(new AgentEvent.Usage(TotalUsage));
                }
                foreach (var t in turn.Thinking) Emit(new AgentEvent.Thinking(t));
                // "Wait" holds everything, the answer too, until "go on" or stop.
                if (IsPaused)
                {
                    await WaitWhilePaused();
                    CheckStop(cancel);
                }
                // A status line in English to a user who speaks Hebrew goes
                // to the history as thinking, not onto the screen.
                // A reply with no action may be the final one: shown once it is
                // known to be (not before the look-back, which could show it twice).
                List<string> finalText = [];
                void FlushFinal()
                {
                    foreach (var t in finalText) Emit(new AgentEvent.AssistantText(t));
                    finalText = [];
                }
                foreach (var t in turn.Text)
                {
                    if (turn.ToolCalls.IsEmpty) { finalText.Add(t); continue; }
                    if (done is null) ShowStep(t, userMessage);
                }
                CheckStop(cancel);

                if (turn.StopReason is StopReason.Refusal(var category))
                    return new AgentOutcome.Failed(new ProviderError.Refused(category).Message);
                if (Following)
                {
                    finalText.RemoveAll(t => Silences.Contains(t.Trim()));
                    FlushFinal();
                    // (A brain that does not say its steps as it writes them.)
                    if (done is null && !turn.ToolCalls.IsEmpty)
                    {
                        next = new TurnInput(toolResults: await Execute(turn.ToolCalls, cancel));
                        outstanding = [.. next.ToolResults];
                        continue;
                    }
                    workTurns += turn.ToolCalls.IsEmpty ? 0 : 1;
                    next = await NextOfTalk(new TurnInput(toolResults: done ?? []), cancel);
                    continue;
                }
                if (turn.ToolCalls.IsEmpty)
                {
                    if (turn.StopReason is StopReason.PauseTurn)
                    {
                        FlushFinal();
                        next = new TurnInput();
                        continue;
                    }
                    // The user is still talking (the task started on the first
                    // words): wait for the rest instead of ending here.
                    var waited = 0.0;
                    while (Delegate?.UserIsSpeaking() == true && waited < 6 && !stopRequested)
                    {
                        await Nap(0.2, cancel);
                        waited += 0.2;
                    }
                    if (waited > 0) await Nap(0.3, cancel);
                    CheckStop(cancel);
                    var corrections = DrainInterjections();
                    if (corrections.Count > 0)
                    {
                        FlushFinal();
                        var fresh = await CaptureActive(cancel);
                        var note = TakeDisplayNote();
                        var elementsNow = await ElementsText();
                        next = new TurnInput(userText: [.. corrections, .. Those(note, elementsNow, await NewSelection())], images: [fresh]);
                        continue;
                    }
                    // "@x1,y1,x2,y2" first: where on the screen the answer is
                    // (a zoom without the extra turn).
                    // "אני מסתכל על סרגל הלשוניות." and no action: the model
                    // stopped mid-way. Tell it once to go on.
                    if (progressNudges < 2 && IsProgressNote(turn.Text.Joined(" ")))
                    {
                        progressNudges += 1;
                        FlushFinal();
                        next = new TurnInput(userText: ["[Kitte]: You wrote what you are doing but sent no action, so nothing happened and the task is not done. Carry on now with the actions (in this same reply), or, if it really is finished, give the final reply."]);
                        continue;
                    }
                    // Before ending a real piece of work (several steps, or words
                    // the user added while it worked), the brain looks back once
                    // over everything asked: its own judgment, not a rule.
                    var endText = turn.Text.Joined(" ").Trim();
                    // "-" in the middle of the work ("not for me": words said to
                    // someone else, or the user went to another app) does not
                    // end the work that came before it.
                    var silent = Silences.Contains(endText);
                    var asked = userWords.Select(w => "- " + w.First(1500)).Joined("\n");
                    // Nothing done and nothing said to somebody who called Kitte
                    // by its name, or who says it again after a silence: asked
                    // once more. (Other words may well have been for someone else.)
                    if (silent && workTurns == 0 && !handedOver)
                    {
                        var again = silence is { } before && Since(before.At) < 60 && SpeechIntent.IsAgain(said, before.Words);
                        silence = (DateTime.UtcNow, said);
                        if (!Called && !again || askedAgain) { FlushFinal(); return new AgentOutcome.Completed(""); }
                        askedAgain = true;
                        next = new TurnInput(userText: [$"[Kitte]: You did nothing and said nothing. The user's words:\n{asked}\n{(Called ? "This was meant for you: they called you for it, or wrote it to you." : "They said it before too, and you were silent then as well.")} Do what they ask now, or answer in one short sentence (also when you are not sure what they meant: then ask). Only if it was plainly said to someone else, or dictated for another app, reply \"-\" again."]);
                        continue;
                    }
                    if (silent && !handedOver && !reviewedBeforeEnd && workTurns > 0)
                    {
                        reviewedBeforeEnd = true;
                        next = new TurnInput(userText: [$"[Kitte]: You replied that there is nothing for you, in the middle of a task. The user's words in this run:\n{asked}\nWords that were not for you, or the user working in another app meanwhile, do not end the task: leave them and carry on with what is left (open the app you worked in again if it is not in front). If everything asked of you is done, or none of it was for you, reply only \"-\"."]);
                        continue;
                    }
                    if (!reviewedBeforeEnd && !silent && (workTurns >= 4 || userWords.Count > 1 && workTurns > 0))
                    {
                        reviewedBeforeEnd = true;
                        heldFinal = turn.Text;
                        next = new TurnInput(userText: [$"[Kitte]: Before you end, look back at everything the user asked in this run:\n{asked}\nGo over it part by part: is each one done, on the screen, for every item, including what they added while you worked? If anything is left, carry on with it now (actions in this reply); a way that did not work (a search, a menu) is a reason to try another way, not to end. If it is all done, reply only \"=\" (your final reply above stands)."]);
                        continue;
                    }
                    // "=" (or nothing) after the look-back: the held reply stands.
                    var texts = turn.Text;
                    if (heldFinal is { } held)
                    {
                        var t = texts.Joined().Trim();
                        if (t == "=" || Silences.Contains(t)) texts = held;
                        heldFinal = null;
                    }
                    finalText = [.. texts];
                    FlushFinal();
                    var (region, raw) = SplitAnchor(SafetyPolicy.WithoutKeys(texts.Joined("\n")));
                    // "-": nothing for Kitte (talk to someone else in the room).
                    var reply = raw.Trim() is "-" or "—" or "–" or "…" ? "" : raw;
                    if (region is { } r && Geometry is { } geo) Emit(new AgentEvent.FocusRegion(geo.GlobalRect(r)));
                    return new AgentOutcome.Completed(reply);
                }
                Emit(new AgentEvent.Phase(AgentPhase.Acting));
                workTurns += 1;
                var results = done ?? await Execute(turn.ToolCalls, cancel);
                if (endWith is { } last)
                {
                    endWith = null;
                    if (MayEnd(results))
                    {
                        outstanding = [.. results];
                        EndedWithStep = true;
                        if (last.Length > 0) Emit(new AgentEvent.AssistantText(last));
                        return new AgentOutcome.Completed(last);
                    }
                }
                next = new TurnInput(toolResults: results);
                // (Cancelled counts too: what did not run is answered next time.)
                if (stopRequested || cancel.IsCancellationRequested)
                {
                    outstanding = [.. results];
                    return AgentOutcome.Stopped.It;
                }
            }
            return AgentOutcome.StepLimit.It;
        }
        catch (StopRequested) { return AgentOutcome.Stopped.It; }
        // (A request that ran out of time is no stop, though .NET calls it cancelled.)
        catch (OperationCanceledException e) when (e.InnerException is not TimeoutException) { return AgentOutcome.Stopped.It; }
        catch (Exception e) { return stopRequested ? AgentOutcome.Stopped.It : new AgentOutcome.Failed(e.Message); }
    }

    private static IEnumerable<string> Those(params string?[] texts) => texts.OfType<string>();
    private static TurnInput Telling(TurnInput input, string words) => input with { UserText = input.UserText.Adding(words) };
    private static TurnInput TellingFirst(TurnInput input, string words) => input with { UserText = [words, .. input.UserText] };
    private static string Words(ToolResult result) => result.Content.OfType<ResultContent.Text>().Select(t => t.Value).Joined(" ");

    /// <summary>Waits for the next words of the talk. When none come and the hands are
    /// done, the brain looks once at how it came out.</summary>
    private async Task<TurnInput> NextOfTalk(TurnInput input, CancellationToken cancel)
    {
        var next = input;
        // It just began: what was asked, and said until now, comes first.
        if (rulesJustGiven) { rulesJustGiven = false; return next; }
        DateTime still = DateTime.UtcNow, nextGlance = DateTime.MinValue;
        var working = inHand;
        while (true)
        {
            CheckStop(cancel);
            var finished = working?.Batch.IsDone != false;
            if (!finished) still = DateTime.UtcNow;
            // Every few blocks the brain has to see what it drew.
            var mayGo = finished || blind < (proven ? BlindBlocks : 1);
            if (finished && Since(talkAt) > FollowTalk.LongSilence)
            {
                Follow(false);
                next = Telling(next, FollowTalk.Silent);
                break;
            }
            // Something written to it, or said to it alone: the steps in hand
            // were from before that. They end here, and then it hears it.
            if (!finished && pendingInterjections.Count > 0)
            {
                if (working is not null) working.Batch.Halt ??= CorrectionText;
                await Nap(0.04, cancel);
                continue;
            }
            // It is time to look, and the hands are still at it: the words do not
            // wait for them. A picture of the work as it stands goes along.
            // (The picture first: when there is none the words stay for later.)
            if (!mayGo && Pace.Quick && DateTime.UtcNow >= nextGlance && talk.Ready() is not null)
            {
                if (await Glance() is not { } shot || talk.Take() is not { } meanwhile) { nextGlance = DateTime.UtcNow.AddSeconds(0.4); continue; }
                next = Telling(Telling(next, FollowTalk.Glance), FollowTalk.Heard(meanwhile, Elsewhere));
                next = next with { Images = next.Images.Adding(shot) };
                blind = BlindBlocks - 1; // (the block in hand is not all in it)
                proven = true;
                break;
            }
            if (mayGo)
            {
                if (pendingNotes.Count > 0 || pendingInterjections.Count > 0) break;
                if (talk.Take(idle: finished) is { } words) { next = Telling(next, FollowTalk.Heard(words, Elsewhere)); break; }
            }
            // The brain asked to look, or something went differently.
            if (finished && (next.ToolResults.Any(r => r.IsError) || working?.Batch.Halt is not null || HasPicture(next.ToolResults))) break;
            // (Not while they are talking: the look comes with the next words, and
            // they do not wait for an answer about it.)
            if (finished && unseen && Since(still) > 0.7 && Since(talkAt) > 1)
            {
                next = Telling(next, FollowTalk.Quiet);
                break;
            }
            await Nap(0.04, cancel);
        }
        if (talkTrouble is { } t) { talkTrouble = null; next = TellingFirst(next, "[Kitte]: Of the steps before, not done: " + t); }
        if (working?.Batch.IsDone != false)
        {
            if (working is not null)
            {
                var late = working.Batch.Results.Skip(working.Told).ToList();
                var wrong = late.Where(r => r.IsError).Take(2).Select(Words).ToList();
                if (late.Count > 0)
                    next = TellingFirst(next, "[Kitte]: The steps that were in hand: " + (wrong.Count == 0 ? "done." : $"{(late.Count - late.Count(r => r.IsError)).Plain()} done, then: " + wrong.Joined(" / ")));
            }
            inHand = null;
            if (unseen)
            {
                var shot = await CaptureActive(cancel);
                next = next with { Images = next.Images.Adding(shot) };
                if (await ElementsText() is { } list) next = Telling(next, list);
                unseen = false;
                blind = 0;
                proven = true;
            }
        }
        return next;
    }

    /// <summary>The screen in the middle of the hands' work. It does not count as a look
    /// for the steps in hand: those are still checked against the one before.</summary>
    private async Task<ImagePayload?> Glance()
    {
        if (Geometry is not { } geo || ActiveIndex < 0 || ActiveIndex >= Displays.Count || Displays[ActiveIndex].Frame != geo.Display.Frame) return null;
        ImagePayload shot;
        try { shot = await Screen.Capture(Displays[ActiveIndex], Options.Limits, []); }
        catch (Exception) { return null; }
        return shot.Width == geo.ImageWidth && shot.Height == geo.ImageHeight ? shot : null;
    }

    /// <summary>The app the user went to, away from the one the work is in.</summary>
    private string? Elsewhere
    {
        get
        {
            if (workApp is not { } work || Delegate?.RiskContext() is not { FrontmostAppId: { } id } now || id == work.Id || SystemUI.Contains(id)) return null;
            return now.FrontmostAppName ?? id;
        }
    }

    /// <summary>How many blocks may be written without a look at the screen.</summary>
    internal const int BlindBlocks = 2;

    private List<string> DrainInterjections()
    {
        if (pendingNotes.Count > 0) wordsGiven = SpeechIntent.Words(newestSaid).Count;
        // Only the newest note matters: each one repeats everything said so far.
        List<string> all = [.. pendingNotes.TakeLast(1), .. pendingInterjections.Select(i => $"[The user, while you were working]: {i}")];
        pendingInterjections.Clear();
        pendingNotes.Clear();
        return all;
    }
}
