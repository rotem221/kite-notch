using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>"What can you do?": a window that plays one example after another. It
/// never takes the keyboard; a request that is said meanwhile closes it.</summary>
public sealed class Tour
{
    public static readonly Tour Shared = new();
    private KitteWindow? window;
    private IDisposable? keys;
    private TourState state = new();

    public bool IsOpen => window is not null;

    public void Show(GuideTalk.Request about)
    {
        Close();
        state = new TourState();
        state.Begin(about);
        // On the display with the pointer, in the middle of what the taskbar leaves.
        GetCursorPos(out var at);
        var screen = Screens.At(new CGPoint(at.X, at.Y));
        double w = Math.Min(TourView.Size.Width * screen.Scale, screen.Work.Width), h = Math.Min(TourView.Size.Height * screen.Scale, screen.Work.Height);
        var view = new TourView(state, Close);
        window = new KitteWindow { Title = Say("מדריך Kitte", "Kitte’s guide"), Content = new Viewbox { Child = view, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly } };
        // It can be held anywhere that is not a button.
        var mine = window;
        window.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) mine.DragMove(); };
        window.PlaceAt(new CGRect(screen.Work.MidX - w / 2, screen.Work.MidY - h / 2, w, h));
        window.Show();
        window.Raise();
        // One Esc is enough here, whichever app has the keyboard.
        keys = UserInput.Listen(e => { if (e.Kind == HandKind.KeyDown && e.Key == 0x1B) Close(); });
        InputManager.Current.PreProcessInput += Own;
        state.Announce(view);
    }

    /// <summary>Esc in a window of Kitte's own, of which <see cref="UserInput"/> says nothing.</summary>
    private void Own(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is not KeyEventArgs { Key: Key.Escape } key || key.RoutedEvent != Keyboard.PreviewKeyDownEvent) return;
        e.Cancel();
        MainActor.Post(Close);
    }

    public void Move(GuideTalkMove m)
    {
        switch (m)
        {
            case GuideTalkMove.Next: if (state.IsLast) Close(); else state.Go(1); break;
            case GuideTalkMove.Back: state.Go(-1); break;
            case GuideTalkMove.Again: state.Again(); break;
            case GuideTalkMove.Close: Close(); break;
        }
    }

    public void Close()
    {
        keys?.Dispose();
        keys = null;
        InputManager.Current.PreProcessInput -= Own;
        if (window is not { } old) return;
        window = null;
        state.Shown = false;
        // The window goes once the card has faded.
        Job.After(0.25, old.Close);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out Spot at);
}

public sealed class TourState : Observable
{
    public IReadOnlyList<Ability> Pages { get; private set; } = Abilities.All;
    public int At { get; private set; }
    /// <summary>Grows each time a page begins, also the same one again.</summary>
    public int Turn { get => turn; private set => Set(ref turn, value); }
    private int turn;
    /// <summary>Which way the pages move.</summary>
    public bool Forward { get; private set; } = true;
    public bool Shown { get => shown; set => Set(ref shown, value); }
    private bool shown = true;

    public Ability Page => Pages[Math.Min(At, Pages.Count - 1)];
    public bool IsLast => At == Pages.Count - 1;
    private WpfElement? view;

    public void Begin(GuideTalk.Request about)
    {
        Pages = about is GuideTalk.Request.One(var a) ? [a] : Abilities.All;
        At = 0;
        Turn += 1;
    }

    public void Go(int by)
    {
        var to = Math.Min(Math.Max(At + by, 0), Pages.Count - 1);
        if (to == At) return;
        Forward = to > At;
        At = to;
        Turn += 1;
        if (view is not null) Announce(view);
    }

    public void Again() => Turn += 1;

    public void Announce(WpfElement from)
    {
        view = from;
        Forms.Announce(from, Page.Title() + ". " + Page.Line() + " " + Say("למשל", "For example") + ": " + Page.Example());
    }
}

public sealed class TourView : Decorator
{
    /// <summary>The window; the card has room around it for its shadow.</summary>
    public static readonly Size Size = new(640, 640);

    private static readonly Brush ink = Theme.Brush(Theme.Ink);
    internal static readonly Brush Paper = Ui.Frozen(new LinearGradientBrush([new(Theme.Hex("#F3FAFF"), 0), new(Theme.Hex("#DCEBFF"), 0.5), new(Theme.Hex("#B9CFFF"), 1)], new Point(0, 0), new Point(1, 1)));

    private readonly TourState state;
    private readonly Action close;
    private readonly Grid scenes = new() { Height = 340 };
    private readonly Grid pages = new();
    private readonly ContentControl footer = new() { Focusable = false, Height = 30, Margin = new Thickness(0, 16, 0, 0) };
    private readonly Grid card;
    private int at = -1;
    private Job? playing;
    private IDisposable? following;

    public TourView(TourState state, Action close)
    {
        this.state = state;
        this.close = close;
        Width = Size.Width;
        Height = Size.Height;
        FlowDirection = Theme.Direction;
        TextElement.SetForeground(this, ink);

        var body = Ui.Column(0, scenes, pages, footer);
        body.Margin = new Thickness(28, 28, 28, 20);
        var shut = new CircleButton("xmark", Say("סגירה", "Close"), Theme.Hex("#E6FFFFFF"), Theme.Ink, close, 26, 10) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10) };
        // The shadow is of the ground alone: with the moving picture in it, it would be made again for each picture.
        card = new Grid
        {
            Width = 600, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 1),
            Children =
            {
                new Border { Background = Paper, CornerRadius = new CornerRadius(30), Effect = Ui.FloatingShadow() },
                new Border { BorderBrush = Theme.Brush(Colors.White, 0.7), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(30), Child = body },
                shut,
            },
        };
        Child = card;
        Loaded += (_, _) =>
        {
            following ??= state.Follow(Changed, nameof(TourState.Turn), nameof(TourState.Shown));
            Page();
            Arrive();
        };
        Unloaded += (_, _) => { following?.Dispose(); following = null; playing?.Cancel(); };
    }

    // MARK: Coming and going

    /// <summary>It rises from the taskbar, where Kitte's capsule is, and goes back there.</summary>
    private void Arrive()
    {
        var (size, place) = (new ScaleTransform(1, 1), new TranslateTransform());
        card.RenderTransform = new TransformGroup { Children = { size, place } };
        card.Opacity = 0;
        card.Move(OpacityProperty, 1, new Ease(0.25));
        if (!Theme.Moves) return;
        size.ScaleX = size.ScaleY = 0.86;
        place.Y = 40;
        var spring = new Spring(0.45, 0.86);
        size.Move(ScaleTransform.ScaleXProperty, 1, spring);
        size.Move(ScaleTransform.ScaleYProperty, 1, spring);
        place.Move(TranslateTransform.YProperty, 0, spring);
    }

    private void Leave()
    {
        playing?.Cancel();
        var quick = new Ease(0.2, System.Windows.Media.Animation.EasingMode.EaseIn);
        card.Move(OpacityProperty, 0, quick);
        if (!Theme.Moves || card.RenderTransform is not TransformGroup { Children: [ScaleTransform size, TranslateTransform place] }) return;
        size.Move(ScaleTransform.ScaleXProperty, 0.86, quick);
        size.Move(ScaleTransform.ScaleYProperty, 0.86, quick);
        place.Move(TranslateTransform.YProperty, 40, quick);
    }

    private void Changed() { if (state.Shown) Page(); else Leave(); }

    // MARK: Pages

    private void Page()
    {
        // The example from its beginning, over the old one while that fades.
        Turn(scenes, new KitteScenePlayer(state.Page.Scene(), 544) { HorizontalAlignment = HorizontalAlignment.Center }, 0);
        // The next page comes from the side the text goes to, the old one leaves the other way.
        if (at != state.At) Turn(pages, Words(), at < 0 || !Theme.Moves ? 0 : 46 * (state.Forward ? 1 : -1));
        at = state.At;
        footer.Content = Footer();
        playing?.Cancel();
        playing = Job.Start(Play);
    }

    private static void Turn(Grid place, FrameworkElement now, double from)
    {
        var before = place.Children.OfType<FrameworkElement>().ToList();
        place.Children.Add(now);
        if (before.Count == 0) return;
        var spring = new Spring(0.4, 1);
        now.Opacity = 0;
        now.Move(OpacityProperty, 1, spring);
        foreach (var old in before)
        {
            old.IsHitTestVisible = false;
            old.Move(OpacityProperty, 0, spring, () => place.Children.Remove(old));
            Slide(old, 0, -from, spring);
        }
        Slide(now, from, 0, spring);
    }

    // (A window that is read from right to left is a mirror image: "forward" is the same number in it.)
    private static void Slide(FrameworkElement e, double from, double to, IMotion motion)
    {
        if (from == to) return;
        var move = new TranslateTransform(from, 0);
        e.RenderTransform = move;
        move.Move(TranslateTransform.XProperty, to, motion);
    }

    private StackPanel Words()
    {
        var page = state.Page;
        var example = Ui.Row(8, Voice(), Forms.Text(Say($"״{page.Example()}״", $"“{page.Example()}”"), 17, ink, FontWeights.SemiBold));
        var pill = Ui.Box(example, Theme.Brush(Colors.White, 0.7), 22, new Thickness(18, 10, 18, 10));
        pill.HorizontalAlignment = HorizontalAlignment.Center;
        return Ui.Column(0,
            Forms.Text(page.Title(), 26, ink, FontWeights.Bold).Centered().Above(20),
            Forms.Text(page.Line(), 16, Theme.Brush(Theme.Ink, 0.75)).Centered().Above(5),
            pill.Above(14));
    }

    private static readonly Geometry talking = Ui.Frozen(Geometry.Parse(
        "M7,1.5 A3.6,3.6 0 1 1 6.99,1.5 Z M0.5,17 C0.8,9 13.2,9 13.5,17 Z M14.4,2.6 C16,4 16,6.6 14.4,8 L15.4,9 C17.7,7 17.7,3.6 15.4,1.6 Z M17,0.2 C20,3 20,7.6 17,10.4 L18,11.4 C21.8,8 21.8,2.6 18,-0.8 Z"));

    /// <summary>Someone who speaks (Windows' icon font has none).</summary>
    private static System.Windows.Shapes.Path Voice() => new() { Data = talking, Fill = Theme.Brush(Theme.Blue), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The next example comes by itself, unless the pointer rests on the window.</summary>
    private async Task Play(CancellationToken cancel)
    {
        if (!Theme.Moves || state.Pages.Count < 2 || state.IsLast) return;
        if (!await MainActor.Sleep(state.Page.Scene().Seconds() - 0.1, cancel)) return;
        while (card.IsMouseOver) if (!await MainActor.Sleep(0.3, cancel)) return;
        state.Go(1);
    }

    private FrameworkElement Footer()
    {
        if (state.Pages.Count < 2) return Forms.Text(Say("אפשר לנסות עכשיו, במילים שלך", "Try it now, in your own words"), 14, Theme.Brush(Theme.Ink, 0.6)).Centered();
        var dots = Ui.Row(7, [.. Enumerable.Range(0, state.Pages.Count).Select(i => (WpfElement)new Border { Width = i == state.At ? 20 : 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Theme.Brush(Theme.Ink, i == state.At ? 0.85 : 0.18), VerticalAlignment = VerticalAlignment.Center })]);
        dots.VerticalAlignment = VerticalAlignment.Center;
        dots.Named(Say($"{state.At + 1} מתוך {state.Pages.Count}", $"{state.At + 1} of {state.Pages.Count}"), hint: false);
        // (An icon is not mirrored with the language, so the other one is taken.)
        var hebrew = Languages.Current == AppLanguage.Hebrew;
        var row = Ui.Row(14, Arrow(hebrew ? "chevron.right" : "chevron.left", Say("הקודם", "Back"), state.At > 0, -1), dots, Arrow(hebrew ? "chevron.left" : "chevron.right", Say("הבא", "Next"), !state.IsLast, 1));
        row.HorizontalAlignment = HorizontalAlignment.Center;
        return row;
    }

    private CircleButton Arrow(string symbol, string name, bool on, int by) => new(symbol, name, Theme.Hex("#B3FFFFFF"), Theme.Ink, () => state.Go(by), 30, 13) { IsEnabled = on };
}
