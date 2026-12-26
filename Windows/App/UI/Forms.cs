using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Kitte.App;

// The ordinary windows (settings, first run) are put together from these: rows,
// switches, choices, fields and buttons, light and dark. (The Mac's come with
// SwiftUI's grouped form.)

// MARK: - Colours

/// <summary>The colours of the ordinary windows, as Windows is set now: light, dark, or
/// the person's own high contrast.</summary>
public sealed class Look
{
    public bool Dark { get; private init; }
    public required Brush Page { get; init; }
    /// <summary>The ground of a group of rows.</summary>
    public required Brush Section { get; init; }
    public required Brush Line { get; init; }
    public required Brush Text { get; init; }
    public required Brush Second { get; init; }
    public required Brush Third { get; init; }
    /// <summary>A button at rest, and with the pointer on it.</summary>
    public required Brush Control { get; init; }
    public required Brush Over { get; init; }
    /// <summary>The list that opens from a choice.</summary>
    public required Brush Floating { get; init; }
    /// <summary>What shows where a field or a switch ends.</summary>
    public required Brush Edge { get; init; }
    public required Brush Accent { get; init; }
    public required Brush OnAccent { get; init; }
    public required Brush Good { get; init; }
    public required Brush Warn { get; init; }
    public required Brush Bad { get; init; }

    private static Look? now;
    private static bool listening;

    public static Look Now { get { Listen(); return now ??= Read(); } }

    /// <summary>Windows turned light or dark, or its contrast changed. On the main thread.</summary>
    public static event Action? Changed;

    private static Look Read() => SystemParameters.HighContrast ? Contrast() : Theme.IsDark ? Night() : Day();

    private static Look Day() => new()
    {
        Page = B("#FFFFFF"), Section = B("#F4F6FA"), Line = B("#E2E6EE"), Text = B("#1B1F27"), Second = B("#5C6370"), Third = B("#6F7683"),
        Control = B("#E4E8F0"), Over = B("#DBE6FF"), Floating = B("#FFFFFF"), Edge = B("#7C8493"), Accent = B("#2F6BFF"), OnAccent = Brushes.White,
        Good = B("#1E8E3E"), Warn = B("#B25E00"), Bad = B("#C5221F"),
    };

    private static Look Night() => new()
    {
        Dark = true, Page = B("#1B1D21"), Section = B("#25282E"), Line = B("#363A42"), Text = B("#ECEEF2"), Second = B("#ABB1BD"), Third = B("#949BA8"),
        Control = B("#383D47"), Over = B("#34466F"), Floating = B("#2B2F36"), Edge = B("#8D95A3"), Accent = B("#2F6BFF"), OnAccent = Brushes.White,
        Good = B("#5BC777"), Warn = B("#FFB457"), Bad = B("#FF7B72"),
    };

    /// <summary>The colours the person chose, and none of Kitte's.</summary>
    private static Look Contrast()
    {
        Brush page = SystemColors.WindowBrush, text = SystemColors.WindowTextBrush, chosen = SystemColors.HighlightBrush;
        return new()
        {
            Dark = SystemColors.WindowColor is { R: < 128, G: < 128 }, Page = page, Section = page, Line = text, Text = text, Second = text, Third = text, Control = page,
            Over = page, Floating = page, Edge = text, Accent = chosen, OnAccent = SystemColors.HighlightTextBrush, Good = text, Warn = text, Bad = text,
        };
    }

    private static SolidColorBrush B(string hex) => Theme.Brush(hex);

    private static void Listen()
    {
        if (listening) return;
        listening = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle)) return;
            MainActor.Post(() =>
            {
                var old = now;
                now = Read();
                // (Windows says the same change several times.)
                if (old is null || old.Dark != now.Dark || Colour(old.Page) != Colour(now.Page) || Colour(old.Text) != Colour(now.Text)) Changed?.Invoke();
            });
        };
    }

    private static Color? Colour(Brush b) => (b as SolidColorBrush)?.Color;
}

// MARK: - Pages

/// <summary>A page of an ordinary window: a function of the state, drawn again when the
/// language or Windows' colours change, and when the page asks for it. It keeps
/// the place in a long page and the control the keyboard is on.</summary>
public abstract class KittePage : Decorator
{
    private readonly AppModel? model;
    private readonly List<IDisposable> following = [];
    private AppLanguage shown;

    protected KittePage(AppModel? model)
    {
        this.model = model;
        Loaded += (_, _) => Begin();
        Unloaded += (_, _) => End();
    }

    protected abstract WpfElement Draw();
    /// <summary>On the screen: what the page follows is given to <see cref="Follow"/> here.</summary>
    protected virtual void Began() { }
    protected virtual void Ended() { }
    /// <summary>It is on the screen.</summary>
    protected bool IsOn { get; private set; }

    /// <summary>Until the page goes off the screen.</summary>
    protected void Follow(Observable what, Action update, params string[] names) => following.Add(what.Follow(update, names));

    /// <summary>Drawn before it is measured, so that the window opens at its real size.</summary>
    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) Redraw();
        return base.MeasureOverride(constraint);
    }

    private void Begin()
    {
        if (IsOn) return;
        IsOn = true;
        if (Window.GetWindow(this) is { } window) Forms.Dress(window);
        if (Child is null || shown != Languages.Current) Redraw();
        Look.Changed += Redraw;
        if (model is not null) following.Add(model.Follow(() => { if (Languages.Current != shown) Redraw(); }, nameof(AppModel.Settings)));
        Began();
    }

    private void End()
    {
        if (!IsOn) return;
        IsOn = false;
        Look.Changed -= Redraw;
        foreach (var f in following) f.Dispose();
        following.Clear();
        Ended();
    }

    public void Redraw()
    {
        shown = Languages.Current;
        FlowDirection = Theme.Direction;
        TextElement.SetForeground(this, Look.Now.Text);
        if (Window.GetWindow(this) is { } window) Forms.Dress(window);
        Forms.Replace(this, Draw());
    }
}

/// <summary>One part of a page that changes by itself, without the rest being drawn
/// again under the person's hands.</summary>
public sealed class Live : Decorator
{
    private readonly Func<WpfElement?> draw;
    private readonly List<IDisposable> following = [];

    public Live(Func<WpfElement?> draw, params (Observable What, string[] Names)[] on)
    {
        this.draw = draw;
        Child = draw();
        Loaded += (_, _) =>
        {
            if (following.Count > 0) return;
            foreach (var (what, names) in on) following.Add(what.Follow(Redraw, names));
        };
        Unloaded += (_, _) =>
        {
            foreach (var f in following) f.Dispose();
            following.Clear();
        };
    }

    public void Redraw() => Forms.Replace(this, draw());
}

// MARK: - The pieces

public static partial class Forms
{
    /// <summary>The sizes of text in the ordinary windows.</summary>
    public const double Body = 14, Detail = 12, Callout = 13, Title3 = 16, Title = 24;

    static Forms()
    {
        // Small windows of WPF's own (a hint, a menu) are left out of captures too,
        // and are written in Kitte's font and direction.
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((o, _) => DressPopup(o as Control)));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((o, _) => DressPopup(o as Control)));
    }

    private static void DressPopup(Control? popup)
    {
        if (popup is null) return;
        popup.FontFamily = Theme.Font;
        popup.FlowDirection = Theme.Direction;
        HidePopup(popup);
    }

    /// <summary>The window a list, a menu or a hint opened in.</summary>
    internal static void HidePopup(Visual inside)
    {
        if (PresentationSource.FromVisual(inside) is HwndSource { Handle: not 0 } source) CaptureShield.Hide(source.Handle);
    }

    private static readonly DependencyProperty DressedProperty = DependencyProperty.RegisterAttached("Dressed", typeof(bool), typeof(Forms), new PropertyMetadata(false));

    /// <summary>Font, colours, direction, icon and title bar of an ordinary window; also
    /// again, after the language or the colours changed.</summary>
    public static void Dress(Window window)
    {
        if (window is KitteWindow) return;
        var look = Look.Now;
        window.Background = look.Page;
        window.Foreground = look.Text;
        window.FlowDirection = Theme.Direction;
        if (!(bool)window.GetValue(DressedProperty))
        {
            window.SetValue(DressedProperty, true);
            window.FontFamily = Theme.Font;
            window.FontSize = Body;
            window.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
            try { window.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Kitte.ico")); }
            catch (Exception e) when (e is System.IO.IOException or NotSupportedException or System.IO.FileFormatException) { VoiceLog.Write($"no window icon: {e.GetType().Name}"); }
            CaptureShield.Hide(window);
            window.SourceInitialized += (_, _) => TitleBar(window);
        }
        TitleBar(window);
    }

    /// <summary>The title bar is Windows' own: told only which colours to be in.</summary>
    private static void TitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var dark = Look.Now.Dark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, 4);
        // (The colour of the page, on Windows 11; Windows 10 does not know it.)
        if (!SystemParameters.HighContrast && Look.Now.Page is SolidColorBrush { Color: var c })
        {
            var colour = c.R | c.G << 8 | c.B << 16;
            _ = DwmSetWindowAttribute(handle, 35, ref colour, 4);
        }
    }

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    // MARK: Drawn again

    /// <summary>Puts something new in the place of the old, and gives back the place in a
    /// long page, and the keyboard to the control of the same name.</summary>
    internal static void Replace(Decorator place, WpfElement? now)
    {
        var held = Keyboard.FocusedElement as FrameworkElement;
        var name = held is not null && place.IsAncestorOf(held) ? AutomationProperties.GetName(held) : null;
        var offset = Find<ScrollViewer>(place, _ => true)?.VerticalOffset ?? 0;
        var before = place.Child;
        place.Child = now;
        (before as IDisposable)?.Dispose();
        if (now is null || name is null && offset == 0) return;
        place.UpdateLayout();
        if (offset > 0) Find<ScrollViewer>(place, _ => true)?.ScrollToVerticalOffset(offset);
        if (!string.IsNullOrEmpty(name)) Find<Control>(place, c => c.Focusable && c.IsEnabled && AutomationProperties.GetName(c) == name)?.Focus();
    }

    private static T? Find<T>(DependencyObject at, Func<T, bool> right) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            if (child is T t && right(t)) return t;
            if (Find(child, right) is { } deeper) return deeper;
        }
        return null;
    }

    // MARK: Words

    /// <summary>Words, from the side Kitte's language is read from.</summary>
    public static TextBlock Text(string text, double size = Body, Brush? brush = null, FontWeight? weight = null, int lines = 0) => Ui.Text(Languages.Mark + text, size, brush, weight, lines);
    public static TextBlock Quiet(string text, double size = Detail) => Text(text, size, Look.Now.Second);

    public static TextBlock Centered(this TextBlock t) { t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; return t; }

    /// <summary>Kept from left to right inside a Hebrew window: a key, a shortcut.</summary>
    public static T LeftToRight<T>(this T e) where T : FrameworkElement { e.FlowDirection = FlowDirection.LeftToRight; return e; }

    public static T Above<T>(this T e, double space) where T : FrameworkElement { e.Margin = new Thickness(e.Margin.Left, e.Margin.Top + space, e.Margin.Right, e.Margin.Bottom); return e; }

    /// <summary>Words that open a page in the browser, or a file.</summary>
    public static FrameworkElement Link(string text, string address, double size = Callout) => new LinkText(text, () => Open(address), size) { ToolTip = address.Starts("https://") ? address : null };
    public static FrameworkElement Link(string text, Action action, double size = Callout) => new LinkText(text, action, size);

    /// <summary>In the program Windows opens it with.</summary>
    public static void Open(string address)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.FileNotFoundException) { VoiceLog.Write($"could not open a link: {e.GetType().Name}"); }
    }

    // MARK: Rows

    /// <summary>A long page, with a slim bar at its side.</summary>
    public static ScrollViewer Scroll(WpfElement inside)
    {
        var scroll = new ScrollViewer { Content = inside, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        scroll.Resources[typeof(ScrollBar)] = SlimBar.Look();
        return scroll;
    }

    /// <summary>A group of rows, with words over it and under it.</summary>
    public static FrameworkElement Section(string? header, string? footer, params WpfElement?[] rows)
    {
        var look = Look.Now;
        var inside = new StackPanel();
        foreach (var row in rows)
        {
            if (row is null) continue;
            if (inside.Children.Count > 0) { var line = Ui.Divider(look.Line); line.Margin = new Thickness(14, 0, 14, 0); inside.Children.Add(line); }
            inside.Children.Add(row);
        }
        var box = Ui.Box(inside, look.Section, 10, stroke: SystemParameters.HighContrast ? look.Line : null);
        var words = header is null ? null : Text(header, Callout, look.Second, FontWeights.SemiBold);
        if (words is not null) { words.Margin = new Thickness(14, 0, 14, 0); AutomationProperties.SetHeadingLevel(words, AutomationHeadingLevel.Level2); }
        var foot = footer is null ? null : Quiet(footer);
        if (foot is not null) foot.Margin = new Thickness(14, 0, 14, 0);
        var whole = Ui.Column(6, words, box, foot);
        whole.Margin = new Thickness(0, 0, 0, 18);
        return whole;
    }

    /// <summary>The words on one side, what is changed on the other.</summary>
    public static FrameworkElement Row(string title, string? detail, params WpfElement?[] end) => Row(Words(title, detail), end);

    public static FrameworkElement Row(WpfElement words, params WpfElement?[] end)
    {
        var row = Ui.Spread(10, words, end);
        row.MinHeight = 24;
        return Ui.Box(row, null, 0, new Thickness(14, 9, 14, 9));
    }

    public static FrameworkElement Words(string title, string? detail, Brush? brush = null, int lines = 0)
    {
        var column = Ui.Column(1, Text(title, lines: lines), detail is null ? null : Text(detail, Detail, brush ?? Look.Now.Second));
        column.VerticalAlignment = VerticalAlignment.Center;
        return column;
    }

    /// <summary>One line of quiet words in a group.</summary>
    public static FrameworkElement Note(string text) => Ui.Box(Quiet(text, Callout), null, 0, new Thickness(14, 10, 14, 10));

    /// <summary>A row that leads to another page: all of it can be pressed.</summary>
    public static FrameworkElement RowButton(string title, Action action)
    {
        // (An icon is not mirrored with the language, so the other one is taken.)
        var way = Theme.Icon(Languages.Current == AppLanguage.Hebrew ? "chevron.left" : "chevron.right", 10, Look.Now.Third);
        return new RowPress(Ui.Spread(10, Text(title), way), title, action);
    }

    /// <summary>One switch, its words, and what it changes.</summary>
    public static FrameworkElement SwitchRow(string title, string? detail, bool on, Action<bool> set) => Row(title, detail, new Switch(title, on, set));

    /// <summary>A small picture that is a button, at the end of a row.</summary>
    public static FrameworkElement IconButton(string symbol, string name, Action action) =>
        new RowPress(Theme.Icon(symbol, 13, Look.Now.Second), name, action, small: true);

    public static FormButton Button(string text, Action action, bool main = false, bool danger = false) => new(text, action, main, danger);

    // MARK: Waiting

    /// <summary>How much is done; null: it goes on, nobody knows how long.</summary>
    public static FrameworkElement Progress(double? part, string name, double width = 90)
    {
        FrameworkElement e = part is { } p ? new Bar(p) { Width = width, Height = 6 } : new Busy();
        e.Named(name, hint: false);
        if (part is { } done) AutomationProperties.SetItemStatus(e, $"{((int)(done * 100)).Plain()}%");
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }

    // MARK: Asking

    /// <summary>A question that stops the page until it is answered. Enter and Esc both
    /// mean "Cancel": a dangerous thing is only ever done with a click on it.</summary>
    public static bool Ask(Window? from, string title, string text, string yes, bool danger = false) => Ask(from, title, text, yes, danger, only: false);

    /// <summary>Something to know, with one button.</summary>
    public static void Tell(Window? from, string title, string text, string fine) => Ask(from, title, text, fine, danger: false, only: true);

    private static bool Ask(Window? from, string title, string text, string yes, bool danger, bool only)
    {
        var said = false;
        var window = new Window
        {
            Title = "Kitte", ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false, Owner = from,
            WindowStartupLocation = from is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
        Dress(window);
        var cancel = Button(Say("ביטול", "Cancel"), window.Close);
        cancel.IsCancel = true;
        cancel.IsDefault = true;
        var go = Button(yes, () => { said = true; window.Close(); }, main: !danger, danger: danger);
        if (only) { cancel.IsDefault = false; go.IsDefault = true; go.IsCancel = true; }
        var buttons = Ui.Row(8, go, only ? null : cancel);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var body = Ui.Column(8, Text(title, 18, weight: FontWeights.SemiBold), Text(text, Body, Look.Now.Second), buttons.Above(12));
        body.Margin = new Thickness(24, 18, 24, 20);
        body.Width = 380;
        window.Content = body;
        window.Loaded += (_, _) => (only ? go : cancel).Focus();
        window.ShowDialog();
        return said;
    }

    /// <summary>For a screen reader: said once, whatever it is on.</summary>
    public static void Announce(WpfElement from, string text)
    {
        var peer = UIElementAutomationPeer.FromElement(from) ?? UIElementAutomationPeer.CreatePeerForElement(from);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text, "Kitte");
    }
}

// MARK: - Buttons

/// <summary>A button of the ordinary windows. The main one is blue, a dangerous one red.</summary>
public sealed class FormButton : PlainButton
{
    public FormButton(string text, Action action, bool main = false, bool danger = false) : base("", text, action, hint: false)
    {
        var look = Look.Now;
        var strong = main || danger;
        var plain = SystemParameters.HighContrast;
        Content = Forms.Text(text, Forms.Callout, strong ? look.OnAccent : look.Text, strong ? FontWeights.SemiBold : FontWeights.Medium, lines: 1);
        MinHeight = 30;
        Padding = new Thickness(14, 5, 14, 5);
        Radius = new CornerRadius(8);
        HorizontalAlignment = HorizontalAlignment.Left;
        var rest = danger && !plain ? Theme.Brush(SolidButton.Red) : strong ? look.Accent : look.Control;
        var over = plain ? rest : danger ? Theme.Brush("#B8231A") : main ? Theme.Brush("#2459DB") : look.Over;
        if (plain) { BorderBrush = look.Edge; BorderThickness = new Thickness(1); }
        Background = rest;
        MouseEnter += (_, _) => Background = over;
        MouseLeave += (_, _) => Background = rest;
    }
}

/// <summary>A whole row, or a small picture, that can be pressed.</summary>
internal sealed class RowPress : PlainButton
{
    public RowPress(WpfElement inside, string name, Action action, bool small = false) : base(inside, name, action, hint: small)
    {
        // (A button does not take the colour of the words around it.)
        Foreground = Look.Now.Text;
        HorizontalContentAlignment = small ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        HorizontalAlignment = small ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        Radius = new CornerRadius(small ? 7 : 10);
        if (small) { Width = 28; Height = 28; Margin = new Thickness(0, -3, -6, -3); }
        else { Padding = new Thickness(14, 11, 14, 11); MinHeight = 42; }
        MouseEnter += (_, _) => Background = Look.Now.Over;
        MouseLeave += (_, _) => Background = Ui.AlmostClear;
    }
}

/// <summary>Words that are a link.</summary>
internal sealed class LinkText : PlainButton
{
    public LinkText(string text, Action action, double size) : base("", text, action, hint: false)
    {
        var words = Forms.Text(text, size, SystemParameters.HighContrast ? SystemColors.HotTrackBrush : Look.Now.Dark ? Theme.Brush(Theme.Glow) : Look.Now.Accent);
        Content = words;
        Cursor = Cursors.Hand;
        HorizontalAlignment = HorizontalAlignment.Center;
        MouseEnter += (_, _) => words.TextDecorations = TextDecorations.Underline;
        MouseLeave += (_, _) => words.TextDecorations = null;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer(LinkText owner) : ButtonAutomationPeer(owner) { protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Hyperlink; }
}

/// <summary>On or off.</summary>
public sealed class Switch : ToggleButton
{
    private static readonly DependencyProperty PartProperty = DependencyProperty.Register("Part", typeof(double), typeof(Switch), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Switch(string name, bool on, Action<bool> set)
    {
        Template = null;
        Width = 40;
        Height = 22;
        FocusVisualStyle = null;
        this.Named(name, hint: false);
        IsChecked = on;
        SetValue(PartProperty, on ? 1.0 : 0.0);
        void Turned(bool now)
        {
            this.Move(PartProperty, now ? 1 : 0, new Ease(0.16, EasingMode.EaseInOut));
            set(now);
        }
        Checked += (_, _) => Turned(true);
        Unchecked += (_, _) => Turned(false);
        Opacity = 1;
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.4;
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    protected override void OnRender(DrawingContext d)
    {
        var look = Look.Now;
        var k = (double)GetValue(PartProperty);
        d.DrawRoundedRectangle(Ui.AlmostClear, null, new Rect(0, 0, Width, Height), 11, 11);
        d.DrawRoundedRectangle(null, new Pen(look.Edge, 1.5), new Rect(0.75, 0.75, Width - 1.5, Height - 1.5), 10.25, 10.25);
        d.PushOpacity(k);
        d.DrawRoundedRectangle(look.Accent, null, new Rect(0, 0, Width, Height), 11, 11);
        d.Pop();
        d.DrawEllipse(k > 0.5 ? look.OnAccent : look.Edge, null, new Point(11 + 18 * k, 11), 6 + k, 6 + k);
        if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice) d.DrawRoundedRectangle(null, new Pen(look.Text, 2), new Rect(-3, -3, Width + 6, Height + 6), 14, 14);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer(Switch owner) : ToggleButtonAutomationPeer(owner) { protected override string GetLocalizedControlTypeCore() => Say("מתג", "switch"); }
}

/// <summary>From nothing to all of it, by dragging or with the arrows.</summary>
public sealed class LevelBar : Slider
{
    private const double Knob = 8;
    private bool quiet;

    public LevelBar(string name, double value, Action<double> set)
    {
        Template = null;
        Width = 150;
        Height = 22;
        (Minimum, Maximum, SmallChange, LargeChange) = (0, 1, 0.05, 0.1);
        FocusVisualStyle = null;
        this.Named(name, hint: false);
        Value = value;
        ValueChanged += (_, _) => { InvalidateVisual(); if (!quiet) set(Value); };
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    /// <summary>Changed elsewhere: shown, without it being the person's choice.</summary>
    public void Show(double value)
    {
        quiet = true;
        Value = value;
        quiet = false;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        Focus();
        CaptureMouse();
        Take(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured) Take(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    private void Take(MouseEventArgs e) => Value = Math.Clamp((e.GetPosition(this).X - Knob) / (Width - 2 * Knob), 0, 1);

    protected override void OnRender(DrawingContext d)
    {
        var look = Look.Now;
        double x = Knob + Value * (Width - 2 * Knob), y = Height / 2;
        d.DrawRectangle(Ui.AlmostClear, null, new Rect(0, 0, Width, Height));
        d.DrawRoundedRectangle(SystemParameters.HighContrast ? look.Edge : look.Control, null, new Rect(0, y - 2, Width, 4), 2, 2);
        d.DrawRoundedRectangle(look.Accent, null, new Rect(0, y - 2, x, 4), 2, 2);
        d.DrawEllipse(look.OnAccent, new Pen(look.Accent, 2.5), new Point(x, y), Knob - 1.25, Knob - 1.25);
        if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice) d.DrawEllipse(null, new Pen(look.Text, 2), new Point(x, y), Knob + 2, Knob + 2);
    }
}

// MARK: - Fields

/// <summary>A line to write in, with light words in it while it is empty.</summary>
public sealed class FieldBox : Grid
{
    /// <summary>A <see cref="TextBox"/>, or a <see cref="PasswordBox"/> for a key.</summary>
    public Control Box { get; }
    private readonly TextBlock hint;

    public FieldBox(string text, string name, string hint, Action<string> changed, Action? submit = null, bool secret = false)
    {
        this.hint = Ui.Text(hint, Forms.Body, Look.Now.Third, lines: 1);
        this.hint.Margin = new Thickness(11, 0, 11, 0);
        this.hint.VerticalAlignment = VerticalAlignment.Center;
        this.hint.IsHitTestVisible = false;
        void Told(string now) { Shown(now); changed(now); }
        if (secret)
        {
            // Never in a TextBox: what is pasted is not shown, not kept for undoing,
            // and not read out by a screen reader.
            var box = new PasswordBox { Password = text };
            box.PasswordChanged += (_, _) => Told(box.Password);
            Box = box;
            FlowDirection = FlowDirection.LeftToRight;
        }
        else
        {
            var box = new TextBox { Text = text }.TypedByLanguage();
            box.TextChanged += (_, _) => Told(box.Text);
            Box = box;
        }
        Dress(Box);
        Box.Named(name, hint: false);
        Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && submit is not null) { e.Handled = true; submit(); } };
        Children.Add(Box);
        Children.Add(this.hint);
        Shown(text);
    }

    private void Shown(string text) => hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Hidden;

    private static void Dress(Control box)
    {
        var look = Look.Now;
        box.Template = Frame(box.GetType());
        box.Background = look.Page;
        box.Foreground = look.Text;
        box.FontSize = Forms.Body;
        box.MinHeight = 32;
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.FocusVisualStyle = null;
        if (box is TextBoxBase t) { t.CaretBrush = look.Text; t.SelectionBrush = look.Accent; }
        if (box is PasswordBox p) { p.CaretBrush = look.Text; p.SelectionBrush = look.Accent; }
        void Edge(bool held)
        {
            box.BorderBrush = held ? look.Accent : look.Edge;
            box.BorderThickness = new Thickness(held ? 2 : 1);
            box.Padding = held ? new Thickness(7, 4, 7, 4) : new Thickness(8, 5, 8, 5);
        }
        Edge(false);
        box.GotKeyboardFocus += (_, _) => Edge(true);
        box.LostKeyboardFocus += (_, _) => Edge(false);
    }

    private static readonly Dictionary<Type, ControlTemplate> frames = [];
    private static ControlTemplate Frame(Type kind)
    {
        if (frames.TryGetValue(kind, out var known)) return known;
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        box.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        box.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        box.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        box.AppendChild(host);
        var t = new ControlTemplate(kind) { VisualTree = box };
        t.Seal();
        return frames[kind] = t;
    }
}

// MARK: - One of several

/// <summary>One of several: a list that opens under it.</summary>
public sealed class Choice<T> : ComboBox
{
    private readonly List<T> values = [];
    private bool quiet = true;

    /// <param name="line">A line over the last one: it is of another kind.</param>
    public Choice(string name, IEnumerable<(T Value, string Title)> all, T now, Action<T> set, bool line = false)
    {
        var look = Look.Now;
        var items = all.ToList();
        Template = ChoiceLook.Choice(look);
        Foreground = look.Text;
        FontSize = Forms.Callout;
        MinHeight = 30;
        MaxWidth = 230;
        MaxDropDownHeight = 320;
        FocusVisualStyle = null;
        this.Named(name, hint: false);
        for (var i = 0; i < items.Count; i++)
        {
            values.Add(items[i].Value);
            Items.Add(new ComboBoxItem
            {
                Content = items[i].Title, Template = ChoiceLook.Item(look), Foreground = look.Text, Padding = new Thickness(10, 7, 10, 7), BorderBrush = look.Line,
                BorderThickness = new Thickness(0, line && i == items.Count - 1 ? 1 : 0, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Left, FocusVisualStyle = null,
            });
        }
        Choose(now);
        SelectionChanged += (_, _) => { if (!quiet && SelectedIndex >= 0) set(values[SelectedIndex]); };
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.45;
        // A turn of the wheel over a closed one moves the page, and never changes a choice.
        PreviewMouseWheel += (_, e) =>
        {
            if (IsDropDownOpen) return;
            e.Handled = true;
            (VisualTreeHelper.GetParent(this) as WpfElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
        };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Popup") is Popup list) list.Opened += (_, _) => { if (list.Child is { } inside) Forms.HidePopup(inside); };
    }

    /// <summary>Shows it as the chosen one, without it being the person's choice.</summary>
    public void Choose(T value)
    {
        quiet = true;
        SelectedIndex = values.FindIndex(v => EqualityComparer<T>.Default.Equals(v, value));
        quiet = false;
    }
}

internal static class ChoiceLook
{
    private static Look? of;
    private static ControlTemplate? choice, item;

    public static ControlTemplate Choice(Look look) { Make(look); return choice!; }
    public static ControlTemplate Item(Look look) { Make(look); return item!; }

    private static void Make(Look look)
    {
        if (of == look) return;
        (of, choice, item) = (look, MakeChoice(look), MakeItem(look));
    }

    private static ControlTemplate MakeChoice(Look look)
    {
        var parent = new RelativeSource(RelativeSourceMode.TemplatedParent);
        var whole = new FrameworkElementFactory(typeof(Grid));

        // Under everything: the ground, which is also what opens the list.
        var press = new FrameworkElementFactory(typeof(ToggleButton));
        var ground = new FrameworkElementFactory(typeof(Border), "Ground");
        ground.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        ground.SetValue(Border.BackgroundProperty, look.Control);
        ground.SetValue(Border.BorderBrushProperty, look.Edge);
        ground.SetValue(Border.BorderThicknessProperty, new Thickness(SystemParameters.HighContrast ? 1 : 0));
        var pressLook = new ControlTemplate(typeof(ToggleButton)) { VisualTree = ground };
        var over = new Trigger { Property = WpfElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, look.Over, "Ground"));
        pressLook.Triggers.Add(over);
        pressLook.Seal();
        press.SetValue(Control.TemplateProperty, pressLook);
        press.SetValue(WpfElement.FocusableProperty, false);
        press.SetValue(ButtonBase.ClickModeProperty, ClickMode.Press);
        press.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ComboBox.IsDropDownOpen)) { RelativeSource = parent, Mode = BindingMode.TwoWay });
        whole.AppendChild(press);

        var words = new FrameworkElementFactory(typeof(ContentPresenter));
        words.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
        words.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 5, 30, 5));
        words.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        words.SetValue(WpfElement.IsHitTestVisibleProperty, false);
        whole.AppendChild(words);

        var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Ui.Frozen(Geometry.Parse("M0,0 L4,4 L8,0")));
        arrow.SetValue(Shape.StrokeProperty, look.Second);
        arrow.SetValue(Shape.StrokeThicknessProperty, 1.5);
        arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 11, 0));
        arrow.SetValue(WpfElement.IsHitTestVisibleProperty, false);
        whole.AppendChild(arrow);

        var ring = new FrameworkElementFactory(typeof(Border), "Ring");
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        ring.SetValue(Border.BorderBrushProperty, look.Accent);
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        ring.SetValue(FrameworkElement.MarginProperty, new Thickness(-2));
        ring.SetValue(WpfElement.IsHitTestVisibleProperty, false);
        ring.SetValue(WpfElement.VisibilityProperty, Visibility.Collapsed);
        whole.AppendChild(ring);

        var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
        popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
        popup.SetValue(Popup.VerticalOffsetProperty, -4.0);
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetValue(WpfElement.FocusableProperty, false);
        popup.SetBinding(Popup.IsOpenProperty, new Binding(nameof(ComboBox.IsDropDownOpen)) { RelativeSource = parent, Mode = BindingMode.TwoWay });
        var air = new FrameworkElementFactory(typeof(Border));
        air.SetValue(Border.PaddingProperty, new Thickness(8, 6, 8, 14));
        var list = new FrameworkElementFactory(typeof(Border));
        list.SetValue(Border.BackgroundProperty, look.Floating);
        list.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        list.SetValue(Border.BorderBrushProperty, look.Line);
        list.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        list.SetValue(Border.PaddingProperty, new Thickness(4));
        list.SetValue(WpfElement.EffectProperty, Ui.Shadow(12, 3, 0.22));
        list.SetBinding(FrameworkElement.MinWidthProperty, new Binding(nameof(FrameworkElement.ActualWidth)) { RelativeSource = parent });
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        scroll.SetValue(WpfElement.FocusableProperty, false);
        scroll.SetBinding(FrameworkElement.MaxHeightProperty, new Binding(nameof(ComboBox.MaxDropDownHeight)) { RelativeSource = parent });
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        list.AppendChild(scroll);
        air.AppendChild(list);
        popup.AppendChild(air);
        whole.AppendChild(popup);

        var t = new ControlTemplate(typeof(ComboBox)) { VisualTree = whole };
        var held = new Trigger { Property = WpfElement.IsKeyboardFocusWithinProperty, Value = true };
        held.Setters.Add(new Setter(WpfElement.VisibilityProperty, Visibility.Visible, "Ring"));
        t.Triggers.Add(held);
        t.Seal();
        return t;
    }

    private static ControlTemplate MakeItem(Look look)
    {
        var edge = new FrameworkElementFactory(typeof(Border));
        edge.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        edge.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var ground = new FrameworkElementFactory(typeof(Border), "Ground");
        ground.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        ground.SetValue(Border.BackgroundProperty, Ui.AlmostClear);
        ground.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        ground.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 1));
        var row = new FrameworkElementFactory(typeof(DockPanel));
        var tick = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "Tick");
        tick.SetValue(System.Windows.Shapes.Path.DataProperty, Ui.Frozen(Geometry.Parse("M0,4 L3.5,7.5 L10,0")));
        tick.SetValue(Shape.StrokeProperty, look.Text);
        tick.SetValue(Shape.StrokeThicknessProperty, 1.8);
        tick.SetValue(FrameworkElement.WidthProperty, 12.0);
        tick.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        tick.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        // (A tick is the same in both directions of writing.)
        tick.SetValue(FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight);
        tick.SetValue(WpfElement.VisibilityProperty, Visibility.Hidden);
        row.AppendChild(tick);
        var words = new FrameworkElementFactory(typeof(ContentPresenter));
        words.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        row.AppendChild(words);
        ground.AppendChild(row);
        edge.AppendChild(ground);
        var t = new ControlTemplate(typeof(ComboBoxItem)) { VisualTree = edge };
        var over = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, SystemParameters.HighContrast ? look.Accent : look.Over, "Ground"));
        if (SystemParameters.HighContrast) over.Setters.Add(new Setter(Control.ForegroundProperty, look.OnAccent));
        var chosen = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        chosen.Setters.Add(new Setter(WpfElement.VisibilityProperty, Visibility.Visible, "Tick"));
        t.Triggers.Add(over);
        t.Triggers.Add(chosen);
        t.Seal();
        return t;
    }
}

// MARK: - Small pictures of waiting

/// <summary>How much has come in.</summary>
internal sealed class Bar : FrameworkElement
{
    private static readonly DependencyProperty PartProperty = DependencyProperty.Register("Part", typeof(double), typeof(Bar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Ground { get; init; } = Look.Now.Control;

    public Bar(double part) => SetValue(PartProperty, Math.Clamp(part, 0, 1));
    public void Go(double part) => this.Move(PartProperty, Math.Clamp(part, 0, 1), new Ease(0.3));

    protected override void OnRender(DrawingContext d)
    {
        double h = ActualHeight, w = ActualWidth, r = h / 2;
        d.DrawRoundedRectangle(Ground, null, new Rect(0, 0, w, h), r, r);
        d.DrawRoundedRectangle(Look.Now.Accent, null, new Rect(0, 0, Math.Min(w, Math.Max(h, w * (double)GetValue(PartProperty))), h), r, r);
    }
}

/// <summary>It goes on: a ring that turns, or three dots when movements are off.</summary>
internal sealed class Busy : FrameworkElement
{
    private readonly RotateTransform turn = new();

    public Busy(double size = 18)
    {
        Width = Height = size;
        RenderTransform = turn;
        RenderTransformOrigin = new Point(0.5, 0.5);
        if (!Theme.Moves) return;
        Loaded += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        Unloaded += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    protected override void OnRender(DrawingContext d)
    {
        var look = Look.Now;
        double c = Width / 2, r = c - 1.5;
        if (!Theme.Moves) { for (var i = -1; i <= 1; i++) d.DrawEllipse(look.Second, null, new Point(c + i * 6, c), 1.8, 1.8); return; }
        d.DrawEllipse(null, new Pen(look.Control, 2.5), new Point(c, c), r, r);
        var arc = new StreamGeometry();
        using (var g = arc.Open()) { g.BeginFigure(new Point(c, c - r), false, false); g.ArcTo(new Point(c + r, c), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false); }
        d.DrawGeometry(null, new Pen(look.Accent, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }
}

/// <summary>The slim bar at the side of a long page.</summary>
internal sealed class SlimBar : Track
{
    public SlimBar()
    {
        var hold = new FrameworkElementFactory(typeof(Border));
        hold.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        hold.SetValue(Border.BackgroundProperty, App.Look.Now.Edge);
        hold.SetValue(MarginProperty, new Thickness(2));
        Thumb = new Thumb { Template = new ControlTemplate(typeof(Thumb)) { VisualTree = hold }, MinHeight = 28, Opacity = 0.75 };
        static RepeatButton Page(RoutedCommand way) => new() { Command = way, Opacity = 0, Focusable = false };
        DecreaseRepeatButton = Page(ScrollBar.PageUpCommand);
        IncreaseRepeatButton = Page(ScrollBar.PageDownCommand);
        IsDirectionReversed = true;
    }

    public static Style Look()
    {
        var ground = new FrameworkElementFactory(typeof(Border));
        ground.SetValue(Border.BackgroundProperty, Ui.AlmostClear);
        ground.AppendChild(new FrameworkElementFactory(typeof(SlimBar), "PART_Track"));
        var style = new Style(typeof(ScrollBar));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ScrollBar)) { VisualTree = ground }));
        style.Setters.Add(new Setter(WidthProperty, 10.0));
        style.Setters.Add(new Setter(MinWidthProperty, 10.0));
        return style;
    }
}
