using System.Text.RegularExpressions;

namespace Kitte.Core;

// Names here that could not follow the Swift ones (a C# type cannot hold an
// inner type and a member with one name): `ScreenCard.Placement` is
// `CardPlacement`.

/// <summary>Where a card goes, in global points (top-left origin).</summary>
public abstract record CardPlacement
{
    /// <summary>Next to something on the screen (below it, or above it near the bottom edge).</summary>
    public sealed record Near(CGRect Value) : CardPlacement;
    /// <summary>The card's top-left corner.</summary>
    public sealed record At(CGPoint Value) : CardPlacement;
    public sealed record Place(ScreenCard.Place Value) : CardPlacement;
}

/// <summary>A card the model puts on the screen: text in any size and colour, with
/// or without a background, optionally with a small drawing, placed
/// anywhere. The user can select its text, drag it, pin it, resize it or
/// close it.</summary>
public sealed record ScreenCard
{
    /// <summary>Keeps an on-screen answer short: at most <paramref name="maxLines"/> lines and about
    /// <paramref name="maxChars"/> characters, ending with "…" when something was cut.</summary>
    public static string Condense(string text, int maxLines = 6, int maxChars = 360)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).ToList();
        List<string> kept = [];
        var count = 0;
        var cut = false;
        foreach (var line in lines)
        {
            if (line.Length == 0) { if (kept.Count > 0 && kept[^1].Length > 0) kept.Add(""); continue; }
            var length = line.CharCount();
            if (kept.Count(k => k.Length > 0) >= maxLines || count + length > maxChars) { cut = true; break; }
            kept.Add(line);
            count += length;
        }
        while (kept.Count > 0 && kept[^1].Length == 0) kept.RemoveAt(kept.Count - 1);
        if (kept.Count == 0 && lines.FirstOrDefault(l => l.Length > 0) is { } first) return first.First(maxChars) + "…";
        return kept.Joined("\n") + (cut ? "\n…" : "");
    }

    public enum Size { Small, Medium, Large, Huge }

    public enum Place { Top, Center, Bottom, TopLeft, TopRight, BottomLeft, BottomRight, NearCursor }

    public string Id { get; set; }
    public string Text { get; set; }
    public double FontSize { get; set; }
    public bool Bold { get; set; }
    /// <summary>One for the whole card, or one for each line of the text. None: the regular one.</summary>
    public ValueList<string> Fonts { get; set; } = [];
    public string? TextHex { get; set; }
    /// <summary>null = the user's answer style; "none" = no background (text only).</summary>
    public string? BackgroundHex { get; set; }
    public double Opacity { get; set; }
    public string? BorderHex { get; set; }
    public double MaxWidth { get; set; }
    public CardPlacement Placement { get; set; }
    /// <summary>The display the card belongs to (global frame).</summary>
    public CGRect Display { get; set; }
    /// <summary>Draw a ring around the <c>near</c> region.</summary>
    public bool Ring { get; set; }
    /// <summary>0 = stays until the user or the model closes it.</summary>
    public double Seconds { get; set; }
    /// <summary>A drawing, and its size on the screen.</summary>
    public Drawing? Picture { get; set; }
    public CGSize PictureSize { get; set; } = CGSize.Zero;
    /// <summary>After a correction: the elements the pen draws, the others stay (null: all are new).</summary>
    public ValueList<int>? Pen { get; set; }
    public bool IsError { get; set; }

    // (C# wants what has no default first: placement and display come right after the text.)
    public ScreenCard(string id, string text, CardPlacement placement, CGRect display, double fontSize = 19, bool bold = false, string? textHex = null,
                      string? backgroundHex = null, double opacity = 1, string? borderHex = null, double maxWidth = 420,
                      bool ring = false, double seconds = 0, Drawing? picture = null, bool isError = false)
    {
        Id = id;
        Text = text;
        FontSize = fontSize;
        Bold = bold;
        TextHex = textHex;
        BackgroundHex = backgroundHex;
        Opacity = opacity;
        BorderHex = borderHex;
        MaxWidth = maxWidth;
        Placement = placement;
        Display = display;
        Ring = ring;
        Seconds = seconds;
        Picture = picture;
        IsError = isError;
    }

    public bool HasBackground => BackgroundHex?.Lower() != "none";

    /// <summary>Reading time for text this long: 9 s + 80 ms a character, at most 40 s.</summary>
    public static double ReadingTime(string text) => Math.Min(40, 9 + text.CharCount() * 0.08);

    /// <summary>The place of the capsule and of its message, at the bottom in the middle or where
    /// the user put it: a card that is put on the screen keeps clear of it (460×140 units).</summary>
    /// <param name="free">The display without the taskbar.</param>
    /// <param name="scale">Pixels in one unit of 1/96 inch.</param>
    /// <param name="spot">The place that was chosen (<see cref="Seat.Usual"/> when null).</param>
    public static CGRect CapsuleRoom(CGRect free, double scale, CGPoint? spot = null)
    {
        double w = Math.Min(free.Width, 460 * scale), h = Math.Min(free.Height, 140 * scale);
        var at = spot ?? Seat.Usual;
        var y = free.MinY + at.Y * free.Height - (Seat.HangsDown(at) ? 0 : h);
        return new(Math.Clamp(free.MinX + at.X * free.Width - w / 2, free.MinX, free.MaxX - w), Math.Clamp(y, free.MinY, free.MaxY - h), w, h);
    }

    // Parsing the model's tool call

    public sealed class ParseError(string message) : Exception(message);

    internal static readonly Dictionary<string, string> Named = new()
    {
        ["black"] = "#000000", ["white"] = "#FFFFFF", ["red"] = "#FF3B30", ["orange"] = "#FF9500", ["yellow"] = "#FFCC00",
        ["green"] = "#34C759", ["mint"] = "#00C7BE", ["teal"] = "#30B0C7", ["cyan"] = "#32ADE6", ["blue"] = "#007AFF",
        ["indigo"] = "#5856D6", ["purple"] = "#AF52DE", ["pink"] = "#FF2D55", ["brown"] = "#A2845E", ["gray"] = "#8E8E93", ["grey"] = "#8E8E93",
    };

    /// <summary>"#RGB", "#RRGGBB", "RRGGBB" or a colour name → "#RRGGBB"; "none"/"transparent" → "none".</summary>
    public static string? Color(string? raw)
    {
        var s = raw?.Trim().Lower();
        if (string.IsNullOrEmpty(s)) return null;
        if (s is "none" or "transparent" or "clear") return "none";
        if (Named.TryGetValue(s, out var n)) return n;
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
        if (s.Length == 8) s = s[..6];
        return s.Length == 6 && s.All(char.IsAsciiHexDigit) ? "#" + s.Upper() : null;
    }

    internal static CGPoint? Point(JSONValue? v) =>
        v?.ArrayValue is { Count: >= 2 } a && a[0].DoubleValue is { } x && a[1].DoubleValue is { } y ? new CGPoint(x, y) : null;

    /// <summary>Big words as big as asked, and whole on the screen: no word cut in the
    /// middle, no line past the edge.</summary>
    internal static (double Size, double Width) Fitted(double asked, double width, string text, CGRect display, IReadOnlyList<string>? fonts = null)
    {
        var lines = new List<(double[] Words, double Scale)>();
        foreach (var line in text.Split('\n', '\r'))
        {
            if (line.Length == 0) continue;
            var words = line.Split(' ').Where(w => w.Length > 0 && !w.All(c => c == '#'));
            var family = FontBook.Family(fonts is null ? null : fonts.Count > 1 ? fonts.ElementAtOrDefault(lines.Count) : fonts.FirstOrDefault());
            lines.Add(([.. words.Select(w => family is not null && FontBook.Catalog is { } known ? known.Width(w, family) / 0.6
                    : new System.Globalization.StringInfo(w).LengthInTextElements)],
                line.StartsWith("# ", StringComparison.Ordinal) ? 1.45 : line.StartsWith('#') ? 1.2 : 1));
        }
        for (var size = asked; ; size = Math.Max(60, size - 4))
        {
            // A letter is about 0.62 of the size; around the words, 0.8 on each side.
            var room = Math.Min(width, display.Width - size * 1.6 - 60);
            double rows = 0, longest = 0;
            foreach (var (words, scale) in lines)
            {
                var letter = 0.62 * size * scale;
                rows += scale * Math.Max(1, Math.Ceiling((words.Sum() + 0.5 * words.Length) * letter / room));
                longest = Math.Max(longest, words.DefaultIfEmpty(0).Max() * letter);
            }
            var height = rows * size * 1.4 + size * 1.1;
            if (size <= 60 || (longest <= room && height <= display.Height * 0.8)) return (size, Math.Max(120, room));
        }
    }

    /// <summary>Builds a card from <c>show_card</c> input. Screen positions are in
    /// screenshot pixels; the card keeps global points.</summary>
    public static ScreenCard Parse(JSONValue input, ScreenshotGeometry geometry, string defaultID, CGPoint? cursor = null, Drawing? picture = null)
    {
        var geo = geometry;
        var text = input["text"]?.StringValue ?? "";
        if (text.Trim().Length == 0 && picture is null) throw new ParseError("show_card needs text.");
        var fontSize = Size.Medium.Points();
        if (input["font_size"]?.DoubleValue is { } n) fontSize = Math.Min(300, Math.Max(9, n));
        else if (CardNames.SizeFrom(input["size"]?.StringValue?.Lower()) is { } size) fontSize = size.Points();

        CardPlacement placement = new CardPlacement.Place(Place.Top);
        var ring = false;
        if (input["near"]?.ArrayValue is { Count: 4 } r && r[0].DoubleValue is { } x0 && r[1].DoubleValue is { } y0
            && r[2].DoubleValue is { } x1 && r[3].DoubleValue is { } y1)
        {
            var a = geo.ToGlobal(new(Math.Min(x0, x1), Math.Min(y0, y1)));
            var b = geo.ToGlobal(new(Math.Max(x0, x1), Math.Max(y0, y1)));
            placement = new CardPlacement.Near(new(a.X, a.Y, b.X - a.X, b.Y - a.Y));
            ring = input["ring"]?.BoolValue ?? false;
        }
        else if (Point(input["at"]) is { } p) placement = new CardPlacement.At(geo.ToGlobal(p));
        else if (CardNames.PlaceFrom(input["place"]?.StringValue?.Lower()) is { } place)
            placement = place == Place.NearCursor && cursor is { } c
                ? new CardPlacement.At(new(c.X + 18, c.Y + 18))
                : new CardPlacement.Place(place);

        var opacity = Math.Min(1, Math.Max(0.1, input["opacity"]?.DoubleValue ?? 1));
        var width = Math.Min(1400, Math.Max(120, input["width"]?.DoubleValue ?? (fontSize > 60 ? 1400 : fontSize > 20 ? 640 : 420)));
        var asked = (input["fonts"]?.ArrayValue?.Select(v => v.StringValue ?? "") ?? [(input["fonts"] ?? input["font"])?.StringValue ?? ""]).ToList();
        // (An empty one is a line in the regular font, unless there are more fonts than lines.)
        if (asked.Count > text.Split('\n', '\r').Count(l => !string.IsNullOrWhiteSpace(l)) || asked.All(f => f.Length == 0)) asked.RemoveAll(f => f.Length == 0);
        // A table or code is several lines that are one thing.
        if (asked.Count > 1 && CardBlock.Parse(text).Any(b => b is CardBlock.Table or CardBlock.Code)) asked = [asked.First(f => f.Length > 0)];
        var fonts = asked.ToValueList();
        if (fontSize > 60 && picture is null) (fontSize, width) = Fitted(fontSize, width, text, geo.Display.Frame, fonts);
        return new ScreenCard(
            id: input["id"]?.StringValue ?? defaultID,
            text: text,
            fontSize: fontSize,
            bold: input["bold"]?.BoolValue ?? false,
            textHex: Color(input["text_color"]?.StringValue),
            backgroundHex: Color(input["background"]?.StringValue),
            opacity: opacity,
            borderHex: Color(input["border"]?.StringValue),
            maxWidth: width,
            placement: placement,
            display: geo.Display.Frame,
            ring: ring,
            seconds: Math.Max(0, input["seconds"]?.DoubleValue ?? ReadingTime(text)),
            picture: picture) { Fonts = fonts };
    }

    /// <summary>The blocks of the text, each with the font it is in.</summary>
    public IReadOnlyList<(CardBlock Block, string? Font)> Blocks() => Fonts.Count <= 1
        ? [.. CardBlock.Parse(Text).Select(b => (b, FontBook.Family(Fonts.FirstOrDefault())))]
        : [.. Text.Split('\n').SelectMany(CardBlock.Parse).Select((b, i) => (b, FontBook.Family(Fonts.ElementAtOrDefault(i))))];

    /// <summary>Builds the card of a <c>draw</c> call: a sheet of paper with the drawing,
    /// or the drawing right on the screen.</summary>
    /// <param name="input">What the model wrote.</param>
    /// <param name="geometry">The screenshot its places are in.</param>
    /// <param name="defaultID">The card's name when the model gave none.</param>
    /// <param name="complete">The whole call is written.</param>
    public static ScreenCard Drawing(JSONValue input, ScreenshotGeometry geometry, string defaultID, bool complete = true)
    {
        var geo = geometry;
        var picture = Core.Drawing.FromSvg(input["svg"]?.StringValue ?? "");
        if (picture is null || complete && picture.Elements.IsEmpty)
            throw new ParseError("Nothing to draw: give svg, one <svg viewBox='0 0 W H'>…</svg> with shapes in it.");
        if (complete) picture = picture with { Complete = true };
        var card = Parse(input, geometry, defaultID, picture: picture);
        var shape = picture.Box.Size;
        var paper = Color(input["paper"]?.StringValue);
        var room = new CGSize(Math.Min(1200, Math.Max(80, input["width"]?.DoubleValue ?? 460)), geo.Display.Frame.Height * 0.62);
        room = room with { Width = Math.Min(room.Width, geo.Display.Frame.Width * 0.7) };
        card.BackgroundHex = paper ?? "#FFFFFF";
        if (input["region"]?.ArrayValue?.Select(v => v.DoubleValue).OfType<double>().ToList() is { Count: 4 } r)
        {
            // Exactly there, on the screen itself.
            CGPoint a = geo.ToGlobal(new(Math.Min(r[0], r[2]), Math.Min(r[1], r[3]))), b = geo.ToGlobal(new(Math.Max(r[0], r[2]), Math.Max(r[1], r[3])));
            room = new(Math.Min(geo.Display.Frame.Width * 2, Math.Max(20, b.X - a.X)), Math.Min(geo.Display.Frame.Height * 2, Math.Max(20, b.Y - a.Y)));
            card.Placement = new CardPlacement.At(a);
            card.BackgroundHex = paper ?? "none";
        }
        else if (input["place"] is null && input["at"] is null && input["near"] is null) card.Placement = new CardPlacement.Place(Place.Center);
        var k = Math.Min(room.Width / shape.Width, room.Height / shape.Height);
        card.PictureSize = new(shape.Width * k, shape.Height * k);
        if (card.Placement is CardPlacement.At(var p) && input["region"] is not null)
            card.Placement = new CardPlacement.At(new(p.X + (room.Width - card.PictureSize.Width) / 2, p.Y + (room.Height - card.PictureSize.Height) / 2));
        card.Text = input["caption"]?.StringValue ?? "";
        card.FontSize = 17;
        card.TextHex = null;
        card.MaxWidth = Math.Max(120, card.PictureSize.Width);
        card.Seconds = Math.Max(0, input["seconds"]?.DoubleValue ?? 0);
        return card;
    }

    /// <summary>The card with its drawing after a change: where it is, as large as it is.</summary>
    public ScreenCard Changed((Drawing Drawing, ValueList<int> Pen) @new)
    {
        var card = this with { Picture = @new.Drawing, Pen = @new.Pen };
        var box = @new.Drawing.Box;
        if (Picture?.Box is not { Width: > 0 } old || old == box) return card;
        // Another sheet: what is drawn keeps its size, and its place on the screen.
        var k = Math.Min(PictureSize.Width / old.Width, Math.Min(Display.Width * 0.9 / box.Width, Display.Height * 0.8 / box.Height));
        card.PictureSize = new(box.Width * k, box.Height * k);
        card.MaxWidth = Math.Max(120, card.PictureSize.Width);
        if (Placement is CardPlacement.At(var p)) card.Placement = new CardPlacement.At(new(p.X + (box.MinX - old.MinX) * k, p.Y + (box.MinY - old.MinY) * k));
        return card;
    }
}

public static class CardNames
{
    public static double Points(this ScreenCard.Size size) => size switch
    {
        ScreenCard.Size.Small => 15,
        ScreenCard.Size.Medium => 19,
        ScreenCard.Size.Large => 26,
        _ => 38,
    };

    public static string RawValue(this ScreenCard.Size size) => size switch
    {
        ScreenCard.Size.Small => "small",
        ScreenCard.Size.Medium => "medium",
        ScreenCard.Size.Large => "large",
        _ => "huge",
    };

    public static string RawValue(this ScreenCard.Place place) => place switch
    {
        ScreenCard.Place.Top => "top",
        ScreenCard.Place.Center => "center",
        ScreenCard.Place.Bottom => "bottom",
        ScreenCard.Place.TopLeft => "top_left",
        ScreenCard.Place.TopRight => "top_right",
        ScreenCard.Place.BottomLeft => "bottom_left",
        ScreenCard.Place.BottomRight => "bottom_right",
        _ => "near_cursor",
    };

    public static ScreenCard.Size? SizeFrom(string? raw)
    {
        foreach (var s in Enum.GetValues<ScreenCard.Size>()) if (s.RawValue() == raw) return s;
        return null;
    }

    public static ScreenCard.Place? PlaceFrom(string? raw)
    {
        foreach (var p in Enum.GetValues<ScreenCard.Place>()) if (p.RawValue() == raw) return p;
        return null;
    }
}

/// <summary>Block-level layout of card text: headings, bullets, numbered steps,
/// code and plain paragraphs.</summary>
public abstract partial record CardBlock
{
    public sealed record Heading(string Value, int Level) : CardBlock;
    public sealed record Bullet(string Value) : CardBlock;
    public sealed record Step(int Number, string Text) : CardBlock;
    public sealed record Code(string Value) : CardBlock;
    public sealed record Paragraph(string Value) : CardBlock;
    /// <summary>A table written in markdown ("| a | b |"): its first row is the header
    /// when a "|---|" line follows it.</summary>
    public sealed record Table(ValueList<string>? Header, ValueList<ValueList<string>> Rows) : CardBlock;

    internal static ValueList<string> Cells(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|')) t = t[..^1];
        return t.Split('|').Select(c => c.Trim()).ToValueList();
    }

    internal static bool IsRule(string line) => line.Has("-") && line.All(c => c is '|' or '-' or ':' or ' ');

    private enum Line { Blank, Fence, TableRow, Block, Plain }

    [GeneratedRegex(@"\A(#{1,3})\s+(.+)\z", RegexOptions.CultureInvariant)] private static partial Regex HeadingLine();
    [GeneratedRegex(@"\A[-*•]\s+(.+)\z", RegexOptions.CultureInvariant)] private static partial Regex BulletLine();
    [GeneratedRegex(@"\A(\d{1,2})[.)]\s+(.+)\z", RegexOptions.CultureInvariant)] private static partial Regex StepLine();

    /// <summary>What one line of card text is, before lines are joined into blocks.</summary>
    private static (Line Kind, CardBlock? Block) Read(string raw)
    {
        var t = raw.Trim();
        if (t.Length == 0) return (Line.Blank, null);
        if (t.Starts("```")) return (Line.Fence, null);
        if (t[0] == '|' && t.Count(c => c == '|') > 1) return (Line.TableRow, null);
        if (HeadingLine().Match(t) is { Success: true } h) return (Line.Block, new Heading(h.Groups[2].Value, h.Groups[1].Length));
        if (BulletLine().Match(t) is { Success: true } b) return (Line.Block, new Bullet(b.Groups[1].Value));
        if (StepLine().Match(t) is { Success: true } s) return (Line.Block, new Step(s.Groups[1].Value.Whole() ?? 1, s.Groups[2].Value));
        return (Line.Plain, null);
    }

    /// <summary>Takes the text one block at a time: each turn takes the lines that belong together.</summary>
    public static IReadOnlyList<CardBlock> Parse(string text)
    {
        List<CardBlock> blocks = [];
        var lines = text.Split('\n');
        var at = 0;
        List<string> Take(Func<Line, bool> belongs)
        {
            var from = at;
            while (at < lines.Length && belongs(Read(lines[at]).Kind)) at++;
            return [.. lines[from..at]];
        }
        while (at < lines.Length)
        {
            var (kind, block) = Read(lines[at]);
            switch (kind)
            {
                case Line.Blank: at++; break;
                case Line.Block: at++; blocks.Add(block!); break;
                case Line.Fence:
                    at++;
                    blocks.Add(new Code(Take(k => k != Line.Fence).Joined("\n")));
                    at++;
                    break;
                case Line.TableRow: blocks.Add(TableOf(Take(k => k == Line.TableRow))); break;
                default: blocks.Add(ParagraphOf(Take(k => k == Line.Plain))); break;
            }
        }
        return blocks;
    }

    private static CardBlock ParagraphOf(List<string> lines) => new Paragraph(lines.Select(l => l.Trim()).Joined("\n"));

    /// <summary>A single row is just text with bars in it, not a table.</summary>
    private static CardBlock TableOf(List<string> lines)
    {
        if (lines.Count <= 1) return ParagraphOf(lines);
        var hasHeader = IsRule(lines[1]) && !IsRule(lines[0]);
        var rows = lines.Where(l => !IsRule(l)).Select(Cells).ToList();
        return new Table(hasHeader ? rows.FirstOrDefault() : null, rows.Skip(hasHeader ? 1 : 0).ToValueList());
    }
}

/// <summary>One of Kitte's blocks on the screen, as the brain is told about it.</summary>
/// <param name="Id">The card's name.</param>
/// <param name="Text">What it says.</param>
/// <param name="Frame">Global points.</param>
/// <param name="IsDrawing">It holds a drawing, which can be corrected.</param>
public sealed record ScreenCardInfo(string Id, string Text, CGRect Frame, bool IsDrawing = false);
