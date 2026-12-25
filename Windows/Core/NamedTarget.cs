using System.Text.RegularExpressions;

namespace Kitte.Core;

/// <summary>Finds a control by the name it shows, at the moment it is needed. A step can
/// then be written before its control is on the screen (what an "Edit" button
/// opens, an item of a menu), instead of looking at the screen in between.</summary>
public static class NamedTarget
{
    public abstract record Found
    {
        public sealed record One(UIElement Value) : Found;
        /// <summary>Several fit: the caller must say which.</summary>
        public sealed record Several(ValueList<UIElement> Value) : Found;
        /// <summary>It is there but cannot be pressed now.</summary>
        public sealed record Disabled(UIElement Value) : Found;
        public sealed record None : Found { public static readonly None It = new(); }
    }

    private static readonly HashSet<string> Plain = new(StringComparer.Ordinal) { "text", "heading", "image", "group" };
    private static readonly Regex Marks = new(@"[\u200E\u200F\u202A-\u202E\u2066-\u2069]", RegexOptions.CultureInvariant);

    /// <summary>As a name is compared.</summary>
    internal static string Normal(string s) => TrimEnds(Marks.Replace(s, "").With("...", "…")).Lower();

    private static string TrimEnds(string s)
    {
        static bool Out(char c) => char.IsWhiteSpace(c) || c is '…' or ':';
        int a = 0, b = s.Length;
        while (a < b && Out(s[a])) a++;
        while (b > a && Out(s[b - 1])) b--;
        return s[a..b];
    }

    /// <summary>Only the whole name counts: "Save" never presses "Save and send".</summary>
    public static Found Find(string name, UISnapshot snapshot, CGRect display, CGPoint? near = null)
    {
        var wanted = Normal(name);
        if (wanted.Length == 0) return Found.None.It;
        var fit = snapshot.Elements.Where(e => e.Frame.Width > 0 && e.Frame.Height > 0 && display.Contains(e.Center) && e.Role != "dock item" && Normal(e.Label) == wanted).ToList();
        // A button and the text on it are one thing.
        var controls = fit.Where(e => !Plain.Contains(e.Role)).ToList();
        if (controls.Count > 0) fit = controls;
        var apart = new List<UIElement>();
        foreach (var e in fit)
            if (!apart.Any(o => o.Frame.InsetBy(-2, -2).Contains(e.Center) || e.Frame.InsetBy(-2, -2).Contains(o.Center))) apart.Add(e);
        fit = apart;
        if (near is { } n && fit.Count > 1)
        {
            var byDistance = fit.OrderBy(e => e.Center.DistanceTo(n)).ToList();
            // Clearly the nearer one, or it is not known which is meant.
            if (byDistance[1].Center.DistanceTo(n) - byDistance[0].Center.DistanceTo(n) > 8) fit = [byDistance[0]];
        }
        if (fit.Count == 0) return Found.None.It;
        if (fit.Count > 1) return new Found.Several(fit);
        return fit[0].Enabled ? new Found.One(fit[0]) : new Found.Disabled(fit[0]);
    }

    /// <summary>Whether these words show anywhere in the list (a name or a value).</summary>
    public static bool Shows(string text, UISnapshot snapshot, CGRect display, CGPoint? near = null)
    {
        var wanted = Normal(text);
        if (wanted.Length == 0) return false;
        return snapshot.Elements.Any(e =>
        {
            if (!display.Contains(e.Center) || e.Role == "dock item") return false;
            if (near is { } n && Math.Abs(e.Center.Y - n.Y) > 40) return false;
            return Normal(e.Label).Has(wanted) || e.Value is { } v && Normal(v).Has(wanted);
        }) || near is null && snapshot.Window is { } w && Normal(w).Has(wanted);
    }
}
