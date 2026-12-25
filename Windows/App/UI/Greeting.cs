using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Kitte.App;

/// <summary>"Welcome", once, when the first run is over: a card that rises beside the
/// clock, shows where Kitte lives and what to say first, and leaves by itself.
/// It never takes the keyboard. A click closes it.</summary>
public sealed class Greeting
{
    public static readonly Greeting Shared = new();
    private const string Seen = "Greeted";
    private KitteWindow? window;

    public void ShowOnce(double after)
    {
        if (Preferences.Bool(Seen)) return;
        Preferences.Set(Seen, true);
        Job.After(after, Show);
    }

    private void Show()
    {
        if (window is not null) return;
        var view = new GreetingView(Close);
        window = new KitteWindow { Title = "Kitte", Content = view };
        window.PlaceAt(Corner.Place(GreetingView.Size, gap: 0));
        window.Show();
        window.Raise();
        Forms.Announce(view, GreetingView.Title + ". " + GreetingView.Place);
    }

    /// <summary>Kitte has something to say or is spoken to: it opens where this stands.</summary>
    public void MakeRoom() => (window?.Content as GreetingView)?.Go();

    private void Close()
    {
        window?.Close();
        window = null;
    }
}

/// <summary>The corner of the screen where the clock and Kitte's icon are.</summary>
internal static class Corner
{
    /// <summary>On the left when Windows itself is in a language read from right to left.</summary>
    public static bool AtLeft { get; } = CultureInfo.InstalledUICulture.TextInfo.IsRightToLeft || CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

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
    /// <summary>The window; the card has room around it for its shadow and its bounce.</summary>
    public static readonly Size Size = new(420, 270);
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

    private readonly Action close;
    private readonly PressCard card;
    private readonly TextBlock place;
    private readonly Border example;
    private readonly FrameworkElement kite;
    private readonly ScaleTransform size = new(1, 1);
    private readonly TranslateTransform rise = new();
    private Job? staying;
    private bool leaving;

    public GreetingView(Action close)
    {
        this.close = close;
        Width = Size.Width;
        Height = Size.Height;
        FlowDirection = Theme.Direction;
        var ink = Theme.Brush(Theme.Ink);
        TextElement.SetForeground(this, ink);

        kite = Ui.Kitte(62, 52, ink);
        // (Its own transform puts the shape in its box: it sways in a box around it.)
        var sways = new Border { Child = kite, HorizontalAlignment = HorizontalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
        place = Forms.Text(Place, 15, Theme.Brush(Theme.Ink, 0.78)).Centered();
        example = Ui.Box(Forms.Text(Example, 14, ink, FontWeights.Medium), Theme.Brush(Colors.White, 0.62), 16, new Thickness(14, 7, 14, 7));
        example.HorizontalAlignment = HorizontalAlignment.Center;
        var words = Ui.Column(0, sways, Forms.Text(Title, 24, ink, FontWeights.Bold).Centered().Above(12), place.Above(4), example.Above(14));
        words.Margin = new Thickness(20, 22, 20, 20);
        card = new PressCard(Title + ". " + Place + " " + Example, () => _ = Leave())
        {
            Width = 360, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 16),
            RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new TransformGroup { Children = { size, rise } }, Opacity = 0,
            Children =
            {
                new Border { Background = TourView.Paper, CornerRadius = new CornerRadius(26), Effect = Ui.FloatingShadow() },
                new Border { BorderBrush = Theme.Brush(Colors.White, 0.7), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26), Child = words },
            },
        };
        Child = card;
        Loaded += (_, _) => { Arrive(sways); staying ??= Job.Start(Stay); };
        Unloaded += (_, _) => staying?.Cancel();
    }

    private void Arrive(Border sways)
    {
        var still = !Theme.Moves;
        card.Move(OpacityProperty, 1, new Ease(0.25));
        // The words a moment after the card.
        foreach (FrameworkElement e in new FrameworkElement[] { place, example })
        {
            e.Opacity = 0;
            e.Move(OpacityProperty, 1, new Ease(0.4), after: still ? 0 : 0.28);
            if (still) continue;
            var up = new TranslateTransform(0, 6);
            e.RenderTransform = up;
            up.Move(TranslateTransform.YProperty, 0, new Ease(0.4), after: 0.28);
        }
        if (still) return;
        size.ScaleX = size.ScaleY = 0.3;
        rise.Y = 30;
        size.Move(ScaleTransform.ScaleXProperty, 1, Spring.Arrive);
        size.Move(ScaleTransform.ScaleYProperty, 1, Spring.Arrive);
        rise.Move(TranslateTransform.YProperty, 0, Spring.Arrive);
        // A kite in a light wind.
        var (turn, lift) = (new RotateTransform(-5), new TranslateTransform(0, 2));
        sways.RenderTransform = new TransformGroup { Children = { turn, lift } };
        DoubleAnimation Sway(double from, double to) => new(from, to, TimeSpan.FromSeconds(1.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        turn.BeginAnimation(RotateTransform.AngleProperty, Sway(-5, 5));
        lift.BeginAnimation(TranslateTransform.YProperty, Sway(2, -3));
        // (Without an end, it would go on also when the card is gone.)
        Unloaded += (_, _) => { turn.BeginAnimation(RotateTransform.AngleProperty, null); lift.BeginAnimation(TranslateTransform.YProperty, null); };
    }

    /// <summary>Long enough to read, and longer while the pointer is on it.</summary>
    private async Task Stay(CancellationToken cancel)
    {
        var left = 8.0;
        while (left > 0)
        {
            if (!await MainActor.Sleep(0.25, cancel)) return;
            if (!card.IsMouseOver) left -= 0.25;
        }
        await Leave();
    }

    public void Go() => _ = Leave();

    /// <summary>Back to the clock it came from.</summary>
    private async Task Leave()
    {
        if (leaving) return;
        leaving = true;
        var quick = new Ease(0.24, EasingMode.EaseIn);
        card.Move(OpacityProperty, 0, quick);
        if (Theme.Moves)
        {
            size.Move(ScaleTransform.ScaleXProperty, 0.3, quick);
            size.Move(ScaleTransform.ScaleYProperty, 0.3, quick);
            rise.Move(TranslateTransform.YProperty, 30, quick);
        }
        await MainActor.Sleep(0.28);
        close();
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
