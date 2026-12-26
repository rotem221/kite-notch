using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MediaPen = System.Windows.Media.Pen;

namespace Kitte.App;

// Kitte is a black capsule: at its start the kite (while it works, Stop), in the
// middle a word for what it does, at its end the microphone. The user chooses
// where it stays (KitteHome): in the taskbar beside the clock, floating above it,
// or as a tab at the upper edge. At rest it is small, without a word; or it is
// there only while something is going on, and at rest only the icon by the clock. A soft blue light
// is on its edge while the user talks to Kitte (with the voice's loudness) and
// breathes while it works, inside it and never around it. Above it stands a message with a small arrow
// pointing down at it: longer answers, "for me?", questions and approvals.
// The line to write in is the capsule itself, wider. Answers drawn elsewhere
// on the screen are not part of this. (docs/PLACEMENT.md; on the Mac this is
// the notch, and N… in the names there is C… here: NotchView, CapsuleView.)

/// <summary>The window of the capsule and its message. It is never closed, takes the
/// mouse only where something is drawn, and the keyboard only for writing.</summary>
public sealed partial class BubblePanel : KitteWindow
{
    private int through;

    public BubblePanel()
    {
        Title = "Kitte";
        new WindowInteropHelper(this).EnsureHandle();
    }

    /// <summary>Whether a click on it gives it the keyboard. (Changing it writes the
    /// window's style anew, so what <see cref="LetThrough"/> set is set again.)</summary>
    public void TakeKeyboard(bool on)
    {
        if (TakesKeyboard == on) return;
        TakesKeyboard = on;
        Pass();
    }

    /// <summary>The mouse goes through the window until the result is disposed of: around
    /// Kitte's own clicks. From any thread; the last one that ends gives it back.</summary>
    public IDisposable LetThrough()
    {
        Interlocked.Increment(ref through);
        Pass();
        return new Ending(this);
    }

    /// <summary>(No lock: Windows asks the window's own thread while the style changes, and that
    /// thread must never be waiting here. Whoever finds the count changed does it again.)</summary>
    private void Pass()
    {
        const int exStyle = -20;
        const nint transparent = 0x20;
        bool on;
        do
        {
            on = Volatile.Read(ref through) > 0;
            var style = GetWindowLongPtr(Handle, exStyle);
            var wanted = on ? style | transparent : style & ~transparent;
            if (wanted != style) SetWindowLongPtr(Handle, exStyle, wanted);
        }
        while (on != Volatile.Read(ref through) > 0);
    }

    private sealed class Ending(BubblePanel panel) : IDisposable
    {
        private int ended;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref ended, 1) != 0) return;
            Interlocked.Decrement(ref panel.through);
            panel.Pass();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Application.Current?.Dispatcher.HasShutdownStarted != true) e.Cancel = true;
        base.OnClosing(e);
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);
}

/// <summary>How large the capsule is, in units of 1/96 inch.</summary>
public readonly record struct CapsuleSize(double Width, double Height)
{
    /// <summary>With a state word. It grows for a longer one.</summary>
    public static readonly CapsuleSize State = new(210, 36);
    /// <summary>At rest in sight: the kite and the microphone.</summary>
    public static readonly CapsuleSize Rest = new(TaskbarSeat.Rest, 36);
    /// <summary>The line to write in. It grows upwards with a second and a third line.</summary>
    public static readonly CapsuleSize Line = new(420, 44);
    /// <summary>No word makes it wider than this.</summary>
    public const double Widest = 440;
}

/// <summary>What the capsule's view shares with whoever shows it. By itself it is
/// simply there, so that the view works without a window (the guide, Settings).</summary>
public sealed class CapsuleState : Observable
{
    /// <summary>It is up; else it is folded away, lower and clear.</summary>
    public bool Shown { get => shown; set => Set(ref shown, value); }
    private bool shown = true;
    public bool Hover { get => hover; set => Set(ref hover, value); }
    private bool hover;
    /// <summary>The pointer rests on the capsule: the place to write shows itself.</summary>
    public bool Near { get => near; set => Set(ref near, value); }
    private bool near;
    /// <summary>The window has the keyboard (the user is typing to Kitte).</summary>
    public bool IsKey { get => isKey; set => Set(ref isKey, value); }
    private bool isKey;
    /// <summary>The light of arriving or leaving, while it runs.</summary>
    public CapsulePulse? Pulse { get => pulse; set => Set(ref pulse, value); }
    private CapsulePulse? pulse;
    /// <summary>How large the capsule is at this moment of its movement.</summary>
    public CapsuleSize Capsule { get => capsule; set => Set(ref capsule, value); }
    /// <summary>The kite is on its way here (<see cref="Greeting"/>): its place is empty until it comes.</summary>
    public bool KiteAway { get => kiteAway; set => Set(ref kiteAway, value); }
    private bool kiteAway;
    /// <summary>It stays in sight at rest too, without a word.</summary>
    public bool Stays { get => stays; set => Set(ref stays, value); }
    private bool stays;
    /// <summary>Its place in the taskbar, while it is there.</summary>
    public TaskbarSlot? Slot { get => slot; set => Set(ref slot, value); }
    private TaskbarSlot? slot;
    /// <summary>It hangs from the upper edge of the display, square at the top.</summary>
    public bool IsTab { get => isTab; set => Set(ref isTab, value); }
    private bool isTab;
    /// <summary>How far to the right of its place it stands: in the taskbar the end at the
    /// clock stays, and the other one moves.</summary>
    public double Slide => slot is { } s ? TaskbarSeat.Slide(s.Grows, capsule.Width) : 0;
    /// <summary>It is in the upper half of the display: the message is under it.</summary>
    public bool HangsDown { get => hangsDown; set => Set(ref hangsDown, value); }
    private bool hangsDown;
    private CapsuleSize capsule = CapsuleSize.State;
    /// <summary>What the light on it says.</summary>
    public CapsuleGlow.Mode Glow { get => glow; set => Set(ref glow, value); }
    private CapsuleGlow.Mode glow;
}

public sealed record CapsulePulse(CapsuleMotion Motion) { public double Start { get; init; } = PenClock.Now; }

public sealed class BubbleController
{
    /// <summary>The window: room for the capsule and the tallest message. Its size never
    /// changes, so that nothing jumps while the message grows; what is clear in
    /// it lets the mouse through, and it is there only with the capsule.</summary>
    public static readonly Size Canvas = new(470, 420);

    public BubblePanel Panel { get; } = new();
    public AppModel Model { get; }
    public CapsuleState State { get; } = new() { Shown = false };
    private readonly CapsuleView view;
    private readonly SeatKeeper keeper = new();
    private readonly CapsuleTravel travel;
    private readonly DispatcherTimer watch;

    /// <summary>Pixels per unit where it is now, and its size there.</summary>
    private double scale = 1;
    /// <summary>Until then Kitte is acting where the capsule was: that place is kept free.</summary>
    private (CGPoint At, double Until)? aside;
    /// <summary>In front of a program that fills the screen: the user turned to Kitte meanwhile.</summary>
    private bool calledFor;
    private bool leavingForGood;
    /// <summary>Where it was when the user took hold of it.</summary>
    private CGPoint? held;
    private CGPoint spot = Seat.Usual;
    private Job? leaveTask, hideTask;

    public BubbleController(AppModel model)
    {
        Model = model;
        view = new CapsuleView(model, State);
        Panel.Content = view;
        travel = new CapsuleTravel(Put);
        model.Bubble = this;
        view.Refreshed += Follow;
        view.WantsKeyboard += Focus;
        view.Dragged += Drag;
        watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(0.1) };
        watch.Tick += (_, _) => { if (State.Shown) Sit(); Follow(); };
        Foreground.Watch();
        // The taskbar comes to the front when it is used, and over what stands in it.
        Foreground.Changed += () => { if (State.Slot is not null) { Above(); Job.After(0.15, Above); } };
        Screens.Changed += () => { if (State.Shown) { keeper.Forget(); Sit(jump: true); } };
        Panel.Activated += (_, _) => State.IsKey = true;
        Panel.Deactivated += (_, _) =>
        {
            State.IsKey = false;
            // Clicked away with nothing typed: the line goes. (What was typed stays.)
            if (model.BubbleExpanded && model.PendingQuestion is null && model.Draft.Trim().Length == 0) model.SetBubbleExpanded(false);
        };
        Panel.DpiChanged += (_, _) => MainActor.Post(() => { if (State.Shown) Put(travel.At); });
        Follow();
    }

    // MARK: Coming and going by itself

    /// <summary>Whether it should be up now, and what has to be watched for.</summary>
    private void Follow()
    {
        if (leavingForGood) return;
        State.Stays = Model.Settings.KitteHome != KitteHome.WhenNeeded;
        var something = view.HasSomething || State.Shown && (State.Hover || State.Near || held is not null);
        var wanted = State.Stays || something;
        Surroundings.Resting = !something;
        if (something) Greeting.Shared.MakeRoom();
        var full = wanted && Surroundings.FullScreen;
        if (!something) calledFor = false;
        else if (view.IsCalledFor) calledFor = true;
        // Its place in the taskbar is not known yet: a moment, and not first somewhere else.
        if (wanted && !State.Shown && !view.NeedsUser && Model.Settings.KitteHome == KitteHome.Taskbar && !Surroundings.InTaskbar.Known) { if (!watch.IsEnabled) watch.Start(); return; }
        // A film, a game or a presentation: only when the user turned to Kitte, or Kitte needs them.
        var up = !Model.PillMinimized && !Model.PillAsKitte && wanted && (!full || view.NeedsUser || calledFor);
        if (up) Rise();
        else if (State.Shown && leaveTask is null)
        {
            // (Between two states there is a moment with none.)
            leaveTask = Job.After(0.25, () => { leaveTask = null; Fold(); });
        }
        var pace = something && (up || State.Shown) ? 0.1 : State.Slot is not null && State.Shown ? 0.25 : 1;
        if (watch.Interval.TotalSeconds != pace) watch.Interval = TimeSpan.FromSeconds(pace);
        if (up || State.Shown || wanted && !Model.PillMinimized) { if (!watch.IsEnabled) watch.Start(); }
        else watch.Stop();
    }

    private void Rise()
    {
        leaveTask?.Cancel();
        leaveTask = null;
        if (State.Shown) { Sit(); return; }
        Home();
        hideTask?.Cancel();
        hideTask = null;
        // (Called back while it was leaving: from where it is.)
        var fresh = !Panel.IsVisible;
        if (fresh) keeper.Forget();
        Sit(jump: fresh);
        if (fresh)
        {
            Panel.Show();
            Put(travel.At);
        }
        Light(CapsuleMotion.Arriving);
        State.Shown = true;
        Sit();
    }

    private double Fold()
    {
        if (!State.Shown) return 0;
        Light(CapsuleMotion.Leaving);
        State.Shown = false;
        State.Hover = State.Near = false;
        var length = CapsuleMotion.Leaving.Length();
        hideTask?.Cancel();
        hideTask = Job.After(length, () =>
        {
            // (Unless it was called back meanwhile.)
            if (State.Shown) return;
            Panel.Hide();
            keeper.Forget();
        });
        return length;
    }

    private void Light(CapsuleMotion motion)
    {
        // (Being muted is said quietly.)
        if (view.IsMutedNotice) return;
        var pulse = new CapsulePulse(motion);
        State.Pulse = pulse;
        Job.After(motion.Length() + 0.1, () => { if (State.Pulse == pulse) State.Pulse = null; });
    }

    // MARK: Its place

    /// <summary>Follows the hand (pixels from where it was taken); null: it was let go, and
    /// from now on this is its place.</summary>
    private void Drag(Vector? by)
    {
        var around = Surroundings.Now;
        double w = State.Capsule.Width * scale, h = State.Capsule.Height * scale;
        CGRect Capsule(CGPoint edge) => new(edge.X - w / 2, State.HangsDown ? edge.Y : edge.Y - h, w, h);
        if (by is { } way)
        {
            var from = held ??= travel.At;
            var now = Seat.Held(Capsule(new(from.X + way.X, from.Y + way.Y)), around);
            travel.Go(new CGPoint(now.MidX, State.HangsDown ? now.MinY : now.MaxY), atOnce: true);
            return;
        }
        if (held is null) return;
        held = null;
        var chosen = Seat.Dropped(Capsule(travel.At), around);
        if (chosen != Model.Settings.CapsuleSpot) Model.Settings = Model.Settings with { CapsuleSpot = chosen };
        keeper.Forget();
        Sit();
    }

    /// <summary>Asks for its place again, and goes there: its lower edge stays, whatever stands on
    /// it (in the upper half of the display, its upper one).</summary>
    private void Sit(bool jump = false)
    {
        if (held is not null) return;
        Home();
        if (State.Slot is { } slot)
        {
            // In the taskbar. (Kitte's own clicks go through it: nothing moves it aside.)
            var other = scale != slot.Scale;
            scale = slot.Scale;
            keeper.Forget();
            travel.Go(new CGPoint(slot.Middle.X, slot.Middle.Y + slot.Height / 2 * scale), jump || other || !Panel.IsVisible);
            Above();
            return;
        }
        var around = Surroundings.Now;
        if (aside is { } a)
        {
            if (PenClock.Now >= a.Until) aside = null;
            else
            {
                var half = 24 * around.Scale;
                around = around with { InTheWay = around.InTheWay.Adding(new CGRect(a.At.X - half, a.At.Y - half, 2 * half, 2 * half)) };
            }
        }
        // (To another display at once, and not all the way across.)
        var moved = scale != around.Scale || display is { } was && was != around.Display;
        display = around.Display;
        scale = around.Scale;
        if (spot != around.Spot) { spot = around.Spot; keeper.Forget(); }
        if (State.HangsDown != Seat.HangsDown(spot))
        {
            // Held by its other edge from here on: it does not move for that.
            State.HangsDown = Seat.HangsDown(spot);
            var h = State.Capsule.Height * scale;
            travel.Go(new CGPoint(travel.At.X, travel.At.Y + (State.HangsDown ? -h : h)), atOnce: true);
        }
        var need = view.Needs;
        var seat = keeper.Next(new CGSize(Math.Ceiling(need.Width * scale), Math.Ceiling(need.Height * scale)), around, PenClock.Now);
        travel.Go(new CGPoint(seat.MidX, State.HangsDown ? seat.MinY : seat.MaxY), jump || moved || !Panel.IsVisible);
    }

    private CGRect? display;

    /// <summary>In the taskbar, unless it is the line to write in, which has no room there and
    /// opens right above it. It goes from one to the other from where it is seen.</summary>
    private void Home()
    {
        State.IsTab = Model.Settings.KitteHome == KitteHome.Top;
        var slot = Model.Settings.KitteHome == KitteHome.Taskbar ? Surroundings.InTaskbar.Slot : null;
        if (view.IsLine) slot = null;
        if (slot == State.Slot) return;
        var before = State.Slide;
        State.Slot = slot;
        if (State.Slide != before) travel.Go(new CGPoint(travel.At.X + (before - State.Slide) * scale, travel.At.Y), atOnce: true);
    }

    /// <summary>Back over the taskbar, when that has come over it.</summary>
    private void Above()
    {
        if (State.Slot is null || !State.Shown || !Panel.IsVisible) return;
        nint over = Panel.Handle;
        for (var i = 0; i < 60 && (over = Native.GetWindow(over, 3 /* GW_HWNDPREV */)) != 0; i++)
        {
            if (!FrontApp.IsTaskbar(Native.ClassOf(over))) continue;
            Panel.Raise();
            return;
        }
    }

    /// <summary>The middle of the capsule's lower edge is put here (in the upper half of the
    /// display, of its upper one).</summary>
    private void Put(CGPoint foot)
    {
        Panel.PlaceAt(new CGRect(foot.X - Canvas.Width / 2 * scale, foot.Y - (State.HangsDown ? CapsuleView.Room : Canvas.Height - CapsuleView.Room) * scale, Canvas.Width * scale, Canvas.Height * scale));
    }

    // MARK: For the others

    /// <summary>Back from being hidden. (It comes up when there is something to show.)</summary>
    public void Show(bool restoring = true)
    {
        if (Model.PillMinimized)
        {
            if (restoring) Model.PillMinimized = false;
            return;
        }
        Follow();
    }

    public void PrepareArrival() => Model.PillAsKitte = true;

    public void Arrive(Action completion) => Job.After(0.05, () =>
    {
        Model.PillAsKitte = false;
        Follow();
        Job.After(0.5, completion);
    });

    public void Depart(Action completion)
    {
        Model.PillAsKitte = true;
        var length = Fold();
        Job.After(length, completion);
    }

    /// <summary>Quitting: the capsule leaves first. Returns how long that takes.</summary>
    public double LeaveForGood()
    {
        if (leavingForGood || !Panel.IsVisible || !State.Shown) { leavingForGood = true; return 0; }
        leavingForGood = true;
        watch.Stop();
        return Fold();
    }

    /// <summary>Hidden: it does not come up until the user calls it.</summary>
    public void SetMinimized(bool minimized, Action? completion = null)
    {
        if (minimized) { Depart(() => completion?.Invoke()); return; }
        PrepareArrival();
        Arrive(() => completion?.Invoke());
    }

    public bool IsVisible => Panel.IsVisible;

    /// <summary>The capsule and the message above it, in global points.</summary>
    public CGRect? PillQuartzFrame()
    {
        if (!Panel.IsVisible || !State.Shown || Model.PillMinimized) return null;
        double w = view.Needs.Width * scale, h = view.Needs.Height * scale;
        return new CGRect(travel.Target.X + State.Slide * scale - w / 2, State.HangsDown ? travel.Target.Y : travel.Target.Y - h, w, h);
    }

    /// <summary>The kite in the capsule (global points): Kitte's cursor sets off from here
    /// and comes back here. While Kitte rests: the capsule's place.</summary>
    public CGPoint? HomeQuartzPoint()
    {
        double w = State.Capsule.Width, h = State.Capsule.Height;
        if (!Panel.IsVisible || !State.Shown)
        {
            var around = Surroundings.Now;
            var size = CapsuleSize.State;
            return Seat.Home(new CGSize(size.Width * around.Scale, size.Height * around.Scale), around).Center;
        }
        // (The kite is where reading starts: right in Hebrew, left in English.)
        var side = (w / 2 - CapsuleView.End / 2) * (Theme.Direction == FlowDirection.RightToLeft ? 1 : -1);
        return new CGPoint(travel.Target.X + (State.Slide + side) * scale, travel.Target.Y + (State.HangsDown ? h : -h) / 2 * scale);
    }

    /// <summary>The middle of the kite in the capsule as it is seen now; null while it is not.</summary>
    public CGPoint? KiteNow => Panel.IsVisible && State.Shown ? view.Kite : null;

    /// <summary>The same for a Kitte that rests, before it is there; null: not known yet.</summary>
    public CGPoint? KittePlace
    {
        get
        {
            var home = Model.Settings.KitteHome;
            if (home == KitteHome.WhenNeeded) return Corner.Clock;
            var side = (CapsuleSize.Rest.Width / 2 - CapsuleView.End / 2) * (Theme.Direction == FlowDirection.RightToLeft ? 1 : -1);
            if (home == KitteHome.Taskbar)
            {
                var (known, slot) = Surroundings.InTaskbar;
                if (!known) return null;
                if (slot is not null) return new CGPoint(slot.Middle.X + side * slot.Scale, slot.Middle.Y);
            }
            var around = Surroundings.Now;
            var at = Seat.Home(new CGSize(CapsuleSize.Rest.Width * around.Scale, (home == KitteHome.Top ? 30 : CapsuleSize.Rest.Height) * around.Scale), around).Center;
            return new CGPoint(at.X + side * around.Scale, at.Y);
        }
    }

    /// <summary>The line takes typing: the only time Kitte asks for the keyboard.</summary>
    public void Focus()
    {
        view.Refresh();
        Follow();
        if (!State.Shown || !view.IsLine) return;
        Panel.TakeKeyboard(true);
        Panel.Activate();
        view.TakeCursor();
    }

    public void ResignFocus()
    {
        var had = Panel.IsActive;
        if (had) Keyboard.ClearFocus();
        Panel.TakeKeyboard(false);
        if (had) Foreground.GiveBack();
    }

    /// <summary>Kitte's own clicks go through the capsule: until the result is disposed of
    /// the window does not take the mouse. From any thread.</summary>
    public IDisposable LetThrough() => Panel.LetThrough();

    /// <summary>Makes room when the agent acts where the capsule is. (On the Mac it goes
    /// clear for a moment; here it has somewhere to go.)</summary>
    public void Avoid(CGPoint global)
    {
        // (In the taskbar and at the upper edge it stays: the click goes through it.)
        if (State.Slot is not null || State.IsTab || PillQuartzFrame() is not { } r) return;
        var near = 12 * scale;
        if (!r.InsetBy(-near, -near).Contains(global)) return;
        aside = (global, PenClock.Now + 1.6);
        Sit();
    }
}

/// <summary>Takes the capsule to its place with a spring, at the display's own rate, and
/// only while it is on its way.</summary>
internal sealed class CapsuleTravel(Action<CGPoint> put)
{
    public CGPoint At { get; private set; }
    public CGPoint Target { get; private set; }
    private double vx, vy;
    private TimeSpan? last;
    private bool moving;

    public void Go(CGPoint to, bool atOnce)
    {
        if (atOnce || !Theme.Moves)
        {
            var same = At == to && Target == to;
            Stop();
            At = Target = to;
            vx = vy = 0;
            if (!same || atOnce) put(to);
            return;
        }
        Target = to;
        if (moving || At == to) return;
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
        if (last == now) return;
        var dt = last is { } before ? Math.Min(0.05, (now - before).TotalSeconds) : 1.0 / 60;
        last = now;
        const double pace = 2 * Math.PI / 0.35, hold = 2 * 0.82 * pace;
        var parts = Math.Max(1, (int)Math.Ceiling(dt / 0.002));
        var h = dt / parts;
        double x = At.X, y = At.Y;
        for (var i = 0; i < parts; i++)
        {
            vx += (pace * pace * (Target.X - x) - hold * vx) * h;
            vy += (pace * pace * (Target.Y - y) - hold * vy) * h;
            x += vx * h;
            y += vy * h;
        }
        At = new CGPoint(x, y);
        if (At.DistanceTo(Target) < 0.5 && Math.Abs(vx) + Math.Abs(vy) < 20) { At = Target; vx = vy = 0; Stop(); }
        put(At);
    }
}

// MARK: - The view

/// <summary>The capsule with its message above it, for a model and a state. The
/// controller puts it in a window; elsewhere it is an element like any other.</summary>
public sealed class CapsuleView : Grid, IDisposable
{
    /// <summary>Clear room below the capsule and around the message, for their shadows.</summary>
    public const double Room = 16;
    /// <summary>One end of the capsule: a button or the kite.</summary>
    public const double End = 38;
    /// <summary>Between the capsule and the point of the message's arrow.</summary>
    private const double Gap = 5;

    private readonly AppModel model;
    private readonly CapsuleState state;
    private readonly List<IDisposable> following;
    private readonly Border capsule;
    private readonly Grid inside = new();
    private readonly Rectangle typingFrame;
    private readonly ContentControl start = new() { Focusable = false }, middle = new() { Focusable = false }, end = new() { Focusable = false };
    private readonly TypingBox box;
    private readonly Grid message;
    private readonly ScaleTransform messageSize = new(1, 1);
    private readonly TranslateTransform messageLift = new(), lift = new();
    private readonly StackPanel stack;
    private readonly MessageGround ground = new();
    private readonly ContentControl words = new() { Focusable = false };
    private Job? nearTask;
    private int focusTick;
    private bool up;
    private double heightShown = CapsuleSize.State.Height;

    /// <summary>What it shows, or how large it is, changed.</summary>
    public event Action? Refreshed;
    /// <summary>The capsule is dragged: how far from where it was taken, in pixels; null when it is
    /// let go.</summary>
    public event Action<Vector?>? Dragged;
    private Point? taken;
    private bool dragging;
    /// <summary>The line was clicked in a window that does not have the keyboard.</summary>
    public event Action? WantsKeyboard;

    /// <param name="model">What Kitte does now.</param>
    /// <param name="state">Shared with whoever shows it.</param>
    public CapsuleView(AppModel model, CapsuleState state)
    {
        this.model = model;
        this.state = state;
        focusTick = model.BubbleFocusTick;
        FlowDirection = Theme.Direction;

        box = new TypingBox(15, 3, Brushes.White, Theme.Brush("#AEB9D0")) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
        box.Changed += text => model.Draft = text;
        box.Submitted += model.SubmitDraft;
        box.Escaped += () => { if (model.BubbleExpanded) model.SetBubbleExpanded(false); else model.Bubble?.ResignFocus(); };
        box.SizeChanged += (_, _) => { if (IsLine) Resize(); };
        box.PreviewMouseLeftButtonDown += (_, _) => { if (!state.IsKey) WantsKeyboard?.Invoke(); };

        inside.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inside.ColumnDefinitions.Add(new ColumnDefinition());
        inside.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(middle, 1);
        SetColumn(box, 1);
        SetColumn(end, 2);
        middle.VerticalAlignment = start.VerticalAlignment = end.VerticalAlignment = VerticalAlignment.Center;
        middle.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (WpfElement e in new WpfElement[] { start, middle, box, end }) inside.Children.Add(e);
        TextElement.SetForeground(inside, Brushes.White);
        // Typing: a frame of light on the line's edge.
        typingFrame = new Rectangle
        {
            Stroke = Ui.Frozen(new LinearGradientBrush(Theme.Pale, Theme.Halo, 90)), StrokeThickness = 1.6, IsHitTestVisible = false, Opacity = 0, RadiusX = 18, RadiusY = 18,
        };
        capsule = new Border
        {
            Background = Brushes.Black, CornerRadius = new CornerRadius(18), Width = CapsuleSize.State.Width, Height = CapsuleSize.State.Height, HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Grid { Children = { new CapsuleLights(state), inside, new Grid { ClipToBounds = true, IsHitTestVisible = false, Children = { typingFrame } } } }, Cursor = Cursors.Hand,
        };
        capsule.SizeChanged += (_, e) =>
        {
            RoundOff(e.NewSize.Height);
            state.Capsule = new CapsuleSize(e.NewSize.Width, e.NewSize.Height);
            Slide();
        };
        // It can be taken to another place. (Its buttons keep their own clicks.)
        capsule.MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled || IsLine || Dragged is null || state.Slot is not null || state.IsTab) return;
            taken = capsule.PointToScreen(e.GetPosition(capsule));
            capsule.CaptureMouse();
        };
        capsule.MouseMove += (_, e) =>
        {
            if (taken is not { } from || !capsule.IsMouseCaptured) return;
            var way = capsule.PointToScreen(e.GetPosition(capsule)) - from;
            // (A hand that shakes a little still clicks.)
            if (!dragging && way.Length < 6 * VisualTreeHelper.GetDpi(capsule).DpiScaleX) return;
            dragging = true;
            Dragged?.Invoke(way);
        };
        capsule.LostMouseCapture += (_, _) =>
        {
            taken = null;
            if (!dragging) return;
            dragging = false;
            Dragged?.Invoke(null);
        };
        capsule.MouseLeftButtonUp += (_, e) =>
        {
            var moved = dragging;
            if (capsule.IsMouseCaptured) capsule.ReleaseMouseCapture();
            if (moved) { e.Handled = true; return; }
            if (e.Handled || IsLine) return;
            if (model.Teaching) model.EndTeaching(); else model.SetBubbleExpanded(true, focus: true);
        };
        capsule.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(); };

        message = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, Gap), Visibility = Visibility.Collapsed, Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new TransformGroup { Children = { messageSize, messageLift } }, Children = { ground, words },
        };
        message.SizeChanged += (_, _) => Refreshed?.Invoke();
        message.PreviewMouseLeftButtonUp += (_, e) => { if (offering && !e.Handled) { e.Handled = true; model.SetBubbleExpanded(true, focus: true); } };

        stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(Room), Children = { message, capsule }, RenderTransform = lift };
        Hang();
        Children.Add(stack);

        stack.MouseEnter += (_, _) => Rest();
        stack.MouseLeave += (_, _) => { state.Hover = false; Rest(); };
        capsule.MouseEnter += (_, _) => state.Hover = true;
        capsule.MouseLeave += (_, _) => state.Hover = false;
        // Ctrl+Shift+Enter approves, when the keyboard is here.
        PreviewKeyDown += (_, e) =>
        {
            if (model.PendingConfirmation is null || e.Key != Key.Enter || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) return;
            e.Handled = true;
            model.ResolveConfirmation(ConfirmationDecision.Approve.It);
        };
        following =
        [
            model.Follow(Refresh), model.Voice.Follow(Refresh, nameof(VoiceController.IsListening)),
            state.Follow(Refresh, nameof(CapsuleState.Hover), nameof(CapsuleState.Near), nameof(CapsuleState.IsKey)),
            state.Follow(Presence, nameof(CapsuleState.Shown)),
            state.Follow(Hang, nameof(CapsuleState.HangsDown)),
            state.Follow(() => start.Move(OpacityProperty, state.KiteAway ? 0 : 1, new Ease(state.KiteAway ? 0 : 0.3)), nameof(CapsuleState.KiteAway)),
            state.Follow(() => { Slide(); Refresh(); }, nameof(CapsuleState.Slot), nameof(CapsuleState.Stays)),
            state.Follow(() => { RoundOff(capsule.ActualHeight); Refresh(); }, nameof(CapsuleState.IsTab)),
        ];
        up = state.Shown;
        if (!up) { stack.Opacity = 0; lift.Y = Away(12); }
        Refresh();
    }

    public void Dispose() { foreach (var f in following) f.Dispose(); }

    /// <summary>The capsule's corners and those of the frame on it. A tab has none above, and its
    /// frame goes on over the edge of the display, cut off there.</summary>
    private void RoundOff(double height)
    {
        var round = CapsuleShape.Radius(height);
        capsule.CornerRadius = state.IsTab ? new CornerRadius(0, 0, round, round) : new CornerRadius(round);
        typingFrame.RadiusX = typingFrame.RadiusY = round;
        typingFrame.Margin = new Thickness(0, state.IsTab ? -CapsuleLights.Above : 0, 0, 0);
    }

    /// <summary>The message stands on the capsule, or hangs under it: its arrow points at the
    /// capsule either way.</summary>
    private void Hang()
    {
        var down = state.HangsDown;
        stack.VerticalAlignment = down ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        stack.Children.Remove(message);
        stack.Children.Insert(down ? 1 : 0, message);
        message.Margin = down ? new Thickness(0, Gap, 0, 0) : new Thickness(0, 0, 0, Gap);
        message.RenderTransformOrigin = new Point(0.5, down ? 0 : 1);
        words.Margin = down ? new Thickness(15, 10 + MessageShape.Tip, 15, 10) : new Thickness(15, 10, 15, 10 + MessageShape.Tip);
        ground.HangsDown = down;
    }

    /// <summary>(In a right-to-left window to the right is to the left.)</summary>
    private void Slide() => lift.X = state.Slide * (FlowDirection == FlowDirection.RightToLeft ? -1 : 1);

    /// <summary>On the side it comes from: below, or in the upper half of the display above.</summary>
    private double Away(double way) => state.HangsDown ? -way : way;

    // MARK: What there is to show

    private bool Listening => model.AmbientListening || model.Voice.IsListening;
    private bool HeardLive => model.Voice.IsListening && (!model.AmbientListening || model.IsEngaged);
    /// <summary>The microphone was opened for one request: everything said is for Kitte.</summary>
    private bool AskedToListen => model.Voice.IsListening && !model.AmbientListening;
    private bool WaitsForUser => model.PendingConfirmation is not null || model.PendingMaybe is not null || model.MicOffer is not null || model.PendingQuestion is not null;

    /// <summary>The middle of the kite, in pixels of the screen.</summary>
    public CGPoint? Kite
    {
        get
        {
            if (!start.IsVisible || start.ActualWidth <= 0 || PresentationSource.FromVisual(start) is null) return null;
            var p = start.PointToScreen(new Point(start.ActualWidth / 2, start.ActualHeight / 2));
            return new CGPoint(p.X, p.Y);
        }
    }

    /// <summary>The capsule is the line to write in.</summary>
    public bool IsLine => model.BubbleExpanded || model.PendingQuestion is not null;
    /// <summary>It says that the microphone was just closed.</summary>
    public bool IsMutedNotice => model.MicrophoneJustChanged && !model.IsListeningSession && model.WorkState is null && !IsLine && !WaitsForUser;

    /// <summary>In sight, and nothing goes on: the kite and the microphone, without a word.</summary>
    private bool Rests => state.Stays && !HasSomething;
    /// <summary>Anything to say at all; else Kitte rests.</summary>
    public bool HasSomething => WaitsForUser || model.BubbleExpanded || model.WorkState is not null || model.BubbleLine is not null || model.MicrophoneJustChanged || model.NotLooking || AskedToListen;
    /// <summary>It cannot go on, or tell what it must, without being seen.</summary>
    public bool NeedsUser => WaitsForUser || model.BubbleExpanded || model.MicrophoneJustChanged;
    /// <summary>The user turned to Kitte.</summary>
    public bool IsCalledFor => NeedsUser || model.Hearing || AskedToListen;

    /// <summary>In units: the capsule, or the capsule with its message.</summary>
    public CapsuleSize Needs
    {
        get
        {
            var c = wanted;
            if (!messageShown) return c;
            // (With the gap below it.)
            var m = message.DesiredSize;
            return new CapsuleSize(Math.Max(c.Width, m.Width), c.Height + m.Height);
        }
    }

    private CapsuleSize wanted = CapsuleSize.State;
    private bool messageShown, offering;

    /// <summary>One line of the capsule, as it is drawn: nothing is built again while it is the same.</summary>
    private sealed record Look(string Start, string Middle, string End, string? Message, bool Line, bool Black);
    private Look? look;

    // MARK: Putting together

    public void Refresh()
    {
        // In another language now: every part is built again.
        if (FlowDirection != Theme.Direction) { FlowDirection = Theme.Direction; box.Box.TypedByLanguage(); look = null; Slide(); }
        var says = Says();
        var tall = (says.Icon == Sign.None || state.Slot is not null) && !Fits(says.Text, says.Icon == Sign.None ? 0 : 27);
        var (kind, text) = MessageNow(says, tall);
        offering = kind == "offer";
        var draft = model.Draft.Trim().Length > 0;
        // What has no room in the taskbar stands above it, and the capsule itself needs no word.
        var word = Rests || tall && state.Slot is not null ? "" : tall ? "Kitte" : says.Text;
        var next = new Look(
            Start: model.IsRunning ? model.IsPaused ? "paused" : "stop" : Listening ? "kite on" : "kite",
            Middle: IsLine ? "" : $"{says.Icon}|{word}",
            End: (model.IsRunning && model.IsPaused ? "wide " : "") + (IsLine && draft ? "send" : state.Hover ? Listening ? "mute" : "unmute" : Listening ? HeardLive ? "voice" : Rests ? "rest" : "on" : "muted"),
            Message: kind is null ? null : $"{kind}|{text}|{model.Following}|{model.IsRunning}",
            Line: IsLine, Black: model.Settings.CapsuleLook == "black");
        var old = look;
        look = next;
        if (old?.Start != next.Start || old.Line != next.Line) start.Content = StartSide(next.Line);
        if (old?.End != next.End || old.Line != next.Line) end.Content = Side(EndSide(), next.Line);
        if (old?.Middle != next.Middle) Middle(says.Icon, word);
        if (old?.Line != next.Line)
        {
            box.Visibility = next.Line ? Visibility.Visible : Visibility.Collapsed;
            middle.Visibility = next.Line ? Visibility.Collapsed : Visibility.Visible;
            capsule.Cursor = next.Line ? Cursors.Arrow : Cursors.Hand;
        }
        box.Hint = Hint;
        box.Text = model.Draft;
        if (old?.Message != next.Message || old?.Black != next.Black) Message(kind, text, next.Black);
        state.Glow = Glow();
        typingFrame.Move(OpacityProperty, state.IsKey && next.Line ? 1 : 0, new Ease(0.2));
        if (focusTick != model.BubbleFocusTick) { focusTick = model.BubbleFocusTick; if (state.IsKey) TakeCursor(); }
        Resize();
        Refreshed?.Invoke();
    }

    private enum Sign { None, Dots, Voice, Eye, Hand, Muted }

    /// <summary>The word in the capsule. Never what the user said, and never what Kitte thinks.</summary>
    private (Sign Icon, string Text) Says()
    {
        if (model.WorkState is WorkState.Listening heard) return (Sign.Voice, heard.Text);
        if (WaitsForUser) return (Sign.None, Say("מחכה לך", "Waiting for you"));
        // Told not to look: it stays there for as long as it is so.
        if (model.NotLooking && (model.IsRunning || model.BubbleLine is null)) return (Sign.None, AppModel.NotLookingLine);
        if (model.WorkState is { } now)
            return (now switch
            {
                WorkState.Working or WorkState.Correcting or WorkState.Trouble => Sign.Dots,
                WorkState.Following => Sign.Voice,
                WorkState.Learning => Sign.Eye,
                WorkState.Stopping => Sign.Hand,
                _ => Sign.None,
            }, now.Text);
        if (IsMutedNotice) return (Sign.Muted, Say("מושתק", "Muted"));
        if (model.BubbleLine is { } line) return (Sign.None, line);
        if (model.MicrophoneJustChanged || AskedToListen) return (Sign.Voice, WorkState.Listening.It.Text);
        return (Sign.None, "Kitte");
    }

    private const double WordSize = 14;
    private double EndsWide => model.IsRunning && model.IsPaused ? 72 : End;

    private static double Wide(string text) => PenStrokes.Words(text, WordSize, FontWeights.Medium, Brushes.White).WidthIncludingTrailingWhitespace;
    /// <summary>A few words are in the capsule itself; more stand above it.</summary>
    private bool Fits(string text, double icon = 0) => !text.Has("\n") && Wide(text) + icon <= Widest - 2 * EndsWide - 16;
    private double Widest => state.Slot?.Widest ?? CapsuleSize.Widest;

    private void Middle(Sign sign, string text)
    {
        var blue = Theme.Brush("#5B95FF");
        FrameworkElement? icon = sign switch
        {
            Sign.Dots => new WorkingDots(),
            Sign.Voice => Theme.Icon("waveform", 12, blue),
            Sign.Eye => Theme.Icon("eye", 12, blue),
            Sign.Hand => Theme.Icon("pause.fill", 11, Brushes.White),
            _ => null,
        };
        var word = Ui.Text(text.RtlLines(), WordSize, sign == Sign.Muted ? Theme.Brush(Theme.Muted) : Brushes.White, FontWeights.Medium, lines: 1);
        word.Margin = new Thickness(icon is null ? 0 : 7, 0, 0, 0);
        word.MaxWidth = CapsuleSize.Widest - 2 * End - 10;
        middle.Content = text.Length == 0 ? icon : Ui.Row(0, icon, word);
        if (text.Length == 0) return;
        Tell(word, text);
    }

    /// <summary>A screen reader says it when it changes.</summary>
    private static void Tell(FrameworkElement e, string text)
    {
        AutomationProperties.SetName(e, text);
        AutomationProperties.SetLiveSetting(e, AutomationLiveSetting.Polite);
        e.Loaded += (_, _) =>
        {
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) UIElementAutomationPeer.CreatePeerForElement(e)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        };
    }

    // The kite; while working, Stop (and Continue when paused) take its place.

    private FrameworkElement StartSide(bool line)
    {
        if (!model.IsRunning) return Side(new KitteBadge(Listening, () => model.ToggleListeningSession()), line);
        var stop = new CircleButton("stop.fill", Say("עצור", "Stop") + (model.IsPaused ? "" : Keys(ShortcutAction.Stop)), Colors.White, Colors.Black, () => model.Stop(Say("נעצר", "Stopped")));
        if (!model.IsPaused) return Side(stop, line);
        return Side(Ui.Row(6, new CircleButton("play.fill", Say("המשך", "Continue"), Theme.Blue, Colors.White, model.TogglePause), stop), line);
    }

    /// <summary>The sound meter (or a muted microphone, in red); under the pointer, the
    /// microphone switch; while something is written, the button that sends it.</summary>
    private FrameworkElement EndSide()
    {
        if (IsLine && model.Draft.Trim().Length > 0) return new CircleButton("arrow.up", Say("שליחה", "Send"), Theme.Blue, Colors.White, model.SubmitDraft, 24, 11);
        if (state.Hover)
            return new CircleButton("mic.slash.fill", // to mute, and then (red) muted
                Listening ? Say("הפסק להקשיב (המיקרופון נסגר)", "Stop listening (the microphone closes)") : Say("התחל להקשיב", "Start Listening"),
                Listening ? Colors.White : Theme.Muted, Listening ? Colors.Black : Colors.White, () => model.ToggleListeningSession(), icon: 10);
        if (Listening) return new ListeningLight(HeardLive, calm: Rests);
        return Theme.Icon("mic.slash.fill", 12, Theme.Brush(Theme.Muted)).Named(Say("מושתק", "Muted"));
    }

    private Border Side(FrameworkElement content, bool line)
    {
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = content, MinWidth = line ? 46 : EndsWide, Height = 30 };
    }

    private string Keys(ShortcutAction action) => "  \u2066" + model.Settings.Shortcut(action).Title + "\u2069";

    private void Resize()
    {
        CapsuleSize size;
        if (IsLine)
        {
            box.Measure(new Size(CapsuleSize.Line.Width - 2 * 46 - 4, double.PositiveInfinity));
            size = CapsuleSize.Line with { Height = Math.Max(CapsuleSize.Line.Height, Math.Ceiling(box.DesiredSize.Height) + 20) };
        }
        else
        {
            // (A new word marks only the inside as changed: without this the width of the last word comes back.)
            middle.InvalidateMeasure();
            middle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var words = Math.Ceiling(middle.DesiredSize.Width);
            var ends = words + 2 * EndsWide + (words == 0 ? 8 : 12);
            size = new CapsuleSize(
                Rests ? CapsuleSize.Rest.Width : Math.Clamp(ends, state.Slot is null ? CapsuleSize.State.Width : CapsuleSize.Rest.Width, Widest),
                state.Slot?.Height ?? (Rests && state.IsTab ? 30 : CapsuleSize.State.Height));
        }
        if (size == wanted) return;
        wanted = size;
        if (!up) { capsule.Width = size.Width; capsule.Height = heightShown = size.Height; return; }
        capsule.Move(WidthProperty, size.Width, Spring.Quick);
        // A taller line at once: the letters are there already.
        if (IsLine && heightShown >= CapsuleSize.Line.Height) { capsule.BeginAnimation(HeightProperty, null); capsule.Height = size.Height; }
        else capsule.Move(HeightProperty, size.Height, Spring.Quick);
        heightShown = size.Height;
    }

    /// <summary>Up: it rises a little while it comes, and opens from its middle with a small
    /// bounce. Away: it folds smoothly to the end. With no movements it only fades.</summary>
    private void Presence()
    {
        if (up == state.Shown) return;
        up = state.Shown;
        if (up)
        {
            capsule.BeginAnimation(WidthProperty, null);
            if (Theme.Moves && stack.Opacity < 0.05) { capsule.Width = Math.Min(80, wanted.Width); lift.Y = Away(12); }
            capsule.Move(WidthProperty, wanted.Width, Spring.Open);
            lift.Move(TranslateTransform.YProperty, 0, Spring.Open);
            stack.Move(OpacityProperty, 1, new Ease(0.3));
            // What is in it comes when there is room for it. (A word for the user does not wait.)
            inside.BeginAnimation(OpacityProperty, null);
            inside.Opacity = 1;
            if (!Theme.Moves || !Rests) return;
            inside.Opacity = 0;
            inside.Move(OpacityProperty, 1, new Ease(0.45), after: 0.3);
            return;
        }
        nearTask?.Cancel();
        nearTask = null;
        var fold = new Ease(CapsuleMotion.Fold, System.Windows.Media.Animation.EasingMode.EaseIn);
        capsule.Move(WidthProperty, 80, fold, after: CapsuleMotion.FoldDelay);
        lift.Move(TranslateTransform.YProperty, Away(12), fold, after: CapsuleMotion.FoldDelay);
        stack.Move(OpacityProperty, 0, new Ease(0.24, System.Windows.Media.Animation.EasingMode.EaseIn), after: CapsuleMotion.FoldDelay + 0.08);
    }

    private CapsuleGlow.Mode Glow() => HeardLive ? CapsuleGlow.Mode.Listening : model.IsRunning && !model.IsPaused ? CapsuleGlow.Mode.Working : CapsuleGlow.Mode.Off;

    // MARK: The pointer

    /// <summary>Resting on the capsule, and not only passing on the way to something else.
    /// (From the capsule up to its message there is a gap to cross.)</summary>
    private void Rest()
    {
        var on = stack.IsMouseOver;
        nearTask?.Cancel();
        nearTask = null;
        if (on == state.Near) return;
        nearTask = Job.After(on ? 0.35 : 0.25, () => { nearTask = null; state.Near = stack.IsMouseOver && up; });
    }

    private void Menu()
    {
        if (Window.GetWindow(this) is not KitteWindow window) return;
        var menu = new NativeMenu()
            .Add(Listening ? Say("הפסק להקשיב", "Stop Listening") : Say("התחל להקשיב", "Start Listening"), () => model.ToggleListeningSession())
            .Add(Say("כתוב ל-Kitte", "Write to Kitte"), () => model.SetBubbleExpanded(true, focus: true))
            .Add(Say("משימה חדשה", "New Task"), model.NewTask)
            .Add(Say("סמן על המסך", "Mark the Screen"), () => model.SetDrawing(!model.OverlayModel.Drawing));
        if (model.IsRunning) menu.Add(model.IsPaused ? Say("המשך", "Continue") : Say("השהה", "Pause"), model.TogglePause);
        if (model.Teaching) menu.Add(Say("סיימתי להראות", "Done Showing"), () => model.EndTeaching());
        if (model.Watching.Count > 0)
        {
            var names = model.Watching.Joined(", ");
            menu.Add(Say($"הפסק לעקוב: {names}", $"Stop Watching: {names}"), () => model.StopWatching());
        }
        menu.Line()
            .Add(Say("היסטוריה ופעולות", "History and Actions"), () => model.Panel?.Toggle())
            .Add(Say("הגדרות…", "Settings…"), () => AppDelegate.Shared?.ShowSettings())
            .Add(Say("הסתר את Kitte", "Hide Kitte"), () => model.PillMinimized = true);
        if (model.Settings.KitteHome is KitteHome.Floating or KitteHome.WhenNeeded && model.Settings.CapsuleSpot != Seat.Usual) menu.Add(Say("החזר למקום הרגיל", "Back to the Usual Place"), () => model.Settings = model.Settings with { CapsuleSpot = Seat.Usual });
        menu.Show(window);
    }

    // MARK: The message above the capsule

    private string Hint => model.PendingQuestion is not null ? Say("התשובה שלך…", "Your answer…")
        : model.IsRunning ? Say("תיקון או הוראה…", "A correction or instruction…") : Say("לכתוב ל-Kitte…", "Write to Kitte…");

    /// <summary>Which message there is, and what makes it another one.</summary>
    private (string? Kind, string Text) MessageNow((Sign Icon, string Text) says, bool tall)
    {
        if (model.PendingConfirmation is { } request) return ("approve", request.Id.ToString());
        if (model.PendingMaybe is { } maybe) return ("maybe", maybe);
        if (model.MicOffer is { } percent) return ("louder", percent.Plain());
        if (model.PendingQuestion is not null) return ("question", "");
        // The line has taken the place of the word: the word goes above it.
        if (model.BubbleExpanded) return model.IsRunning && model.WorkState is { } work ? ("work", work.Text) : (null, "");
        if (tall) return ("line", says.Text);
        // Nothing else to show, and the pointer rests here: where to write, and
        // the keys that open it from anywhere.
        return state.Near && !model.IsRunning ? ("offer", "") : (null, "");
    }

    private void Message(string? kind, string text, bool black)
    {
        messageShown = kind is not null;
        if (kind is null)
        {
            if (message.Visibility != Visibility.Visible) return;
            var away = new Ease(0.16, System.Windows.Media.Animation.EasingMode.EaseIn);
            messageSize.Move(ScaleTransform.ScaleXProperty, 0.6, away);
            messageSize.Move(ScaleTransform.ScaleYProperty, 0.6, away);
            messageLift.Move(TranslateTransform.YProperty, Away(10), away);
            message.Move(OpacityProperty, 0, away, () => { if (!messageShown) { message.Visibility = Visibility.Collapsed; words.Content = null; } });
            return;
        }
        var ink = black ? Colors.White : Colors.Black;
        Brush main = Theme.Brush(ink), quiet = Theme.Brush(ink, black ? 0.62 : 0.6);
        ground.Fill = black ? Theme.Brush(Theme.Black, 0.95) : Brushes.White;
        ground.Effect = Ui.Shadow(12, 3, black ? 0.25 : 0.16);
        TextElement.SetForeground(words, main);
        FrameworkElement content = kind switch
        {
            "approve" => new CompactConfirmation(model.PendingConfirmation!, model, quiet) { Width = 300 },
            "maybe" => Maybe(text, quiet),
            "louder" => Louder(text, quiet),
            // The question is on the screen; here only the place to answer.
            "question" => Ui.Text(Say("❓ מחכה לתשובה שלך", "❓ Waiting for your answer"), 13.5, null, FontWeights.SemiBold),
            "work" => Ui.Text(text.RtlLines(), 12, quiet, lines: 1),
            "offer" => Offer(quiet),
            _ => Ui.Text(text.RtlLines(), 13.5, null, FontWeights.Medium, lines: 6),
        };
        if (kind is "line" or "work" or "question") content.MaxWidth = 320;
        if (kind == "line") Tell(content, text);
        message.Cursor = kind == "offer" ? Cursors.Hand : Cursors.Arrow;
        words.Content = content;
        var fresh = message.Visibility != Visibility.Visible || message.Opacity < 0.05;
        message.Visibility = Visibility.Visible;
        message.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (fresh && Theme.Moves) { messageSize.ScaleX = messageSize.ScaleY = 0.4; messageLift.Y = Away(14); }
        var spring = new Spring(0.45, 0.78);
        messageSize.Move(ScaleTransform.ScaleXProperty, 1, spring);
        messageSize.Move(ScaleTransform.ScaleYProperty, 1, spring);
        messageLift.Move(TranslateTransform.YProperty, 0, spring);
        message.Move(OpacityProperty, 1, new Ease(0.18));
        if (fresh) return;
        // Another message in the same place: its words come in softly.
        content.Opacity = 0.2;
        content.Move(OpacityProperty, 1, new Ease(0.18));
    }

    private FrameworkElement Maybe(string maybe, Brush quiet)
    {
        var said = Ui.Text(Say($"״{maybe}״", $"“{maybe}”").RtlLines(), 13, null, FontWeights.Medium, lines: 3);
        var buttons = Ui.Row(8, new SolidButton(Say("כן, בצע", "Yes, Do It"), () => model.ResolveMaybe(maybe), SolidButton.Blue), new SolidButton(Say("לא", "No"), () => model.ResolveMaybe(null)));
        var all = Ui.Column(8, Ui.Text(Say("בשבילי?", "For me?"), 11, quiet, lines: 1), said, Ui.Spread(8, buttons, Ui.Text(Say("או אמור ״כן״", "or say “yes”"), 10.5, quiet, lines: 1)));
        all.Width = 300;
        AutomationProperties.SetName(all, Say("בשבילי?", "For me?") + " " + maybe);
        return all;
    }

    private FrameworkElement Louder(string percent, Brush quiet)
    {
        var words = Say($"קשה לי לשמוע: המיקרופון מונמך ל־{percent}%.", $"It’s hard for me to hear: the microphone is turned down to {percent}%.");
        var good = MicVolume.Percent(MicVolume.Good);
        var buttons = Ui.Row(8, new SolidButton(Say($"להעלות ל־{good}%", $"Raise to {good}%"), () => model.ResolveMicOffer(true), SolidButton.Blue), new SolidButton(Say("לא", "No"), () => model.ResolveMicOffer(false)));
        var all = Ui.Column(8, Ui.Text(words.RtlLines(), 13, null, FontWeights.Medium, lines: 3), Ui.Spread(8, buttons, Ui.Text(Say("או אמור ״כן״", "or say “yes”"), 10.5, quiet, lines: 1)));
        all.Width = 300;
        AutomationProperties.SetName(all, words);
        return all;
    }

    private FrameworkElement Offer(Brush quiet)
    {
        var row = Ui.Spread(8, Ui.Text(Hint, 13, quiet, FontWeights.Medium, lines: 1), Ui.Text(model.Settings.Shortcut(ShortcutAction.Write).Title, 11, quiet, FontWeights.Medium, lines: 1));
        row.Width = 250;
        row.Background = Ui.AlmostClear;
        AutomationProperties.SetName(row, Say("כתוב ל-Kitte", "Write to Kitte"));
        return row;
    }

    /// <summary>After what was already written, and not over it.</summary>
    public void TakeCursor()
    {
        // (Opened to write: the box is only now being shown.)
        if (box.IsVisible && box.IsLoaded) box.TakeCursor();
        else MainActor.Post(() => { UpdateLayout(); box.TakeCursor(); });
    }
}

// MARK: - Pieces

/// <summary>The kite in the capsule, and the listening switch: blue while Kitte
/// listens, dim when the microphone is off.</summary>
internal sealed class KitteBadge : PlainButton
{
    public KitteBadge(bool listening, Action toggle) : base(Mark(listening),
        listening ? Say("הפסק להקשיב (המיקרופון נסגר)", "Stop listening (the microphone closes)") : Say("התחל להקשיב", "Start Listening"), toggle)
    {
        Width = 28;
        Height = 26;
    }

    private static FrameworkElement Mark(bool listening)
    {
        var kite = Ui.Kitte(22, 19, listening ? Theme.Brush(Theme.Glow) : Theme.Brush(Colors.White, 0.6));
        if (listening) kite.Effect = Ui.Shadow(5, 0, 0.8, Theme.Halo); // (no wider than the black around it)
        return kite;
    }
}

/// <summary>Thirty times a second, for the few small things that move by themselves (bars,
/// dots, the light). Nothing runs while none of them is seen. (WPF's own
/// animations would draw at the display's full rate.)</summary>
internal static class Beat
{
    private static readonly List<Action<double>> heard = [];
    private static DispatcherTimer? timer;

    public static void Add(Action<double> tick)
    {
        heard.Add(tick);
        timer ??= Made();
        timer.Start();
    }

    public static void Remove(Action<double> tick)
    {
        heard.Remove(tick);
        if (heard.Count == 0) timer?.Stop();
    }

    private static DispatcherTimer Made()
    {
        var t = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        t.Tick += (_, _) => { var now = PenClock.Now; foreach (var h in heard.ToArray()) Frames.Run(() => h(now), () => Remove(h)); };
        return t;
    }
}

/// <summary>Something small that moves by itself while it is seen, and only then.</summary>
public abstract class LivePiece : FrameworkElement
{
    private bool running;
    protected double Now { get; private set; } = PenClock.Now;

    protected LivePiece()
    {
        IsHitTestVisible = false;
        FlowDirection = FlowDirection.LeftToRight;
        IsVisibleChanged += (_, _) => Check();
        Loaded += (_, _) => Check();
        Unloaded += (_, _) => Check();
    }

    /// <summary>There is something to move now.</summary>
    protected virtual bool IsLive => true;
    /// <summary>This moment looks different from the last one drawn.</summary>
    protected virtual bool IsNew() => true;

    protected void Check()
    {
        var on = IsVisible && IsLoaded && IsLive;
        if (on == running) return;
        running = on;
        if (on) Beat.Add(Tick); else Beat.Remove(Tick);
        InvalidateVisual();
    }

    private void Tick(double now)
    {
        Now = now;
        if (IsNew()) InvalidateVisual();
        Check();
    }
}

/// <summary>Listening: four bars that move with the microphone, like a sound meter
/// (brighter while the user talks to Kitte).</summary>
public sealed class ListeningLight : LivePiece
{
    private readonly Brush ink;
    private readonly SmoothLevel smooth = new();
    private double level, drawn = -1;
    private readonly bool calm;
    private int beat;

    /// <param name="engaged">The user talks to Kitte now.</param>
    /// <param name="calm">Kitte only rests in sight: a third of the pictures is enough.</param>
    public ListeningLight(bool engaged = false, bool calm = false)
    {
        this.calm = calm;
        ink = Theme.Brush(engaged ? "#6E93FF" : "#4A6FE0");
        Width = Height = 22;
        AutomationProperties.SetName(this, Say("המיקרופון פתוח", "The microphone is open"));
    }

    protected override bool IsNew()
    {
        level = smooth.Next(MicLevel.Shared.Current);
        if (calm && ++beat % 3 != 0) return false;
        // (In a quiet room the bars rest, and nothing is drawn.)
        return level > 0.01 || drawn > 0.01;
    }

    protected override void OnRender(DrawingContext dc)
    {
        drawn = level;
        for (var k = 0; k < 4; k++)
        {
            var wobble = 0.45 + 0.55 * Math.Abs(Math.Sin(Now * (6 + k * 1.7) + k * 1.3));
            var height = 14 * (0.18 + Math.Min(1, level * 1.3) * wobble * 0.82);
            dc.DrawRoundedRectangle(ink, null, new Rect(2.5 + k * 4.8, 11 - height / 2, 2.6, height), 1.3, Math.Min(1.3, height / 2));
        }
    }
}

/// <summary>A level eased so bars follow the voice without flicker.</summary>
public sealed class SmoothLevel
{
    private double v;
    public double Next(double target)
    {
        v += (Math.Clamp(target, 0, 1) - v) * (target > v ? 0.5 : 0.15);
        return v;
    }
}

/// <summary>Three dots that breathe while Kitte works.</summary>
internal sealed class WorkingDots : LivePiece
{
    public WorkingDots() { Width = 18; Height = 6; }

    protected override void OnRender(DrawingContext dc)
    {
        for (var k = 0; k < 3; k++) dc.DrawEllipse(Theme.Brush("#5B83FF", 0.35 + 0.65 * Math.Abs(Math.Sin(Now * 3 + k * 0.7))), null, new Point(3 + k * 6.5, 3), 2, 2);
    }
}

/// <summary>The capsule's outline: fully round ends, or as round as 22 when it is taller.</summary>
public static class CapsuleShape
{
    public static Geometry Path(Rect r, double round) => Ui.Frozen(new RectangleGeometry(r, round, round));
    /// <summary>The corners of a capsule this high.</summary>
    public static double Radius(double height) => Math.Min(22, height / 2);

    /// <summary>The edge as one line, from the middle of its upper side around and back: its
    /// half way is the middle of the lower side, where the light begins.</summary>
    public static FlatLine Outline(Rect r, double e)
    {
        var points = new List<Point> { new(r.Left + r.Width / 2, r.Top) };
        void Corner(double x, double y, double from)
        {
            for (var i = 0; i <= 12; i++) { var a = (from + 90.0 * i / 12) * Math.PI / 180; points.Add(new Point(x + e * Math.Cos(a), y + e * Math.Sin(a))); }
        }
        Corner(r.Right - e, r.Top + e, -90);
        Corner(r.Right - e, r.Bottom - e, 0);
        Corner(r.Left + e, r.Bottom - e, 90);
        Corner(r.Left + e, r.Top + e, 180);
        points.Add(points[0]);
        return new FlatLine(points);
    }
}

/// <summary>A rounded message with a small arrow at the bottom middle, pointing down at
/// the capsule it came out of.</summary>
public static class MessageShape
{
    public const double Tip = 7;

    /// <summary>One outline: the rounded body with the arrow going down out of its lower
    /// edge, so a frame drawn on it wraps the arrow too.</summary>
    public static Geometry Path(Rect r, double radius = 17)
    {
        var bottom = r.Bottom - Tip;
        var rad = Math.Max(0, Math.Min(radius, Math.Min((bottom - r.Top) / 2, r.Width / 2)));
        double mid = r.Left + r.Width / 2, half = 9; // half the arrow's base
        var g = new StreamGeometry();
        using (var p = g.Open())
        {
            var turn = new Size(rad, rad);
            p.BeginFigure(new Point(r.Left + rad, r.Top), true, true);
            p.LineTo(new Point(r.Right - rad, r.Top), true, true);
            p.ArcTo(new Point(r.Right, r.Top + rad), turn, 0, false, SweepDirection.Clockwise, true, true);
            p.LineTo(new Point(r.Right, bottom - rad), true, true);
            p.ArcTo(new Point(r.Right - rad, bottom), turn, 0, false, SweepDirection.Clockwise, true, true);
            // Lower edge to the arrow, down to its rounded point, and up again.
            p.LineTo(new Point(mid + half, bottom), true, true);
            p.BezierTo(new Point(mid + half * 0.45, bottom), new Point(mid + 3.2, r.Bottom - 2), new Point(mid + 1.6, r.Bottom - 0.8), true, true);
            p.QuadraticBezierTo(new Point(mid, r.Bottom + 0.4), new Point(mid - 1.6, r.Bottom - 0.8), true, true);
            p.BezierTo(new Point(mid - 3.2, r.Bottom - 2), new Point(mid - half * 0.45, bottom), new Point(mid - half, bottom), true, true);
            p.LineTo(new Point(r.Left + rad, bottom), true, true);
            p.ArcTo(new Point(r.Left, bottom - rad), turn, 0, false, SweepDirection.Clockwise, true, true);
            p.LineTo(new Point(r.Left, r.Top + rad), true, true);
            p.ArcTo(new Point(r.Left + rad, r.Top), turn, 0, false, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>The message's surface: black, or white. (The Mac's other look is glass that
/// blurs what is behind it; Windows gives that only to whole windows.)</summary>
public sealed class MessageGround : FrameworkElement
{
    private Brush? fill;
    public Brush? Fill { get => fill; set { fill = value; InvalidateVisual(); } }
    private bool hangsDown;
    /// <summary>The arrow is at the top, pointing up.</summary>
    public bool HangsDown { get => hangsDown; set { hangsDown = value; InvalidateVisual(); } }
    protected override void OnRender(DrawingContext dc)
    {
        if (RenderSize.Width <= 0 || RenderSize.Height <= MessageShape.Tip) return;
        if (hangsDown) dc.PushTransform(new ScaleTransform(1, -1, 0, RenderSize.Height / 2));
        dc.DrawGeometry(fill, null, MessageShape.Path(new Rect(RenderSize)));
        if (hangsDown) dc.Pop();
    }
}

// MARK: - Light

/// <summary>The capsule's lights. On the Mac they fall around the notch, over the black of
/// the menu bar. Here the capsule stands on whatever is there (a light taskbar, a page, an
/// icon beside it), where light around it is only a stain. So they are on the capsule itself:
/// a thin line on its edge, and a glow from it inwards. Nothing is ever drawn outside it.</summary>
public sealed class CapsuleLights : Grid
{
    public CapsuleLights(CapsuleState state)
    {
        FlowDirection = FlowDirection.LeftToRight;
        IsHitTestVisible = false;
        Children.Add(new CapsuleGlow(state));
        Children.Add(new CapsulePulseLight(state));
    }

    /// <summary>The capsule in a piece as large as it is.</summary>
    /// <remarks>(The tab goes on above the edge of the display, where its upper corners would be.)</remarks>
    internal static Rect Body(Size all, CapsuleState s) => s.IsTab ? new(0, -Above, all.Width, all.Height + Above) : new(all);
    internal const double Above = 24;

    /// <summary>Along a part of the edge: brightest on it, and gone <paramref name="depth"/> further in.
    /// The caller cuts off what is outside. (Clear lines over each other, each narrower than the
    /// one before: a real blur is worked out by the processor, thirty times a second.)</summary>
    internal static void Shine(DrawingContext dc, Geometry line, double strength, double depth)
    {
        strength = Math.Clamp(strength, 0, 1);
        var layers = Math.Max(4, (int)Math.Ceiling(depth * 1.5));
        double before = 0;
        for (var i = 0; i < layers; i++)
        {
            double part = (i + 1.0) / layers, sum = 0.62 * strength * part * part;
            Stroke(dc, line, Theme.Halo, 1 - (1 - sum) / (1 - before), 2 * depth * (1 - (double)i / layers));
            before = sum;
        }
        Stroke(dc, line, Theme.Pale, 0.85 * strength, 3);
    }

    internal static void Stroke(DrawingContext dc, Geometry line, Color color, double opacity, double width)
    {
        var pen = new MediaPen(Theme.Brush(color, opacity), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}

/// <summary>While the user talks to Kitte the light follows the voice (deeper and brighter as
/// they speak); while Kitte works it breathes.</summary>
public sealed class CapsuleGlow : LivePiece
{
    public enum Mode { Off, Listening, Working }

    private readonly CapsuleState state;
    private Mode shown;
    /// <summary>How much of it is there: it comes and goes softly.</summary>
    private double there, eased;

    public CapsuleGlow(CapsuleState state)
    {
        this.state = state;
        state.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(CapsuleState.Glow) or nameof(CapsuleState.Shown)) Check(); };
    }

    private bool On => state.Glow != Mode.Off && state.Shown;
    protected override bool IsLive => On || there > 0.01;

    protected override bool IsNew()
    {
        if (On) shown = state.Glow;
        there = On ? Math.Min(1, there + 0.09) : Math.Max(0, there - 0.09);
        // The voice's level, eased so the light follows it without flicker.
        var level = shown == Mode.Listening ? MicLevel.Shared.Current : 0;
        eased += (Math.Clamp(level, 0, 1) - eased) * (level > eased ? 0.45 : 0.12);
        return true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (there <= 0.01 || shown == Mode.Off) return;
        var edge = CapsuleShape.Path(CapsuleLights.Body(RenderSize, state), CapsuleShape.Radius(RenderSize.Height));
        var working = shown == Mode.Working;
        // (With Windows' animations off it is simply there.)
        var breath = Theme.Moves ? 0.5 + 0.5 * Math.Sin(Now * (working ? 1.6 : 2.4)) : 0.5;
        dc.PushClip(edge);
        CapsuleLights.Shine(dc, edge, (working ? 0.45 + 0.35 * breath : 0.55 + 0.1 * breath + 0.35 * eased) * there, working ? 5 + 2 * breath : 5 + 6 * eased);
        dc.Pop();
    }
}

/// <summary>The light of arriving and leaving: it opens from the middle of the capsule's
/// lower edge to both sides, with a brighter point at each end, and goes back
/// the same way.</summary>
public sealed class CapsulePulseLight : LivePiece
{
    private readonly CapsuleState state;

    public CapsulePulseLight(CapsuleState state)
    {
        this.state = state;
        state.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CapsuleState.Pulse)) { Check(); InvalidateVisual(); } };
    }

    protected override bool IsLive => state.Pulse is not null;

    protected override void OnRender(DrawingContext dc)
    {
        if (state.Pulse is not { } pulse) return;
        var still = !Theme.Moves;
        var light = pulse.Motion.Light(Now - pulse.Start, still);
        if (light.Strength <= 0.003) return;
        var body = CapsuleLights.Body(RenderSize, state);
        var edge = CapsuleShape.Outline(body, CapsuleShape.Radius(RenderSize.Height));
        var half = light.Reach / 2;
        dc.PushClip(CapsuleShape.Path(body, CapsuleShape.Radius(RenderSize.Height)));
        CapsuleLights.Shine(dc, edge.Trimmed(0.5 - half, 0.5 + half).Part, light.Strength, 4 + 6 * light.Spread);
        // The two ends lead, until they meet at the top.
        if (!still && light.Reach < 0.98)
        {
            var tip = Math.Min(0.05, half);
            foreach (var part in new[] { edge.Trimmed(0.5 - half, 0.5 - half + tip).Part, edge.Trimmed(0.5 + half - tip, 0.5 + half).Part })
                CapsuleLights.Stroke(dc, part, Colors.White, 0.9 * light.Strength, 3);
        }
        dc.Pop();
    }
}

/// <summary>An approval: what will be done, why Kitte asks, and the two buttons.</summary>
public sealed class CompactConfirmation : StackPanel
{
    public CompactConfirmation(ConfirmationRequest request, AppModel model, Brush quiet)
    {
        var dangerous = request.Risk == RiskLevel.Dangerous;
        var sign = Theme.Icon("exclamationmark.triangle.fill", 13, Theme.Brush(dangerous ? "#FF3B30" : "#FF9500"));
        sign.VerticalAlignment = VerticalAlignment.Top;
        sign.Margin = new Thickness(0, 2, 7, 0);
        // (A whole command, as it will run. The Enter at its end would leave the quotation mark alone on a line.)
        var title = System.Text.RegularExpressions.Regex.Replace(request.Title, @"\s+(?=[”״""]\s*\z)", "");
        var head = new DockPanel { Children = { sign, Ui.Text(title.RtlLines(), 12.5, null, FontWeights.SemiBold, lines: 9) } };
        DockPanel.SetDock(sign, Dock.Left);
        Children.Add(head);
        // Why, and where: whoever approves here sees no other window.
        var why = new[] { request.Detail }.Concat(request.Reasons).Where(r => r.Length > 0).Joined("\n");
        if (why.Length > 0)
        {
            var reasons = Ui.Text(why.RtlLines(), 11, quiet, lines: 4);
            reasons.Margin = new Thickness(0, 6, 0, 0);
            Children.Add(reasons);
        }
        var buttons = Ui.Row(8,
            new SolidButton(Say("אשר", "Approve"), () => model.ResolveConfirmation(ConfirmationDecision.Approve.It), dangerous ? SolidButton.Red : SolidButton.Blue),
            new SolidButton(Say("דחה", "Deny"), () => model.ResolveConfirmation(new ConfirmationDecision.Deny(null))));
        var row = Ui.Spread(8, buttons, Ui.Text(Say("או אמור ״כן״ / ״לא״", "or say “yes” / “no”"), 10.5, quiet, lines: 1));
        row.Margin = new Thickness(0, 8, 0, 0);
        Children.Add(row);
        AutomationProperties.SetName(this, request.Title + (why.Length > 0 ? "\n" + why : ""));
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Assertive);
        Loaded += (_, _) => { if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); };
    }
}
