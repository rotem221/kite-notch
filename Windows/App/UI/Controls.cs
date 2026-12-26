using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Kitte.App;

/// <summary>Small pieces every window of Kitte's is put together from. (The Mac's
/// come with SwiftUI: stacks with a spacing, texts with a line limit.)</summary>
public static class Ui
{
    /// <summary>So nearly clear that nobody sees it, but the mouse finds it. In a
    /// see-through window Windows hands a click on a wholly clear pixel to
    /// whatever is under the window.</summary>
    public static readonly Brush AlmostClear = Frozen(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));

    // MARK: Putting together

    /// <summary>Side by side, from where reading starts.</summary>
    public static StackPanel Row(double spacing, params WpfElement?[] children) => Stack(Orientation.Horizontal, spacing, children);
    /// <summary>One under the other.</summary>
    public static StackPanel Column(double spacing, params WpfElement?[] children) => Stack(Orientation.Vertical, spacing, children);

    private static StackPanel Stack(Orientation way, double spacing, WpfElement?[] children)
    {
        var stack = new StackPanel { Orientation = way };
        foreach (var child in children)
        {
            if (child is null) continue;
            if (stack.Children.Count > 0 && spacing != 0 && child is FrameworkElement e)
            {
                var m = e.Margin;
                e.Margin = way == Orientation.Horizontal ? new Thickness(m.Left + spacing, m.Top, m.Right, m.Bottom) : new Thickness(m.Left, m.Top + spacing, m.Right, m.Bottom);
            }
            if (way == Orientation.Horizontal && child is FrameworkElement f && f.VerticalAlignment == VerticalAlignment.Stretch) f.VerticalAlignment = VerticalAlignment.Center;
            stack.Children.Add(child);
        }
        return stack;
    }

    /// <summary>In a row: the first takes the room that is left (null: empty room), the others stay at the end.</summary>
    public static DockPanel Spread(double spacing, WpfElement? first, params WpfElement?[] end)
    {
        var dock = new DockPanel { LastChildFill = true };
        foreach (var child in end.Reverse())
        {
            if (child is null) continue;
            if (child is FrameworkElement e)
            {
                e.Margin = new Thickness(e.Margin.Left + spacing, e.Margin.Top, e.Margin.Right, e.Margin.Bottom);
                if (e.VerticalAlignment == VerticalAlignment.Stretch) e.VerticalAlignment = VerticalAlignment.Center;
            }
            DockPanel.SetDock(child, Dock.Right);
            dock.Children.Add(child);
        }
        dock.Children.Add(first ?? new Border());
        return dock;
    }

    /// <summary>Words. <paramref name="lines"/>: at most so many, with "…" at the end (0: all of them).</summary>
    public static TextBlock Text(string text, double size, Brush? brush = null, FontWeight? weight = null, int lines = 0)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = lines == 1 ? TextWrapping.NoWrap : TextWrapping.Wrap,
            LineHeight = Math.Ceiling(size * 1.32), LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        if (brush is not null) t.Foreground = brush;
        if (lines > 0)
        {
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.MaxHeight = t.LineHeight * lines;
        }
        return t;
    }

    /// <summary>A rounded box, with something in it or not.</summary>
    public static Border Box(WpfElement? child, Brush? fill, double radius, Thickness? padding = null, Brush? stroke = null, double line = 1) => new()
    {
        Child = child, Background = fill, CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(0),
        BorderBrush = stroke, BorderThickness = new Thickness(stroke is null ? 0 : line),
    };

    public static Ellipse Dot(double size, Brush fill) => new() { Width = size, Height = size, Fill = fill };

    /// <summary>A thin line across (or down).</summary>
    public static Rectangle Divider(Brush brush, bool down = false) => down
        ? new Rectangle { Width = 1, Fill = brush, VerticalAlignment = VerticalAlignment.Stretch }
        : new Rectangle { Height = 1, Fill = brush, HorizontalAlignment = HorizontalAlignment.Stretch };

    /// <summary>What it is called: for a screen reader, and (<paramref name="hint"/>) when the pointer rests on it.</summary>
    public static T Named<T>(this T e, string name, bool hint = true) where T : FrameworkElement
    {
        AutomationProperties.SetName(e, name.Trim());
        if (hint) e.ToolTip = name;
        return e;
    }

    /// <summary>The kite in a frame of its own size, never mirrored.</summary>
    public static FrameworkElement Kitte(double width, double height, Brush brush) =>
        new Path { Data = Theme.KitteIn(width, height), Fill = brush, Width = width, Height = height, Stretch = Stretch.None, FlowDirection = FlowDirection.LeftToRight };

    // MARK: Look

    public static Color With(this Color c, double opacity) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1) * c.A / 255), c.R, c.G, c.B);
    public static T Frozen<T>(T f) where T : Freezable { if (f.CanFreeze) f.Freeze(); return f; }

    /// <summary>The one shadow of every floating bubble. Needs about 24 units of
    /// room around it in its window. Put it on the surface behind the words, not
    /// on the words: what has an effect is drawn again as a whole.
    /// (The Mac lays two shadows, WPF has room for one: between them.)</summary>
    public static DropShadowEffect FloatingShadow(double strength = 1) => Shadow(18, 4, 0.24 * strength);
    public static DropShadowEffect Shadow(double blur, double down, double opacity, Color? color = null) => Frozen(new DropShadowEffect
    {
        BlurRadius = blur, ShadowDepth = down, Direction = 270, Opacity = opacity, Color = color ?? Colors.Black, RenderingBias = RenderingBias.Performance,
    });

    /// <summary>A small picture that is a button: room to hit it, without moving
    /// anything around it.</summary>
    public static Border RoomToHit(this FrameworkElement e, double side = 24)
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        e.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = e, Width = side, Height = side, Background = AlmostClear, Margin = new Thickness(-(side - 14) / 2) };
    }

    /// <summary>A field for typing starts at the side its words are read from, also
    /// when Windows is in another language than Kitte.</summary>
    public static T TypedByLanguage<T>(this T field) where T : TextBox
    {
        field.FlowDirection = Theme.Direction;
        field.TextAlignment = TextAlignment.Left; // (in a right-to-left field: its right side)
        return field;
    }

    // MARK: Movement

    /// <summary>Takes a number of <paramref name="e"/> to a new value from where it
    /// is now, and leaves no clock running after it.</summary>
    public static void Move(this WpfElement e, DependencyProperty property, double to, IMotion motion, Action? done = null, double after = 0) => Run(e, e, property, to, motion, done, after);
    public static void Move(this Animatable e, DependencyProperty property, double to, IMotion motion, Action? done = null, double after = 0) => Run(e, e, property, to, motion, done, after);

    private static void Run(DependencyObject o, IAnimatable a, DependencyProperty property, double to, IMotion motion, Action? done, double after)
    {
        var now = (double)o.GetValue(property);
        o.SetValue(property, to);
        if (!Theme.Moves || motion.Length <= 0 || double.IsNaN(now) || Math.Abs(now - to) < 0.0005 && after == 0)
        {
            a.BeginAnimation(property, null);
            done?.Invoke();
            return;
        }
        var way = new DoubleAnimation(now, to, new Duration(TimeSpan.FromSeconds(motion.Length))) { EasingFunction = motion, FillBehavior = FillBehavior.Stop };
        if (after > 0)
        {
            // Until it begins, it stays where it was.
            var whole = after + motion.Length;
            way.Duration = TimeSpan.FromSeconds(whole);
            way.EasingFunction = new Later(motion, after / whole);
        }
        if (done is not null) way.Completed += (_, _) => done();
        a.BeginAnimation(property, way);
    }

    private sealed class Later(IMotion motion, double part) : IEasingFunction
    {
        public double Ease(double t) => t <= part ? 0 : motion.Ease((t - part) / (1 - part));
    }
}

/// <summary>How something gets from one value to another, and how long it takes.</summary>
public interface IMotion : IEasingFunction { double Length { get; } }

/// <summary>A spring with SwiftUI's two numbers: how fast it answers, and how much
/// it is held back (1: no bounce).</summary>
public sealed class Spring(double response, double damping) : IMotion
{
    /// <summary>The usual one of the capsule and its message.</summary>
    public static readonly Spring Soft = new(0.42, 0.78);
    public static readonly Spring Quick = new(0.32, 0.8);
    /// <summary>Out of the edge of the screen, with a small bounce.</summary>
    public static readonly Spring Arrive = new(0.55, 0.72);

    /// <summary>The capsule opens softly: no bounce, and no sharp beginning.</summary>
    public static readonly Spring Open = new(CapsuleMotion.Unfold, 1);

    private readonly double pace = 2 * Math.PI / response;
    private readonly double held = Math.Clamp(damping, 0.05, 1);

    /// <summary>Until it is within a five-hundredth of its place.</summary>
    public double Length => 6.2 / (held * pace);

    public double Ease(double part)
    {
        if (part <= 0) return 0;
        if (part >= 1) return 1;
        var t = part * Length;
        if (held >= 0.999) return 1 - Math.Exp(-pace * t) * (1 + pace * t);
        var turn = pace * Math.Sqrt(1 - held * held);
        return 1 - Math.Exp(-held * pace * t) * (Math.Cos(turn * t) + held * pace / turn * Math.Sin(turn * t));
    }
}

/// <summary>Out quickly and in slowly, the other way, or both.</summary>
public sealed class Ease(double seconds, EasingMode mode = EasingMode.EaseOut) : IMotion
{
    public double Length => seconds;
    double IEasingFunction.Ease(double t) => mode switch
    {
        EasingMode.EaseIn => t * t * t,
        EasingMode.EaseInOut => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2,
        _ => 1 - Math.Pow(1 - t, 3),
    };
}

// MARK: - Buttons

/// <summary>A button with nothing of Windows' own look: what is in it, on a rounded
/// ground. It works on the first click, and takes the keyboard only in a
/// window that takes it.</summary>
public class PlainButton : Button
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(nameof(Radius), typeof(CornerRadius), typeof(PlainButton), new FrameworkPropertyMetadata(new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsRender));
    public CornerRadius Radius { get => (CornerRadius)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    private static readonly ControlTemplate face = Face();
    private static readonly Style ring = Ring();
    private readonly ScaleTransform size = new(1, 1);

    public PlainButton(object content, string name, Action action, bool hint = true)
    {
        Template = face;
        FocusVisualStyle = ring;
        Content = content;
        Background = Ui.AlmostClear;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        RenderTransform = size;
        RenderTransformOrigin = new Point(0.5, 0.5);
        this.Named(name, hint);
        Click += (_, _) => action();
        IsEnabledChanged += (_, _) => Show();
    }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) { base.OnIsPressedChanged(e); Show(); }

    private void Show()
    {
        var quick = new Ease(0.1);
        this.Move(OpacityProperty, !IsEnabled ? 0.4 : IsPressed ? 0.7 : 1, quick);
        size.Move(ScaleTransform.ScaleXProperty, IsPressed ? 0.97 : 1, quick);
        size.Move(ScaleTransform.ScaleYProperty, IsPressed ? 0.97 : 1, quick);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        // A click in a window without the keyboard must not ask for it.
        var takes = Focusable;
        if (Window.GetWindow(this) is KitteWindow { IsActive: false }) Focusable = false;
        base.OnMouseLeftButtonDown(e);
        Focusable = takes;
    }

    private static ControlTemplate Face()
    {
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.CornerRadiusProperty, new TemplateBindingExtension(RadiusProperty));
        box.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        box.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        box.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        box.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var inside = new FrameworkElementFactory(typeof(ContentPresenter));
        inside.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        inside.SetValue(VerticalAlignmentProperty, new TemplateBindingExtension(VerticalContentAlignmentProperty));
        box.AppendChild(inside);
        var t = new ControlTemplate(typeof(PlainButton)) { VisualTree = box };
        t.Seal();
        return t;
    }

    /// <summary>Which button the keyboard is on.</summary>
    private static Style Ring()
    {
        var line = new FrameworkElementFactory(typeof(Rectangle));
        line.SetValue(Shape.StrokeProperty, Theme.Brush(Theme.Light));
        line.SetValue(Shape.StrokeThicknessProperty, 2.0);
        line.SetValue(Rectangle.RadiusXProperty, 12.0);
        line.SetValue(Rectangle.RadiusYProperty, 12.0);
        line.SetValue(MarginProperty, new Thickness(-3));
        var t = new ControlTemplate(typeof(Control)) { VisualTree = line };
        t.Seal();
        var style = new Style(typeof(Control));
        style.Setters.Add(new Setter(TemplateProperty, t));
        style.Seal();
        return style;
    }
}

/// <summary>Kitte's own buttons in its windows. The main one has a colour, the
/// quiet one beside it only a light ground: "Approve" never looks like "Deny",
/// also in a window without the keyboard.</summary>
public sealed class SolidButton : PlainButton
{
    public static readonly Color Blue = Theme.Hex("#2F6BFF");
    public static readonly Color Red = Theme.Hex("#D92D20");

    /// <param name="fill">null: the quiet one beside the main one.</param>
    /// <param name="ink">What the quiet one is written with (null: as the text around it, black or white).</param>
    public SolidButton(string text, Action action, Color? fill = null, bool wide = false, Color? ink = null) : base("", text, action, hint: false)
    {
        words = Ui.Text(text, 12, fill is null ? null : Brushes.White, fill is null ? FontWeights.Medium : FontWeights.SemiBold, lines: 1);
        Content = words;
        Height = 24;
        Radius = new CornerRadius(12);
        Padding = new Thickness(13, 0, 13, 0);
        HorizontalAlignment = wide ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        this.fill = fill;
        this.ink = ink;
        Ground();
        Loaded += (_, _) => Ground();
    }

    private readonly TextBlock words;
    private readonly Color? fill, ink;

    public string Label { get => words.Text; set { words.Text = value; this.Named(value, hint: false); } }

    private void Ground()
    {
        if (fill is { } f) { Background = Theme.Brush(f); return; }
        var c = ink ?? ((TextElementColor(Parent as DependencyObject ?? this) as SolidColorBrush)?.Color ?? Colors.Black);
        words.Foreground = Theme.Brush(c);
        Background = Theme.Brush(c, SystemParameters.HighContrast ? 0.28 : 0.14);
    }

    private static Brush? TextElementColor(DependencyObject o) => o.GetValue(System.Windows.Documents.TextElement.ForegroundProperty) as Brush;
}

/// <summary>A small round button with an icon.</summary>
public sealed class CircleButton : PlainButton
{
    private readonly string name;

    public CircleButton(string symbol, string name, Color fill, Color ink, Action action, double size = 22, double icon = 9.5)
        : base(Theme.Icon(symbol, icon, Theme.Brush(ink)), name, action)
    {
        this.name = name;
        Width = size;
        Height = size;
        Radius = new CornerRadius(size / 2);
        Background = Theme.Brush(fill);
    }

    public override string ToString() => name;
}

// MARK: - Writing

/// <summary>A field without a frame: Enter sends, Shift+Enter breaks the line,
/// Esc closes. A light line says what to write there.</summary>
public sealed class TypingBox : Grid
{
    public TextBox Box { get; }
    private readonly TextBlock hint;
    /// <summary>The words changed, by the person.</summary>
    public event Action<string>? Changed;
    public event Action? Submitted;
    public event Action? Escaped;
    private bool setting;

    public TypingBox(double size, int maxLines, Brush ink, Brush quiet)
    {
        Box = new TextBox
        {
            FontSize = size, FontWeight = FontWeights.Medium, Foreground = ink, CaretBrush = ink, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, AcceptsTab = false,
            MinLines = 1, MaxLines = maxLines, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalContentAlignment = VerticalAlignment.Center,
            SelectionBrush = Theme.Brush(Theme.Light), FocusVisualStyle = null,
        }.TypedByLanguage();
        hint = Ui.Text("", size, quiet, FontWeights.Medium, lines: 1);
        hint.Margin = new Thickness(3, 0, 0, 0);
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(hint);
        Children.Add(Box);
        Box.TextChanged += (_, _) =>
        {
            hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            if (!setting) Changed?.Invoke(Box.Text);
        };
        Box.PreviewKeyDown += (_, e) =>
        {
            // (While an input method is choosing a word, the key is its own.)
            if (e.Key is Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { e.Handled = true; Submitted?.Invoke(); }
            else if (e.Key is Key.Escape) { e.Handled = true; Escaped?.Invoke(); }
        };
    }

    public string Text
    {
        get => Box.Text;
        set
        {
            if (Box.Text == value) return;
            setting = true;
            Box.Text = value;
            Box.CaretIndex = value.Length;
            setting = false;
        }
    }

    public string Hint { get => hint.Text; set { hint.Text = value; AutomationProperties.SetName(Box, value); } }

    /// <summary>After what was already written, and not over it.</summary>
    public void TakeCursor()
    {
        Box.Focus();
        Keyboard.Focus(Box);
        Box.CaretIndex = Box.Text.Length;
    }
}

// MARK: - Menu

/// <summary>A menu of Windows' own. (WPF's is a window that would stay open over an
/// app that is not Kitte, and looks like no other menu on the PC.)</summary>
public sealed partial class NativeMenu
{
    private readonly List<(string Title, Action? Action, bool Checked)> items = [];

    public NativeMenu Add(string title, Action action, bool isChecked = false) { items.Add((title, action, isChecked)); return this; }
    public NativeMenu Line() { if (items.Count > 0 && items[^1].Action is not null) items.Add(("", null, false)); return this; }

    /// <summary>At the pointer; runs what was chosen. The keyboard goes back afterwards.</summary>
    public void Show(KitteWindow owner)
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        for (var i = 0; i < items.Count; i++)
        {
            var (title, action, on) = items[i];
            if (action is null) AppendMenu(menu, Separator, 0, null);
            else AppendMenu(menu, on ? Ticked : 0, (nuint)(i + 1), title.With("&", "&&"));
        }
        var before = Foreground.Window;
        // Without the front, a click elsewhere would not close it.
        SetForegroundWindow(owner.Handle);
        GetCursorPos(out var at);
        var rtl = Languages.Current == AppLanguage.Hebrew ? RightToLeft | RightAlign : 0;
        var chosen = TrackPopupMenuEx(menu, ReturnCommand | rtl, at.X, at.Y, owner.Handle, 0);
        PostMessage(owner.Handle, 0, 0, 0);
        DestroyMenu(menu);
        if (before != 0 && before != owner.Handle) SetForegroundWindow(before);
        if (chosen > 0 && chosen <= items.Count && items[chosen - 1].Action is { } run) MainActor.Post(run);
    }

    private const uint Separator = 0x800, Ticked = 0x8, ReturnCommand = 0x100, RightToLeft = 0x8000, RightAlign = 0x8;
    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AppendMenu(nint menu, uint flags, nuint id, string? title);
    [LibraryImport("user32.dll")] private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out Spot at);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint window, uint message, nint w, nint l);
}
