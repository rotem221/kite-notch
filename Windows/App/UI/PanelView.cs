using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>The full panel: the task and its plan, the whole conversation, the tasks before
/// it, and a line to write in. Light or dark with Windows.</summary>
public sealed class PanelView : KittePage
{
    private readonly AppModel model;
    /// <summary>One for the life of the page: what is written in it is not lost when the page is drawn again.</summary>
    private TypingBox? field;

    public PanelView(AppModel model) : base(model)
    {
        this.model = model;
        MinWidth = 320;
        MinHeight = 190;
        PreviewKeyDown += Pressed;
    }

    protected override void Began() => model.RefreshPermissions();

    protected override WpfElement Draw()
    {
        var whole = new DockPanel();
        void Dock_(WpfElement e, Dock side) { DockPanel.SetDock(e, side); whole.Children.Add(e); }
        Dock_(new Live(Header, (model, [nameof(AppModel.StatusText), nameof(AppModel.Phase), nameof(AppModel.IsRunning), nameof(AppModel.IsDryRun), nameof(AppModel.ShowHistory), nameof(AppModel.Settings)]),
            (model.Voice, [nameof(VoiceController.IsListening)]), (model.OverlayModel, [nameof(OverlayModel.Drawing)])), Dock.Top);
        Dock_(Ui.Divider(Look.Now.Line), Dock.Top);
        whole.Children.Add(new Live(() => model.ShowHistory ? new HistoryList(model) : Conversation(), (model, [nameof(AppModel.ShowHistory)])));
        return whole;
    }

    private DockPanel Conversation()
    {
        var whole = new DockPanel();
        void Put(WpfElement e, Dock side) { DockPanel.SetDock(e, side); whole.Children.Add(e); }
        Put(new Live(PermissionBanner, (model, [nameof(AppModel.PermissionsVersion)])), Dock.Top);
        Put(new Live(() => model.Plan.Count == 0 ? null : new PlanView(model.Plan) { Margin = new Thickness(12, 8, 12, 0) }, (model, [nameof(AppModel.Plan)])), Dock.Top);
        Put(Footer(), Dock.Bottom);
        Put(new Live(() =>
            model.PendingConfirmation is { } request ? new ConfirmationCard(request, model) { Margin = new Thickness(12, 0, 12, 8) }
            : model.PendingQuestion is { } question ? new QuestionCard(question) { Margin = new Thickness(12, 0, 12, 8) }
            : null, (model, [nameof(AppModel.PendingConfirmation), nameof(AppModel.PendingQuestion)])), Dock.Bottom);
        whole.Children.Add(new TranscriptView(model));
        return whole;
    }

    /// <summary>Ctrl+Enter sends from anywhere in the panel; Ctrl+Shift+Enter approves, Esc denies.</summary>
    private void Pressed(object sender, KeyEventArgs e)
    {
        var held = Keyboard.Modifiers;
        if (e.Key == Key.Enter && held == (ModifierKeys.Control | ModifierKeys.Shift) && model.PendingConfirmation is not null) { e.Handled = true; model.ResolveConfirmation(ConfirmationDecision.Approve.It); }
        else if (e.Key == Key.Enter && held == ModifierKeys.Control) { e.Handled = true; Send(); }
        else if (e.Key == Key.Escape && held == ModifierKeys.None && model.PendingConfirmation is not null) { e.Handled = true; model.ResolveConfirmation(new ConfirmationDecision.Deny(null)); }
    }

    // MARK: Header

    private WpfElement Header()
    {
        var look = Look.Now;
        var kite = Ui.Kitte(24, 20, look.Accent);
        kite.VerticalAlignment = VerticalAlignment.Center;
        var status = Ui.Row(4, Ui.Dot(7, StatusColor()), Forms.Text(model.StatusText, Forms.Detail, look.Second, lines: 1), model.IsDryRun ? Forms.Text(Say("· הדמיה", "· Simulation"), Forms.Detail, look.Warn, lines: 1) : null);
        foreach (FrameworkElement e in status.Children) e.VerticalAlignment = VerticalAlignment.Center;
        var words = Ui.Column(0, Forms.Text("Kitte", Forms.Body, weight: FontWeights.SemiBold), status);
        words.VerticalAlignment = VerticalAlignment.Center;
        var buttons = Ui.Row(0,
            HeadButton("mic.fill", Say("דבר", "Talk") + ListenShortcutRow.Keys(ShortcutAction.Listen), model.Voice.IsListening, model.ToggleListening),
            HeadButton("pencil", Say("סמן על המסך", "Mark the screen") + ListenShortcutRow.Keys(ShortcutAction.Draw), model.OverlayModel.Drawing, () => model.SetDrawing(!model.OverlayModel.Drawing)),
            HeadButton("clock.arrow.circlepath", Say("היסטוריית משימות", "Task history"), model.ShowHistory, () => model.ShowHistory = !model.ShowHistory),
            HeadButton("plus", Say("משימה חדשה", "New Task"), false, model.NewTask),
            HeadButton("gearshape", Say("הגדרות", "Settings"), false, () => model.Panel?.OpenSettings()));
        buttons.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { Margin = new Thickness(12, 2, 12, 8) };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(Ui.Row(8, kite, words));
        return row;
    }

    private Brush StatusColor() => Theme.Brush(model.Phase switch
    {
        AgentPhase.Thinking => Theme.Blue,
        AgentPhase.Acting => Theme.Hex("#9B5DE5"),
        AgentPhase.Paused => Theme.Hex("#E5B800"),
        AgentPhase.AwaitingConfirmation or AgentPhase.AwaitingAnswer => Theme.Hex("#F08C00"),
        _ => model.IsRunning ? Theme.Blue : Theme.Hex("#28A745"),
    });

    private static PlainButton HeadButton(string symbol, string name, bool active, Action action)
    {
        var look = Look.Now;
        var button = new PlainButton(Theme.Icon(symbol, 14, active ? look.OnAccent : look.Text), name, action) { Width = 28, Height = 28, Radius = new CornerRadius(14) };
        if (active) { button.Background = look.Accent; AutomationProperties.SetItemStatus(button, Say("פעיל", "On")); }
        else
        {
            button.MouseEnter += (_, _) => button.Background = look.Over;
            button.MouseLeave += (_, _) => button.Background = Ui.AlmostClear;
        }
        return button;
    }

    private WpfElement? PermissionBanner()
    {
        if (model.MissingPermissions.Count == 0) return null;
        var names = model.MissingPermissions.Joined(", ");
        var row = Ui.Spread(8, Ui.Row(6, Theme.Icon("exclamationmark.triangle.fill", 13, Look.Now.Warn), Forms.Text(Say($"חסרות הרשאות: {names}", $"Missing permissions: {names}"), Forms.Detail)),
            Forms.Button(Say("הגדרות", "Settings"), () => model.Panel?.OpenSettings()));
        var box = Ui.Box(row, Theme.Brush(Theme.Hex("#F08C00"), 0.12), 8, new Thickness(8));
        box.Margin = new Thickness(12, 8, 12, 0);
        return box;
    }

    // MARK: Footer

    private StackPanel Footer()
    {
        var look = Look.Now;
        var running = new Live(() =>
        {
            if (!model.IsRunning) return null;
            var stop = new SolidButton(Say("עצור", "Stop") + ListenShortcutRow.Keys(ShortcutAction.Stop), () => model.Stop(Say("נעצר לבקשתך", "Stopped, as you asked")), SolidButton.Red, wide: true) { Height = 30 };
            var waits = model.Phase == AgentPhase.Paused;
            var pause = new SolidButton(waits ? Say("המשך", "Continue") : Say("השהה", "Pause"), model.TogglePause) { Height = 30, Margin = new Thickness(8, 0, 0, 0) };
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(pause, Dock.Right);
            row.Children.Add(pause);
            row.Children.Add(stop);
            return row;
        }, (model, [nameof(AppModel.IsRunning), nameof(AppModel.Phase)]));

        var box = field = new TypingBox(Forms.Body, 4, look.Text, look.Second) { Text = model.Draft, Hint = Placeholder };
        var send = new CircleButton("arrow.up", Say("שליחה", "Send"), SolidButton.Blue, Colors.White, Send, 28, 13) { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 0, 1) };
        void CanSend() => send.IsEnabled = model.Draft.Trim().Length > 0;
        box.Changed += text => { model.Draft = text; CanSend(); };
        box.Submitted += Send;
        CanSend();
        var line = new DockPanel();
        DockPanel.SetDock(send, Dock.Right);
        line.Children.Add(send);
        line.Children.Add(Ui.Box(box, look.Section, 10, new Thickness(10, 6, 10, 6), look.Line));

        // Not drawn again: only the hint and what was sent from elsewhere change.
        IDisposable? words = null, state = null;
        line.Loaded += (_, _) =>
        {
            words ??= model.Follow(() => { box.Text = model.Draft; CanSend(); }, nameof(AppModel.Draft));
            state ??= model.Follow(() => box.Hint = Placeholder, nameof(AppModel.PendingQuestion), nameof(AppModel.PendingConfirmation), nameof(AppModel.IsRunning), nameof(AppModel.Transcript));
        };
        line.Unloaded += (_, _) => { words?.Dispose(); state?.Dispose(); words = state = null; };

        var hearing = new Live(() => !model.Voice.IsListening ? null
            : Forms.Quiet(model.Voice.Partial.Length == 0 ? Say("מאזין… דבר עכשיו", "Listening… speak now") : Say("מקשיב…", "Hearing you…")).Above(8),
            (model.Voice, [nameof(VoiceController.IsListening), nameof(VoiceController.Partial)]));
        var whole = Ui.Column(0, running, line, hearing);
        whole.Margin = new Thickness(12);
        return whole;
    }

    private void Send()
    {
        if (model.Draft.Trim().Length == 0) return;
        model.SubmitDraft();
        if (field is not null) field.Text = model.Draft;
    }

    private string Placeholder =>
        model.PendingQuestion is not null ? Say("התשובה שלך…", "Your answer…")
        : model.PendingConfirmation is not null ? Say("כן / לא / או הוראה אחרת…", "Yes / no / or something else…")
        : model.IsRunning ? Say("תיקון או הוראה נוספת…", "A correction or another instruction…")
        : model.Transcript.Count == 0 ? Say("מה לעשות? למשל: פתח את ההגדרות והפעל מצב כהה", "What should I do? For example: open Settings and turn on dark mode") : Say("המשך את השיחה…", "Continue the conversation…");
}

// MARK: - Plan

public sealed class PlanView : Decorator
{
    public PlanView(IReadOnlyList<PlanStep> steps)
    {
        var look = Look.Now;
        var rows = Ui.Column(4, [.. steps.Select(step =>
        {
            var words = Forms.Text(step.Title, Forms.Detail, step.Status == PlanStepStatus.Done ? look.Second : look.Text);
            if (step.Status is PlanStepStatus.Done or PlanStepStatus.Skipped) words.TextDecorations = TextDecorations.Strikethrough;
            AutomationProperties.SetItemStatus(words, Told(step.Status));
            var mark = Mark(step.Status);
            mark.VerticalAlignment = VerticalAlignment.Top;
            var row = new DockPanel();
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            row.Children.Add(words);
            return (WpfElement)row;
        })]);
        var scroll = Forms.Scroll(rows);
        // (A long plan leaves room for the conversation.)
        scroll.MaxHeight = 160;
        Child = Ui.Box(scroll, look.Section, 10, new Thickness(10));
    }

    private static string Told(PlanStepStatus s) => s switch
    {
        PlanStepStatus.Pending => Say("עוד לא", "To do"),
        PlanStepStatus.InProgress => Say("עכשיו", "In progress"),
        PlanStepStatus.Done => Say("נעשה", "Done"),
        _ => Say("דילגתי", "Skipped"),
    };

    private static FrameworkElement Mark(PlanStepStatus s)
    {
        var look = Look.Now;
        FrameworkElement Ring(Brush brush, WpfElement? inside = null)
        {
            var g = new Grid { Children = { new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Stroke = brush, StrokeThickness = 1.4 } } };
            if (inside is not null) g.Children.Add(inside);
            return g;
        }
        FrameworkElement mark = s switch
        {
            PlanStepStatus.Pending => Ring(look.Third),
            PlanStepStatus.InProgress => Ring(look.Accent, new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Fill = look.Accent }),
            PlanStepStatus.Done => Theme.Icon("checkmark", 11, look.Good),
            _ => Ring(look.Third, new System.Windows.Shapes.Rectangle { Width = 6, Height = 1.4, Fill = look.Third }),
        };
        return new Border { Width = 14, Height = 16, Margin = new Thickness(0, 0, 6, 0), Child = mark };
    }
}

// MARK: - Transcript

/// <summary>The whole conversation. Only what is new or changed in it is drawn.</summary>
public sealed class TranscriptView : Decorator
{
    private readonly AppModel model;
    private readonly StackPanel rows = new() { Margin = new Thickness(12) };
    private readonly List<(TranscriptEntry Entry, FrameworkElement Row)> shown = [];
    private readonly ScrollViewer scroll;
    private IDisposable? following;

    public TranscriptView(AppModel model)
    {
        this.model = model;
        Child = scroll = Forms.Scroll(rows);
        Update();
        Loaded += (_, _) => { following ??= model.Follow(Update, nameof(AppModel.Transcript)); Update(); scroll.ScrollToEnd(); };
        Unloaded += (_, _) => { following?.Dispose(); following = null; };
    }

    private void Update()
    {
        var entries = model.Transcript;
        // What is the same from the start stays, with what is marked or opened in it.
        var same = 0;
        while (same < entries.Count && same < shown.Count && shown[same].Entry.Id == entries[same].Id) same++;
        var last = shown.Count > 0 ? shown[^1].Entry.Id : (Guid?)null;
        if (shown.Count == 0) rows.Children.Clear();
        for (var i = shown.Count - 1; i >= same; i--) { rows.Children.RemoveAt(i); shown.RemoveAt(i); }
        for (var i = 0; i < same; i++)
        {
            if (shown[i].Entry == entries[i]) continue;
            var again = Row(entries[i]);
            rows.Children.RemoveAt(i);
            rows.Children.Insert(i, again);
            shown[i] = (entries[i], again);
        }
        for (var i = same; i < entries.Count; i++)
        {
            var row = Row(entries[i]);
            rows.Children.Add(row);
            shown.Add((entries[i], row));
        }
        if (entries.Count == 0) { rows.Children.Clear(); rows.Children.Add(EmptyState()); }
        else if (entries[^1].Id != last) Dispatcher.BeginInvoke(scroll.ScrollToEnd, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static FrameworkElement Row(TranscriptEntry entry) => new EntryRow(entry) { Margin = new Thickness(0, 0, 0, 6) };

    private static StackPanel EmptyState()
    {
        TextBlock Line(string text) => Forms.Quiet(text);
        return Ui.Column(8, Forms.Text(Say("היי! אני רואה את המסך ויכול לעבוד עליו בשבילך.", "Hi! I see the screen and can work on it for you."), Forms.Callout, weight: FontWeights.Medium),
            Line(Say("• כתוב או אמור מה לעשות. האזנה:", "• Write or say what to do. Listening:") + ListenShortcutRow.Keys(ShortcutAction.Listen)),
            Line(Say("• Esc פעמיים עוצר אותי מיד. גם:", "• Esc twice stops me at once. Also:") + ListenShortcutRow.Keys(ShortcutAction.Stop)),
            Line(Say("• אם תזיז את העכבר או תקליד – אשהה", "• If you move the mouse or type, I pause")),
            Line(Say("• סמן על המסך כדי להראות לי משהו:", "• Mark the screen to show me something:") + ListenShortcutRow.Keys(ShortcutAction.Draw)),
            Line(Say("• לפני פעולות רגישות אבקש אישור", "• I ask before sensitive actions"))).Above(8);
    }
}

public sealed class EntryRow : Decorator
{
    public EntryRow(TranscriptEntry entry)
    {
        var look = Look.Now;
        switch (entry.Kind)
        {
            case TranscriptEntryKind.User:
                var mine = Ui.Box(Selectable(entry.Text, Forms.Callout, look.Text), Theme.Brush(Theme.Blue, 0.22), 12, new Thickness(10, 7, 10, 7));
                mine.HorizontalAlignment = HorizontalAlignment.Right;
                mine.Margin = new Thickness(40, 0, 0, 0);
                Child = mine;
                break;
            case TranscriptEntryKind.Assistant:
                var said = Ui.Box(Selectable(entry.Text, Forms.Callout, look.Text, marked: true), look.Section, 12, new Thickness(10, 7, 10, 7));
                said.HorizontalAlignment = HorizontalAlignment.Left;
                Child = said;
                break;
            case TranscriptEntryKind.Thinking:
                var thought = Forms.Text(entry.Text, 11, look.Second, lines: 1);
                var icon = Theme.Icon("brain", 11, look.Second);
                icon.Margin = new Thickness(0, 1, 4, 0);
                icon.VerticalAlignment = VerticalAlignment.Top;
                var row = new DockPanel();
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                row.Children.Add(thought);
                var open = false;
                Child = new PlainButton(row, entry.Text, () =>
                {
                    open = !open;
                    var now = Forms.Text(entry.Text, 11, look.Second, lines: open ? 0 : 1);
                    row.Children.Remove(thought);
                    row.Children.Add(thought = now);
                }, hint: false) { HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Left };
                break;
            case TranscriptEntryKind.Action:
                var risk = entry.Risk ?? 0;
                var symbol = Theme.Icon(entry.Symbol ?? "cursorarrow", 12, look.Second);
                symbol.Width = 16;
                symbol.TextAlignment = TextAlignment.Center;
                symbol.VerticalAlignment = VerticalAlignment.Center;
                FrameworkElement end = entry.Success switch
                {
                    true => Theme.Icon("checkmark", 10, look.Good).Named(Say("הצליח", "Done"), hint: false),
                    false => Theme.Icon("xmark", 10, look.Bad).Named(Say("נכשל", "Failed"), hint: false),
                    null => new Busy(11).Named(Say("עכשיו", "In progress"), hint: false),
                };
                end.VerticalAlignment = VerticalAlignment.Center;
                var warns = risk > 0 ? Theme.Icon("exclamationmark.triangle.fill", 10, risk > 1 ? look.Bad : look.Warn).Named(risk > 1 ? Say("מסוכן", "Dangerous") : Say("רגיש", "Sensitive"), hint: false) : null;
                if (warns is not null) warns.VerticalAlignment = VerticalAlignment.Center;
                var words = Forms.Text(entry.Text, Forms.Detail, look.Second, lines: 2);
                words.VerticalAlignment = VerticalAlignment.Center;
                words.Margin = new Thickness(6, 0, 0, 0);
                var line = new DockPanel();
                DockPanel.SetDock(symbol, Dock.Left);
                line.Children.Add(symbol);
                line.Children.Add(words);
                var action = Ui.Spread(6, line, warns, end);
                action.Margin = new Thickness(6, 0, 6, 0);
                Child = action;
                break;
            case TranscriptEntryKind.Notice:
                Child = Forms.Quiet(entry.Text).Centered();
                break;
            default:
                var sign = Theme.Icon("exclamationmark.triangle.fill", 12, look.Bad);
                sign.Margin = new Thickness(0, 2, 6, 0);
                sign.VerticalAlignment = VerticalAlignment.Top;
                var trouble = new DockPanel();
                DockPanel.SetDock(sign, Dock.Left);
                trouble.Children.Add(sign);
                trouble.Children.Add(Selectable(entry.Text, Forms.Detail, look.Bad));
                Child = !ChatGPTPlan.IsLimit(entry.Text) ? trouble
                    : Ui.Column(8, trouble, new SolidButton(Say("ניהול השימוש ב-ChatGPT", "Manage usage in ChatGPT"), () => Forms.Open(ChatGPTPlan.UsagePage), SolidButton.Blue));
                break;
        }
    }

    private static readonly ControlTemplate bare = Bare();
    private static ControlTemplate Bare()
    {
        var t = new ControlTemplate(typeof(RichTextBox)) { VisualTree = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost") };
        t.Seal();
        return t;
    }

    /// <summary>Words that can be marked and copied, each line from the side it is read from.</summary>
    /// <param name="marked">With bold, code and the like.</param>
    private static RichTextBox Selectable(string text, double size, Brush ink, bool marked = false)
    {
        // (A RichTextBox gives its document 5 units at each side, whatever it had: they go beside the words' place.)
        var document = new FlowDocument { PagePadding = new Thickness(5, 0, 5, 0), FontFamily = Theme.Font, FontSize = size };
        foreach (var part in text.Split('\n'))
        {
            var p = new Paragraph { Margin = new Thickness(0), FlowDirection = (part.IsHebrew() || !part.Any(char.IsLetter) && text.IsHebrew()) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
            if (marked) p.Inlines.AddRange(ScreenText.Inlines(part, size)); else p.Inlines.Add(new Run(part));
            document.Blocks.Add(p);
        }
        var box = new RichTextBox
        {
            Template = bare, Document = document, IsReadOnly = true, IsUndoEnabled = false, Foreground = ink, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            FocusVisualStyle = null, AllowDrop = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            SelectionBrush = Theme.Brush(Theme.Light), IsInactiveSelectionHighlightEnabled = true,
            // As wide as its longest line, so that a short answer is a small bubble.
            Width = double.NaN, Margin = new Thickness(-5, 0, -5, 0),
        };
        var wide = text.Split('\n').Max(l => Measured(marked ? l.With("**", "").With("`", "") : l, size, box));
        box.MaxWidth = Math.Ceiling(wide) + 16;
        AutomationProperties.SetName(box, text);
        // The wheel belongs to the conversation, not to the words under the pointer.
        box.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            (VisualTreeHelper.GetParent(box) as WpfElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        };
        return box;
    }

    private static double Measured(string line, double size, Visual on) =>
        new FormattedText(line, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, Brushes.Black, VisualTreeHelper.GetDpi(on).PixelsPerDip).WidthIncludingTrailingWhitespace;
}

// MARK: - Cards

public sealed class ConfirmationCard : Decorator
{
    public ConfirmationCard(ConfirmationRequest request, AppModel model)
    {
        var look = Look.Now;
        var danger = request.Risk == RiskLevel.Dangerous;
        var title = Forms.Text(danger ? Say("פעולה מסוכנת – לאשר?", "A dangerous action. Approve?") : Say("לאשר את הפעולה?", "Approve this action?"), Forms.Callout, weight: FontWeights.SemiBold);
        var buttons = Ui.Row(8,
            new SolidButton(Say("אשר", "Approve"), () => model.ResolveConfirmation(ConfirmationDecision.Approve.It), danger ? SolidButton.Red : SolidButton.Blue) { Height = 28 },
            new SolidButton(Say("דחה", "Deny"), () => model.ResolveConfirmation(new ConfirmationDecision.Deny(null))) { Height = 28 });
        var source = Forms.Text(request.Source == ConfirmationRequestSource.Model ? Say("בקשת העוזר", "Kitte asks") : Say("כלל בטיחות", "Safety rule"), 11, look.Second);
        source.VerticalAlignment = VerticalAlignment.Center;
        var reasons = Ui.Column(8, [.. request.Reasons.Select(r => (WpfElement)Forms.Quiet("• " + r))]);
        // (A long command or message is read to its end before it is approved.)
        var told = Forms.Scroll(Ui.Column(8, Forms.Text(request.Title, Forms.Callout), request.Detail.Length == 0 ? null : Forms.Quiet(request.Detail), request.Reasons.Count == 0 ? null : reasons));
        told.MaxHeight = 180;
        var hand = Theme.Icon("exclamationmark.triangle.fill", 14, danger ? look.Bad : look.Warn);
        hand.VerticalAlignment = VerticalAlignment.Center;
        Child = Ui.Box(Ui.Column(8, Ui.Row(6, hand, title), told, Ui.Spread(8, buttons, source)), Theme.Brush(Theme.Hex("#F08C00"), 0.12), 12, new Thickness(12), Theme.Brush(Theme.Hex("#F08C00"), 0.5));
        Loaded += (_, _) => Forms.Announce(this, title.Text + " " + request.Title);
    }
}

public sealed class QuestionCard : Decorator
{
    public QuestionCard(string question)
    {
        var icon = Theme.Icon("questionmark.circle", 15, Look.Now.Accent);
        icon.Margin = new Thickness(0, 1, 7, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(Forms.Text(question, Forms.Callout));
        Child = Ui.Box(row, Theme.Brush(Theme.Blue, 0.12), 12, new Thickness(10));
        Loaded += (_, _) => Forms.Announce(this, question);
    }
}

// MARK: - History

public sealed class HistoryList : Decorator
{
    private readonly AppModel model;

    public HistoryList(AppModel model)
    {
        this.model = model;
        Child = new Live(Rows, (model, [nameof(AppModel.Tasks)]));
    }

    private WpfElement Rows()
    {
        if (model.Tasks.Count == 0)
        {
            var none = Forms.Text(Say("אין עדיין משימות", "No tasks yet"), brush: Look.Now.Second).Centered();
            none.VerticalAlignment = VerticalAlignment.Center;
            return none;
        }
        var list = Ui.Column(2, [.. model.Tasks.Select(t => (WpfElement)Row(t))]);
        list.Margin = new Thickness(8);
        return Forms.Scroll(list);
    }

    private RowPress Row(TaskRecord task)
    {
        var look = Look.Now;
        var (symbol, brush, told) = task.Status switch
        {
            TaskRecordStatus.Running => ("play.fill", look.Accent, Say("עובדת", "Running")),
            TaskRecordStatus.Completed => ("checkmark", look.Good, Say("הסתיימה", "Completed")),
            TaskRecordStatus.Stopped => ("stop.fill", look.Second, Say("נעצרה", "Stopped")),
            _ => ("exclamationmark.triangle", look.Bad, Say("נכשלה", "Failed")),
        };
        var icon = Theme.Icon(symbol, 13, brush);
        icon.Width = 18;
        icon.Margin = new Thickness(0, 0, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var words = Ui.Column(1, Forms.Text(task.Title, lines: 1), Forms.Text(Ago(task.Created), 11, look.Second));
        var inside = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        inside.Children.Add(icon);
        inside.Children.Add(words);
        var row = new RowPress(inside, task.Title, () => model.SelectTask(task.Id)) { Padding = new Thickness(8, 6, 8, 6), MinHeight = 0 };
        AutomationProperties.SetItemStatus(row, told);
        void Delete() => model.DeleteTask(task.Id);
        // Also with the menu key or Delete, for whoever has no mouse.
        row.KeyDown += (_, e) => { if (e.Key == Key.Delete) { e.Handled = true; Delete(); } };
        var delete = new MenuItem { Header = Say("מחק", "Delete") };
        delete.Click += (_, _) => Delete();
        row.ContextMenu = new ContextMenu { Items = { delete } };
        return row;
    }

    /// <summary>How long ago, in words ("5 minutes ago"), as the Mac writes by itself.</summary>
    internal static string Ago(DateTime then, DateTime? now = null)
    {
        var passed = (now ?? DateTime.UtcNow).ToUniversalTime() - then.ToUniversalTime();
        static string Hebrew(double n, string one, string two, string many) => (int)n switch { 1 => one, 2 => two, var k => $"{k} {many}" };
        static string English(double n, string what) => (int)n == 1 ? $"1 {what} ago" : $"{(int)n} {what}s ago";
        if (passed.TotalMinutes < 1) return Say("עכשיו", "Just now");
        if (passed.TotalHours < 1) return Say("לפני " + Hebrew(passed.TotalMinutes, "דקה", "שתי דקות", "דקות"), English(passed.TotalMinutes, "minute"));
        if (passed.TotalDays < 1) return Say("לפני " + Hebrew(passed.TotalHours, "שעה", "שעתיים", "שעות"), English(passed.TotalHours, "hour"));
        if (passed.TotalDays < 7) return Say("לפני " + Hebrew(passed.TotalDays, "יום", "יומיים", "ימים"), English(passed.TotalDays, "day"));
        if (passed.TotalDays < 31) return Say("לפני " + Hebrew(passed.TotalDays / 7, "שבוע", "שבועיים", "שבועות"), English(passed.TotalDays / 7, "week"));
        if (passed.TotalDays < 365) return Say("לפני " + Hebrew(passed.TotalDays / 30.5, "חודש", "חודשיים", "חודשים"), English(passed.TotalDays / 30.5, "month"));
        return Say("לפני " + Hebrew(passed.TotalDays / 365, "שנה", "שנתיים", "שנים"), English(passed.TotalDays / 365, "year"));
    }
}
