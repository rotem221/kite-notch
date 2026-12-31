using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Kitte.App;

/// <summary>The cards on the screen, one small window each, so the user can select
/// their text, drag them anywhere, pin them, make the text bigger or
/// smaller, copy and close them.</summary>
public sealed class CardWindows
{
    /// <summary>Look used when the model leaves background and colours out.</summary>
    public AnswerStyle Style { get; set; } = AnswerStyle.Dark;
    /// <summary>Colours the user asked for (through the agent); null = from the style.</summary>
    public string? DefaultBackground { get; set; }
    public string? DefaultText { get; set; }
    /// <summary>True while a task runs: the agent's own clicks and keys must not close cards.</summary>
    public Func<bool> IsBusy { get; set; } = () => false;
    /// <summary>Called when a card with a ring closes (the ring lives in the overlay).</summary>
    public Action<string> OnClose { get; set; } = _ => { };

    private readonly Dictionary<string, CardPanel> panels = new(StringComparer.Ordinal);
    private IDisposable? monitor;
    /// <summary>The last drawings, whole: one can be saved after it was closed.</summary>
    private List<ScreenCard> drawings = [];

    public bool IsEmpty => panels.Count == 0;

    public void Show(ScreenCard shown)
    {
        var card = shown with { };
        card.BackgroundHex ??= DefaultBackground;
        if (card.TextHex is null && card.BackgroundHex == DefaultBackground) card.TextHex = DefaultText;
        if (card.Picture?.Complete == true)
        {
            drawings.RemoveAll(d => d.Id == card.Id);
            drawings = [.. drawings.TakeLast(7), card];
        }
        // A few words never land on a drawing: they come under it.
        if (card.Id == "brief" && panels.Values.FirstOrDefault(p => p.State.Card.Picture is not null && p.IsVisible) is { } sheet)
        {
            var room = CardView.Room * sheet.UiScale;
            card.Placement = new CardPlacement.Near(sheet.Place.InsetBy(room, room));
        }
        // (One that is on its way out cannot take new words: a new one does.)
        if (panels.TryGetValue(card.Id, out var open) && !open.IsClosing) open.Update(card, Style);
        else
        {
            var panel = new CardPanel(card, Style);
            panel.OnClose = id => Closed(id, panel);
            panels[card.Id] = panel;
            panel.Present();
        }
        InstallMonitor();
    }

    /// <summary>How long the pen still needs for what is on the screen.</summary>
    public double DrawingLeft => panels.Values.Where(p => p.State.Drawing).Select(p => p.State.Plan.End - PenClock.Now).DefaultIfEmpty(0).Max();

    /// <summary>A drawing as it is now, where the user has it (null: the last one).</summary>
    public ScreenCard? Drawn(string? id)
    {
        if ((id is null ? drawings.LastOrDefault() : drawings.LastOrDefault(d => d.Id == id)) is not { } last) return null;
        return panels.TryGetValue(last.Id, out var panel) && !panel.IsClosing && panel.State.Card.Picture == last.Picture ? panel.State.Card : last;
    }

    /// <summary>Saves a drawing (null: the last one) as a picture file, and gives its path.</summary>
    public Outcome<string, DrawingFile.SaveError> Save(string? id, string? name, string? folder)
    {
        var card = id is null ? drawings.LastOrDefault() : drawings.LastOrDefault(d => d.Id == id);
        if (card is null)
            return Outcome<string, DrawingFile.SaveError>.Failure(new(drawings.Count == 0 ? "There is no drawing to save." : $"No drawing \"{id}\". Drawings: {drawings.Select(d => d.Id).Joined(", ")}."));
        var result = DrawingPicture.Save(card, name, folder);
        if (result.Ok && panels.TryGetValue(card.Id, out var panel)) panel.State.Saved = result.Value;
        return result;
    }

    public void Close(string? id)
    {
        if (id is null) foreach (var p in panels.Values.ToList()) p.Dismiss();
        else if (panels.TryGetValue(id, out var panel)) panel.Dismiss();
    }

    /// <summary>Moves any card that covers <paramref name="point"/> (global) out of the agent's way.</summary>
    public void Avoid(CGPoint point)
    {
        foreach (var p in panels.Values) if (p.Covers(point)) p.MoveAway(point);
    }

    /// <summary>The cards on the screen, for the brain (the status line is not one of its blocks).</summary>
    public IReadOnlyList<ScreenCardInfo> Infos =>
        [.. panels.Values.Where(p => p.IsVisible && p.State.Card.Id != "status").Select(p => new ScreenCardInfo(p.State.Card.Id, p.State.Card.Text, p.Place, IsDrawing: p.State.Card.Picture is not null))];

    /// <summary>Moves a card, its content kept (with the dashed "picked up" look).</summary>
    public bool Move(string id, CardPlacement to)
    {
        if (!panels.TryGetValue(id, out var panel) || !panel.IsVisible) return false;
        panel.Move(to);
        return true;
    }

    /// <summary>Global frames of the cards on the screen.</summary>
    public IReadOnlyDictionary<string, CGRect> Frames => panels.ToDictionary(p => p.Key, p => p.Value.Place, StringComparer.Ordinal);

    /// <summary>Closes the cards the user has not pinned or moved.</summary>
    public void CloseLoose()
    {
        foreach (var p in panels.Values.Where(p => p.IsLoose).ToList()) p.Dismiss();
    }

    private void Closed(string id, CardPanel panel)
    {
        // Another card has its place already.
        if (!panels.TryGetValue(id, out var now) || now != panel) return;
        panels.Remove(id);
        OnClose(id);
        if (panels.Count > 0) return;
        monitor?.Dispose();
        monitor = null;
    }

    /// <summary>A click elsewhere or Esc closes loose cards (not while the agent works:
    /// its own clicks would close them).</summary>
    private void InstallMonitor() => monitor ??= UserInput.Listen(e =>
    {
        var isEscape = e is { Kind: HandKind.KeyDown, Key: 0x1B };
        if (!isEscape && e.Kind is not (HandKind.LeftDown or HandKind.RightDown) || IsBusy()) return;
        foreach (var p in panels.Values.Where(p => p.IsLoose && PenClock.Now - p.ShownAt > 0.6).ToList()) p.Dismiss();
    });
}

/// <summary>What a card shows, and how. Its view follows it.</summary>
public sealed class CardState : Observable
{
    public ScreenCard Card { get => card; set => Set(ref card, value); }
    private ScreenCard card;
    public AnswerStyle Style { get => style; set => Set(ref style, value); }
    private AnswerStyle style;
    public double Scale { get => scale; set => Set(ref scale, value); }
    private double scale = 1;
    public bool Pinned { get => pinned; set => Set(ref pinned, value); }
    private bool pinned;
    public bool Hovering { get => hovering; set => Set(ref hovering, value); }
    private bool hovering;
    public bool Copied { get => copied; set => Set(ref copied, value); }
    private bool copied;
    /// <summary>Kitte is moving the card: a marching dashed frame while it glides.</summary>
    public bool Moving { get => moving; set => Set(ref moving, value); }
    private bool moving;
    /// <summary>When each stroke of the card's drawing is drawn, and whether the pen is at it.</summary>
    public PenPlan Plan { get; set; } = new();
    public bool Drawing { get => drawing; set => Set(ref drawing, value); }
    private bool drawing;
    /// <summary>(A fixed moment of the drawing, for pictures of it.)</summary>
    public double? Moment { get => moment; set => Set(ref moment, value); }
    private double? moment;
    private Job? penTask;
    /// <summary>Where the drawing was saved: its button then shows the file.</summary>
    public string? Saved { get => saved; set => Set(ref saved, value); }
    private string? saved;
    /// <summary>Drives the open / close spring (scale, fade).</summary>
    public bool Shown { get => shown; set => Set(ref shown, value); }
    private bool shown;

    public CardState(ScreenCard card, AnswerStyle style)
    {
        this.card = card;
        this.style = style;
        DrawOn();
    }

    /// <summary>Gives the pen what the drawing has now (more of it may still be written).</summary>
    /// <param name="after">The picture that was there, when this is a correction of it.</param>
    /// <param name="now">On <see cref="PenClock"/>.</param>
    public void DrawOn(Drawing? after = null, double? now = null)
    {
        if (Card.Picture is not { } picture) return;
        var at = now ?? PenClock.Now;
        // (The pen goes by what is seen: units of a window, not pixels.)
        var k = Card.PictureSize.Width / picture.Box.Width / Screens.Scale(Card.Display.Center);
        double[] lengths = [.. picture.Elements.Select(e => e.Length * k)];
        // (After a correction only what is new in it is drawn, and what the pen had not come to.)
        if (Card.Pen is { } pen) Plan = new PenPlan(lengths, pen, at, instant: !Theme.Moves, before: Drawing ? Plan : null, was: after is null ? null : picture.Was(after, pen));
        else Plan.Take(lengths, at, complete: picture.Complete, instant: !Theme.Moves);
        Drawing = Card.Pen is null || Plan.End > at;
        penTask?.Cancel();
        // Finished; or nothing more came for a while (the brain broke off).
        penTask = Job.After(Math.Max(0, Plan.End - at + (picture.Complete ? 0.15 : 12)), () => Drawing = false);
    }
}

public sealed partial class CardPanel : KitteWindow
{
    public CardState State { get; }
    public Action<string> OnClose { get; set; } = _ => { };
    /// <summary>On <see cref="PenClock"/>.</summary>
    public double ShownAt { get; private set; } = PenClock.Now;
    public bool IsClosing { get; private set; }
    private readonly CardView view;
    private readonly WindowGlide slide;
    private readonly DispatcherTimer timer;
    private double remaining;
    private bool placing;
    private int ticks;

    public CardPanel(ScreenCard card, AnswerStyle style)
    {
        State = new CardState(card, style);
        remaining = card.Seconds;
        view = new CardView(State, new CardView.Actions
        {
            Close = Dismiss,
            TogglePin = () => State.Pinned = !State.Pinned,
            Bigger = () => Rescale(1.15),
            Smaller = () => Rescale(1 / 1.15),
            Copy = Copy,
            Save = Save,
            SizeChanged = FitKeepingTop,
        });
        Content = view;
        slide = new WindowGlide(this);
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(0.25) };
        timer.Tick += (_, _) => Tick();
        State.Follow(StartTimer, nameof(CardState.Pinned));
        new WindowInteropHelper(this).EnsureHandle();
        PreviewMouseLeftButtonDown += Pressed;
        PreviewMouseMove += Dragged;
        PreviewMouseLeftButtonUp += (_, _) => Released();
        LostMouseCapture += (_, _) => hold = null;
        PreviewMouseRightButtonDown += (_, e) => e.Handled = true;
        PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; Menu(); };
        PreviewMouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            e.Handled = true;
            Rescale(e.Delta > 0 ? 1.15 : 1 / 1.15);
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } };
        Deactivated += (_, _) => TakesKeyboard = false;
        Closed += (_, _) => view.Dispose();
    }

    /// <summary>Closes on a click elsewhere: not pinned, not moved, and not meant to
    /// stay until closed (seconds 0).</summary>
    public bool IsLoose => !State.Pinned && State.Card.Seconds > 0;

    // MARK: What the person does with it

    private void Copy()
    {
        try { Clipboard.SetDataObject(State.Card.Text, true); }
        // (Another program holds the clipboard at this moment.)
        catch (ExternalException) { System.Media.SystemSounds.Beep.Play(); return; }
        State.Copied = true;
        Job.After(1.2, () => State.Copied = false);
    }

    private void Save()
    {
        if (State.Saved is { } path && File.Exists(path))
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""))?.Dispose(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { System.Media.SystemSounds.Beep.Play(); }
            return;
        }
        var result = DrawingPicture.Save(State.Card, name: null, folder: null);
        if (result.Ok) State.Saved = result.Value;
        else System.Media.SystemSounds.Beep.Play();
    }

    private void Menu()
    {
        var menu = new NativeMenu();
        if (State.Card.Text.Length > 0) menu.Add(Say("העתק", "Copy"), Copy);
        if (State.Card.Picture?.Complete == true) menu.Add(State.Saved is null ? Say("שמור כתמונה", "Save as a Picture") : Say("הצג בתיקייה", "Show in Folder"), Save);
        menu.Add(Say("השאר על המסך", "Keep on the Screen"), () => State.Pinned = !State.Pinned, State.Pinned).Line()
            .Add(Say("גדול יותר", "Bigger"), () => Rescale(1.15)).Add(Say("קטן יותר", "Smaller"), () => Rescale(1 / 1.15)).Line()
            .Add(Say("סגור", "Close"), Dismiss).Show(this);
    }

    // Held anywhere but on its words and buttons, it is dragged.

    private (CGPoint Mouse, CGPoint Corner, bool Went)? hold;

    private void Pressed(object sender, MouseButtonEventArgs e)
    {
        for (var o = e.OriginalSource as DependencyObject; o is not null && o != this; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o is System.Windows.Controls.Primitives.ButtonBase) return;
        if (view.IsOnWords(e))
        {
            // Words are being selected: Ctrl+C has to reach them.
            TakesKeyboard = true;
            Activate();
            return;
        }
        if (!Native.GetCursorPos(out var at)) return;
        e.Handled = true;
        hold = (at.Cg, Place.Origin, false);
        CaptureMouse();
    }

    private void Dragged(object sender, MouseEventArgs e)
    {
        if (hold is not { } h || !Native.GetCursorPos(out var at)) return;
        if (!h.Went && at.Cg.DistanceTo(h.Mouse) < 3 * UiScale) return;
        if (!h.Went)
        {
            slide.Stop();
            State.Moving = placing = false; // (its end, which says so, does not come any more)
            hold = h with { Went = true };
            State.Pinned = true; // the user moved it: it stays
        }
        MoveTo(new CGPoint(h.Corner.X + at.X - h.Mouse.X, h.Corner.Y + at.Y - h.Mouse.Y));
    }

    private void Released()
    {
        if (hold is not null) { hold = null; ReleaseMouseCapture(); return; }
        // Pressed on words without selecting any: the keyboard goes back.
        if (IsActive) MainActor.Post(() => { if (IsActive && !view.HasSelection) Kitte.App.Foreground.GiveBack(); });
    }

    // MARK: Coming, changing, moving

    public void Present()
    {
        State.Shown = false;
        PutInPlace();
        Show();
        PutInPlace();
        MainActor.Post(() => State.Shown = true);
        StartTimer();
    }

    public void Update(ScreenCard card, AnswerStyle style)
    {
        var moved = State.Pinned;
        var old = State.Card;
        // Another picture in the same place is drawn from its first stroke.
        if (card.Pen is null && card.Picture is { } now && old.Picture is { } before && !(now.Elements.Count >= before.Elements.Count && now.Elements.Take(before.Elements.Count).SequenceEqual(before.Elements)))
            State.Plan = new PenPlan();
        if (card.Picture != old.Picture) State.Saved = null;
        State.Card = card;
        State.Style = style;
        State.DrawOn(after: old.Picture);
        view.Refresh();
        remaining = card.Seconds;
        ShownAt = PenClock.Now;
        StartTimer();
        // The same sheet with more strokes on it: it stays where it is.
        if (card.Picture is not null && old.Picture is not null && card.PictureSize == old.PictureSize && card.Text == old.Text && card.Placement == old.Placement) return;
        if (moved) FitKeepingTop(); else PutInPlace();
    }

    public void Move(CardPlacement placement)
    {
        State.Card = State.Card with { Placement = placement };
        State.Pinned = false;
        remaining = Math.Max(remaining, 8); // time to read it in its new place
        PutInPlace();
        StartTimer();
    }

    private void Rescale(double f)
    {
        State.Scale = Math.Min(4, Math.Max(0.5, State.Scale * f));
        State.Pinned = true;
        view.Refresh();
        FitKeepingTop();
    }

    // MARK: Placement (global points)

    private ScreenArea Screen => Screens.Of(State.Card.Display);

    public bool Covers(CGPoint p) => IsVisible && Place.InsetBy(-28 * UiScale, -28 * UiScale).Contains(p);

    /// <summary>Kitte takes the card and moves it, so the user sees it happen: a dashed
    /// frame runs around it, it glides to the new place, the frame lets go.</summary>
    private void GlideTo(CGPoint origin)
    {
        placing = true;
        State.Moving = true;
        Job.After(0.35, () =>
        {
            // (Taken by the user, or closed, meanwhile.)
            if (IsClosing || hold is not null) { State.Moving = placing = false; return; }
            slide.Go(origin, 0.5, () => Job.After(0.3, () => State.Moving = placing = false));
        });
    }

    /// <summary>Slides the card to the free corner farthest from <paramref name="from"/> on its display.</summary>
    public void MoveAway(CGPoint from)
    {
        var size = Place.Size;
        var k = Screen.Scale;
        var d = Screen.Work;
        double m = 8 * k, top = 20 * k, bottom = 52 * k;
        CGPoint[] spots =
        [
            new(d.MinX + m, d.MinY + top), new(d.MaxX - size.Width - m, d.MinY + top),
            new(d.MinX + m, d.MaxY - size.Height - bottom), new(d.MaxX - size.Width - m, d.MaxY - size.Height - bottom),
        ];
        var best = spots.MaxBy(p => new CGRect(p, size).Center.DistanceTo(from));
        // (The action follows at once: out of its way first, and nicely only when there is time.)
        slide.Stop();
        GlideTo(best);
    }

    private CGSize Fitting()
    {
        view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var k = Screen.Scale;
        return new CGSize(Math.Ceiling(view.DesiredSize.Width * k), Math.Ceiling(view.DesiredSize.Height * k));
    }

    private void PutInPlace()
    {
        var size = Fitting();
        var card = State.Card;
        var screen = Screen;
        double k = screen.Scale, margin = 16 * k;
        // The whole display for what is in the middle, without the taskbar for what is at an edge.
        CGRect d = card.Display, free = screen.Work;
        // Where Kitte's capsule and its message are, nothing is put.
        var capsule = ScreenCard.CapsuleRoom(free, k, Surroundings.Spot);
        CGPoint origin;
        switch (card.Placement)
        {
            case CardPlacement.Near(var r):
                var x = r.MidX - size.Width / 2;
                bool Fits(CGPoint p) => p.Y > free.MinY && p.Y + size.Height < free.MaxY && !new CGRect(p, size).Intersects(capsule);
                CGPoint below = new(x, r.MaxY + 10 * k), above = new(x, r.MinY - 10 * k - size.Height);
                if (Fits(below)) origin = below;
                else if (Fits(above)) origin = above;
                else if (r.MaxX + 14 * k + size.Width < d.MaxX) origin = new(r.MaxX + 14 * k, r.MidY - size.Height / 2);
                else origin = new(r.MinX - 14 * k - size.Width, r.MidY - size.Height / 2);
                break;
            case CardPlacement.At(var p):
                origin = new(p.X - CardView.Room * k, p.Y - CardView.Room * k);
                break;
            default:
                var cx = d.MidX - size.Width / 2;
                var place = card.Placement is CardPlacement.Place(var named) ? named : ScreenCard.Place.Top;
                origin = place switch
                {
                    // A short reply: plain words a little lower.
                    ScreenCard.Place.Top when card.Id == "brief" => new(cx, d.MinY + d.Height * 0.22),
                    ScreenCard.Place.Center => new(cx, d.MidY - size.Height / 2),
                    ScreenCard.Place.Bottom => new(cx, Surroundings.Spot == Seat.Usual ? capsule.MinY - size.Height : free.MaxY - size.Height - margin),
                    ScreenCard.Place.TopLeft => new(free.MinX + margin, free.MinY + 20 * k),
                    ScreenCard.Place.TopRight => new(free.MaxX - size.Width - margin, free.MinY + 20 * k),
                    ScreenCard.Place.BottomLeft => new(free.MinX + margin, free.MaxY - size.Height - margin),
                    ScreenCard.Place.BottomRight => new(free.MaxX - size.Width - margin, free.MaxY - size.Height - margin),
                    _ => new(cx, d.MinY + d.Height * 0.12),
                };
                break;
        }
        // Out of the way of the window in use (and of what it points at):
        // beside it, not on top of it.
        // (A few words of "brief" stay where they were put, for a moment.)
        if (card.Placement is not CardPlacement.At && card.Id != "brief")
        {
            List<CGRect> avoid = [];
            if (card.Placement is CardPlacement.Near(var r))
            {
                avoid.Add(r.InsetBy(-8 * k, -8 * k));
                if (WindowLookup.Window(r.Center) is { } w) avoid.Add(w);
            }
            else if (card.Id != "status" && WindowLookup.WindowInUse() is { } w) avoid.Add(w);
            var fills = avoid.Any(a => a.Width >= d.Width * 0.92 && a.Height >= d.Height * 0.75);
            avoid = avoid.Where(a => a.Intersects(d) && a.Width < d.Width * 0.92).ToList();
            // The window in use fills the screen: no free side. The answer
            // comes out over the page's top (its header), not over what is
            // being worked on.
            if (fills && card.Id != "status") origin = new(d.MidX - size.Width / 2, d.MinY + 64 * k);
            else if (avoid.Count > 0) origin = FreeSpot.Origin(size, d, [.. avoid, capsule], origin, scale: k);
        }
        if (card.Placement is CardPlacement.At)
        {
            // Where it was asked for, as long as all of it is on the screen.
            var m = CardView.Room * k;
            origin = new(Math.Min(Math.Max(origin.X, d.MinX - m), d.MaxX - size.Width + m), Math.Min(Math.Max(origin.Y, d.MinY - m), d.MaxY - size.Height + m));
        }
        else
            origin = new(Math.Min(Math.Max(origin.X, free.MinX + 8 * k), free.MaxX - size.Width - 8 * k), Math.Max(Math.Min(origin.Y, free.MaxY - size.Height - 8 * k), free.MinY + 8 * k));
        // The capsule at the top: the card comes under it.
        if (card.Placement is not CardPlacement.At && Seat.HangsDown(Surroundings.Spot) && new CGRect(origin, size).Intersects(capsule) && capsule.MaxY + size.Height <= free.MaxY) origin = new(origin.X, capsule.MaxY);
        var now = Place;
        if (IsVisible && State.Shown && !placing && origin.DistanceTo(now.Origin) > 40 * k)
        {
            PlaceAt(new CGRect(now.Origin, size));
            GlideTo(origin);
        }
        else
        {
            if (slide.IsMoving) { slide.Stop(); State.Moving = placing = false; }
            PlaceAt(new CGRect(origin, size));
        }
    }

    /// <summary>Every second: when the window in use now lies over the bubble (it
    /// moved, or another one came forward), the bubble slides aside.</summary>
    private void KeepClear()
    {
        if (State.Pinned || State.Hovering || State.Drawing || IsClosing || placing || !IsVisible || !StepsAside) return;
        var d = State.Card.Display;
        if (WindowLookup.WindowInUse() is not { } w || w.Width >= d.Width * 0.92) return;
        var me = Place;
        if (FreeSpot.Coverage(me, by: w) <= 0.15) return;
        var k = Screen.Scale;
        var target = FreeSpot.Origin(me.Size, d, [w, ScreenCard.CapsuleRoom(Screen.Work, k, Surroundings.Spot)], me.Origin, scale: k);
        if (target.DistanceTo(me.Origin) > 20 * k) GlideTo(target);
    }

    private bool StepsAside => State.Card.Id is not ("status" or "brief") && State.Card.Placement is not CardPlacement.At;

    private void FitKeepingTop()
    {
        if (IsClosing) return;
        PlaceAt(new CGRect(Place.Origin, Fitting()));
    }

    /// <summary>On a display of another scale its size in pixels is another one.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        AfterScale(() =>
        {
            if (IsClosing) return;
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            PlaceAt(new CGRect(Place.Origin, new CGSize(Math.Ceiling(view.DesiredSize.Width * newDpi.DpiScaleX), Math.Ceiling(view.DesiredSize.Height * newDpi.DpiScaleY))));
        });
    }

    // MARK: Time

    /// <summary>Runs only while something depends on it: a card that is pinned waits for nothing.</summary>
    private void StartTimer()
    {
        if (!IsClosing && !State.Pinned && (State.Card.Seconds > 0 || StepsAside)) timer.Start(); else timer.Stop();
    }

    private void Tick()
    {
        ticks += 1;
        if (ticks % 4 == 0) KeepClear();
        if (State.Card.Seconds <= 0 || State.Pinned || State.Hovering) return;
        remaining -= 0.25;
        if (remaining <= 0) Dismiss();
    }

    public void Dismiss()
    {
        if (IsClosing) return;
        IsClosing = true;
        timer.Stop();
        slide.Stop();
        State.Shown = false;
        if (IsActive) Kitte.App.Foreground.GiveBack();
        Job.After(0.22, () =>
        {
            OnClose(State.Card.Id);
            Close();
        });
    }
}

// MARK: - The card

/// <summary>What is on a card. Works without a window too (the guide's examples).</summary>
public sealed class CardView : Grid, IDisposable
{
    public sealed record Actions
    {
        public Action Close { get; init; } = () => { };
        public Action TogglePin { get; init; } = () => { };
        public Action Bigger { get; init; } = () => { };
        public Action Smaller { get; init; } = () => { };
        public Action Copy { get; init; } = () => { };
        public Action Save { get; init; } = () => { };
        public Action SizeChanged { get; init; } = () => { };
    }

    /// <summary>Clear room around the card in its window (<c>margin</c> on the Mac): for the X
    /// and the whole shadow, which the window never cuts.</summary>
    public const double Room = 26;

    private readonly CardState state;
    private readonly Actions actions;
    private readonly List<IDisposable> following;
    private readonly Grid whole;
    private readonly ScaleTransform size = new(0.92, 0.92);
    private readonly TranslateTransform lift = new(0, -10);
    private PictureView? picture;
    private RichTextBox? words;
    private FrameworkElement? bareFrame, toolbar;
    private MovingFrame? movingFrame;
    private (string Text, double Size, bool Bold, ValueList<string> Fonts, string? Ink, string? Ground, double Opacity, string? Border, double Width, bool Error, AnswerStyle Style, bool Picture, CGSize Paper)? built;

    public CardView(CardState state, Actions actions)
    {
        this.state = state;
        this.actions = actions;
        // The card stands at the top left of its room; its words have a direction of their own.
        FlowDirection = FlowDirection.LeftToRight;
        whole = new Grid
        {
            Margin = new Thickness(Room), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0), RenderTransform = new TransformGroup { Children = { size, lift } },
        };
        Children.Add(whole);
        whole.MouseEnter += (_, _) => state.Hovering = true;
        whole.MouseLeave += (_, _) => state.Hovering = false;
        following =
        [
            state.Follow(() => { var was = built; Refresh(); if (was != built) actions.SizeChanged(); }, nameof(CardState.Card), nameof(CardState.Style), nameof(CardState.Scale)),
            state.Follow(Picture, nameof(CardState.Drawing), nameof(CardState.Moment)),
            state.Follow(Hover, nameof(CardState.Hovering), nameof(CardState.Saved)),
            state.Follow(Moving, nameof(CardState.Moving)),
            state.Follow(Presence, nameof(CardState.Shown)),
        ];
        Refresh();
        if (state.Shown) { whole.Opacity = 1; size.ScaleX = size.ScaleY = 1; lift.Y = 0; }
    }

    public void Dispose() { foreach (var f in following) f.Dispose(); }

    private ScreenCard Card => state.Card;
    private double FontSize => Card.FontSize * state.Scale;
    private bool Rtl => Card.Text.IsHebrew();

    /// <summary>Open and close: a soft spring. (Without the Mac's slight blur: it
    /// would be worked out by the processor for the whole card in every frame.)</summary>
    private void Presence()
    {
        IMotion way = state.Shown ? Spring.Soft : new Ease(0.2, EasingMode.EaseIn);
        size.Move(ScaleTransform.ScaleXProperty, state.Shown ? 1 : 0.92, way);
        size.Move(ScaleTransform.ScaleYProperty, state.Shown ? 1 : 0.92, way);
        lift.Move(TranslateTransform.YProperty, state.Shown ? 0 : -10, way);
        whole.Move(OpacityProperty, state.Shown ? 1 : 0, new Ease(0.2));
    }

    /// <summary>Puts it together again when something of its look is new; a picture only goes on.</summary>
    public void Refresh()
    {
        var c = Card;
        var look = (c.Text, FontSize, c.Bold, c.Fonts, c.TextHex, BackgroundHex, BackgroundOpacity, c.BorderHex, c.MaxWidth * Math.Max(1, state.Scale), c.IsError, state.Style, c.Picture is not null, c.PictureSize);
        if (built == look) { Picture(); Hover(); return; }
        built = look;
        whole.Children.Clear();
        picture = null;
        words = null;
        bareFrame = toolbar = null;
        movingFrame = null;

        var s = FontSize;
        if (Ground() is { } ground) whole.Children.Add(ground);
        var content = new StackPanel
        {
            Margin = c.HasBackground ? new Thickness(s * 0.8, s * (c.Picture is null ? 0.55 : 0.8), s * 0.8, s * (c.Picture is null ? 0.55 : 0.8))
                : c.Picture is null ? new Thickness(4, 2, 4, 2) : new Thickness(0),
        };
        if (c.Picture is not null)
        {
            picture = new PictureView { HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(picture);
        }
        if (c.Picture is null || c.Text.Length > 0)
        {
            words = Words();
            if (picture is not null) words.Margin = new Thickness(-5, s * 0.5, -5, 0);
            content.Children.Add(words);
        }
        whole.Children.Add(content);
        Picture();
        Hover();
        Moving();
    }

    private void Picture()
    {
        if (picture is null || Card.Picture is not { } drawing) return;
        // (Its size is in pixels of the display, like every place on the screen.)
        var k = state.Scale / Screens.Scale(Card.Display.Center);
        picture.Update(drawing, state.Plan, new Size(Card.PictureSize.Width * k, Card.PictureSize.Height * k), Foreground, state.Drawing, state.Moment);
    }

    // MARK: Words

    /// <summary>Whether the pointer is on a letter: there it selects, elsewhere it drags the card.</summary>
    public bool IsOnWords(MouseEventArgs e)
    {
        if (words is null) return false;
        var at = e.GetPosition(words);
        if (at.X < 0 || at.Y < 0 || at.X > words.ActualWidth || at.Y > words.ActualHeight) return false;
        return words.GetPositionFromPoint(at, snapToText: false) is not null;
    }

    public bool HasSelection => words is { Selection.IsEmpty: false };

    private static readonly ControlTemplate bare = Bare();
    private static ControlTemplate Bare()
    {
        var t = new ControlTemplate(typeof(RichTextBox)) { VisualTree = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost") };
        t.Seal();
        return t;
    }

    /// <summary>All the words in one field, so that a selection can go over several lines.</summary>
    private RichTextBox Words()
    {
        double s = FontSize, width = ContentWidth(out var columns);
        var weight = Card.Bold || !Card.HasBackground ? FontWeights.SemiBold : FontWeights.Normal;
        var ink = Theme.Brush(Foreground);
        // (A RichTextBox gives its document 5 units at each side, whatever it had: they go beside the words' place.)
        var document = new FlowDocument
        {
            PagePadding = new Thickness(5, 0, 5, 0), FontFamily = Theme.Font, FontSize = s, FontWeight = weight, Foreground = ink, TextAlignment = TextAlignment.Left,
            FlowDirection = Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, PageWidth = width + 10,
        };
        var table = 0;
        foreach (var (block, family) in Card.Blocks())
        {
            // A font the user asked for is shown as it is: bold only when that was asked too.
            var one = Built(block, s, family is null ? weight : Card.Bold ? FontWeights.Bold : FontWeights.Normal, block is CardBlock.Table ? columns[table++] : []);
            if (family is not null) one.FontFamily = Theme.Named(family);
            if (document.Blocks.Count > 0) one.Margin = new Thickness(one.Margin.Left, one.Margin.Top + s * 0.45, one.Margin.Right, one.Margin.Bottom);
            document.Blocks.Add(one);
        }
        var field = new RichTextBox
        {
            Template = bare, Document = document, IsReadOnly = true, IsReadOnlyCaretVisible = false, IsUndoEnabled = false, Focusable = true, FocusVisualStyle = null,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Width = width + 10, Margin = new Thickness(-5, 0, -5, 0), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            SelectionBrush = Theme.Brush(Theme.Light), IsInactiveSelectionHighlightEnabled = true, ContextMenu = null, AllowDrop = false,
            // On words the pointer writes, beside them it holds the card.
            Cursor = null,
        };
        ScrollViewer.SetCanContentScroll(field, false);
        // Bare words over a light page: a wide soft glow keeps them readable, with no bubble.
        if (!Card.HasBackground) field.Effect = Ui.Shadow(Math.Max(7, s * 0.45), 0.5, 0.9);
        System.Windows.Automation.AutomationProperties.SetName(field, Card.Text);
        return field;
    }

    private static FontWeight Heavy(CardBlock block, ScreenCard card, string? family) => block is CardBlock.Heading || card.Bold || !card.HasBackground && family is null ? FontWeights.Bold : FontWeights.Normal;
    private static double Wide(string text, double size, FontWeight weight, string? family) => PenStrokes.Words(text.With("**", ""), size, weight, Brushes.Black, family).WidthIncludingTrailingWhitespace;

    /// <summary>The text's own width, measured, capped at the card's maximum: every
    /// line then wraps inside the bubble instead of running past it.</summary>
    /// <param name="tables">How wide the columns of every table are.</param>
    private double ContentWidth(out List<double[]> tables)
    {
        double most = Card.MaxWidth * Math.Max(1, state.Scale), s = FontSize, w = 0;
        tables = [];
        foreach (var (block, family) in Card.Blocks())
        {
            if (block is CardBlock.Table(var header, var rows))
            {
                // Each column as wide as its widest cell, plus the gaps between them.
                List<ValueList<string>> all = [.. header is null ? [] : new[] { header }, .. rows];
                var wide = Enumerable.Range(0, all.Select(r => r.Count).DefaultIfEmpty(0).Max())
                    .Select(c => all.Max(r => c < r.Count ? Wide(r[c], s, FontWeights.SemiBold, family) : 0)).ToArray();
                for (var c = 0; c < wide.Length - 1; c++) wide[c] += s * 1.1;
                var total = wide.Sum();
                if (total > most - 6) wide = [.. wide.Select(x => x * (most - 6) / total)];
                tables.Add(wide);
                w = Math.Max(w, total);
                continue;
            }
            var (text, scale, indent) = block switch
            {
                CardBlock.Heading(var t, var level) => (t, level == 1 ? 1.45 : 1.2, 0.0),
                CardBlock.Bullet(var t) => (t, 1, s * 0.92),
                CardBlock.Step(_, var t) => (t, 1, s * 1.9),
                CardBlock.Code(var t) => (t, 0.9, s),
                CardBlock.Paragraph(var t) => (t, 1, 0),
                _ => ("", 1, 0),
            };
            foreach (var line in text.Split('\n'))
            {
                var wide = block is CardBlock.Code ? line.Length * s * 0.9 * 0.6 : Wide(line, s * scale, Heavy(block, Card, family), family);
                w = Math.Max(w, wide + indent);
            }
        }
        return Math.Min(most, Math.Ceiling(w) + 6);
    }

    private Block Built(CardBlock block, double s, FontWeight weight, double[] columns)
    {
        var accent = Theme.Brush(Accent);
        switch (block)
        {
            case CardBlock.Heading(var t, var level):
                return Line(t, s * (level == 1 ? 1.45 : 1.2), FontWeights.Bold, new Thickness(0, 0, 0, s * 0.15));
            case CardBlock.Bullet(var t):
            {
                var p = Line(t, s, weight, new Thickness(s * 0.92, 0, 0, 0), -s * 0.92);
                // The dot sits in the middle of the first line, however the text wraps.
                p.Inlines.InsertBefore(p.Inlines.FirstInline, Mark(new Ellipse { Width = s * 0.36, Height = s * 0.36, Fill = accent, Margin = new Thickness(0, 0, s * 0.55, 0) }));
                return p;
            }
            case CardBlock.Step(var n, var t):
            {
                var p = Line(t, s, weight, new Thickness(s * 1.86, 0, 0, 0), -s * 1.86);
                var number = Ui.Text(n.Plain(), s * 0.8, Brushes.White, FontWeights.Bold, lines: 1);
                number.HorizontalAlignment = HorizontalAlignment.Center;
                number.VerticalAlignment = VerticalAlignment.Center;
                p.Inlines.InsertBefore(p.Inlines.FirstInline, Mark(new Border { Width = s * 1.35, Height = s * 1.35, CornerRadius = new CornerRadius(s), Background = accent, Child = number, Margin = new Thickness(0, 0, s * 0.5, 0) }));
                return p;
            }
            case CardBlock.Code(var t):
                return new Paragraph(new Run(t))
                {
                    FontFamily = ScreenText.FixedWidth, FontSize = s * 0.9, FontWeight = FontWeights.Normal, Padding = new Thickness(s * 0.5), Margin = new Thickness(0),
                    Background = Theme.Brush(Foreground.With(0.1)), FlowDirection = FlowDirection.LeftToRight, TextAlignment = TextAlignment.Left,
                };
            // "מקורות: …" under research: small and quiet.
            case CardBlock.Paragraph(var t) when IsSources(t):
            {
                var p = Line(t, s * 0.72, FontWeights.Medium, new Thickness(0, s * 0.2, 0, 0));
                p.Foreground = Theme.Brush(Foreground.With(0.62));
                return p;
            }
            case CardBlock.Table(var header, var rows):
                return TableOf(header, rows, s, weight, columns);
            default:
                return Line(block is CardBlock.Paragraph(var text) ? text : "", s, weight, new Thickness(0));
        }
    }

    private static Inline Mark(WpfElement picture) => new InlineUIContainer(picture) { BaselineAlignment = BaselineAlignment.Center };

    private static Paragraph Line(string text, double size, FontWeight weight, Thickness margin, double indent = 0)
    {
        var p = new Paragraph { FontSize = size, FontWeight = weight, Margin = margin, TextIndent = indent, LineHeight = size * 1.35, LineStackingStrategy = LineStackingStrategy.MaxHeight };
        p.Inlines.AddRange(ScreenText.Inlines(text, size));
        if (p.Inlines.Count == 0) p.Inlines.Add(new Run(""));
        return p;
    }

    private Table TableOf(ValueList<string>? header, ValueList<ValueList<string>> rows, double s, FontWeight weight, double[] columns)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, s * 0.15, 0, s * 0.15) };
        foreach (var w in columns) table.Columns.Add(new TableColumn { Width = new GridLength(w) });
        var group = new TableRowGroup();
        void Row(ValueList<string> cells, double size, FontWeight heavy, bool head)
        {
            var row = new TableRow();
            for (var c = 0; c < columns.Length; c++)
            {
                var p = Line(c < cells.Count ? cells[c] : "", size, heavy, new Thickness(0));
                if (head) p.Foreground = Theme.Brush(Foreground.With(0.7));
                row.Cells.Add(new TableCell(p)
                {
                    Padding = new Thickness(0, group.Rows.Count == 0 ? 0 : s * 0.35, c < columns.Length - 1 ? s * 0.5 : 0, head ? s * 0.35 : 0),
                    BorderBrush = head ? Theme.Brush(Foreground.With(0.25)) : null, BorderThickness = new Thickness(0, 0, 0, head ? 1 : 0),
                });
            }
            group.Rows.Add(row);
        }
        if (header is not null) Row(header, s * 0.82, FontWeights.Bold, true);
        foreach (var r in rows) Row(r, s, weight, false);
        table.RowGroups.Add(group);
        return table;
    }

    public static bool IsSources(string t)
    {
        var s = t.Trim().Lower();
        return s.Starts("מקורות:") || s.Starts("מקור:") || s.Starts("sources:") || s.Starts("source:");
    }

    // MARK: Colours

    private string? BackgroundHex => Card.BackgroundHex is { } b ? b == "none" ? null : b : state.Style switch
    {
        AnswerStyle.Dark => "#000000", AnswerStyle.Light => "#FFFFFF", _ => null,
    };

    private double BackgroundOpacity => Card is { BackgroundHex: null, Opacity: >= 1 } ? state.Style == AnswerStyle.Light ? 0.98 : 0.95 : Card.Opacity;

    private Color Foreground => Card.IsError ? Theme.Hex(IsLight ? "#C62828" : "#FF6B6B") : Card.TextHex is { } t ? Theme.Hex(t) : IsLight ? Colors.Black : Colors.White;

    /// <summary>True when the background is light enough to need dark text.</summary>
    private bool IsLight => Card.HasBackground && BackgroundHex is { } hex && Luminance(hex) * BackgroundOpacity + (1 - BackgroundOpacity) * 0.2 > 0.55;

    /// <summary>Kitte periwinkle: deeper on light bubbles, lighter on dark ones.</summary>
    private Color Accent => Theme.Hex(Card.BorderHex ?? (IsLight ? "#3A5BD9" : "#8FA8FF"));

    public static double Luminance(string hex)
    {
        var c = Theme.Hex(hex);
        return (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
    }

    private double Radius => Math.Min(18, FontSize * 0.8);

    private Border? Ground()
    {
        // Almost clear, so that a card without a ground can be held and hovered too.
        if (!Card.HasBackground || BackgroundHex is not { } hex)
            return new Border { Background = Ui.AlmostClear, Margin = new Thickness(-4) };
        var line = Card.BorderHex is { } b ? Theme.Hex(b) : IsLight ? Colors.Black.With(0.08) : Colors.White.With(0.1);
        return new Border
        {
            Background = Theme.Brush(Theme.Hex(hex).With(BackgroundOpacity)), CornerRadius = new CornerRadius(Radius),
            BorderBrush = Theme.Brush(line), BorderThickness = new Thickness(Card.BorderHex is null ? 1 : 2), Effect = Ui.FloatingShadow(),
        };
    }

    // MARK: Hover: only a small X, and on a drawing a way to keep it

    private void Hover()
    {
        if (toolbar is not null) whole.Children.Remove(toolbar);
        if (bareFrame is not null) whole.Children.Remove(bareFrame);
        toolbar = bareFrame = null;
        if (!state.Hovering) return;
        // No background: show where the card is while the pointer is over it.
        if (!Card.HasBackground || BackgroundHex is null)
            whole.Children.Add(bareFrame = new Rectangle { RadiusX = 8, RadiusY = 8, Stroke = Theme.Brush(Colors.White, 0.6), StrokeThickness = 1, StrokeDashArray = [4, 3], Margin = new Thickness(-4), IsHitTestVisible = false });
        // The X sits on the top-left corner, in Hebrew and English alike.
        var row = Ui.Row(6, Round("xmark", Say("סגור", "Close"), actions.Close));
        if (Card.Picture?.Complete == true)
        {
            var keep = state.Saved is null ? Round("arrow.down", Say("שמור כתמונה", "Save as a picture"), actions.Save) : Round("checkmark", Say("נשמר. הצג בתיקייה", "Saved. Show in folder"), actions.Save);
            keep.Margin = new Thickness(6, 0, 0, 0);
            row.Children.Add(keep);
        }
        row.FlowDirection = FlowDirection.LeftToRight;
        row.HorizontalAlignment = HorizontalAlignment.Left;
        row.VerticalAlignment = VerticalAlignment.Top;
        row.Margin = new Thickness(-7, -7, 0, 0);
        whole.Children.Add(toolbar = row);
    }

    private CircleButton Round(string symbol, string label, Action action) =>
        new(symbol, label, IsLight ? Colors.Black.With(0.75) : Colors.White.With(0.92), IsLight ? Colors.White : Colors.Black, action, 18, 8);

    private void Moving()
    {
        if (movingFrame is not null) { whole.Children.Remove(movingFrame); movingFrame = null; }
        if (state.Moving) whole.Children.Add(movingFrame = new MovingFrame(Accent, Radius) { Margin = new Thickness(-5) });
    }
}

/// <summary>The "picked up" look while Kitte moves a card: a dashed frame that runs around it.</summary>
internal sealed class MovingFrame : Grid
{
    public MovingFrame(Color color, double radius)
    {
        IsHitTestVisible = false;
        var line = new Rectangle
        {
            RadiusX = radius + 4, RadiusY = radius + 4, Stroke = Theme.Brush(color), StrokeThickness = 2, StrokeDashCap = PenLineCap.Round, StrokeDashArray = [3.5, 2.5],
        };
        Children.Add(line);
        if (!Theme.Moves) return;
        // (It is there for a second or so, and with it its movement.)
        Loaded += (_, _) => line.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(0, -6, TimeSpan.FromSeconds(0.43)) { RepeatBehavior = RepeatBehavior.Forever });
        Unloaded += (_, _) => line.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
    }
}
