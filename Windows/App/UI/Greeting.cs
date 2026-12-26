using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Kitte.App;

/// <summary>"Welcome", once, when the first run is over: a card beside Kitte's place, in which the
/// kite writes Kitte's name (<see cref="KitteIntro"/>). Then the capsule opens, the kite flies from the card
/// to its place there, and the card says where Kitte lives and what to say first. It leaves
/// by itself. It never takes the keyboard. A click closes it.</summary>
public sealed class Greeting
{
    public static readonly Greeting Shared = new();
    private const string Seen = "Greeted";
    private KitteWindow? window;
    private Job? coming;
    private Action? opensKitte, stopsSound;
    private BubbleController? bubble;

    /// <summary>It was not shown yet.</summary>
    public bool IsDue => !Preferences.Bool(Seen);

    /// <summary>The capsule is away until the name is written (<see cref="BubbleController.PrepareArrival"/>);
    /// it is always called back, once.</summary>
    public void ShowOnce(double after, BubbleController bubble, SoundFX sounds)
    {
        if (!IsDue || coming is not null || window is not null) return;
        Preferences.Set(Seen, true);
        this.bubble = bubble;
        opensKitte = () => bubble.Arrive(() => { });
        coming = Job.Start(async cancel =>
        {
            try
            {
                var files = Theme.Moves ? IntroFiles.Read() : Task.FromResult<(KitteIntro?, short[])>((null, []));
                if (!await MainActor.Sleep(after, cancel)) return;
                var (intro, sound) = await files;
                // (Its place in the taskbar is looked for in the first moments.)
                for (var i = 0; i < 40 && bubble.KittePlace is null; i++) if (!await MainActor.Sleep(0.1, cancel)) return;
                if (cancel.IsCancellationRequested) return;
                Show(intro, sound, bubble, sounds);
            }
            catch (Exception e) when (!Mishaps.IsDrawingGone(e)) { Safety.Log("the welcome", e); Close(); }
        });
    }

    private void Show(KitteIntro? intro, short[] sound, BubbleController bubble, SoundFX sounds)
    {
        var screen = Screens.Main;
        var home = bubble.KittePlace ?? Corner.Clock;
        var (place, card) = Corner.Beside(home, GreetingView.Card, screen);
        // (The intro has its own sound; without it the capsule opens with the usual one.)
        if (intro is null) { var opens = opensKitte; opensKitte = () => { sounds.Play(InterfaceSound.Open); opens?.Invoke(); }; }
        else { var opens = opensKitte; opensKitte = () => { bubble.State.KiteAway = true; opens?.Invoke(); }; }
        Point Inside(CGPoint p) => new((p.X - place.MinX) / screen.Scale, (p.Y - place.MinY) / screen.Scale);
        var view = new GreetingView(intro, new Rect(Inside(card.Origin), GreetingView.Card), () => Inside(bubble.KiteNow ?? home), step =>
        {
            switch (step)
            {
                case GreetingView.Step.Begins: stopsSound = sounds.PlayRecorded(sound); break;
                case GreetingView.Step.Skipped: Quiet(); break;
                case GreetingView.Step.Written: OpenKitte(); break;
                case GreetingView.Step.Landed: bubble.State.KiteAway = false; break;
                case GreetingView.Step.Closed: Close(); break;
            }
        });
        window = new KitteWindow { Title = "Kitte", Content = view };
        window.PlaceAt(place);
        window.Show();
        window.Raise();
        Forms.Announce(view, GreetingView.Title + ". " + GreetingView.Place);
    }

    /// <summary>Kitte has something to say or is spoken to: it opens where this stands.</summary>
    public void MakeRoom()
    {
        if (opensKitte is null && window is null) return;
        coming?.Cancel();
        OpenKitte();
        Quiet();
        if (bubble is { } b) b.State.KiteAway = false;
        (window?.Content as GreetingView)?.Go();
    }

    private void OpenKitte()
    {
        var open = opensKitte;
        opensKitte = null;
        open?.Invoke();
    }

    private void Quiet()
    {
        stopsSound?.Invoke();
        stopsSound = null;
    }

    private void Close()
    {
        OpenKitte();
        Quiet();
        if (bubble is { } b) b.State.KiteAway = false;
        window?.Close();
        window = null;
    }
}

/// <summary>The corner of the screen where the clock and Kitte's icon are.</summary>
internal static class Corner
{
    /// <summary>On the left when Windows itself is in a language read from right to left.</summary>
    public static bool AtLeft { get; } = CultureInfo.InstalledUICulture.TextInfo.IsRightToLeft || CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>About where the clock is, for a Kitte that is seen only when it is needed.</summary>
    public static CGPoint Clock
    {
        get
        {
            var s = Screens.Main;
            var away = 60 * s.Scale;
            return new(AtLeft ? s.Frame.MinX + away : s.Frame.MaxX - away, s.Frame.MaxY - s.Work.MaxY is > 0 and var bar ? s.Frame.MaxY - bar / 2 : s.Frame.MaxY - 20 * s.Scale);
        }
    }

    /// <summary>A card above Kitte's place, or below one in the upper half; and a window with room for the
    /// card's shadow and for the way from it to that place. In pixels.</summary>
    /// <param name="card">Its size, in units.</param>
    public static (CGRect Window, CGRect Card) Beside(CGPoint home, Size card, ScreenArea screen)
    {
        double s = screen.Scale, w = card.Width * s, h = card.Height * s, edge = 16 * s, away = 32 * s;
        var free = screen.Work;
        var x = Math.Clamp(home.X - w / 2, free.MinX + edge, Math.Max(free.MinX + edge, free.MaxX - edge - w));
        var y = home.Y < free.MidY ? Math.Max(home.Y + away, free.MinY + edge) : Math.Min(home.Y - away, free.MaxY - edge) - h;
        var place = new CGRect(Math.Round(x), Math.Round(y), w, h);
        var all = place.InsetBy(-30 * s, -30 * s).Union(new CGRect(home, CGSize.Zero).InsetBy(-40 * s, -40 * s)).Intersection(screen.Frame);
        return (new(Math.Floor(all.MinX), Math.Floor(all.MinY), Math.Ceiling(all.Width), Math.Ceiling(all.Height)), place);
    }

    /// <param name="size">In units of a window.</param>
    public static CGRect Place(Size size, double gap)
    {
        var screen = Screens.Main;
        double w = Math.Ceiling(size.Width * screen.Scale), h = Math.Ceiling(size.Height * screen.Scale), away = gap * screen.Scale;
        return new CGRect(AtLeft ? screen.Work.MinX + away : screen.Work.MaxX - w - away, screen.Work.MaxY - h - away, w, h);
    }
}

public sealed class GreetingView : Decorator
{
    public enum Step { Begins, Skipped, Written, Landed, Closed }

    /// <summary>One size from the first moment of the intro to the end.</summary>
    public static readonly Size Card = new(360, 202);
    public static string Title => Say("ברוכים הבאים ל-Kitte", "Welcome to Kitte");
    public static string Place
    {
        get
        {
            var s = AppDelegate.Shared?.Model.Settings ?? new AppSettings();
            var keys = s.Shortcut(ShortcutAction.Listen).Title;
            var here = s.KitteHome switch
            {
                KitteHome.Floating => Say("אני כאן, על המסך.", "I live here, on the screen."),
                KitteHome.Top => Say("אני כאן, למעלה באמצע.", "I live here, at the top."),
                _ => Say("אני כאן, ליד השעון.", "I live here, by the clock."),
            };
            return here + Say($" לוחצים \u2066{keys}\u2069 ומדברים.", $" Press {keys} and talk.");
        }
    }
    public static string Example => Say("למשל: ״תפתח לי את היומן״", "Try: “Open my calendar”");

    private readonly KitteIntro? intro;
    private readonly KitteIntroView? drawn;
    private readonly Action<Step> tell;
    private readonly PressCard card;
    private readonly StackPanel words;
    private readonly Grid stage;
    private readonly ScaleTransform size = new(1, 1);
    private readonly TranslateTransform rise = new(), up = new();
    private Job? playing;
    private double? began;
    private bool wordsShown, hurry, leaving;

    /// <param name="intro">The name comes first, in the same card. Null: only the words.</param>
    /// <param name="place">The card, in this element; and <paramref name="home"/> the middle of the kite in the capsule.</param>
    public GreetingView(KitteIntro? intro, Rect place, Func<Point> home, Action<Step> tell)
    {
        this.intro = intro;
        this.tell = tell;
        FlowDirection = FlowDirection.LeftToRight;
        var ink = Theme.Brush(Theme.Ink);
        var example = Ui.Box(Forms.Text(Example, 14, ink, FontWeights.Medium), Theme.Brush(Colors.White, 0.62), 16, new Thickness(14, 7, 14, 7));
        example.HorizontalAlignment = HorizontalAlignment.Center;
        // (No kite here: it is in its place already.)
        words = Ui.Column(0, Forms.Text(Title, 26, ink, FontWeights.Bold).Centered(), Forms.Text(Place, 15, Theme.Brush(Theme.Ink, 0.78)).Centered().Above(6), example.Above(18));
        words.VerticalAlignment = VerticalAlignment.Center;
        words.Margin = new Thickness(16, 0, 16, 0);
        words.Opacity = 0;
        words.RenderTransform = up;
        card = new PressCard(Title + ". " + Place + " " + Example, Press)
        {
            Width = place.Width, Height = place.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(place.X, place.Y, 0, 0),
            FlowDirection = Theme.Direction,
            Children =
            {
                // (The light on the paper comes from the left in both languages.)
                new Border { Background = TourView.Paper, CornerRadius = new CornerRadius(26), Effect = Ui.FloatingShadow(), FlowDirection = FlowDirection.LeftToRight },
                new Border { BorderBrush = Theme.Brush(Colors.White, 0.7), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26), Child = words },
            },
        };
        TextElement.SetForeground(card, ink);
        // It comes out of Kitte's place, and goes back there.
        var from = home();
        size.CenterX = place.X + place.Width / 2;
        size.CenterY = from.Y < place.Y ? place.Y : place.Bottom;
        away = from.Y < place.Y ? -30 : 30;
        stage = new Grid { Children = { card }, Opacity = 0, RenderTransform = new TransformGroup { Children = { size, rise } } };
        if (intro is not null) stage.Children.Add(drawn = new KitteIntroView(intro, new Point(place.X + place.Width / 2, place.Y + place.Height / 2), home));
        Child = stage;
        Loaded += (_, _) => playing ??= Job.Start(Play);
        Unloaded += (_, _) => playing?.Cancel();
    }

    private readonly double away;

    private async Task Play(CancellationToken cancel)
    {
        stage.Move(OpacityProperty, 1, new Ease(0.25));
        if (Theme.Moves)
        {
            size.ScaleX = size.ScaleY = 0.3;
            rise.Y = away;
            size.Move(ScaleTransform.ScaleXProperty, 1, Spring.Arrive);
            size.Move(ScaleTransform.ScaleYProperty, 1, Spring.Arrive);
            rise.Move(TranslateTransform.YProperty, 0, Spring.Arrive);
        }
        if (drawn is not null)
        {
            if (!await MainActor.Sleep(0.3, cancel)) return;
            if (!hurry) tell(Step.Begins);
            began = PenClock.Now;
            drawn.Play(() => PenClock.Now - began ?? 0);
            if (!await Reach(KitteIntro.Written, cancel)) return;
            tell(Step.Written);
            if (!await Reach(KitteIntro.Lands - 0.1, cancel)) return;
            ShowWords(0.5);
            if (!await Reach(KitteIntro.Lands, cancel)) return;
            tell(Step.Landed);
        }
        else
        {
            if (!await MainActor.Sleep(0.2, cancel)) return;
            tell(Step.Written);
            ShowWords(0.4);
        }
        // Long enough to read, and longer while the pointer is on it.
        var left = 8.0;
        while (left > 0)
        {
            if (!await MainActor.Sleep(0.25, cancel)) return;
            if (!card.IsMouseOver) left -= 0.25;
        }
        await Leave();
    }

    /// <summary>Waits for a moment of the intro. (A click goes straight to the end of the writing.)</summary>
    private async Task<bool> Reach(double moment, CancellationToken cancel)
    {
        while (true)
        {
            var now = PenClock.Now - began ?? 0;
            if (hurry && now < KitteIntro.Written) { began = PenClock.Now - KitteIntro.Written; continue; }
            if (now >= moment) return !cancel.IsCancellationRequested;
            if (!await MainActor.Sleep(Math.Min(0.05, moment - now), cancel)) return false;
        }
    }

    private void ShowWords(double seconds)
    {
        wordsShown = true;
        words.Move(OpacityProperty, 1, new Ease(seconds));
        if (!Theme.Moves) return;
        up.Y = 8;
        up.Move(TranslateTransform.YProperty, 0, new Ease(seconds));
    }

    private void Press()
    {
        if (wordsShown) { _ = Leave(); return; }
        if (hurry) return;
        hurry = true;
        tell(Step.Skipped);
    }

    public void Go() => _ = Leave();

    /// <summary>Back to the place it came from.</summary>
    private async Task Leave()
    {
        if (leaving) return;
        leaving = true;
        playing?.Cancel();
        var quick = new Ease(0.24, EasingMode.EaseIn);
        stage.Move(OpacityProperty, 0, quick);
        if (Theme.Moves)
        {
            size.Move(ScaleTransform.ScaleXProperty, 0.3, quick);
            size.Move(ScaleTransform.ScaleYProperty, 0.3, quick);
            rise.Move(TranslateTransform.YProperty, away, quick);
        }
        await MainActor.Sleep(0.28);
        tell(Step.Closed);
    }

    /// <summary>All of it is one button, for the mouse and for a screen reader.</summary>
    private sealed class PressCard : Grid
    {
        private readonly Action press;
        public PressCard(string name, Action press)
        {
            this.press = press;
            Background = Ui.AlmostClear;
            AutomationProperties.SetName(this, name);
            AutomationProperties.SetHelpText(this, Say("סגירה", "Close"));
            MouseLeftButtonUp += (_, _) => press();
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer(PressCard owner) : FrameworkElementAutomationPeer(owner), System.Windows.Automation.Provider.IInvokeProvider
        {
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
            protected override bool IsControlElementCore() => true;
            protected override bool IsContentElementCore() => true;
            public void Invoke() => MainActor.Post(owner.press);
        }
    }
}
