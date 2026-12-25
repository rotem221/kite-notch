using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kite.App;

/// <summary>Where Kite stays, chosen in the first run (and in Settings, in one row): a small
/// screen that shows the place, and the places themselves. Kite on the real
/// screen goes there at once.</summary>
public sealed class HomeChoice : Decorator
{
    public static string Title => Say("איפה Kite יהיה?", "Where should Kite stay?");
    public static string Row => Say("מקום על המסך", "Place on the screen");

    /// <summary>What the place means, in one line.</summary>
    public static string Words(KiteHome home) => home switch
    {
        KiteHome.Taskbar => Say("ליד השעון. מה שיש לו להגיד נפתח ממש מעליו", "Beside the clock. What it has to say opens right above"),
        KiteHome.Floating => Say("מעל שורת המשימות. אפשר לגרור אותו לכל מקום", "Above the taskbar. You can drag it anywhere"),
        KiteHome.Top => Say("לשונית קטנה, למעלה באמצע", "A small tab at the top, in the middle"),
        _ => Say("עולה כשפונים אליו או כשהוא עובד. בשאר הזמן רק סמל ליד השעון", "Comes up when you turn to it or while it works. Else only an icon by the clock"),
    };

    /// <summary>Where it does not stay in sight, it shows itself for a moment.</summary>
    public static void Appear(AppModel model, KiteHome home)
    {
        if (home == KiteHome.WhenNeeded && !model.IsRunning) model.FlashLine(Say("אני כאן", "I’m here"), 2.5);
    }

    private readonly AppModel model;
    private readonly HomePicture picture;
    private readonly Live list;

    public HomeChoice(AppModel model)
    {
        this.model = model;
        picture = new HomePicture(model.Settings.KiteHome) { Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
        list = new Live(Places);
        Child = Ui.Column(8, picture, WelcomeView.Heading(Title), list);
    }

    private WpfElement Places()
    {
        var now = model.Settings.KiteHome;
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-4, 4, -4, 0) };
        foreach (var home in Enum.GetValues<KiteHome>())
        {
            var on = home == now;
            grid.Children.Add(new PlaceTile(home.Title(), Words(home), on, () => Choose(home)));
        }
        return Ui.Column(8,
            Forms.Text(Words(now), Forms.Title3, Look.Now.Second).Centered(), grid,
            // (Windows hides a new icon behind the arrow until it is asked not to.)
            now == KiteHome.WhenNeeded
                ? Forms.Link(Say("להשאיר את הסמל גלוי ליד השעון", "Keep the icon in sight by the clock"), () => Permissions.OpenSettings("ms-settings:taskbar"))
                : Forms.Text(Say("אפשר לשנות בכל רגע בהגדרות.", "You can change it any time in Settings."), Forms.Callout, Look.Now.Third).Centered());
    }

    private void Choose(KiteHome home)
    {
        if (home == model.Settings.KiteHome) return;
        model.Settings = model.Settings with { KiteHome = home };
        picture.Show(home);
        list.Redraw();
        Appear(model, home);
    }
}

/// <summary>One of the places: a button that says whether it is the chosen one.</summary>
internal sealed class PlaceTile : ChoiceTile
{
    public PlaceTile(string name, string words, bool on, Action action)
        : base(Forms.Text(name, Forms.Body, on ? Look.Now.Text : Look.Now.Second, on ? FontWeights.SemiBold : FontWeights.Normal), name, on, action)
    {
        Height = 40;
        Margin = new Thickness(4);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        Radius = new CornerRadius(12);
        Background = Look.Now.Control;
        BorderBrush = Look.Now.Accent;
        BorderThickness = new Thickness(on ? 2 : 0);
        AutomationProperties.SetHelpText(this, words);
    }
}

/// <summary>A small screen with Kite in the chosen place. It listens for a moment, rests, and
/// so on; another choice, and it goes there.</summary>
internal sealed class HomePicture : Border
{
    private const double W = 444, H = 164, Bar = 32, Tall = 21, Rest = 48, Wide = 100;
    /// <summary>In a right-to-left Windows the clock is at the left.</summary>
    private static bool Mirrored => CultureInfo.InstalledUICulture.TextInfo.IsRightToLeft;

    private readonly Border kite;
    private readonly TextBlock word;
    private KiteHome home;
    private bool talks;
    private Job? turning;

    public HomePicture(KiteHome home)
    {
        this.home = home;
        Width = W;
        Height = H;
        FlowDirection = FlowDirection.LeftToRight;
        CornerRadius = new CornerRadius(18);
        Background = Ui.Frozen(new LinearGradientBrush([new(Theme.Hex("#DDF5FF"), 0), new(Theme.Hex("#B5D8FF"), 0.5), new(Theme.Hex("#6589FF"), 1)], new Point(0, 0), new Point(1, 1)));
        Clip = Ui.Frozen(new RectangleGeometry(new Rect(0, 0, W, H), 18, 18));
        var screen = new Canvas();
        void Put(FrameworkElement e, double x, double y, double w, double h) { (e.Width, e.Height) = (w, h); Canvas.SetLeft(e, Mirrored ? W - x - w : x); Canvas.SetTop(e, y); screen.Children.Add(e); }

        // A window, and the taskbar with its clock.
        var page = Ui.Box(null, Theme.Brush(Colors.White, 0.92), 8);
        page.Effect = Ui.Shadow(14, 4, 0.16);
        Put(page, 92, 30, 260, 74);
        for (var i = 0; i < 3; i++) Put(Ui.Box(null, Theme.Brush(Theme.Ink, 0.12), 3), 110, 50 + 15 * i, i == 2 ? 130 : 224, 6);
        Put(Ui.Box(null, Theme.Brush(Theme.Hex("#EEF3FC"), 0.95), 0), 0, H - Bar, W, Bar);
        string[] colours = ["#3A7BFF", "#FFB74A", "#4BC38A", "#8E7BFF"];
        for (var i = 0; i < 4; i++) Put(Ui.Box(null, Theme.Brush(colours[i], 0.85), 4), 176 + 24 * i, H - Bar / 2 - 8, 16, 16);
        var clock = Ui.Text("10:24", 11.5, Theme.Brush(Theme.Ink), FontWeights.Medium, lines: 1);
        clock.TextAlignment = Mirrored ? TextAlignment.Left : TextAlignment.Right;
        Put(clock, W - 62, H - Bar / 2 - 8, 44, 16);

        word = Ui.Text(WorkState.Listening.It.Text, 10, Brushes.White, FontWeights.Medium, lines: 1);
        word.HorizontalAlignment = HorizontalAlignment.Center;
        word.VerticalAlignment = VerticalAlignment.Center;
        word.Opacity = 0;
        var mark = Ui.Kite(14, 12, Theme.Brush(Theme.Glow));
        mark.HorizontalAlignment = HorizontalAlignment.Left;
        mark.VerticalAlignment = VerticalAlignment.Center;
        mark.Margin = new Thickness(8, 0, 0, 0);
        var sound = new Canvas { Width = 13, Height = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
        double[] bars = [5, 9, 11, 6];
        for (var i = 0; i < 4; i++)
        {
            var bar = Ui.Box(null, Theme.Brush("#6E93FF"), 1);
            (bar.Width, bar.Height) = (2, bars[i]);
            Canvas.SetLeft(bar, i * 3.6);
            Canvas.SetTop(bar, (11 - bars[i]) / 2);
            sound.Children.Add(bar);
        }
        kite = new Border { Background = Brushes.Black, Height = Tall, FlowDirection = Theme.Direction, Child = new Grid { Children = { word, mark, sound } } };
        screen.Children.Add(kite);
        Child = screen;
        AutomationProperties.SetName(this, HomeChoice.Words(home));
        Place(atOnce: true);
        Loaded += (_, _) => Turn();
        Unloaded += (_, _) => turning?.Cancel();
    }

    public void Show(KiteHome chosen)
    {
        home = chosen;
        AutomationProperties.SetName(this, HomeChoice.Words(home));
        talks = false;
        Place(atOnce: false);
        Turn();
    }

    private void Turn()
    {
        turning?.Cancel();
        if (!Theme.Moves) return;
        turning = Job.After(talks ? 1.8 : 1.5, () => { talks = !talks; Place(atOnce: false); Turn(); });
    }

    private void Place(bool atOnce)
    {
        // (With no movements: the place, as it is while Kite listens.)
        var open = talks || !Theme.Moves;
        var width = open ? Wide : Rest;
        var (x, y) = home switch
        {
            KiteHome.Taskbar => (Mirrored ? 72 : W - 72 - width, H - Bar / 2 - Tall / 2),
            KiteHome.Top => ((W - width) / 2, 0),
            _ => ((W - width) / 2, H - Bar - 7 - Tall),
        };
        kite.CornerRadius = home == KiteHome.Top ? new CornerRadius(0, 0, 10, 10) : new CornerRadius(Tall / 2);
        var seen = home != KiteHome.WhenNeeded || open ? 1.0 : 0;
        if (atOnce)
        {
            kite.Width = width;
            Canvas.SetLeft(kite, x);
            Canvas.SetTop(kite, y);
            kite.Opacity = seen;
            word.Opacity = open ? 1 : 0;
            return;
        }
        var spring = new Spring(0.45, 0.86);
        kite.Move(WidthProperty, width, spring);
        kite.Move(Canvas.LeftProperty, x, spring);
        kite.Move(Canvas.TopProperty, y, spring);
        kite.Move(OpacityProperty, seen, new Ease(0.25));
        word.Move(OpacityProperty, open ? 1 : 0, new Ease(0.18));
    }
}
