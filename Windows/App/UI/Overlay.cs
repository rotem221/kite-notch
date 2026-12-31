using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using MediaPen = System.Windows.Media.Pen;

namespace Kitte.App;

/// <summary>What the person draws with when showing Kitte something.</summary>
public enum DrawTool { Pen, Rect, Circle, Arrow, Text }

public static class DrawTools
{
    public static readonly IReadOnlyList<DrawTool> All = Enum.GetValues<DrawTool>();
    public static string Symbol(this DrawTool t) => t switch
    {
        DrawTool.Pen => "pencil.tip", DrawTool.Rect => "rectangle", DrawTool.Circle => "circle", DrawTool.Arrow => "arrow.up.right", _ => "textformat",
    };
    public static string Title(this DrawTool t) => t switch
    {
        DrawTool.Pen => Say("עט", "Pen"),
        DrawTool.Rect => Say("מלבן", "Rectangle"),
        DrawTool.Circle => Say("עיגול", "Circle"),
        DrawTool.Arrow => Say("חץ", "Arrow"),
        _ => Say("טקסט", "Text"),
    };
}

/// <summary>What is about to be done, where Kitte's own pointer is turned off.</summary>
public sealed record ActionPreview(CGPoint Point, string Label, string Symbol) { public Guid Id { get; } = Guid.NewGuid(); }

/// <summary>A reply drawn right on the screen: next to the result it talks about, or
/// (with no result to point at) in the upper middle of the screen the user is
/// on. Never inside Kitte's own windows.</summary>
/// <param name="Text">Empty: only the ring.</param>
/// <param name="Anchor">Global rectangle of the result (a zoom region, or a small box around a point).</param>
/// <param name="Display">The display to use when there is no anchor.</param>
/// <param name="IsError">In red.</param>
public sealed record ScreenCallout(string Text, CGRect? Anchor, CGRect Display, bool IsError = false)
{
    public Guid Id { get; } = Guid.NewGuid();
    public bool IsOn(CGRect displayFrame) => Anchor is { } a ? displayFrame.Intersects(a.InsetBy(-2, -2)) : displayFrame == Display;
}

/// <summary>Where a mark's window is now: how far it moved, and what covers it.</summary>
public sealed record MarkClip(CGSize Offset, ValueList<CGRect> Holes, bool Hidden = false)
{
    public static readonly MarkClip None = new(CGSize.Zero, []);
    public bool Hides(CGPoint p) => Hidden || Holes.Any(h => h.Contains(p));
}

/// <summary>How Kitte's pointer gets to a new place.</summary>
/// <param name="Response">A spring that answers this fast (0: no spring).</param>
/// <param name="Seconds">Without a spring: evenly, in this time (0: at once).</param>
public readonly record struct CursorTravel(double Response, double Seconds)
{
    public static readonly CursorTravel AtOnce = new(0, 0);
    public static CursorTravel Spring(double response) => new(response, 0);
    public static CursorTravel Timed(double seconds) => new(0, seconds);
}

/// <summary>What is drawn over the screen. All points are global points (physical
/// pixels, y grows downwards).</summary>
public sealed class OverlayModel : Observable
{
    /// <summary>Look of on-screen replies and notes.</summary>
    public AnswerStyle AnswerStyle { get => answerStyle; set => Set(ref answerStyle, value); }
    private AnswerStyle answerStyle = AnswerStyle.Dark;

    /// <summary>Kitte's own cursor: where it is, or is on its way to. null = none.
    /// Set from outside, it glides there: a short way at once (it follows the
    /// text that is written), a long one so that the eye can follow.</summary>
    public CGPoint? AgentCursor
    {
        get => agentCursor;
        set
        {
            var far = value is { } to && agentCursor is { } now ? now.DistanceTo(to) / Screens.Scale(to) : 0;
            SendCursor(value, CursorTravel.Timed(far > 80 ? 0.35 : 0.06));
        }
    }
    private CGPoint? agentCursor;
    internal CursorTravel Travel { get; private set; }
    /// <summary>Told at once, not with the next turn: the cursor must not lag behind the hand.</summary>
    internal event Action? CursorSent;

    private void SendCursor(CGPoint? to, CursorTravel travel)
    {
        Travel = travel;
        agentCursor = to;
        CursorSent?.Invoke();
        Changed(nameof(AgentCursor));
    }

    public bool CursorVisible { get => cursorVisible; set { if (Set(ref cursorVisible, value)) CursorSent?.Invoke(); } }
    private bool cursorVisible;
    /// <summary>While Kitte types: the cursor is a small dot that follows the text.</summary>
    public bool Writing { get => writing; set { if (Set(ref writing, value)) CursorSent?.Invoke(); } }
    private bool writing;
    /// <summary>What the cursor is doing right now ("לחיצה", "הקלדה: …").</summary>
    public string? CursorLabel { get => cursorLabel; set => Set(ref cursorLabel, value); }
    private string? cursorLabel;
    /// <summary>Changes on every click, to play the ripple.</summary>
    public int ClickTick { get => clickTick; private set => Set(ref clickTick, value); }
    private int clickTick;
    public ScreenCallout? Callout { get => callout; set => Set(ref callout, value); }
    private ScreenCallout? callout;

    public ValueList<Annotation> AssistantMarks { get => assistantMarks; set => Set(ref assistantMarks, value); }
    private ValueList<Annotation> assistantMarks = [];
    /// <summary>Kitte draws its marks live, one after another: when each starts, and for how long.</summary>
    public IReadOnlyDictionary<Guid, (DateTime Start, double Duration)> DrawSchedule { get => drawSchedule; private set => Set(ref drawSchedule, value); }
    private IReadOnlyDictionary<Guid, (DateTime Start, double Duration)> drawSchedule = noSchedule;
    private static readonly IReadOnlyDictionary<Guid, (DateTime Start, double Duration)> noSchedule = new Dictionary<Guid, (DateTime, double)>();
    public DateTime ScheduleEnd { get; private set; } = DateTime.MinValue;
    private Job? scheduleTask;

    /// <summary>How long a mark takes to draw: by the length of its line.</summary>
    public static double DrawDuration(Annotation m)
    {
        if (m.Kind == AnnotationKind.Text || !Theme.Moves) return 0;
        var scale = m.Points.Count > 0 ? Screens.Scale(m.Points[0]) : 1;
        return Math.Min(1.6, Math.Max(0.25, new Core.Drawing.Element(m).Length / scale / 650));
    }

    public ValueList<Annotation> UserMarks { get => userMarks; set => Set(ref userMarks, value); }
    private ValueList<Annotation> userMarks = [];
    public ActionPreview? Preview { get => preview; set => Set(ref preview, value); }
    private ActionPreview? preview;
    public CGPoint? ConfirmTarget { get => confirmTarget; set => Set(ref confirmTarget, value); }
    private CGPoint? confirmTarget;
    /// <summary>"Show it something" is on.</summary>
    public bool Drawing { get => drawing; set => Set(ref drawing, value); }
    private bool drawing;
    public DrawTool Tool { get => tool; set => Set(ref tool, value); }
    private DrawTool tool = DrawTool.Pen;
    public Annotation? InProgress { get => inProgress; set => Set(ref inProgress, value); }
    private Annotation? inProgress;
    public (CGPoint Point, string Text)? TextDraft { get => textDraft; set => Set(ref textDraft, value); }
    private (CGPoint Point, string Text)? textDraft;

    /// <summary>"Done" was pressed on the drawing bar (the Mac's <c>.kitteEndDrawing</c>).</summary>
    public event Action? KitteEndDrawing;
    public void EndDrawing() => KitteEndDrawing?.Invoke();

    private Job? clearTask, calloutTask, hideCursorTask;

    /// <summary>Glides the agent cursor to <paramref name="to"/>. The first move starts from
    /// <paramref name="from"/> (the kite, or the user's real cursor), so it looks like it peels off from it.</summary>
    public void MoveCursor(CGPoint to, CGPoint from, string? label, bool quick = false)
    {
        hideCursorTask?.Cancel();
        if (agentCursor is null || !CursorVisible) SendCursor(from, CursorTravel.AtOnce);
        CursorVisible = true;
        CursorLabel = label;
        SendCursor(to, CursorTravel.Spring(quick ? 0.14 : 0.2));
    }

    /// <summary>Moves the cursor with the stroke, without a spring (it is already there).</summary>
    public void FollowCursor(CGPoint to)
    {
        hideCursorTask?.Cancel();
        SendCursor(to, CursorTravel.AtOnce);
        CursorVisible = true;
    }

    public void SetCursorLabel(string? label)
    {
        hideCursorTask?.Cancel();
        CursorLabel = label;
        if (agentCursor is not null) CursorVisible = true;
    }

    public void Click() => ClickTick += 1;

    public void DismissCallout()
    {
        if (Callout is null) return;
        calloutTask?.Cancel();
        Callout = null;
    }

    /// <summary>Reading time: 6 s plus ~70 ms a character, at most 40 s.</summary>
    public static double ReadingTime(string text) => Math.Min(40, 6 + text.CharCount() * 0.07);

    public void ShowCallout(string text, CGRect? at, CGRect display, bool isError = false, double? seconds = null)
    {
        Callout = new ScreenCallout(text, at, display, isError);
        calloutTask?.Cancel();
        calloutTask = Job.After(seconds ?? ReadingTime(text), () => Callout = null);
    }

    /// <summary>Task over: after a pause the cursor flies home (to the kite in the
    /// capsule) and fades there.</summary>
    public void RetireCursor(double after = 3, CGPoint? home = null)
    {
        hideCursorTask?.Cancel();
        hideCursorTask = Job.Start(async cancel =>
        {
            if (!await MainActor.Sleep(after, cancel)) return;
            CursorLabel = null;
            if (home is { } place && CursorVisible && agentCursor is not null)
            {
                SendCursor(place, CursorTravel.Spring(0.55));
                if (!await MainActor.Sleep(0.52, cancel)) return;
            }
            CursorVisible = false;
            CursorLabel = null;
        });
    }

    public void ShowAssistant(IReadOnlyList<Annotation> marks, bool clearPrevious, double seconds)
    {
        if (clearPrevious) { AssistantMarks = []; DrawSchedule = noSchedule; ScheduleEnd = DateTime.MinValue; }
        var now = DateTime.UtcNow;
        var t = ScheduleEnd > now ? ScheduleEnd : now;
        var schedule = new Dictionary<Guid, (DateTime, double)>(DrawSchedule);
        foreach (var m in marks)
        {
            var d = DrawDuration(m);
            schedule[m.Id] = (t, d);
            t = t.AddSeconds(d + (d > 0 ? 0.08 : 0));
        }
        // (The times first: a mark without one would show whole for a moment.)
        DrawSchedule = schedule;
        AssistantMarks = AssistantMarks.Adding(marks);
        ScheduleEnd = t;
        var left = Math.Max(0, (t - now).TotalSeconds);
        scheduleTask?.Cancel();
        scheduleTask = Job.After(left + 0.1, () => DrawSchedule = noSchedule);
        // A mark on a window belongs to it: it moves with it and goes behind
        // whatever window comes over it.
        foreach (var mark in marks)
        {
            if (mark.Points.Count == 0 || WindowLookup.Entry(mark.Points[0]) is not { } w) continue;
            anchors[mark.Id] = (w.Id, w.Frame.Origin);
        }
        TrackMarks();
        clearTask?.Cancel();
        if (seconds <= 0) return;
        // Counted from the end of the drawing, not from its first stroke.
        clearTask = Job.After(seconds + left, () => AssistantMarks = []);
    }

    public IReadOnlyDictionary<Guid, MarkClip> Clips { get => clips; private set => Set(ref clips, value); }
    private IReadOnlyDictionary<Guid, MarkClip> clips = noClips;
    private static readonly IReadOnlyDictionary<Guid, MarkClip> noClips = new Dictionary<Guid, MarkClip>();
    private MarkClip ClipOf(Guid id) => Clips.TryGetValue(id, out var c) ? c : MarkClip.None;
    /// <summary>The mark under the pointer: it shows a small X that removes it.</summary>
    public Guid? HoveredMark { get => hoveredMark; set => Set(ref hoveredMark, value); }
    private Guid? hoveredMark;

    /// <summary>A mark's place now, moved with its window.</summary>
    public CGRect? Bounds(Annotation of)
    {
        if (of.Points.Count == 0) return null;
        var clip = ClipOf(of.Id);
        if (clip.Hidden) return null;
        var room = 8 * Screens.Scale(of.Points[0]);
        return of.Bounds.OffsetBy(clip.Offset.Width, clip.Offset.Height).InsetBy(-room, -room);
    }

    /// <summary>The X of a mark: on its upper-left corner.</summary>
    public CGRect? CloseRect(Annotation of)
    {
        if (Bounds(of) is not { } b) return null;
        var k = Screens.Scale(b.Origin);
        return new CGRect(b.MinX - 4 * k, b.MinY - 4 * k, 22 * k, 22 * k);
    }

    /// <summary>The assistant's mark under a point (not where another window covers it).</summary>
    public Annotation? Mark(CGPoint at)
    {
        var room = 10 * Screens.Scale(at);
        return AssistantMarks.Reverse().FirstOrDefault(m => Bounds(m) is { } b && b.InsetBy(-room, -room).Contains(at) && !ClipOf(m.Id).Hides(at));
    }

    public void RemoveMark(Guid id)
    {
        // An arrow or label that points at this mark goes with it.
        var gone = new HashSet<Guid> { id };
        if (AssistantMarks.FirstOrDefault(m => m.Id == id) is { } mark && mark.Kind != AnnotationKind.Arrow && Bounds(mark) is { } b)
        {
            var room = 30 * Screens.Scale(b.Origin);
            var near = b.InsetBy(-room, -room);
            foreach (var m in AssistantMarks)
            {
                if (m.Id == id || m.Kind is not (AnnotationKind.Arrow or AnnotationKind.Text) || m.Points.Count == 0) continue;
                CGPoint end = m.Points[^1];
                var off = ClipOf(m.Id).Offset;
                if (near.Contains(new CGPoint(end.X + off.Width, end.Y + off.Height))) gone.Add(m.Id);
            }
        }
        AssistantMarks = AssistantMarks.Where(m => !gone.Contains(m.Id)).ToValueList();
        if (HoveredMark == id) HoveredMark = null;
    }

    private readonly Dictionary<Guid, (nint Id, CGPoint Origin)> anchors = [];
    private Job? trackTask;

    private void TrackMarks()
    {
        if (trackTask is not null || anchors.Count == 0) return;
        trackTask = Job.Start(async cancel =>
        {
            while (true)
            {
                var live = AssistantMarks.Select(m => m.Id).ToHashSet();
                foreach (var id in anchors.Keys.Where(k => !live.Contains(k)).ToList()) anchors.Remove(id);
                if (anchors.Count == 0) break;
                var stack = WindowLookup.Stack();
                var next = new Dictionary<Guid, MarkClip>();
                foreach (var (id, a) in anchors)
                {
                    var i = 0;
                    while (i < stack.Count && stack[i].Id != a.Id) i++;
                    if (i == stack.Count) { next[id] = new MarkClip(CGSize.Zero, [], Hidden: true); continue; } // closed or minimised
                    var frame = stack[i].Frame;
                    var holes = stack.Take(i).Where(w => w.Solid && w.Frame.Intersects(frame)).Select(w => w.Frame).ToValueList();
                    next[id] = new MarkClip(new CGSize(frame.MinX - a.Origin.X, frame.MinY - a.Origin.Y), holes);
                }
                if (next.Count != Clips.Count || next.Any(n => !Clips.TryGetValue(n.Key, out var old) || old != n.Value)) Clips = next;
                await MainActor.Sleep(0.15, cancel);
            }
            Clips = noClips;
            trackTask = null;
        });
    }

    public void ShowPreview(CGPoint point, string label, string symbol)
    {
        var shown = new ActionPreview(point, label, symbol);
        Preview = shown;
        Job.After(1.4, () => { if (Preview?.Id == shown.Id) Preview = null; });
    }

    public void ClearAll()
    {
        Callout = null;
        CursorLabel = null;
        CursorVisible = false;
        SendCursor(null, CursorTravel.AtOnce);
        AssistantMarks = [];
        DrawSchedule = noSchedule;
        ScheduleEnd = DateTime.MinValue;
        UserMarks = [];
        Preview = null;
        ConfirmTarget = null;
        InProgress = null;
        TextDraft = null;
    }
}

/// <summary>Shows what the model says. The Mac has one transparent window over each
/// display; here every thing has a small window of its own, which is there only
/// while there is something in it: Windows draws a large see-through window anew
/// as a whole. (Kitte's windows are never in pictures of the screen, so the Mac's
/// setting for that does not exist here.)</summary>
public sealed partial class OverlayController
{
    public OverlayModel Model { get; }

    private PointerWindow? pointer;
    /// <summary>Per display and kind: Kitte's marks, the user's, and the one being drawn (alone,
    /// so that the finished ones are not drawn again with it).</summary>
    private readonly Dictionary<(nint Display, int Kind), MarksWindow> marks = [];
    private readonly List<DrawWindow> drawWindows = [];
    private CloseMarkWindow? close;
    private SmallWindow? ring, words, pulse, target;
    private Guid? shownCallout, shownPreview;
    private readonly DispatcherTimer hover;
    private bool drawingMarks;

    public OverlayController(OverlayModel model)
    {
        Model = model;
        model.CursorSent += Pointer;
        model.Follow(() => Pointing.Click(), nameof(OverlayModel.ClickTick));
        model.Follow(Marks, nameof(OverlayModel.AssistantMarks), nameof(OverlayModel.UserMarks), nameof(OverlayModel.InProgress), nameof(OverlayModel.DrawSchedule), nameof(OverlayModel.Clips));
        model.Follow(Callout, nameof(OverlayModel.Callout), nameof(OverlayModel.AnswerStyle));
        model.Follow(Preview, nameof(OverlayModel.Preview), nameof(OverlayModel.CursorVisible), nameof(OverlayModel.AgentCursor));
        model.Follow(Target, nameof(OverlayModel.ConfirmTarget));
        model.Follow(CloseMark, nameof(OverlayModel.HoveredMark), nameof(OverlayModel.Clips), nameof(OverlayModel.AssistantMarks));
        model.Follow(() => { foreach (var w in drawWindows) w.Refresh(); }, nameof(OverlayModel.Tool), nameof(OverlayModel.UserMarks), nameof(OverlayModel.TextDraft));
        // Under the pointer a mark shows its X. Looked for only while there are marks.
        hover = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        hover.Tick += (_, _) => TrackHover();
        Screens.Changed += Rebuild;
    }

    public void Rebuild()
    {
        foreach (var w in marks.Values) w.Close();
        marks.Clear();
        Marks();
        SetDrawing(Model.Drawing);
        shownCallout = null;
        Callout();
    }

    // MARK: Kitte's pointer

    private PointerWindow Pointing => pointer ??= Kept(new PointerWindow(), () => pointer = null);

    /// <summary>These stay for as long as Kitte runs. One that something outside closed cannot be
    /// shown again: the next time there is a new one.</summary>
    private static T Kept<T>(T window, Action closed) where T : Window
    {
        window.Closed += (_, _) => closed();
        return window;
    }

    private void Pointer()
    {
        if (Model.AgentCursor is not { } at || !Model.CursorVisible) { pointer?.Leave(); return; }
        Pointing.Show(at, Model.Travel, Model.Writing);
    }

    // MARK: Marks

    private void Marks()
    {
        var now = DateTime.UtcNow;
        var busy = false;
        foreach (var screen in Screens.All)
        {
            IReadOnlyList<Annotation>[] kinds = [Model.AssistantMarks, Model.UserMarks, Model.InProgress is { } p ? [p] : []];
            for (var kind = 0; kind < kinds.Length; kind++)
            {
                var key = (screen.Handle, kind);
                marks.TryGetValue(key, out var window);
                if (kinds[kind].Count == 0 && window is null) continue;
                if (window is null) marks[key] = window = new MarksWindow(screen, live: kind == 2);
                if (!window.Update(kinds[kind], Model.Clips, Model.DrawSchedule, now))
                {
                    // Nothing of it on this display now. Kept hidden while there are marks elsewhere:
                    // making a window for every movement of the mouse is a lot of work for nothing.
                    if (kinds[kind].Count > 0) window.Hide(); else { window.Close(); marks.Remove(key); }
                    continue;
                }
                busy |= window.IsDrawing;
            }
        }
        if (busy != drawingMarks)
        {
            drawingMarks = busy;
            if (busy) CompositionTarget.Rendering += DrawMarks; else CompositionTarget.Rendering -= DrawMarks;
        }
        if (Model.AssistantMarks.Count > 0 && !Model.Drawing) hover.Start();
        else { hover.Stop(); Model.HoveredMark = null; }
    }

    /// <summary>One frame of the marks that are being drawn; stops with the last of them.</summary>
    private void DrawMarks(object? sender, EventArgs e) => Frames.Run(Picture, StopDrawing);

    private void StopDrawing()
    {
        drawingMarks = false;
        CompositionTarget.Rendering -= DrawMarks;
    }

    private void Picture()
    {
        var now = DateTime.UtcNow;
        var busy = false;
        foreach (var w in marks.Values) { if (w.IsDrawing) w.Draw(now); busy |= w.IsDrawing; }
        if (!busy) StopDrawing();
    }

    private void TrackHover()
    {
        if (Model.Drawing || !GetCursorPos(out var at)) return;
        var p = new CGPoint(at.X, at.Y);
        // (On the X itself, which may stand a little outside of the mark.)
        if (Model.HoveredMark is { } id && Model.AssistantMarks.FirstOrDefault(m => m.Id == id) is { } now && Model.CloseRect(now) is { } x && x.InsetBy(-3, -3).Contains(p)) return;
        Model.HoveredMark = Model.Mark(p)?.Id;
    }

    private void CloseMark()
    {
        if (Model.HoveredMark is { } id && Model.AssistantMarks.FirstOrDefault(m => m.Id == id) is { } mark && Model.CloseRect(mark) is { } place)
        {
            close ??= Kept(new CloseMarkWindow(() => { if (Model.HoveredMark is { } gone) Model.RemoveMark(gone); }), () => close = null);
            close.At(place);
        }
        else close?.Hide();
    }

    // MARK: "Show it something"

    public void SetDrawing(bool on)
    {
        Model.Drawing = on;
        var had = drawWindows.Count > 0;
        foreach (var w in drawWindows) w.Close();
        drawWindows.Clear();
        if (!on)
        {
            Model.InProgress = null;
            Model.TextDraft = null;
            if (had) Foreground.GiveBack();
            Marks();
            return;
        }
        foreach (var screen in Screens.All)
        {
            var w = new DrawWindow(Model, screen);
            drawWindows.Add(w);
            w.Show();
            w.PlaceAt(screen.Frame);
        }
        GetCursorPos(out var at);
        (drawWindows.FirstOrDefault(w => w.Screen.Frame.Contains(new CGPoint(at.X, at.Y))) ?? drawWindows[0]).Activate();
        // The marks stay in sight, above the layer that takes the mouse.
        foreach (var w in marks.Values) w.Raise();
        Marks();
    }

    // MARK: Small things

    private void Callout()
    {
        if (Model.Callout is not { } c) { shownCallout = null; ring?.Leave(); words?.Leave(); return; }
        if (shownCallout == c.Id) return;
        shownCallout = c.Id;
        var screen = Screens.All.FirstOrDefault(s => c.IsOn(s.Frame)) ?? Screens.Main;
        double k = screen.Scale;
        var d = screen.Frame;
        ring?.Leave();
        words?.Leave();
        if (c.Anchor is { } a && a.Width > 4 * k && a.Height > 4 * k)
        {
            // A thin ring around the result.
            var line = Model.AnswerStyle == AnswerStyle.Light ? Theme.Brush(Colors.Black, 0.55) : Theme.Brush(Colors.White, 0.9);
            ring ??= Kept(new SmallWindow(), () => ring = null);
            ring.Put(new Grid
            {
                Children =
                {
                    new Border { BorderBrush = Theme.Brush(Colors.Black, 0.18), BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(9), Margin = new Thickness(5) },
                    new Border { BorderBrush = line, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Margin = new Thickness(6) },
                },
            }, a.InsetBy(-10 * k, -10 * k).Intersection(d));
        }
        if (c.Text.Length == 0) return;
        words ??= Kept(new SmallWindow(), () => words = null);
        const double room = 16; // for its shadow
        ScreenText text;
        CGRect place;
        if (c.Anchor is { } b)
        {
            text = new ScreenText(c.Text, Model.AnswerStyle, isError: c.IsError);
            var size = Measured(text, room, k);
            var below = b.MaxY + 160 * k < d.MaxY;
            var x = Math.Min(Math.Max(b.MidX, d.MinX + 200 * k), d.MaxX - 200 * k);
            place = new CGRect(x - size.Width / 2, below ? b.MaxY + (12 - room) * k : b.MinY - (12 - room) * k - size.Height, size.Width, size.Height);
        }
        else
        {
            // Nothing to point at: upper middle of the screen.
            text = new ScreenText(c.Text, Model.AnswerStyle, size: 16, maxWidth: 520, isError: c.IsError);
            var size = Measured(text, room, k);
            place = new CGRect(d.MidX - size.Width / 2, d.MinY + d.Height * 0.22 - room * k, size.Width, size.Height);
        }
        words.Put(text, place);
    }

    private static CGSize Measured(FrameworkElement e, double room, double scale)
    {
        e.Margin = new Thickness(room);
        // It is in no window yet, whose font it would take.
        TextElement.SetFontFamily(e, Theme.Font);
        e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new CGSize(Math.Ceiling(e.DesiredSize.Width * scale) + 1, Math.Ceiling(e.DesiredSize.Height * scale) + 1);
    }

    private void Preview()
    {
        // (Kitte's own pointer says it better, when it is there.)
        if (Model.Preview is not { } p || Model.AgentCursor is not null && Model.CursorVisible) { shownPreview = null; pulse?.Leave(); return; }
        if (shownPreview == p.Id) return;
        shownPreview = p.Id;
        var k = Screens.Scale(p.Point);
        var view = new ActionPulse(p.Label, p.Symbol);
        var size = Measured(view, 0, k);
        pulse ??= Kept(new SmallWindow(), () => pulse = null);
        pulse.Put(view, new CGRect(p.Point.X - size.Width / 2, p.Point.Y - ActionPulse.Middle * k, size.Width, size.Height));
    }

    private void Target()
    {
        if (Model.ConfirmTarget is not { } p) { target?.Leave(); return; }
        var side = 68 * Screens.Scale(p);
        target ??= Kept(new SmallWindow(), () => target = null);
        target.Put(new Ellipse { Width = 64, Height = 64, Stroke = Theme.Brush("#FF9500"), StrokeThickness = 4, StrokeDashArray = [2, 1.5] },
            new CGRect(p.X - side / 2, p.Y - side / 2, side, side));
    }

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out Spot at);
}

/// <summary>A small thing over the screen that the mouse passes through.</summary>
internal sealed class SmallWindow : KitteWindow
{
    private CGRect wanted;
    private int turn;

    public SmallWindow()
    {
        ClickThrough = true;
        new WindowInteropHelper(this).EnsureHandle();
    }

    public void Put(FrameworkElement view, CGRect place)
    {
        turn++;
        // Geometry goes from left to right; a text has a direction of its own.
        var grow = new ScaleTransform(0.9, 0.9);
        var root = new Grid { FlowDirection = FlowDirection.LeftToRight, Children = { view }, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = grow };
        Content = root;
        wanted = place;
        PlaceAt(place);
        if (!IsVisible) Show();
        PlaceAt(place);
        Opacity = 0;
        var spring = new Spring(0.4, 0.8);
        this.Move(OpacityProperty, 1, new Ease(0.2));
        grow.Move(ScaleTransform.ScaleXProperty, 1, spring);
        grow.Move(ScaleTransform.ScaleYProperty, 1, spring);
    }

    public void Leave()
    {
        if (!IsVisible) return;
        var mine = ++turn;
        this.Move(OpacityProperty, 0, new Ease(0.25), () => { if (turn == mine) { Hide(); Content = null; } });
    }

    /// <summary>(On a display of another scale Windows gives it another size.)</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        AfterScale(() => PlaceAt(wanted));
    }
}

// MARK: - Kitte's pointer

/// <summary>Kitte's own cursor: an arrow with its tip on the target, and a ripple on
/// each click; while Kitte types, a dot. A small window that is moved at the
/// display's rate, and only while it is on its way.</summary>
internal sealed class PointerWindow : KitteWindow
{
    /// <summary>Room around the tip, for the ripple and the shadow.</summary>
    private const double Tip = 30, Side = 72;

    private readonly Grid arrow, dot;
    private readonly ScaleTransform press = new(1, 1);
    private readonly EllipseGeometry wave = new(new Point(Tip, Tip), 3, 3);
    private readonly Path ripple;

    private CGPoint at, target, from;
    private double vx, vy, response, seconds, gone;
    private TimeSpan? last;
    private bool moving;
    private int turn;
    private bool there;

    public PointerWindow()
    {
        ClickThrough = true;
        ripple = new Path { Data = wave, Stroke = Theme.Brush("#6589FF"), StrokeThickness = 2.5, Fill = Theme.Brush("#6589FF", 0.12), Opacity = 0 };

        // A rounded arrowhead with a thick white outline.
        var ink = new LinearGradientBrush(Theme.Hex("#22325A"), Theme.Hex("#101C35"), 45);
        ink.Freeze();
        var shape = CursorArrow.Path(new Rect(0, 0, 19, 19));
        arrow = new Grid
        {
            Width = 19, Height = 19, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Tip, Tip, 0, 0), RenderTransform = press,
            Children =
            {
                // (On a canvas: the outline is larger than the frame, which would cut it.)
                new Canvas { Children = { new Path { Data = shape, Stroke = Brushes.White, StrokeThickness = 6, StrokeLineJoin = PenLineJoin.Round, Effect = Ui.Shadow(8, 3, 0.45, Theme.Ink) } } },
                new Path { Data = shape, Fill = ink },
            },
        };
        dot = new Grid
        {
            Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Tip - 6, Tip - 6, 0, 0), Opacity = 0,
            Children = { new Ellipse { Fill = Brushes.Black, Stroke = Theme.Brush(Colors.White, 0.9), StrokeThickness = 1.5, Effect = Ui.Shadow(5, 0, 0.3) } },
        };
        // Never mirrored: in a right-to-left window the cursor would point the other way.
        Content = new Grid { FlowDirection = FlowDirection.LeftToRight, Children = { ripple, arrow, dot } };
        new WindowInteropHelper(this).EnsureHandle();
    }

    public void Show(CGPoint to, CursorTravel travel, bool writing)
    {
        turn++;
        if (!there)
        {
            there = true;
            at = target = to;
            Put(size: true);
            Opacity = 0;
            if (!IsVisible) Show();
            Put(size: true);
            Raise();
        }
        this.Move(OpacityProperty, 1, new Ease(0.15));
        var quick = new Ease(0.15);
        arrow.Move(OpacityProperty, writing ? 0 : 1, quick);
        dot.Move(OpacityProperty, writing ? 1 : 0, quick);
        if (to == target && moving) return;
        Go(to, travel);
    }

    public void Leave()
    {
        if (!there) return;
        there = false;
        var mine = ++turn;
        this.Move(OpacityProperty, 0, new Ease(0.35), () => { if (turn == mine) { Stop(); Hide(); } });
    }

    /// <summary>A soft ring spreads from the tip, and the arrow is pressed.</summary>
    public void Click()
    {
        if (!there || !Theme.Moves) return;
        wave.RadiusX = wave.RadiusY = 3;
        ripple.Opacity = 1;
        var spread = new Ease(0.55);
        wave.Move(EllipseGeometry.RadiusXProperty, 22, spread);
        wave.Move(EllipseGeometry.RadiusYProperty, 22, spread);
        ripple.Move(OpacityProperty, 0, spread);
        var down = new Spring(0.12, 0.6);
        press.Move(ScaleTransform.ScaleXProperty, 0.86, down);
        press.Move(ScaleTransform.ScaleYProperty, 0.86, down);
        Job.After(0.12, () =>
        {
            var up = new Spring(0.25, 0.55);
            press.Move(ScaleTransform.ScaleXProperty, 1, up);
            press.Move(ScaleTransform.ScaleYProperty, 1, up);
        });
    }

    // MARK: On its way

    private void Go(CGPoint to, CursorTravel travel)
    {
        target = to;
        from = at;
        response = travel.Response;
        seconds = travel.Seconds;
        gone = 0;
        if (!Theme.Moves || response <= 0 && seconds <= 0) { at = to; vx = vy = 0; Stop(); Put(); return; }
        if (response <= 0) vx = vy = 0;
        if (moving) return;
        moving = true;
        last = null;
        CompositionTarget.Rendering += Step;
    }

    private void Stop()
    {
        if (!moving) return;
        moving = false;
        CompositionTarget.Rendering -= Step;
    }

    private void Step(object? sender, EventArgs e) => Frames.Run(() => Picture(e), Stop);

    private void Picture(EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        // (WPF may ask twice for the same frame.)
        if (last == now) return;
        var dt = last is { } before ? Math.Min(0.05, (now - before).TotalSeconds) : 1.0 / 60;
        last = now;
        if (response > 0)
        {
            // A spring that keeps its speed when the target changes on the way.
            double pace = 2 * Math.PI / response, hold = 2 * 0.9 * pace;
            var parts = Math.Max(1, (int)Math.Ceiling(dt / 0.002));
            var h = dt / parts;
            double x = at.X, y = at.Y;
            for (var i = 0; i < parts; i++)
            {
                vx += (pace * pace * (target.X - x) - hold * vx) * h;
                vy += (pace * pace * (target.Y - y) - hold * vy) * h;
                x += vx * h;
                y += vy * h;
            }
            at = new CGPoint(x, y);
            if (at.DistanceTo(target) < 0.4 && Math.Abs(vx) + Math.Abs(vy) < 20) { at = target; vx = vy = 0; Stop(); }
        }
        else
        {
            gone += dt;
            var t = Math.Min(1, gone / seconds);
            // Along a line of writing evenly; over a longer way softly.
            var k = seconds < 0.1 ? t : t * t * (3 - 2 * t);
            at = new CGPoint(from.X + (target.X - from.X) * k, from.Y + (target.Y - from.Y) * k);
            if (t >= 1) { at = target; Stop(); }
        }
        Put();
    }

    private void Put(bool size = false)
    {
        var k = size ? Screens.Scale(at) : UiScale;
        var corner = new CGPoint(at.X - Tip * k, at.Y - Tip * k);
        if (size) PlaceAt(new CGRect(corner, new CGSize(Side * k, Side * k))); else MoveTo(corner);
    }

    /// <summary>On its way to a display of another scale.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        AfterScale(() => { if (there) Put(size: true); });
    }
}

/// <summary>The agent's pointer: a rounded arrowhead without a tail, tip at the
/// top-left corner. Drawn in an 18-unit square scaled to the frame.</summary>
public static class CursorArrow
{
    private static readonly Geometry shape = Ui.Frozen(Geometry.Parse(
        "M0.6,0.3 L16.4,6.7 Q17.3,7.1 16.5,7.5 L10.5,9.1 Q9.4,9.4 9.1,10.5 L7.5,16.5 Q7.1,17.3 6.7,16.4 L0.3,0.6 Q0,0 0.6,0.3 Z"));

    public static Geometry Path(Rect r)
    {
        var k = Math.Min(r.Width, r.Height) / 18;
        var g = shape.Clone();
        g.Transform = new MatrixTransform(k, 0, 0, k, r.X, r.Y);
        g.Freeze();
        return g;
    }
}

// MARK: - Marks

/// <summary>The marks of one kind on one display, in a window the size of what is in it.</summary>
internal sealed class MarksWindow : KitteWindow
{
    private readonly ScreenArea screen;
    private readonly bool live;
    private readonly MarksView view = new();
    private CGRect place;

    public MarksWindow(ScreenArea screen, bool live)
    {
        this.screen = screen;
        this.live = live;
        ClickThrough = true;
        Content = view;
        new WindowInteropHelper(this).EnsureHandle();
    }

    public bool IsDrawing => view.IsDrawing;
    public void Draw(DateTime now) => view.Draw(now);

    /// <summary>False when nothing of it is on this display.</summary>
    public bool Update(IReadOnlyList<Annotation> marks, IReadOnlyDictionary<Guid, MarkClip> clips, IReadOnlyDictionary<Guid, (DateTime Start, double Duration)> schedule, DateTime now)
    {
        var bounds = view.Update(marks, clips, schedule, screen, now);
        if (bounds.IsNull) return false;
        // Whole steps for a line that is still being drawn: the window grows seldom.
        var step = live ? 256 : 1;
        double x0 = Math.Floor(bounds.MinX / step) * step, y0 = Math.Floor(bounds.MinY / step) * step;
        var wanted = new CGRect(x0, y0, Math.Ceiling(bounds.MaxX / step) * step - x0, Math.Ceiling(bounds.MaxY / step) * step - y0).Intersection(screen.Frame);
        if (wanted.IsEmpty) return false;
        if (wanted != place)
        {
            place = wanted;
            view.Origin = new Vector((screen.Frame.MinX - place.MinX) / screen.Scale, (screen.Frame.MinY - place.MinY) / screen.Scale);
            PlaceAt(place);
        }
        if (!IsVisible) { Show(); PlaceAt(place); }
        return true;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        AfterScale(() => PlaceAt(place));
    }
}

/// <summary>Every mark is a visual of its own, in units from the display's corner: a
/// finished one is not drawn again, also when its window grows or it moves.</summary>
internal sealed class MarksView : FrameworkElement
{
    private sealed class Shown(Annotation mark)
    {
        public Annotation Mark { get; } = mark;
        public ContainerVisual Holder { get; } = new();
        public DrawingVisual Line { get; } = new();
        public DrawingVisual Label { get; } = new();
        public PenStroke? Stroke { get; set; }
        public double Progress { get; set; }
        public bool Labelled { get; set; }
        public MarkClip? Clip { get; set; }
        public (DateTime Start, double Duration)? Time { get; set; }
        public CGRect? Spot { get; set; }
    }

    private readonly ContainerVisual root = new();
    private readonly DrawingVisual pencil = new();
    private readonly VisualCollection visuals;
    private readonly List<Shown> shown = [];
    private ScreenArea screen = Screens.Main;

    public MarksView()
    {
        visuals = new VisualCollection(this) { root };
        IsHitTestVisible = false;
        FlowDirection = FlowDirection.LeftToRight;
    }

    public Vector Origin { set => root.Offset = value; }
    public bool IsDrawing { get; private set; }
    protected override int VisualChildrenCount => visuals.Count;
    protected override Visual GetVisualChild(int index) => visuals[index];

    /// <summary>A global point in units from the display's corner.</summary>
    private Point Local(CGPoint p) => new((p.X - screen.Frame.MinX) / screen.Scale, (p.Y - screen.Frame.MinY) / screen.Scale);

    /// <summary>What it takes on the display, in global points.</summary>
    public CGRect Update(IReadOnlyList<Annotation> marks, IReadOnlyDictionary<Guid, MarkClip> clips, IReadOnlyDictionary<Guid, (DateTime Start, double Duration)> schedule, ScreenArea on, DateTime now)
    {
        screen = on;
        foreach (var s in shown.Where(s => !marks.Any(m => ReferenceEquals(m, s.Mark) || m == s.Mark)).ToList()) { root.Children.Remove(s.Holder); shown.Remove(s); }
        foreach (var m in marks)
        {
            if (shown.Any(s => ReferenceEquals(s.Mark, m) || s.Mark == m)) continue;
            var s = new Shown(m);
            if (m.Kind != AnnotationKind.Text) s.Stroke = new PenStroke(new Drawing.Element(m with { Points = m.Points.Select(p => { var l = Local(p); return new CGPoint(l.X, l.Y); }).ToValueList() }));
            s.Holder.Children.Add(s.Line);
            s.Holder.Children.Add(s.Label);
            root.Children.Add(s.Holder);
            shown.Add(s);
        }
        // (The pencil is over all of them.)
        root.Children.Remove(pencil);
        root.Children.Add(pencil);

        var all = CGRect.Null;
        var k = screen.Scale;
        foreach (var s in shown)
        {
            s.Time = schedule.TryGetValue(s.Mark.Id, out var t) ? t : null;
            var clip = clips.TryGetValue(s.Mark.Id, out var c) ? c : MarkClip.None;
            if (clip != s.Clip) Follow(s, clip);
            if (clip.Hidden) continue;
            var drawing = s.Time is { } time && now < time.Start.AddSeconds(time.Duration);
            if (s.Stroke is { } stroke)
            {
                var b = stroke.Element.Bounds;
                // Room for the line's own width, and for the pencil while it draws.
                var room = stroke.Element.Width / 2 + 3 + (drawing ? 46 : 0);
                all = all.Union(new CGRect(screen.Frame.MinX + (b.MinX - room) * k + clip.Offset.Width, screen.Frame.MinY + (b.MinY - room) * k + clip.Offset.Height, (b.Width + 2 * room) * k, (b.Height + 2 * room) * k).Intersection(screen.Frame));
            }
            if (s.Mark is { ByUser: true, Kind: AnnotationKind.Text, Text: { } note } && s.Mark.Points.Count > 0)
            {
                var w = PenStrokes.Words(note, 18, FontWeights.Bold, Brushes.Black);
                CGPoint p = s.Mark.Points[0];
                all = all.Union(new CGRect(p.X, p.Y - w.Height / 2 * k, (w.WidthIncludingTrailingWhitespace + 2) * k, w.Height * k).Intersection(screen.Frame));
            }
            if (s.Spot is { } spot) all = all.Union(spot.InsetBy(-10 * k, -10 * k));
        }
        Draw(now);
        return all;
    }

    /// <summary>Moves with its window, and is cut where another window lies over it.</summary>
    private void Follow(Shown s, MarkClip clip)
    {
        s.Clip = clip;
        var k = screen.Scale;
        s.Holder.Opacity = clip.Hidden ? 0 : 1;
        var off = new Vector(clip.Offset.Width / k, clip.Offset.Height / k);
        s.Line.Offset = off;
        if (clip.Holes.Count == 0) s.Line.Clip = null;
        else
        {
            Geometry seen = new RectangleGeometry(new Rect(0, 0, screen.Frame.Width / k, screen.Frame.Height / k));
            foreach (var h in clip.Holes)
            {
                var corner = Local(h.Origin);
                seen = new CombinedGeometry(GeometryCombineMode.Exclude, seen, new RectangleGeometry(new Rect(corner.X, corner.Y, h.Width / k, h.Height / k)));
            }
            seen.Transform = new TranslateTransform(-off.X, -off.Y);
            seen.Freeze();
            s.Line.Clip = seen;
        }
        s.Spot = s.Mark.ByUser || string.IsNullOrEmpty(s.Mark.Text) ? null : MarkLabel.Spot(s.Mark, clip.Offset, screen);
        if (s.Spot is { } spot && clip.Hides(spot.Center)) s.Spot = null;
        s.Labelled = false;
        using (s.Label.RenderOpen()) { }
    }

    /// <summary>One moment. A stroke that is done stays as it is.</summary>
    public void Draw(DateTime now)
    {
        (Point At, Color Color)? tip = null;
        var busy = false;
        foreach (var s in shown)
        {
            var progress = 1.0;
            if (s.Time is { } t && t.Duration > 0) progress = Math.Clamp((now - t.Start).TotalSeconds / t.Duration, 0, 1);
            if (progress < 1) busy = true;
            if (progress > s.Progress || s.Progress == 0 && progress > 0)
            {
                using var dc = s.Line.RenderOpen();
                if (s.Stroke is { } stroke)
                {
                    var at = PenStrokes.Paint(dc, stroke, progress, Colors.Black);
                    if (progress < 1 && at is { } p) tip = (p + (s.Line.Offset), Theme.Hex(s.Mark.ColorHex));
                }
                else if (s.Mark is { ByUser: true, Text: { } note } && s.Mark.Points.Count > 0)
                {
                    var words = PenStrokes.Words(note, 18, FontWeights.Bold, Theme.Brush(s.Mark.ColorHex));
                    var p = Local(s.Mark.Points[0]);
                    PenStrokes.DrawWords(dc, words, new Point(p.X, p.Y - words.Height / 2));
                }
                s.Progress = progress;
            }
            // A label comes once its mark is drawn.
            if (!s.Labelled && s.Spot is { } spot && (s.Time is not { } due || now >= due.Start.AddSeconds(due.Duration)))
            {
                s.Labelled = true;
                using var dc = s.Label.RenderOpen();
                var corner = Local(spot.Origin);
                MarkLabel.Draw(dc, s.Mark.Text ?? "", s.Mark.ColorHex, new Rect(corner.X, corner.Y, spot.Width / screen.Scale, spot.Height / screen.Scale));
            }
            else if (!s.Labelled && s.Spot is not null) busy = true;
        }
        if (IsDrawing || tip is not null)
        {
            using var pen = pencil.RenderOpen();
            if (tip is { } here) PenStrokes.Pencil(pen, here.At, here.Color);
        }
        IsDrawing = busy;
    }
}

/// <summary>The words that go with a mark: beside it, never on it, always on the screen.</summary>
public static class MarkLabel
{
    private static FormattedText Words(string text, Brush ink) => PenStrokes.Words(text, 15, FontWeights.SemiBold, ink);

    /// <summary>Where it goes (global points): at an arrow's tail, on a text mark's
    /// point, else above the mark, or below it when there is no room.</summary>
    public static CGRect? Spot(Annotation mark, CGSize offset, ScreenArea screen)
    {
        if (mark.Points.Count == 0) return null;
        CGPoint first = mark.Points[0];
        var k = screen.Scale;
        var display = screen.Frame;
        var words = Words(mark.Text ?? "", Brushes.Black);
        double width = (Math.Ceiling(words.WidthIncludingTrailingWhitespace) + 22) * k, height = (Math.Ceiling(words.Height) + 12) * k;
        var box = mark.Bounds.OffsetBy(offset.Width, offset.Height);
        var start = new CGPoint(first.X + offset.Width, first.Y + offset.Height);
        if (!display.Intersects(box.InsetBy(-1, -1))) return null;
        double x, y;
        switch (mark.Kind)
        {
            case AnnotationKind.Text: (x, y) = (start.X, start.Y); break;
            case AnnotationKind.Arrow:
                CGPoint end = mark.Points[^1];
                var across = Math.Abs(end.X - first.X) > Math.Abs(end.Y - first.Y);
                (x, y) = across ? (end.X > first.X ? start.X - width - 8 * k : start.X + 8 * k, start.Y - height / 2)
                    : (start.X - width / 2, end.Y > first.Y ? start.Y - height - 8 * k : start.Y + 8 * k);
                break;
            default:
                x = box.MidX - width / 2;
                y = box.MinY - height - 14 * k;
                if (y < display.MinY + 8 * k) y = box.MaxY + 14 * k;
                break;
        }
        x = Math.Min(Math.Max(x, display.MinX + 8 * k), display.MaxX - width - 8 * k);
        y = Math.Min(Math.Max(y, display.MinY + 8 * k), display.MaxY - height - 8 * k);
        // Not where Kitte's capsule stands.
        var capsule = ScreenCard.CapsuleRoom(screen.Work, k, Surroundings.Spot);
        if (new CGRect(x, y, width, height).Intersects(capsule)) y = Seat.HangsDown(Surroundings.Spot) ? capsule.MaxY : capsule.MinY - height;
        return new CGRect(x, y, width, height);
    }

    public static void Draw(DrawingContext dc, string text, string hex, Rect r)
    {
        // (A shadow without an effect: these are drawn with the marks.)
        for (var i = 3; i >= 1; i--) dc.DrawRoundedRectangle(Theme.Brush(Colors.Black, 0.07), null, new Rect(r.X - i, r.Y - i + 2, r.Width + 2 * i, r.Height + 2 * i), 9 + i, 9 + i);
        dc.DrawRoundedRectangle(Theme.Brush(hex), null, r, 9, 9);
        var words = Words(text, CardView.Luminance(hex) > 0.55 ? Brushes.Black : Brushes.White);
        PenStrokes.DrawWords(dc, words, new Point(r.X + (r.Width - words.WidthIncludingTrailingWhitespace) / 2, r.Y + (r.Height - words.Height) / 2));
    }
}

/// <summary>The X of the mark under the pointer.</summary>
internal sealed class CloseMarkWindow : KitteWindow
{
    public CloseMarkWindow(Action remove)
    {
        Content = new Grid
        {
            Children = { new CircleButton("xmark", Say("הסר את הסימון", "Remove this mark"), Colors.Black.With(0.75), Colors.White, remove, 20, 8) { BorderBrush = Theme.Brush(Colors.White, 0.5), BorderThickness = new Thickness(1) } },
        };
        new WindowInteropHelper(this).EnsureHandle();
    }

    public void At(CGRect place)
    {
        PlaceAt(place);
        if (IsVisible) return;
        Show();
        PlaceAt(place);
    }
}

// MARK: - "Show it something"

/// <summary>Takes the mouse over one whole display while the person draws. It stays as
/// it is meanwhile: the lines are in windows of their own, above it.</summary>
internal sealed class DrawWindow : KitteWindow
{
    public ScreenArea Screen { get; }
    private readonly OverlayModel model;
    private readonly DrawToolbar toolbar;
    private readonly Canvas notes = new();
    private TextNoteField? note;
    private CGPoint? start;

    public DrawWindow(OverlayModel model, ScreenArea screen)
    {
        this.model = model;
        Screen = screen;
        TakesKeyboard = true;
        var surface = new Border { Background = Theme.Brush(Colors.Black, 0.06), Cursor = Cursors.Cross };
        surface.MouseLeftButtonDown += (_, e) => { start = Global(e); surface.CaptureMouse(); Drag(start.Value); };
        surface.MouseMove += (_, e) => { if (start is not null && e.LeftButton == MouseButtonState.Pressed) Drag(Global(e)); };
        surface.MouseLeftButtonUp += (_, e) => { End(Global(e)); surface.ReleaseMouseCapture(); };
        // (Another window took the mouse in the middle of a line.)
        surface.LostMouseCapture += (_, _) => { if (start is not null) { start = null; model.InProgress = null; } };
        toolbar = new DrawToolbar(model) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 28, 0, 0) };
        // Geometry stays left-to-right; only the toolbar's text follows the language.
        Content = new Grid { FlowDirection = FlowDirection.LeftToRight, Children = { surface, notes, toolbar } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; model.EndDrawing(); } };
        new WindowInteropHelper(this).EnsureHandle();
        PlaceAt(screen.Frame);
        Refresh();
    }

    private CGPoint Global(MouseEventArgs e)
    {
        var p = e.GetPosition((IInputElement)Content);
        return new CGPoint(Screen.Frame.MinX + p.X * Screen.Scale, Screen.Frame.MinY + p.Y * Screen.Scale);
    }

    private const string Pink = "#FF2D95";

    private void Drag(CGPoint p)
    {
        if (start is not { } from) return;
        switch (model.Tool)
        {
            case DrawTool.Pen:
                model.InProgress = model.InProgress is { } line ? line with { Points = line.Points.Adding(p) } : new Annotation(AnnotationKind.Freehand, [from, p], colorHex: Pink, byUser: true);
                break;
            case DrawTool.Rect or DrawTool.Circle or DrawTool.Arrow:
                var kind = model.Tool == DrawTool.Rect ? AnnotationKind.Rect : model.Tool == DrawTool.Circle ? AnnotationKind.Circle : AnnotationKind.Arrow;
                model.InProgress = new Annotation(kind, [from, p], colorHex: Pink, byUser: true);
                break;
        }
    }

    private void End(CGPoint p)
    {
        if (start is null) return;
        start = null;
        if (model.Tool == DrawTool.Text) model.TextDraft = (p, "");
        else if (model.InProgress is { } mark) model.UserMarks = model.UserMarks.Adding(mark);
        model.InProgress = null;
    }

    public void Refresh()
    {
        toolbar.Refresh();
        if (model.TextDraft is { } draft && Screen.Frame.Contains(draft.Point))
        {
            if (note?.Point == draft.Point) return;
            notes.Children.Clear();
            note = new TextNoteField(model, draft.Point);
            var x = (draft.Point.X - Screen.Frame.MinX) / Screen.Scale;
            Canvas.SetLeft(note, Math.Min(x, Screen.Frame.Width / Screen.Scale - TextNoteField.Wide - 8));
            Canvas.SetTop(note, (draft.Point.Y - Screen.Frame.MinY) / Screen.Scale - 15);
            notes.Children.Add(note);
        }
        else if (note is not null) { notes.Children.Clear(); note = null; }
    }
}

public sealed class DrawToolbar : Border
{
    private readonly OverlayModel model;
    private readonly Dictionary<DrawTool, PlainButton> tools = [];
    private readonly SolidButton clear;

    public DrawToolbar(OverlayModel model)
    {
        this.model = model;
        var ink = Theme.IsDark ? Colors.White : Colors.Black;
        FlowDirection = Theme.Direction;
        Background = Theme.Brush(Theme.IsDark ? Theme.Hex("#1C1C1E") : Colors.White);
        BorderBrush = Theme.Brush(ink, 0.12);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(22);
        Padding = new Thickness(18, 7, 10, 7);
        TextElement.SetForeground(this, Theme.Brush(ink));
        foreach (var tool in DrawTools.All)
            tools[tool] = new PlainButton(Picture(tool, Theme.Brush(ink)), tool.Title(), () => model.Tool = tool) { Width = 28, Height = 28, Radius = new CornerRadius(14) };
        clear = new SolidButton(Say("נקה", "Clear"), () => model.UserMarks = [], ink: ink);
        var line = Theme.Brush(ink, 0.2);
        Rectangle Divider() { var d = Ui.Divider(line, down: true); d.Height = 20; return d; }
        Child = Ui.Row(8,
        [
            Ui.Text(Say("סמן על המסך כדי להראות לעוזר", "Mark the screen to show Kitte something"), 13, weight: FontWeights.Medium, lines: 1), Divider(),
            .. tools.Values, Divider(), clear,
            new SolidButton(Say("סיום", "Done"), model.EndDrawing, SolidButton.Blue) { IsDefault = true },
        ]);
        Refresh();
    }

    /// <summary>The tools draw their own pictures: Windows' icon font has no rectangle, circle or slanted arrow of this kind.</summary>
    private static FrameworkElement Picture(DrawTool tool, Brush ink) => tool switch
    {
        DrawTool.Pen => Theme.Icon("pencil", 14, ink),
        DrawTool.Text => Ui.Text("Aa", 13, ink, FontWeights.SemiBold, lines: 1),
        _ => new Path
        {
            Data = Geometry.Parse(tool switch { DrawTool.Rect => "M1,3 H15 V13 H1 Z", DrawTool.Circle => "M8,1 A7,7 0 1 1 7.99,1 Z", _ => "M2,14 L14,2 M6,2 H14 V10" }),
            Stroke = ink, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 16, Height = 16, FlowDirection = FlowDirection.LeftToRight,
        },
    };

    public void Refresh()
    {
        foreach (var (tool, button) in tools)
        {
            var on = model.Tool == tool;
            button.Background = on ? Theme.Brush(Theme.Blue, 0.25) : Ui.AlmostClear;
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, on ? Say("נבחר", "Selected") : "");
        }
        clear.IsEnabled = model.UserMarks.Count > 0;
    }
}

internal sealed class TextNoteField : Border
{
    public const double Wide = 220;
    public CGPoint Point { get; }

    public TextNoteField(OverlayModel model, CGPoint point)
    {
        Point = point;
        Width = Wide;
        Background = Brushes.White;
        BorderBrush = Theme.Brush(Theme.Blue);
        BorderThickness = new Thickness(1.5);
        CornerRadius = new CornerRadius(7);
        Padding = new Thickness(6, 5, 6, 5);
        var field = new TypingBox(13, 1, Brushes.Black, Theme.Brush(Colors.Black, 0.5)) { Hint = Say("כתוב הערה…", "Write a note…") };
        Child = field;
        Loaded += (_, _) => field.TakeCursor();
        field.Submitted += () =>
        {
            if (field.Text.Length > 0) model.UserMarks = model.UserMarks.Adding(new Annotation(AnnotationKind.Text, [point], text: field.Text, colorHex: "#FF2D95", byUser: true));
            model.TextDraft = null;
        };
        field.Escaped += () => model.TextDraft = null;
    }
}

// MARK: - Words on the screen

/// <summary>Text drawn straight on the screen: white on black, black on white, or bare
/// text with a shadow that reads on any background.</summary>
public sealed class ScreenText : Grid
{
    public ScreenText(string text, AnswerStyle style, double size = 15, double maxWidth = 380, int lineLimit = 12, bool isError = false)
    {
        var bare = style == AnswerStyle.Bare;
        FlowDirection = text.IsHebrew() ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;
        var ink = isError ? Theme.Hex(style == AnswerStyle.Light ? "#C62828" : "#FF6B6B") : style == AnswerStyle.Light ? Colors.Black : Colors.White;
        var words = Ui.Text("", size, Theme.Brush(ink), bare ? FontWeights.SemiBold : FontWeights.Medium, lineLimit);
        words.TextWrapping = TextWrapping.Wrap;
        words.MaxWidth = maxWidth;
        words.Margin = bare ? new Thickness(2, 1, 2, 1) : new Thickness(12, 8, 12, 8);
        words.Inlines.AddRange(Inlines(text, size));
        if (bare) words.Effect = Ui.Shadow(6, 1, 0.9);
        else
        {
            var light = style == AnswerStyle.Light;
            var box = Ui.Box(null, Theme.Brush(light ? Colors.White : Colors.Black, light ? 0.96 : 0.86), 12, stroke: Theme.Brush(light ? Colors.Black : Colors.White, light ? 0.08 : 0.1));
            box.Effect = Ui.Shadow(14, 3, 0.24);
            Children.Add(box);
        }
        Children.Add(words);
    }

    private static readonly Regex headings = new(@"(?m)^#{1,6}\s*", RegexOptions.CultureInvariant), marks = new(@"(?m)^\s*[-*]\s+", RegexOptions.CultureInvariant),
        inline = new(@"\*\*(?<bold>.+?)\*\*|(?<![\w_])__(?<bold2>.+?)__(?![\w_])|`(?<code>[^`]+)`|\[(?<link>[^\]\n]+)\]\([^)\s]+\)|~~(?<gone>.+?)~~|\*(?!\s)(?<slant>[^*\n]+?)(?<!\s)\*|(?<![\w_])_(?!\s)(?<slant2>[^_\n]+?)(?<!\s)_(?![\w_])", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>One piece of a text, and how it is written.</summary>
    public sealed record Piece(string Text, bool Bold = false, bool Slanted = false, bool Code = false, bool Struck = false);

    /// <summary>Inline Markdown (bold, code, links shown as text); headings and list marks dropped.</summary>
    public static IReadOnlyList<Piece> Attributed(string text)
    {
        var cleaned = marks.Replace(headings.Replace(text, ""), "• ").RtlLines();
        var pieces = new List<Piece>();
        Split(cleaned, new Piece(""), pieces);
        return pieces;
    }

    private static void Split(string text, Piece look, List<Piece> into)
    {
        var at = 0;
        foreach (Match m in inline.Matches(text))
        {
            if (m.Index > at) into.Add(look with { Text = text[at..m.Index] });
            at = m.Index + m.Length;
            if (m.Groups["code"] is { Success: true } code) into.Add(look with { Text = code.Value, Code = true });
            else if (m.Groups["bold"] is { Success: true } b) Split(b.Value, look with { Bold = true }, into);
            else if (m.Groups["bold2"] is { Success: true } b2) Split(b2.Value, look with { Bold = true }, into);
            else if (m.Groups["link"] is { Success: true } link) Split(link.Value, look, into);
            else if (m.Groups["gone"] is { Success: true } gone) Split(gone.Value, look with { Struck = true }, into);
            else if (m.Groups["slant"] is { Success: true } s) Split(s.Value, look with { Slanted = true }, into);
            else if (m.Groups["slant2"] is { Success: true } s2) Split(s2.Value, look with { Slanted = true }, into);
        }
        if (at < text.Length) into.Add(look with { Text = text[at..] });
    }

    private static readonly FontFamily fixedWidth = new("Cascadia Mono, Consolas");
    public static FontFamily FixedWidth => fixedWidth;

    /// <summary>The same as pieces of a WPF text.</summary>
    public static IReadOnlyList<Inline> Inlines(string text, double size) =>
    [
        .. Attributed(text).Select(p =>
        {
            var run = new Run(p.Text);
            if (p.Bold) run.FontWeight = FontWeights.Bold;
            if (p.Slanted) run.FontStyle = FontStyles.Italic;
            if (p.Struck) run.TextDecorations = TextDecorations.Strikethrough;
            if (p.Code) { run.FontFamily = fixedWidth; run.FontSize = size * 0.94; }
            return run;
        }),
    ];
}

public static class ReadingDirection
{
    public static bool IsHebrew(this string s) { foreach (var c in s) if (c is >= '\u0590' and <= '\u05FF') return true; return false; }

    private static readonly Regex sign = new(@"([A-Za-z0-9""')\]])([,.;:!?])(\s+)(?=[""'(\[]*[\u0590-\u05FF])", RegexOptions.CultureInvariant);

    /// <summary>Every line with Hebrew in it reads right to left, even when it starts
    /// with an English word ("Outlook פתוח"): a right-to-left mark (U+200F)
    /// at its start sets the line's direction, which would otherwise follow
    /// its first letter and scramble the order.</summary>
    public static string RtlLines(this string s)
    {
        if (!s.IsHebrew()) return s;
        return s.Split('\n').Select(l =>
        {
            if (!l.IsHebrew()) return l;
            // English curly quotes do not turn around in Hebrew: plain ones do.
            l = l.With("“", "\"").With("”", "\"");
            // A comma, colon or full stop right after English or a number
            // belongs to the Hebrew sentence, not to the English words next to it.
            l = sign.Replace(l, "$1$2\u200F$3");
            return l.Starts("\u200F") ? l : Languages.Mark + l;
        }).Joined("\n");
    }
}

/// <summary>Where Kitte is about to act, when its own pointer is turned off.</summary>
internal sealed class ActionPulse : Canvas
{
    /// <summary>The place itself, from the top.</summary>
    public const double Middle = 38;

    public ActionPulse(string label, string symbol)
    {
        var ink = Theme.IsDark ? Brushes.White : Brushes.Black;
        var words = Ui.Row(5, Theme.Icon(symbol, 12, ink), Ui.Text(label, 12, ink, FontWeights.Medium, lines: 1));
        var tag = Ui.Box(words, Theme.Brush(Theme.IsDark ? Theme.Hex("#1C1C1E") : Colors.White, 0.97), 12, new Thickness(8, 4, 8, 4), Theme.Brush(Theme.IsDark ? Colors.White : Colors.Black, 0.12));
        tag.FlowDirection = Theme.Direction;
        TextElement.SetFontFamily(tag, Theme.Font);
        tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Width = Math.Max(76, tag.DesiredSize.Width);
        Height = Middle + 24 + tag.DesiredSize.Height;
        FlowDirection = FlowDirection.LeftToRight;
        var center = new Point(Width / 2, Middle);
        var wave = new EllipseGeometry(center, 12, 12);
        var ring = new Path { Data = wave, Stroke = Theme.Brush(Theme.Blue), StrokeThickness = 3 };
        Children.Add(ring);
        Children.Add(new Path { Data = new EllipseGeometry(center, 6, 6), Fill = Theme.Brush(Theme.Blue, 0.85) });
        SetLeft(tag, (Width - tag.DesiredSize.Width) / 2);
        SetTop(tag, Middle + 22);
        Children.Add(tag);
        if (!Theme.Moves) return;
        // It is there for a second and a half, and so is its movement.
        DoubleAnimation Way(double from, double to) => new(from, to, TimeSpan.FromSeconds(0.9)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, RepeatBehavior = new RepeatBehavior(2) };
        wave.BeginAnimation(EllipseGeometry.RadiusXProperty, Way(12, 35));
        wave.BeginAnimation(EllipseGeometry.RadiusYProperty, Way(12, 35));
        ring.BeginAnimation(OpacityProperty, Way(1, 0));
    }
}
