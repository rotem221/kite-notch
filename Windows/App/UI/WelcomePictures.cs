using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Kite.App;

/// <summary>The pictures of the first-run screens: Kite's own interface, moving
/// (<see cref="KiteScene"/>), Kite beside the brains to choose from, and the place
/// by the clock where it lives.</summary>
public sealed class WelcomePicture : Decorator
{
    public enum Kind { Talk, Work, Approve, Brain, Place }

    public static readonly Size Size = new(444, 277);
    /// <summary>Of the pictures with more than words under them: a key to paste, a switch.</summary>
    private const double Low = 200;

    /// <param name="chosen">The picture of the brains is also where one is chosen.</param>
    public WelcomePicture(Kind kind, ProviderKind chosen = ProviderKind.ClaudeCode, Action<ProviderKind>? choose = null)
    {
        Width = Size.Width;
        Height = kind is Kind.Brain or Kind.Place ? Low : Size.Height;
        Child = kind switch
        {
            Kind.Talk => new KiteScenePlayer(KiteScene.Kind.Talk, Size.Width),
            Kind.Work => new KiteScenePlayer(KiteScene.Kind.Work, Size.Width),
            Kind.Approve => new KiteScenePlayer(KiteScene.Kind.Approve, Size.Width),
            Kind.Brain => Ground(Link(chosen, choose ?? (_ => { }))),
            _ => Ground(Corner()),
        };
    }

    private static Border Ground(WpfElement inside)
    {
        var sky = Ui.Frozen(new LinearGradientBrush([new(Theme.Hex("#DDF5FF"), 0), new(Theme.Hex("#B5D8FF"), 0.5), new(Theme.Hex("#6589FF"), 1)], new Point(0, 0), new Point(1, 1)));
        var box = Ui.Box(inside, sky, 18);
        box.Width = Size.Width;
        box.Height = Low;
        box.FlowDirection = FlowDirection.LeftToRight;
        box.Clip = Ui.Frozen(new RectangleGeometry(new Rect(0, 0, Size.Width, Low), 18, 18));
        return box;
    }

    // MARK: Kite and its brain

    private static FrameworkElement Link(ProviderKind chosen, Action<ProviderKind> choose)
    {
        var kite = Ui.Kite(74, 62, Theme.Brush(Theme.Ink));
        kite.HorizontalAlignment = HorizontalAlignment.Center;
        kite.VerticalAlignment = VerticalAlignment.Center;
        var home = Ui.Box(kite, Theme.Brush(Colors.White, 0.75), 26);
        home.Width = home.Height = 112;
        home.VerticalAlignment = VerticalAlignment.Center;
        var tiles = Ui.Column(12, [.. Enum.GetValues<ProviderKind>().Select(k => (WpfElement)Tile(k, k == chosen, choose))]);
        tiles.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Row(18, home, Dots(), tiles);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    /// <summary>Three dots; the dark one goes round while movements are on.</summary>
    private static FrameworkElement Dots()
    {
        var dots = Enumerable.Range(0, 3).Select(_ => Ui.Dot(7, Theme.Brush(Theme.Ink))).ToArray();
        for (var i = 0; i < 3; i++)
        {
            var dot = dots[i];
            var mine = i;
            dot.Opacity = i == 0 ? 0.9 : 0.3;
            if (!Theme.Moves) continue;
            var turn = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(1), RepeatBehavior = RepeatBehavior.Forever };
            for (var step = 0; step < 3; step++) turn.KeyFrames.Add(new DiscreteDoubleKeyFrame(step == mine ? 0.9 : 0.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(step / 3.0))));
            dot.Loaded += (_, _) => dot.BeginAnimation(OpacityProperty, turn);
            dot.Unloaded += (_, _) => dot.BeginAnimation(OpacityProperty, null);
        }
        var row = Ui.Row(6, dots);
        row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    private static PlainButton Tile(ProviderKind kind, bool on, Action<ProviderKind> choose)
    {
        var icon = Brand.Icon(kind, 40);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var words = Ui.Column(1, Ui.Text(Brand.Name(kind), 17, Theme.Brush(Theme.Ink), FontWeights.SemiBold), Ui.Text((kind == ProviderKind.Codex ? Say("מנוי או מפתח", "Plan or key") : Say("מפתח API", "API key")), 12, Theme.Brush(Theme.Ink, 0.65)));
        words.VerticalAlignment = VerticalAlignment.Center;
        return new BrainTile(Ui.Row(10, icon, words), Brand.Name(kind) + ", " + (kind == ProviderKind.Codex ? Say("מנוי או מפתח", "Plan or key") : Say("מפתח API", "API key")), on, () => choose(kind));
    }

    // MARK: By the clock

    /// <summary>The end of the taskbar, larger than it is, with Kite's icon in it.</summary>
    private static FrameworkElement Corner()
    {
        var ink = Theme.Brush(Theme.Ink);
        var kite = Ui.Kite(40, 33, ink);
        kite.HorizontalAlignment = HorizontalAlignment.Center;
        kite.VerticalAlignment = VerticalAlignment.Center;
        var place = Ui.Box(kite, Brushes.White, 14, stroke: Theme.Brush(Theme.Blue), line: 3);
        place.Width = place.Height = 62;
        var more = new System.Windows.Shapes.Path { Data = Ui.Frozen(Geometry.Parse("M0,7 L7,0 L14,7")), Stroke = Theme.Brush(Theme.Ink, 0.7), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        more.VerticalAlignment = VerticalAlignment.Center;
        var clock = Ui.Column(2, Ui.Text("10:24", 19, ink, FontWeights.Medium), Ui.Text("24/03/2026", 14, Theme.Brush(Theme.Ink, 0.7)));
        foreach (var line in clock.Children.OfType<TextBlock>()) line.TextAlignment = TextAlignment.Right;
        clock.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Row(20, more, place, clock);
        row.HorizontalAlignment = HorizontalAlignment.Right;
        row.Margin = new Thickness(0, 0, 24, 0);
        var bar = Ui.Box(row, Theme.Brush(Theme.Hex("#EEF3FC"), 0.94), 0);
        bar.Height = 88;
        bar.VerticalAlignment = VerticalAlignment.Bottom;
        // (The lower part of a full picture.)
        var whole = new Grid { Height = Size.Height, Margin = new Thickness(0, Low - Size.Height, 0, 0) };
        whole.Children.Add(new System.Windows.Shapes.Path { Data = Ui.Frozen(Geometry.Parse("M0,150 C90,100 190,130 280,150 C350,166 400,140 444,118 L444,277 L0,277 Z")), Fill = Theme.Brush(Theme.Hex("#7FA5FA"), 0.75) });
        whole.Children.Add(new System.Windows.Shapes.Path { Data = Ui.Frozen(Geometry.Parse("M0,196 C110,158 230,160 320,184 C370,196 410,186 444,172 L444,277 L0,277 Z")), Fill = Theme.Brush(Theme.Hex("#5F86F2"), 0.8) });
        whole.Children.Add(bar);
        return whole;
    }
}

/// <summary>One of the brains in the picture: a button that says whether it is the chosen one.</summary>
internal sealed class BrainTile : PlainButton
{
    private readonly bool on;

    public BrainTile(WpfElement inside, string name, bool on, Action action) : base(inside, name, action, hint: false)
    {
        this.on = on;
        Width = 172;
        Height = 78;
        Padding = new Thickness(14, 0, 14, 0);
        HorizontalContentAlignment = HorizontalAlignment.Left;
        Radius = new CornerRadius(22);
        Background = Theme.Brush(Colors.White, on ? 0.92 : 0.45);
        BorderBrush = Theme.Brush(Theme.Ink);
        BorderThickness = new Thickness(on ? 2.5 : 0);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(BrainTile owner) : ButtonAutomationPeer(owner), System.Windows.Automation.Provider.ISelectionItemProvider
    {
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.SelectionItem ? this : base.GetPattern(pattern);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.RadioButton;
        public bool IsSelected => owner.on;
        public System.Windows.Automation.Provider.IRawElementProviderSimple? SelectionContainer => null;
        public void Select() => owner.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        public void AddToSelection() => Select();
        public void RemoveFromSelection() { }
    }
}

/// <summary>How each brain looks: its name and a plain symbol. The logos of Anthropic
/// and OpenAI are theirs, and showing them in an app takes their permission.</summary>
public static class Brand
{
    public static string Name(ProviderKind kind) => kind == ProviderKind.Codex ? "Codex" : "Claude";
    public static string Maker(ProviderKind kind) => kind == ProviderKind.Codex ? "OpenAI" : "Anthropic";

    // (Windows' icon font has neither a brain nor a terminal.)
    private static readonly Geometry terminal = Ui.Frozen(Geometry.Parse("M7,8 H33 A3,3 0 0 1 36,11 V29 A3,3 0 0 1 33,32 H7 A3,3 0 0 1 4,29 V11 A3,3 0 0 1 7,8 Z M11,15 L16,20 L11,25 M19,25 H27"));
    private static readonly Geometry thought = Ui.Frozen(Geometry.Parse(
        "M20,9 C17,4 9,6 10,12 C5,13 4,20 8,22 C5,27 9,33 14,31 C16,35 20,34 20,30 Z M20,9 C23,4 31,6 30,12 C35,13 36,20 32,22 C35,27 31,33 26,31 C24,35 20,34 20,30 " +
        "M14,14 C15,16 17,16 17,18 M13,24 C15,23 16,24 17,26 M26,14 C25,16 23,16 23,18 M27,24 C25,23 24,24 23,26"));

    public static FrameworkElement Icon(ProviderKind kind, double size) => new Viewbox
    {
        Width = size, Height = size, FlowDirection = FlowDirection.LeftToRight,
        Child = new Canvas
        {
            Width = 40, Height = 40,
            Children =
            {
                new System.Windows.Shapes.Path
                {
                    Data = kind == ProviderKind.Codex ? terminal : thought, Stroke = Theme.Brush(Theme.Ink), StrokeThickness = 2.4,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                },
            },
        },
    };
}
