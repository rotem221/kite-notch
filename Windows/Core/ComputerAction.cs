namespace Kitte.Core;

public enum MouseButton { Left, Right, Middle }

public enum ScrollDirection { Up, Down, Left, Right }

/// <summary>One member of the computer-use toolset, with coordinates still in the
/// screenshot pixel space the model answered in.</summary>
public abstract record ComputerAction
{
    public sealed record Screenshot : ComputerAction { public static readonly Screenshot It = new(); }
    public sealed record Zoom(CGRect Region) : ComputerAction;
    public sealed record Click(MouseButton Button, int Count, CGPoint? At, Modifiers Modifiers) : ComputerAction;
    public sealed record Drag(CGPoint From, CGPoint To, Modifiers Modifiers) : ComputerAction;
    public sealed record MouseMove(CGPoint Value) : ComputerAction;
    public sealed record LeftMouseDown(CGPoint? Value) : ComputerAction;
    public sealed record LeftMouseUp(CGPoint? Value) : ComputerAction;
    public sealed record CursorPosition : ComputerAction { public static readonly CursorPosition It = new(); }
    public sealed record Scroll(ScrollDirection Direction, int Amount, CGPoint? At, Modifiers Modifiers) : ComputerAction;
    public sealed record Type(string Value) : ComputerAction;
    public sealed record Key(KeyCombo Combo, string Raw, int Repeat) : ComputerAction;
    public sealed record HoldKey(KeyCombo Combo, string Raw, double Duration) : ComputerAction;
    public sealed record Wait(double Value) : ComputerAction;

    /// <summary>The member names of <c>computer_toolset_20260801</c>.</summary>
    public static readonly ValueList<string> MemberNames =
    [
        "screenshot", "zoom", "left_click", "right_click", "middle_click", "double_click", "triple_click",
        "left_click_drag", "mouse_move", "left_mouse_down", "left_mouse_up", "cursor_position", "scroll",
        "type", "key", "hold_key", "wait",
    ];

    /// <summary>A click is expected to change something visible; when nothing changed
    /// the model is told, so it does not assume success.</summary>
    public bool ExpectsVisibleChange => this is Click;

    /// <summary>True when the action changes anything on screen (goes through the
    /// safety policy).</summary>
    public bool IsInput => this is not (Screenshot or Zoom or CursorPosition or Wait);

    /// <summary>The screenshot-space point the action targets, if any.</summary>
    public CGPoint? TargetPoint => this switch
    {
        Click a => a.At,
        Drag a => a.To,
        MouseMove a => a.Value,
        LeftMouseDown a => a.Value,
        LeftMouseUp a => a.Value,
        Scroll a => a.At,
        _ => null,
    };

    public ValueList<CGPoint> PointsToValidate => this switch
    {
        Click { At: { } p } => [p],
        MouseMove { Value: var p } => [p],
        Scroll { At: { } p } => [p],
        LeftMouseDown { Value: { } p } => [p],
        LeftMouseUp { Value: { } p } => [p],
        Drag a => [a.From, a.To],
        Zoom { Region: var r } => [new(r.MinX, r.MinY), new(r.MaxX, r.MaxY)],
        _ => [],
    };

    public abstract class ParseError(string message) : Exception(message)
    {
        public sealed class UnknownMember(string name) : ParseError($"Unknown computer action '{name}'");
        public sealed class Missing(string field, string member) : ParseError($"Missing '{field}' for {member}");
        public sealed class Invalid(string field, string member) : ParseError($"Invalid '{field}' for {member}");
        public override bool Equals(object? obj) => obj is ParseError e && e.GetType() == GetType() && e.Message == Message;
        public override int GetHashCode() => HashCode.Combine(GetType(), Message);
    }

    /// <summary>Parses a toolset member call (<paramref name="name"/>, <paramref name="input"/>).</summary>
    public static ComputerAction Parse(string name, JSONValue input)
    {
        CGPoint? Point(string key)
        {
            if (input[key] is not { } v || v is JSONValue.Null) return null;
            if (v.PointValue is not { } p) throw new ParseError.Invalid(key, name);
            return new CGPoint(p.X, p.Y);
        }
        CGPoint Needed(string key) => Point(key) ?? throw new ParseError.Missing(key, name);
        Modifiers Held()
        {
            if (input["text"]?.StringValue is not { Length: > 0 } text) return Modifiers.None;
            var combo = KeyMapping.Parse(text);
            if (combo.KeyCode is not null) throw new ParseError.Invalid("text", name);
            return combo.Modifiers;
        }
        string Words() => input["text"]?.StringValue ?? throw new ParseError.Missing("text", name);
        double Duration()
        {
            if (input["duration"]?.DoubleValue is not { } d) throw new ParseError.Missing("duration", name);
            if (!(d >= 0 && d <= 300)) throw new ParseError.Invalid("duration", name);
            return d;
        }

        switch (name)
        {
            case "screenshot":
                return Screenshot.It;
            case "zoom":
                var r = input["region"]?.ArrayValue?.Select(v => v.DoubleValue).OfType<double>().ToList();
                if (r is not { Count: 4 }) throw new ParseError.Missing("region", name);
                var rect = new CGRect(Math.Min(r[0], r[2]), Math.Min(r[1], r[3]), Math.Abs(r[2] - r[0]), Math.Abs(r[3] - r[1]));
                if (!(rect.Width >= 1 && rect.Height >= 1)) throw new ParseError.Invalid("region", name);
                return new Zoom(rect);
            case "left_click" or "right_click" or "middle_click" or "double_click" or "triple_click":
                var button = name == "right_click" ? MouseButton.Right : name == "middle_click" ? MouseButton.Middle : MouseButton.Left;
                var count = name == "double_click" ? 2 : name == "triple_click" ? 3 : 1;
                return new Click(button, count, Point("coordinate"), Held());
            case "left_click_drag":
                return new Drag(Needed("start_coordinate"), Needed("coordinate"), Held());
            case "mouse_move":
                return new MouseMove(Needed("coordinate"));
            case "left_mouse_down":
                return new LeftMouseDown(Point("coordinate"));
            case "left_mouse_up":
                return new LeftMouseUp(Point("coordinate"));
            case "cursor_position":
                return CursorPosition.It;
            case "scroll":
                if (input["scroll_direction"]?.StringValue is not { } dirText) throw new ParseError.Missing("scroll_direction", name);
                if (RawValues.From<ScrollDirection>(dirText.Lower()) is not { } dir) throw new ParseError.Invalid("scroll_direction", name);
                var amount = input["scroll_amount"]?.IntValue ?? 3;
                if (amount is < 0 or > 100) throw new ParseError.Invalid("scroll_amount", name);
                return new Scroll(dir, amount, Point("coordinate"), Held());
            case "type":
                return new Type(Words());
            case "key":
                var raw = Words();
                var rep = input["repeat"]?.IntValue ?? 1;
                if (rep is < 1 or > 100) throw new ParseError.Invalid("repeat", name);
                return new Key(KeyMapping.Parse(raw), raw, rep);
            case "hold_key":
                var held = Words();
                return new HoldKey(KeyMapping.Parse(held), held, Duration());
            case "wait":
                return new Wait(Duration());
            default:
                throw new ParseError.UnknownMember(name);
        }
    }

    /// <summary>Short description for the action log and overlay.</summary>
    public string Summary
    {
        get
        {
            static string Pt(CGPoint? p) => p is { } q ? $" ({((int)q.X).Plain()}, {((int)q.Y).Plain()})" : "";
            static string Mods(Modifiers m) => m == Modifiers.None ? "" : Say($" עם {m.DisplayString()}", $" with {m.DisplayString()}");
            // "2.0", as Swift writes a Double.
            static string Seconds(double d) => d.Plain(d == Math.Round(d) ? "0.0" : null);
            switch (this)
            {
                case Screenshot: return Say("צילום מסך", "Screenshot");
                case Zoom { Region: var r }: return Say($"הגדלת אזור {(int)r.Width}×{(int)r.Height}", $"Zoom into {(int)r.Width}×{(int)r.Height}");
                case Click c:
                    var what = (c.Button, c.Count) switch
                    {
                        (MouseButton.Right, _) => Say("לחיצה ימנית", "Right-click"),
                        (MouseButton.Middle, _) => Say("לחיצה אמצעית", "Middle click"),
                        (_, 2) => Say("לחיצה כפולה", "Double-click"),
                        (_, 3) => Say("לחיצה משולשת", "Triple-click"),
                        _ => Say("לחיצה", "Click"),
                    };
                    return what + Pt(c.At) + Mods(c.Modifiers);
                case Drag d: return Say("גרירה", "Drag") + Pt(d.From) + " →" + Pt(d.To) + Mods(d.Modifiers);
                case MouseMove m: return Say("הזזת סמן", "Move the cursor") + Pt(m.Value);
                case LeftMouseDown m: return Say("לחיצה ממושכת (מטה)", "Press and hold") + Pt(m.Value);
                case LeftMouseUp m: return Say("שחרור לחיצה", "Release") + Pt(m.Value);
                case CursorPosition: return Say("בדיקת מיקום הסמן", "Check the cursor’s place");
                case Scroll s:
                    var dir = s.Direction switch
                    {
                        ScrollDirection.Up => Say("למעלה", "up"),
                        ScrollDirection.Down => Say("למטה", "down"),
                        ScrollDirection.Left => Say("שמאלה", "left"),
                        _ => Say("ימינה", "right"),
                    };
                    return Say($"גלילה {dir} ×{s.Amount}", $"Scroll {dir} ×{s.Amount}") + Pt(s.At);
                case Type { Value: var t }:
                    var preview = t.CharCount() > 40 ? t.First(40) + "…" : t;
                    return Say($"הקלדה: \"{preview}\"", $"Type: “{preview}”");
                case Key k: return Say($"מקש {k.Combo.DisplayString}", $"Key {k.Combo.DisplayString}") + (k.Repeat > 1 ? $" ×{k.Repeat}" : "");
                case HoldKey k: return Say($"החזקת {k.Combo.DisplayString} למשך {Seconds(k.Duration)} שנ׳", $"Hold {k.Combo.DisplayString} for {Seconds(k.Duration)} sec");
                case Wait w: return Say($"המתנה {Seconds(w.Value)} שנ׳", $"Wait {Seconds(w.Value)} sec");
                default: return "";
            }
        }
    }

    /// <summary>The Mac's symbol name; <c>Theme.Icon</c> knows the Windows one.</summary>
    public string SymbolName => this switch
    {
        Screenshot => "camera.viewfinder",
        Zoom => "plus.magnifyingglass",
        Click { Button: MouseButton.Right } => "cursorarrow.click.2",
        Click => "cursorarrow.click",
        Drag => "hand.draw",
        MouseMove => "cursorarrow.motionlines",
        LeftMouseDown or LeftMouseUp => "cursorarrow.rays",
        CursorPosition => "location",
        Scroll => "scroll",
        Type => "keyboard",
        Key or HoldKey => "command",
        _ => "hourglass",
    };
}

/// <summary>An input operation in global screen points, ready for the input driver.</summary>
public abstract record InputOperation
{
    public sealed record Move(CGPoint Value) : InputOperation;
    public sealed record Click(MouseButton Button, int Count, CGPoint At, Modifiers Modifiers) : InputOperation;
    public sealed record Drag(CGPoint From, CGPoint To, Modifiers Modifiers) : InputOperation;
    public sealed record LeftDown(CGPoint At) : InputOperation;
    public sealed record LeftUp(CGPoint At) : InputOperation;
    public sealed record Scroll(ScrollDirection Direction, int Amount, CGPoint At, Modifiers Modifiers) : InputOperation;
    public sealed record TypeText(string Value) : InputOperation;
    /// <summary>All at once, over what is selected (the clipboard is given back).</summary>
    public sealed record Paste(string Value) : InputOperation;
    public sealed record Key(KeyCombo Combo, int Repeat) : InputOperation;
    public sealed record HoldKey(KeyCombo Combo, double Duration) : InputOperation;
}
