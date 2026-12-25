using System.Globalization;

namespace Kitte.Core;

/// <summary>Where a drawing the user wants to keep is saved: a picture file, never
/// over another file, in the user's own folders.</summary>
public static class DrawingFile
{
    public sealed class SaveError(string message) : Exception(message)
    {
        public override bool Equals(object? obj) => obj is SaveError e && e.Message == Message;
        public override int GetHashCode() => Message.GetHashCode(StringComparison.Ordinal);
    }

    /// <summary>One of the user's usual folders. On a PC each of them may have been moved
    /// (OneDrive takes the desktop and the documents with it, others put them on
    /// another disk): for the user themselves Windows is asked. It has no answer
    /// in .NET for Downloads, which nearly always stays where it was.</summary>
    private static string? Usual(string word, string home)
    {
        (string Name, Environment.SpecialFolder? Known)? found = word.Lower() switch
        {
            "pictures" => ("Pictures", Environment.SpecialFolder.MyPictures),
            "desktop" => ("Desktop", Environment.SpecialFolder.DesktopDirectory),
            "documents" => ("Documents", Environment.SpecialFolder.MyDocuments),
            "downloads" => ("Downloads", null),
            _ => null,
        };
        if (found is not { } f) return null;
        if (OperatingSystem.IsWindows() && f.Known is { } known && Same(home, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
            && Environment.GetFolderPath(known, Environment.SpecialFolderOption.DoNotVerify) is { Length: > 0 } moved) return moved;
        return Path.Combine(home, f.Name);
    }

    private static readonly string[] UsualNames = ["Pictures", "Desktop", "Documents", "Downloads"];
    private static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
    private static readonly char[] Slashes = ['/', '\\'];

    /// <summary>The folder for <paramref name="name"/>: nothing (Pictures › Kitte), a usual folder
    /// ("desktop"), or a path. Only visible folders in the user's home (and the
    /// usual ones, where they were moved to). Throws <see cref="SaveError"/>.</summary>
    public static string Folder(string? name, string home)
    {
        var asked = (name ?? "").Trim();
        if (asked.Lower() is "" or "pictures" or "kite" or "kitte") return Path.Combine(Usual("pictures", home)!, "Kitte");
        if (Usual(asked, home) is { } usual) return usual;

        string path;
        // "Desktop/Drawings" begins at the user's desktop, wherever it is.
        var inHome = asked.Starts("~/") || asked.Starts("~\\") ? asked[2..] : asked[0] is '/' or '\\' || Path.IsPathRooted(asked) ? null : asked;
        if (inHome is not null)
        {
            var cut = inHome.IndexOfAny(Slashes);
            var first = cut < 0 ? inHome : inHome[..cut];
            path = Usual(first, home) is { } begin ? begin + (cut < 0 ? "" : "/" + inHome[(cut + 1)..]) : home + "/" + inHome;
        }
        else path = asked;
        try { path = Real(path); }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { throw Elsewhere(); }

        // Inside the home folder, or inside a usual folder that was moved out of it.
        var inside = Inside(path, Real(home)) ?? UsualNames.Select(n => Inside(path, Real(Usual(n, home)!))).FirstOrDefault(p => p is not null) ?? throw Elsewhere();
        // (A colon names a hidden stream of a file.)
        if (inside.Length > 0 && (string.Equals(inside[0], "AppData", StringComparison.OrdinalIgnoreCase) || string.Equals(inside[0], "Library", StringComparison.OrdinalIgnoreCase))
            || inside.Any(p => p.Starts(".") || p.Has(":")))
            throw new SaveError("Not a folder for drawings. Use desktop, downloads, documents or pictures.");
        return path;
    }

    private static SaveError Elsewhere() => new("Drawings are saved only in the user's own folders: desktop, downloads, documents, pictures, or a path in the home folder.");

    /// <summary>The whole path, without "..", and with every link (or junction) followed.</summary>
    private static string Real(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.GetPathRoot(full) ?? "";
        var at = root;
        foreach (var part in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            at = Path.Combine(at, part);
            var folder = new DirectoryInfo(at);
            if (folder.Exists && folder.LinkTarget is not null && folder.ResolveLinkTarget(returnFinalTarget: true) is { } target) at = target.FullName;
        }
        return at;
    }

    /// <summary>The parts of <paramref name="path"/> under <paramref name="folder"/>; null when it is not in it.
    /// Large and small letters are one in the names of Windows.</summary>
    private static string[]? Inside(string path, string folder)
    {
        static string[] Split(string p) => p.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        string[] parts = Split(path), start = Split(folder);
        return parts.Length >= start.Length && parts.AsSpan(0, start.Length).SequenceEqual(start, StringComparer.OrdinalIgnoreCase) ? parts[start.Length..] : null;
    }

    /// <summary>A file name out of a few words, or out of the time when there are none.</summary>
    public static string Name(string? words, DateTime? at = null, TimeZoneInfo? timeZone = null)
    {
        var s = (words ?? "").With("**", "");
        if (s.Lower().Ends(".png")) s = s[..^4];
        s = new string([.. s.Select(c => "/\\:*?\"<>|\n\r\v\f\u0085\u2028\u2029".Contains(c, StringComparison.Ordinal) ? ' ' : c)
            .Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format))]);
        s = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Joined(" ").TrimStart('.');
        s = s.First(60).Trim();
        var kind = Say("ציור", "Drawing");
        // Names Windows keeps for devices, with anything after a dot too.
        if (s.Length > 0) return IsDevice(s) ? kind + " " + s : s;
        var time = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at ?? DateTime.UtcNow, DateTimeKind.Utc), timeZone ?? TimeZoneInfo.Local);
        return kind + " " + time.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
    }

    private static bool IsDevice(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        var first = (dot < 0 ? name : name[..dot]).Trim().Upper();
        return first is "CON" or "PRN" or "AUX" or "NUL" || first.Length == 4 && (first.Starts("COM") || first.Starts("LPT")) && (first[3] is >= '1' and <= '9' or '¹' or '²' or '³');
    }

    /// <summary>The first free place: "חתול.png", then "חתול 2.png".</summary>
    public static string Free(string name, string folder, Func<string, bool> taken)
    {
        var path = Path.Combine(folder, name + ".png");
        for (var n = 2; taken(path); n++) path = Path.Combine(folder, $"{name} {n.Plain()}.png");
        return path;
    }

    /// <summary>The path as the user knows it: "Pictures\Kitte\חתול.png". (Windows has no
    /// "~"; a path without a disk begins in the home folder, here and in <see cref="Folder"/>.)</summary>
    public static string Shown(string path, string home)
    {
        foreach (var name in UsualNames)
            if (Inside(path, Usual(name, home)!) is { } parts) return Path.Combine([name, .. parts]);
        return Inside(path, home) is { Length: > 0 } inside ? Path.Combine(inside) : path;
    }

    /// <summary>How many pixels a point of the drawing gets, for a picture that can be printed.</summary>
    public static double Scale(CGSize @for, double longSide = 2400)
    {
        var longest = Math.Max(@for.Width, @for.Height);
        return longest > 0 ? longSide / longest : 1;
    }
}
