namespace Kitte.Core;

public sealed partial class AgentLoop
{
    // MARK: Custom tools

    /// <summary>A rectangle from two opposite corners, in any order.</summary>
    private static CGRect Between(double x0, double y0, double x1, double y1) => new(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0));

    private static List<double> Numbers(JSONValue? v) => [.. (v?.ArrayValue ?? []).Select(x => x.DoubleValue).OfType<double>()];

    internal async Task<ToolResult> RunCustomTool(ToolCall call, CancellationToken cancel = default)
    {
        ToolResult Answer(string text, bool isError = false) => ToolResult.Text(call, text, isError);
        ToolResult NotAvailable() => Answer("Not available.", isError: true);
        ToolResult NoLookYet() => Answer("Take a screenshot first.", isError: true);
        string? Text(string key) => call.Input[key]?.StringValue;
        async Task<ToolResult> AndLook(string text) => new(call.Id, null, [new ResultContent.Text(text), .. await ScreenContent(cancel)]);

        switch (call.Name)
        {
            case KitteTools.Notes:
                return Answer("Kept.");

            case KitteTools.UpdatePlan:
            {
                var steps = (call.Input["steps"]?.ArrayValue ?? []).Select((s, i) => new PlanStep(
                    i, s["title"]?.StringValue ?? "", RawValues.From<PlanStepStatus>(s["status"]?.StringValue ?? "pending") ?? PlanStepStatus.Pending)).ToValueList();
                Emit(new AgentEvent.Plan(steps));
                return Answer("Plan shown to the user.");
            }

            case KitteTools.Annotate:
            {
                if (Geometry is not { } geo) return NoLookYet();
                var frames = LastElementFrames;
                List<Annotation> shapes = [.. Annotations(call.Input, geo).Select(a =>
                {
                    // A circle or box around a control lands exactly on it.
                    if (a.Kind is not (AnnotationKind.Circle or AnnotationKind.Rect or AnnotationKind.Highlight) || a.Points.Count != 2 || a.FillHex is not null) return a;
                    var s = FreeSpot.Snap(Between(a.Points[0].X, a.Points[0].Y, a.Points[1].X, a.Points[1].Y), frames);
                    return a with { Points = [new CGPoint(s.MinX, s.MinY), new CGPoint(s.MaxX, s.MaxY)] };
                })];
                Delegate?.ShowAnnotations(shapes, call.Input["clear_previous"]?.BoolValue ?? true, call.Input["seconds"]?.DoubleValue ?? 12);
                return Answer($"Shown {shapes.Count.Plain()} annotation(s) to the user.");
            }

            case KitteTools.RequestConfirmation:
            {
                var summary = Text("action_summary") ?? Say("פעולה", "Action");
                var risk = Text("risk") == "high" ? RiskLevel.Dangerous : RiskLevel.Sensitive;
                if (Policy.Mode == ConfirmationMode.Open) return Answer("approved. " + SystemPrompt.OpenMode);
                Emit(new AgentEvent.Phase(AgentPhase.AwaitingConfirmation));
                var decision = Delegate is { } asking
                    ? await asking.Confirm(new ConfirmationRequest(title: summary, detail: Text("reason") ?? "", reasons: [], risk: risk, source: ConfirmationRequestSource.Model))
                    : new ConfirmationDecision.Deny(null);
                CheckStop(cancel);
                Emit(new AgentEvent.Phase(AgentPhase.Acting));
                if (decision is ConfirmationDecision.Deny(var reason))
                {
                    // What the reply already holds after this question was written
                    // before the answer: none of it runs.
                    modelApproval = null;
                    throw new ActionRefused("denied" + Because(reason));
                }
                modelApproval = new ModelApproval(summary);
                return Answer("approved");
            }

            case KitteTools.FollowTalk:
            {
                var on = call.Input["on"]?.BoolValue ?? true;
                if (on && Following) return Answer("Yes: you hear them.");
                Follow(on);
                rulesJustGiven = on;
                return Answer(on ? FollowTalk.How : "You no longer hear what is said to others.");
            }

            case KitteTools.AskUser when Following:
                return Answer("Not asked: they are talking to other people and must not be interrupted. Choose what makes most sense and go on.");

            case KitteTools.AskUser:
            {
                Emit(new AgentEvent.Phase(AgentPhase.AwaitingAnswer));
                var answer = Delegate is { } asking ? await asking.Ask(Text("question") ?? "") : null;
                CheckStop(cancel);
                Emit(new AgentEvent.Phase(AgentPhase.Acting));
                return Answer(answer is null ? "The user did not answer." : $"The user answered: {SafetyPolicy.WithoutKeys(answer)}");
            }

            case KitteTools.ShowCard:
            {
                if (Geometry is not { } geo) return NoLookYet();
                cardCount += 1;
                try
                {
                    var card = ScreenCard.Parse(call.Input, geo, defaultID: $"card-{cardCount.Plain()}", cursor: Input.CursorLocation());
                    // (A key seen on the screen is not shown again.)
                    card.Text = SafetyPolicy.WithoutKeys(card.Text);
                    Delegate?.ShowCard(card);
                    ShownCards = true;
                    return Answer($"Card \"{card.Id}\" is on the screen." + FontBook.News(card.Fonts, card.Text));
                }
                catch (Exception e) { return Answer(e.Message, isError: true); }
            }

            case KitteTools.Draw:
            {
                if (Geometry is not { } geo) return NoLookYet();
                try
                {
                    var card = ScreenCard.Drawing(call.Input, geo, NewDrawingID());
                    // The same drawing written once more: what is the same in it stays.
                    if (Standing(Text("id")) is { Picture: { } was } old && card.Picture?.Differs(was) is { } pen)
                    {
                        card.Pen = pen;
                        if (new[] { "place", "at", "near", "region", "width" }.All(k => call.Input[k] is null))
                        {
                            (card.Placement, card.PictureSize, card.MaxWidth) = (old.Placement, old.PictureSize, old.MaxWidth);
                            if (call.Input["paper"] is null) card.BackgroundHex = old.BackgroundHex;
                        }
                    }
                    drawingCount += 1;
                    nextDrawing = null;
                    ownDrawings[card.Id] = Session.Renewals;
                    Delegate?.ShowCard(card);
                    ShownCards = true;
                    return Answer($"The user watched you draw it: drawing \"{card.Id}\", {(card.Picture?.Elements.Count ?? 0).Plain()} shapes." + FontBook.News(card.Picture));
                }
                catch (Exception e) { return Answer(e.Message, isError: true); }
            }

            case KitteTools.ChangeDrawing:
            {
                if (Delegate?.DrawnCard(Text("id")) is not { Picture: { } picture } card)
                    return Answer("There is no such drawing of yours. What you drew in an app is corrected there, with the mouse and the keyboard.", isError: true);
                var change = new DrawingChange(call.Input);
                // (Another brain drew it: this one knows only where its parts are now.)
                if (!ownDrawings.TryGetValue(card.Id, out var wrote) || wrote != Session.Renewals) picture = picture.Settled();
                ToolResult AsItIs(ScreenCard shown, Drawing now, string text)
                {
                    var r = Answer($"{text} Its sheet is {Core.Drawing.Corners(now.Box)}. Its parts, lowest first: {now.PartsText()}");
                    return Delegate?.LookAt(shown) is { } image ? r with { Content = r.Content.Adding(new ResultContent.Image(image) { OfDrawing = true }) } : r;
                }
                if (change.IsEmpty) return AsItIs(card, picture, $"Drawing \"{card.Id}\" as it is now.");
                try
                {
                    var @new = picture.Changed(change);
                    card = card.Changed(@new);
                    ownDrawings[card.Id] = Session.Renewals;
                    Delegate?.ShowCard(card);
                    ShownCards = true;
                    return AsItIs(card, @new.Drawing, $"Changed in place: {@new.Pen.Count.Plain()} shapes drawn, the rest stayed as it was. This is how it looks now." + FontBook.News(@new.Drawing));
                }
                catch (Drawing.ChangeError e) { return Answer(e.Message, isError: true); }
            }

            case KitteTools.SaveDrawing:
            {
                Started(call, Say("שמירת הציור", "Save the drawing"), "square.and.arrow.down");
                if (Delegate?.SaveDrawing(Text("id"), Text("name"), Text("folder")) is not { } saved) return NotAvailable();
                return saved.Ok ? Answer($"Saved: {saved.Value}. Tell the user in a few words where it is.") : Answer(saved.Error!.Message, isError: true);
            }

            case KitteTools.SetBubbleStyle:
            {
                string? bg = ScreenCard.Color(Text("background")), fg = ScreenCard.Color(Text("text_color"));
                Delegate?.SetBubbleStyle(bg, fg == "none" ? null : fg);
                return Answer(bg is null && fg is null ? "Bubbles use the user's style again." : "Bubble colours set.");
            }

            case KitteTools.MoveCard:
            {
                if (Geometry is not { } geo) return NoLookYet();
                if (Text("id") is not { } id) return Answer("Give the id of the block to move.", isError: true);
                CardPlacement? placement = null;
                if (call.Input["away_from"]?.ArrayValue is { Count: 4 } r && r[0].DoubleValue is { } x0 && r[1].DoubleValue is { } y0
                    && r[2].DoubleValue is { } x1 && r[3].DoubleValue is { } y1)
                {
                    var a = geo.ToGlobal(new CGPoint(Math.Min(x0, x1), Math.Min(y0, y1)));
                    var b = geo.ToGlobal(new CGPoint(Math.Max(x0, x1), Math.Max(y0, y1)));
                    placement = new CardPlacement.Near(new CGRect(a.X, a.Y, b.X - a.X, b.Y - a.Y));
                }
                else if (call.Input["at"]?.ArrayValue is { Count: 2 } at && at[0].DoubleValue is { } x && at[1].DoubleValue is { } y)
                    placement = new CardPlacement.At(geo.ToGlobal(new CGPoint(x, y)));
                else if (CardNames.PlaceFrom(Text("place")?.Lower()) is { } where)
                    placement = new CardPlacement.Place(where);
                if (placement is null) return Answer("Say where: place, at [x, y] (its top-left corner), or away_from [x1, y1, x2, y2].", isError: true);
                List<string> ids = [.. (Delegate?.ScreenCards() ?? []).Select(c => c.Id)];
                var open = ids.Contains(id);
                if (Delegate?.MoveCard(id, placement) != true)
                    return Answer($"No block \"{id}\" on the screen. Blocks now: {(ids.Count == 0 ? "none" : ids.Joined(", "))}.", isError: true);
                if (!open) return Answer($"Block \"{id}\" had already closed. Your next answers and questions will appear at that place.");
                ShownCards = true; // the block it moved stays as it is: the final words do not replace it
                return Answer($"Block \"{id}\" moved; its content is unchanged and still on the screen.");
            }

            case KitteTools.ClearCards:
                Delegate?.ClearCards(Text("id"));
                return Answer("Cleared.");

            case KitteTools.OpenApp:
            {
                var name = Text("name") ?? "";
                Started(call, Say($"פתיחת {name}", $"Open {name}"), "app.badge");
                if (Delegate is not { } app) return NotAvailable();
                if (SafetyPolicy.ReachesCredentials(name)) throw RefusedCredentials(call);
                if (await app.OpenApp(name) is { } error) return Answer(error, isError: true);
                CheckStop(cancel);
                await Screen.WaitForScreen(DateTime.UtcNow, 0.5);
                return await AndLook($"{name} is in front.");
            }

            case KitteTools.ChooseMenu:
            {
                List<string> path = [.. (call.Input["path"]?.ArrayValue ?? []).Select(v => v.StringValue).OfType<string>().Where(s => s.Length > 0)];
                if (path.Count < 2) return Answer("Give the menu title and the item, e.g. [\"File\", \"New Window\"].", isError: true);
                if (Policy.Mode != ConfirmationMode.Open && RiskyMenuItem(path[^1]))
                    return Answer("This menu item deletes, sends or quits: click it yourself so the user can approve it.", isError: true);
                var shown = path.Joined(" › ");
                Started(call, Say($"תפריט: {shown}", $"Menu: {shown}"), "filemenu.and.selection");
                if (Delegate is not { } @delegate) return NotAvailable();
                // The same rules as a click in that app.
                var app = Placed(@delegate.RiskContext());
                if (Policy.Mode == ConfirmationMode.RiskyOnly && Policy.LabelReason(path[^1], app) is not null)
                {
                    Finished(call, false);
                    return Answer("This menu item asks the user first: click it yourself so they can approve it.", isError: true);
                }
                if (Policy.IsBlocked(app))
                {
                    Finished(call, false, Say("חסום", "Blocked"));
                    throw new ActionRefused("Blocked by the user's safety settings. Do not try to work around this; tell the user.");
                }
                if (path.Any(SafetyPolicy.ReachesCredentials)) throw RefusedCredentials(call);
                var step = "menu " + shown;
                if ((Policy.Mode == ConfirmationMode.EveryAction || Policy.Mode == ConfirmationMode.RiskyOnly && Policy.IsSensitive(app) && !app.Admitted) && !ApprovedAlready(step, app.FrontmostAppId))
                {
                    var name = SafetyPolicy.NameOf(app);
                    var each = Policy.Mode == ConfirmationMode.EveryAction;
                    Emit(new AgentEvent.Phase(AgentPhase.AwaitingConfirmation));
                    var decision = await @delegate.Confirm(new ConfirmationRequest(
                        title: each ? Say($"תפריט: {shown}", $"Menu: {shown}") : EntryTitle(app), detail: each ? Say($"ב-{name}", $"in {name}") : EntryDetail,
                        reasons: Policy.IsSensitive(app) ? [SafetyPolicy.EntryReason(app)] : [], risk: RiskLevel.Sensitive, source: ConfirmationRequestSource.Policy));
                    CheckStop(cancel);
                    Emit(new AgentEvent.Phase(AgentPhase.Acting));
                    if (decision is ConfirmationDecision.Deny(var reason))
                    {
                        Finished(call, false, Say("נדחה", "Denied"));
                        throw new ActionRefused($"The user denied this menu item{Because(reason)}. Do not retry it.");
                    }
                    Admit(app);
                    var after = @delegate.RiskContext();
                    if (after.FrontmostAppId != app.FrontmostAppId && !(after.FrontmostAppId is { } there && SystemUI.Contains(there)) || Policy.IsBlocked(after))
                    {
                        waitingApproval = (step, app.FrontmostAppId, DateTime.UtcNow);
                        throw new ActionFailed($"Not chosen: another app came to the front while the user was answering. Bring {name} forward first, then choose it again.");
                    }
                }
                if (await @delegate.ChooseMenu(path) is { } error) return Answer(error, isError: true);
                CheckStop(cancel);
                await Screen.WaitForScreen(DateTime.UtcNow, 0.4);
                return await AndLook($"Chose {path.Joined(" > ")}.");
            }

            case KitteTools.LookCamera:
            {
                var seconds = Math.Min(6, Math.Max(1, call.Input["seconds"]?.DoubleValue ?? 3));
                Started(call, Say("מסתכל במצלמה", "Looking through the camera"), "camera");
                if (Delegate is not { } app) return NotAvailable();
                var photo = await app.CameraPhoto(seconds);
                if (!photo.Ok) return Answer(photo.Error!.Message, isError: true);
                return new ToolResult(call.Id, null, [new ResultContent.Text("The camera photo (what the user shows you):"), new ResultContent.Image(photo.Value!)]);
            }

            case KitteTools.CopyShape:
                return await CopyShape(call, cancel);

            case KitteTools.AppCommands:
            {
                Started(call, Say("קורא את הפקודות של התוכנה", "Reading the app's commands"), "menubar.rectangle");
                if (Delegate is not { } app) return NotAvailable();
                var list = await app.AppCommands(Text("find"));
                Finished(call, true);
                return Answer(list);
            }

            case KitteTools.CopyScreenArea:
            {
                if (Geometry is not { } geo) return NoLookYet();
                var n = Numbers(call.Input["region"]);
                if (n.Count != 4) return Answer("region = [x1, y1, x2, y2].", isError: true);
                var r = Between(n[0], n[1], n[2], n[3]);
                if (r.Width < 8 || r.Height < 8) return Answer("The area is too small.", isError: true);
                var area = geo.GlobalRect(r);
                if (area.IsEmpty) return Answer($"The region is outside the screenshot ({geo.ImageWidth}x{geo.ImageHeight}).", isError: true);
                Started(call, Say("מעתיק אזור מהמסך", "Copying an area of the screen"), "camera.viewfinder");
                if (Delegate is not { } app) return NotAvailable();
                if (await app.CopyScreenArea(area) is { } error) return Answer(error, isError: true);
                return Answer("The area is on the clipboard as an image: click where it should go and press ctrl+v.");
            }

            case KitteTools.MicrophoneVolume:
            {
                if (Delegate is not { } app) return NotAvailable();
                if (call.Input["percent"]?.DoubleValue is not { } asked) return Answer(app.MicrophoneVolume(null));
                if (MicVolume.Level(percent: asked) is not { } level) return Answer("percent = 1 to 100.", isError: true);
                Started(call, Say($"מיקרופון ל־{MicVolume.Percent(level)}%", $"Microphone to {MicVolume.Percent(level)}%"), "mic");
                var note = app.MicrophoneVolume(level);
                Finished(call, true);
                return Answer(note);
            }

            case KitteTools.QuitApp:
            {
                var name = Text("name") ?? "";
                if (Delegate is not { } app) return NotAvailable();
                if (app.RunningAppContext(name) is not { } running) return Answer($"{name} is not running (nothing to close).");
                var ctx = Placed(running);
                var shown = ctx.FrontmostAppName ?? name;
                var ask = Policy.QuitNeedsConfirmation(ctx);
                Started(call, Say($"סגירת {shown}", $"Quit {shown}"), "xmark.app", ask ? RiskLevel.Sensitive : RiskLevel.None);
                if (Policy.IsBlocked(ctx))
                {
                    Finished(call, false, Say("חסום", "Blocked"));
                    return Answer("Blocked by the user's safety settings.", isError: true);
                }
                if (ask)
                {
                    Emit(new AgentEvent.Phase(AgentPhase.AwaitingConfirmation));
                    var decision = await app.Confirm(new ConfirmationRequest(
                        title: Say($"סגירת {shown}", $"Quit {shown}"), detail: "", reasons: [Policy.QuitReason(ctx)], risk: RiskLevel.Sensitive, source: ConfirmationRequestSource.Policy));
                    CheckStop(cancel);
                    Emit(new AgentEvent.Phase(AgentPhase.Acting));
                    if (decision is ConfirmationDecision.Deny(var reason))
                    {
                        Finished(call, false, Say("נדחה", "Denied"));
                        throw new ActionRefused($"The user denied closing {shown}{Because(reason)}. Do not retry it.");
                    }
                }
                var began = DateTime.UtcNow;
                var note = await app.QuitApp(name);
                Finished(call, note is null);
                CheckStop(cancel);
                await Screen.WaitForScreen(began, 0.4);
                return await AndLook(note ?? $"{shown} is closed.");
            }

            case KitteTools.Remember:
            {
                // (Memory is a file, and goes to the brain with later requests.)
                if (SafetyPolicy.HoldsKey(Text("text") ?? "")) return Answer("Not kept: it holds an API key.", isError: true);
                var kind = RawValues.From<MemoryItemKind>(Text("kind") ?? "fact") ?? MemoryItemKind.Fact;
                return Answer(Delegate?.Remember(kind, Text("text") ?? "") ?? "Not available.");
            }

            case KitteTools.Forget:
                return Answer(Delegate?.Forget(Text("text") ?? "") ?? "Not available.");

            case KitteTools.WatchScreen:
            {
                var @event = (Text("event") ?? "").Trim();
                if (@event.Length == 0) return Answer("Say what to wait for.", isError: true);
                CGRect? region = null;
                if (Numbers(call.Input["region"]) is { Count: 4 } n && Geometry is { } geo) region = geo.GlobalRect(Between(n[0], n[1], n[2], n[3]));
                if (region is { IsEmpty: true }) return Answer($"The region is outside the screenshot ({Geometry!.ImageWidth}x{Geometry.ImageHeight}).", isError: true);
                Started(call, Say("מתחיל לעקוב", "Starting to watch"), "eye");
                if (Delegate is not { } app) return NotAvailable();
                var problem = await app.StartWatching(@event, Text("title") ?? "", region, call.Input["minutes"]?.DoubleValue);
                Finished(call, problem is null);
                if (problem is not null) return Answer(problem, isError: true);
                if (call.Input["last"]?.BoolValue == true) endWith = Say("אגיד לך", "I’ll tell you");
                return Answer($"Kitte is watching and will tell the user by itself. Do not wait for it: when nothing else was asked, end now with a few words ({Say("\"אגיד לך\"", "\"I'll tell you\"")}).");
            }

            case KitteTools.StopWatching:
                return Answer(Delegate?.StopWatching() ?? "Not available.");

            case KitteTools.WatchMe:
            {
                if (Delegate is not { } app) return NotAvailable();
                if (app.StartTeaching(Text("topic") ?? "") is { } problem) return Answer(problem, isError: true);
                endWith = "";
                handedOver = true;
                return Answer("Kitte is watching the user now. Do nothing on the screen, and end this turn at once with \"-\". When they say they are done, you get what they did.");
            }

            case KitteTools.SaveWay:
            {
                List<string> Texts(string key) => [.. (call.Input[key]?.ArrayValue ?? []).Select(v => v.StringValue).OfType<string>().Select(SafetyPolicy.WithoutKeys)];
                return Answer(Delegate?.SaveWay(Text("name") ?? "", Texts("also"), Texts("steps")) ?? "Not available.");
            }

            case KitteTools.RecallWay:
                return Answer(Delegate?.RecallWay(Text("name") ?? "") ?? "Not available.");

            case KitteTools.ShowGuide:
            {
                if (Delegate is not { } app) return NotAvailable();
                app.ShowGuide(RawValues.From<Ability>(Text("about")));
                endWith = "";
                handedOver = true;
                return Answer("The guide opens now. End this turn at once with \"-\".");
            }

            case KitteTools.OpenURL:
            {
                var raw = Text("url") ?? "";
                var @fixed = raw.Has("://") ? raw : "https://" + raw;
                if (!Uri.TryCreate(@fixed, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
                    return Answer("Only http and https addresses can be opened.", isError: true);
                Started(call, Say($"פתיחת {url.Host}", $"Open {url.Host}"), "safari");
                if (Delegate is not { } app) return NotAvailable();
                if (await app.OpenURL(url, Text("app")) is { } error) return Answer(error, isError: true);
                CheckStop(cancel);
                await Screen.WaitForScreen(DateTime.UtcNow, 1.2);
                return await AndLook($"Opened {url.OriginalString}.");
            }

            case KitteTools.Research:
            {
                var question = Text("question") ?? "";
                if (question.Length == 0) return Answer("Give the research question.", isError: true);
                Started(call, Say($"מחקר ברשת: {question.First(60)}", $"Web research: {question.First(60)}"), "magnifyingglass");
                var found = Delegate is { } app ? await app.Research(question) : null;
                CheckStop(cancel);
                if (found is null) return Answer("Web research is not available now. Search in the browser instead: open several results, not one, and read them.", isError: true);
                return Answer($"Research findings (from the web, read by a researcher):\n{found}\n\nGive the user these findings in your final reply: the answer line, the key bullets and the sources. Keep the facts as found; do not shorten them to one line.");
            }

            case KitteTools.PCInfo:
                Started(call, Say("בדיקת נתוני המחשב", "Checking this PC"), "laptopcomputer");
                return Answer(PCInfo.Summary());

            case KitteTools.ListDisplays:
                return Answer(Displays.Select((d, i) =>
                    $"{i.Plain()}: {d.Name}, {N(d.Frame.Width)}x{N(d.Frame.Height)} px at ({N(d.Frame.MinX)}, {N(d.Frame.MinY)}){(d.IsMain ? ", main" : "")}{(i == ActiveIndex ? ", ACTIVE" : "")}").Joined("\n"));

            case KitteTools.SwitchDisplay:
            {
                if (call.Input["index"]?.IntValue is not { } index || index < 0 || index >= Displays.Count)
                    return Answer("Invalid display index. Call list_displays.", isError: true);
                ActiveIndex = index;
                Emit(new AgentEvent.DisplaySwitched(Displays[index]));
                return await AndLook($"Active display is now {index.Plain()}: {Displays[index].Name}.");
            }

            default:
                return Answer($"Unknown tool {call.Name}", isError: true);
        }
    }

    private ActionRefused RefusedCredentials(ToolCall call)
    {
        Finished(call, false, Say("חסום", "Blocked"));
        return new ActionRefused($"Blocked: {SafetyPolicy.CredentialsReason}. Do not try to work around this; tell the user.");
    }

    // ("Exit" is how Windows programs say Quit.)
    private static readonly string[] RiskyItems =
    [
        "delete", "erase", "empty", "remove", "send", "quit", "exit", "log out", "log off", "sign out", "shut down", "restart", "uninstall", "move to trash", "recycle bin",
        "מחק", "מחיקה", "רוקן", "הסר", "שלח", "שליחה", "צא", "יציאה", "סיים", "התנתק", "כבה", "כיבוי", "הפעל מחדש", "הפעלה מחדש", "העבר לפח", "סל המיחזור", "סל המחזור",
    ];

    /// <summary>Menu items that delete, send or quit go through a click (and approval).</summary>
    internal static bool RiskyMenuItem(string title)
    {
        var t = title.Lower();
        return RiskyItems.Any(t.Has);
    }

    public static IReadOnlyList<Annotation> Annotations(JSONValue from, ScreenshotGeometry geometry)
    {
        var geo = geometry;
        List<Annotation> all = [];
        foreach (var s in from["shapes"]?.ArrayValue ?? [])
            if (Shape(s) is { } shape) all.Add(shape);
        return all;

        Annotation? Shape(JSONValue s)
        {
            if (s["kind"]?.StringValue is not { } kindText) return null;
            if ((RawValues.From<AnnotationKind>(kindText) ?? (kindText is "line" or "path" ? AnnotationKind.Freehand : null)) is not { } kind) return null;
            var text = s["text"]?.StringValue;
            CGPoint? Pt(JSONValue? v) => v?.PointValue is { } p ? geo.ToGlobal(new CGPoint(p.X, p.Y)) : null;
            var region = Numbers(s["region"]);
            var stroke = ScreenCard.Color(s["color"]?.StringValue) is { } c && c != "none" ? c : null;
            var fill = ScreenCard.Color(s["fill"]?.StringValue) is { } f && f != "none" ? f : null;
            double? width = s["width"]?.DoubleValue is { } w ? Math.Min(30, Math.Max(1, w)) : null;
            Annotation Styled(Annotation a) => a with { ColorHex = stroke ?? a.ColorHex, FillHex = fill, LineWidth = width };
            if (kindText is "line" or "path")
            {
                List<CGPoint> pts = [.. (s["points"]?.ArrayValue ?? []).Select(v => Pt(v)).OfType<CGPoint>()];
                if (pts.Count < 2) return null;
                return Styled(new Annotation(AnnotationKind.Freehand, pts, text)) with { Closed = kindText == "path" && (s["closed"]?.BoolValue ?? false) };
            }
            switch (kind)
            {
                case AnnotationKind.Arrow:
                    return Pt(s["from"]) is { } a && Pt(s["to"]) is { } b ? Styled(new Annotation(AnnotationKind.Arrow, [a, b], text)) : null;
                case AnnotationKind.Text:
                    return region.Count >= 2 ? Styled(new Annotation(AnnotationKind.Text, [geo.ToGlobal(new CGPoint(region[0], region[1]))], text ?? "")) : null;
                default:
                    if (region.Count != 4) return null;
                    return Styled(new Annotation(kind, [geo.ToGlobal(new CGPoint(region[0], region[1])), geo.ToGlobal(new CGPoint(region[2], region[3]))], text,
                        colorHex: kind == AnnotationKind.Highlight ? "#FFD60A" : "#FF2D55"));
            }
        }
    }
}
