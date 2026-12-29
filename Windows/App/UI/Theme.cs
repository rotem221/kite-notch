using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>Colours, font, icons and the kite itself.</summary>
public static class Theme
{
    // The same values as in the Mac app.
    public static readonly Color Blue = Hex("#3A7BFF"), Glow = Hex("#8FB0FF"), Light = Hex("#6E93FF"), Halo = Hex("#3A6BFF"), Pale = Hex("#8FB8FF"),
        Muted = Hex("#FF453A"), Ink = Hex("#101C35"), Black = Hex("#0B0B0C");

    public static Color Hex(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(c => new string(c, 2)));
        return h.Length >= 6 && uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? h.Length == 8 ? Color.FromArgb((byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n) : Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n)
            : Colors.Black;
    }
    public static SolidColorBrush Brush(Color c, double opacity = 1) { var b = new SolidColorBrush(c) { Opacity = opacity }; b.Freeze(); return b; }
    public static SolidColorBrush Brush(string hex, double opacity = 1) => Brush(Hex(hex), opacity);

    public static readonly FontFamily Font = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Rubik, Segoe UI Variable Text, Segoe UI");
    /// <summary>A font the user asked for; letters it does not have come from Kitte's own.</summary>
    public static FontFamily Named(string? family) => family is null ? Font : new(new Uri("pack://application:,,,/"), family + ", ./Assets/Fonts/#Rubik, Segoe UI");
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>From the language now in use.</summary>
    public static FlowDirection Direction => Languages.Current == AppLanguage.Hebrew ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>Movements are drawn (Windows › Accessibility › Visual effects).</summary>
    public static bool Moves => SystemParameters.ClientAreaAnimation;

    /// <summary>Windows is set to dark apps.</summary>
    public static bool IsDark
    {
        get
        {
            try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>An icon by the name of the Mac symbol it stands for.</summary>
    public static TextBlock Icon(string symbol, double size, Brush brush) => new()
    {
        Text = Glyph(symbol), FontFamily = Icons, FontSize = size, Foreground = brush,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        // An icon is not text: it is not mirrored with the language.
        FlowDirection = FlowDirection.LeftToRight,
    };

    private static string Glyph(string symbol) => symbol switch
    {
        "mic" or "mic.fill" => "\uE720",
        "mic.slash" or "mic.slash.fill" => "\uF781",
        "stop.fill" => "\uEE95",
        "play.fill" => "\uE768",
        "pause.fill" => "\uE769",
        "waveform" => "\uE9D9",
        "eye" => "\uE7B3",
        "xmark" => "\uE711",
        "checkmark" or "checkmark.circle.fill" => "\uE73E",
        "arrow.up" => "\uE74A",
        "arrow.down" or "arrow.down.circle" or "square.and.arrow.down" => "\uE896",
        "arrow.clockwise" => "\uE72C",
        "pin" or "pin.fill" => "\uE718",
        "doc.on.doc" => "\uE8C8",
        "gearshape" => "\uE713",
        "clock" or "clock.arrow.circlepath" => "\uE81C",
        "trash" => "\uE74D",
        "plus" => "\uE710",
        "minus" => "\uE738",
        "pencil" or "pencil.tip" => "\uE70F",
        "hand.raised" or "hand.raised.fill" => "\uE7C9",
        "keyboard" => "\uE765",
        "character.cursor.ibeam" => "\uE8AC",
        "cursorarrow" or "cursorarrow.click" or "cursorarrow.rays" or "cursorarrow.click.2" or "cursorarrow.motionlines" => "\uE8B0",
        "camera" or "camera.viewfinder" => "\uE722",
        "globe" => "\uE774",
        "magnifyingglass" => "\uE721",
        "plus.magnifyingglass" => "\uE8A3",
        "scroll" or "arrow.up.and.down" => "\uE8CB",
        "rectangle.dashed.badge.record" => "\uE7F4",
        "exclamationmark.triangle" or "exclamationmark.triangle.fill" => "\uE7BA",
        "questionmark.circle" => "\uE897",
        "info.circle" => "\uE946",
        "brain" => "\uE945",
        "lock" or "lock.fill" => "\uE72E",
        "chevron.right" => "\uE76C",
        "chevron.left" => "\uE76B",
        "chevron.down" => "\uE70D",
        "chevron.up" => "\uE70E",
        "arrow.up.right" => "\uE8A7",
        "app.badge" => "\uE7AC",
        "filemenu.and.selection" => "\uE700",
        "hand.draw" => "\uE76D",
        "person.wave" => "\uE77B",
        "plus.bubble" => "\uE8F2",
        "terminal" => "\uE756",
        "book.closed" => "\uE82D",
        "checkmark.shield" => "\uEA18",
        "person.2" => "\uE716",
        "chevron.left.forwardslash.chevron.right" => "\uE943",
        "doc.text" => "\uE8A5",
        "star" => "\uE734",
        "checkmark.seal" => "\uE9D5",
        _ => "\uE9CE",
    };

    /// <summary>A brain in plain lines, like the icons beside it: Windows' font of icons has none (view box 0 0 20 20).</summary>
    private static readonly Geometry BrainLines = Frozen(Geometry.Parse(
        "M10,4.2 L10,15.6 " +
        "M10,4.2 C9.6,2.3 6.6,2.2 6.1,4.4 C4.2,4.4 3.3,6.4 4.2,7.8 C2.3,8.6 2.3,11.2 4,12 C3.3,13.8 4.6,15.4 6.2,15.3 C6.7,17.6 9.6,17.5 10,15.6 M10,8.2 C9.2,8.2 8,7.8 7.7,6.7 M4,12 C5,12.5 6.2,12.2 6.7,11.3 M10,12.6 C9.1,12.6 8.3,13 8,13.9 " +
        "M10,4.2 C10.4,2.3 13.4,2.2 13.9,4.4 C15.8,4.4 16.7,6.4 15.8,7.8 C17.7,8.6 17.7,11.2 16,12 C16.7,13.8 15.4,15.4 13.8,15.3 C13.3,17.6 10.4,17.5 10,15.6 M10,8.2 C10.8,8.2 12,7.8 12.3,6.7 M16,12 C15,12.5 13.8,12.2 13.3,11.3 M10,12.6 C10.9,12.6 11.7,13 12,13.9"));

    public static FrameworkElement BrainMark(double size, Brush brush)
    {
        var lines = BrainLines.Clone();
        lines.Transform = new ScaleTransform(size / 20, size / 20);
        return new System.Windows.Shapes.Path
        {
            Data = Frozen(lines), Stroke = brush, StrokeThickness = size / 20 * 1.15, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = size, Height = size, Stretch = Stretch.None, FlowDirection = FlowDirection.LeftToRight,
        };
    }

    /// <summary>The three shapes of the kite (view box -6 -8 350 290).</summary>
    public static readonly Geometry KiteShape = Frozen(Geometry.Parse(
        "F1 M86,214 L134,74 Q140,61 158,54 L318,2 Q338,-5 337,10 Q336,15 328,22 Q204,106 86,214 Z " +
        "M89,218 Q213,144 335,18 L284,160 Q279,177 263,184 Z " +
        "M0,264 C22,278 63,274 86,224 C65,247 38,263 0,264 Z"));

    /// <summary>The kite filling 90 % of a square, not mirrored in Hebrew.</summary>
    public static FrameworkElement KiteMark(double size, Brush brush)
    {
        return new System.Windows.Shapes.Path { Data = KitteIn(size, size), Fill = brush, Width = size, Height = size, FlowDirection = FlowDirection.LeftToRight, Stretch = Stretch.None };
    }

    /// <summary>The kite in the middle of a frame, 90 % of it. (Made small in the shape itself: a
    /// transform of the element comes after WPF has cut the large shape to the frame.)</summary>
    public static Geometry KitteIn(double width, double height)
    {
        var scale = Math.Min(width / 350, height / 290) * 0.9;
        var shape = KiteShape.Clone();
        shape.Transform = new MatrixTransform(scale, 0, 0, scale, (width - 350 * scale) / 2 + 6 * scale, (height - 290 * scale) / 2 + 8 * scale);
        return Frozen(shape);
    }

    private static Geometry Frozen(Geometry g) { g.Freeze(); return g; }
}
