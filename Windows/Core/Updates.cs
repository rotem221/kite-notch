using System.Text.Json;

namespace Kitte.Core;

/// <summary>A version such as 1.2.0, compared number by number.</summary>
public sealed class AppVersion : IComparable<AppVersion>, IEquatable<AppVersion>
{
    public ValueList<int> Parts { get; }
    private AppVersion(ValueList<int> parts) => Parts = parts;

    /// <summary>Null when the text is no version.</summary>
    public static AppVersion? From(string text)
    {
        var numbers = (text.Starts("v") ? text[1..] : text).Parts(".").Select(p => p.Whole()).ToList();
        if (numbers.Count is < 1 or > 4 || numbers.Exists(n => n is null or < 0)) return null;
        return new(numbers.OfType<int>().ToValueList());
    }

    public override string ToString() => Parts.Select(p => p.Plain()).Joined(".");

    public int CompareTo(AppVersion? other)
    {
        if (other is null) return 1;
        for (var i = 0; i < Math.Max(Parts.Count, other.Parts.Count); i++)
        {
            int x = i < Parts.Count ? Parts[i] : 0, y = i < other.Parts.Count ? other.Parts[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        return 0;
    }
    public bool Equals(AppVersion? other) => other is not null && CompareTo(other) == 0;
    public override bool Equals(object? obj) => Equals(obj as AppVersion);
    // 1.0 and 1.0.0 are the same version.
    public override int GetHashCode() => Parts.Reverse().SkipWhile(p => p == 0).Aggregate(0, HashCode.Combine);

    public static bool operator <(AppVersion a, AppVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(AppVersion a, AppVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(AppVersion a, AppVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(AppVersion a, AppVersion b) => a.CompareTo(b) >= 0;
    public static bool operator ==(AppVersion? a, AppVersion? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(AppVersion? a, AppVersion? b) => !(a == b);
}

/// <summary>One published version on GitHub.</summary>
public sealed record AppRelease
{
    /// <summary>The name of the update file: the installer, the same one a new person downloads.</summary>
    public const string Installer = "Kitte-Setup.exe";

    public required AppVersion Version { get; init; }
    public required string Notes { get; init; }
    /// <summary>The API address of the update file, its size, and its SHA-256.</summary>
    public required Uri File { get; init; }
    public required long Size { get; init; }
    public required string Sha256 { get; init; }

    /// <summary>Reads GitHub's answer. Null when it is not a version Kitte can install:
    /// a draft, no update file, or a file without a checksum.</summary>
    public static AppRelease? From(byte[] json)
    {
        JSONValue a;
        try { a = JSONValue.Decode(json); } catch (JsonException) { return null; }
        if (a["draft"]?.BoolValue != false || a["prerelease"]?.BoolValue != false
            || a["tag_name"]?.StringValue is not { } tag || AppVersion.From(tag) is not { } version
            || a["assets"]?.ArrayValue?.FirstOrDefault(f => f["name"]?.StringValue == Installer) is not { } asset
            || !Uri.TryCreate(asset["url"]?.StringValue, UriKind.Absolute, out var file) || file.Scheme != "https" || file.Host != "api.github.com"
            || (asset["size"] as JSONValue.Number)?.Value is not { } size || !(size is >= 0 and < 1e15)
            || asset["digest"]?.StringValue is not { Length: 71 } digest || !digest.Starts("sha256:")) return null;
        return new() { Version = version, Notes = a["body"]?.StringValue ?? "", File = file, Size = (long)size, Sha256 = digest[7..].Lower() };
    }

    /// <summary>The first thing that is new, in the language of the app and without
    /// Markdown marks. The notes have a part in Hebrew and a part in English;
    /// with one language only, that one is shown.</summary>
    public static string Headline(string notes, AppLanguage? language = null)
    {
        var lines = notes.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !l.Starts("#"))
            .Select(l => l.Trim('*', ' ', '-', '\t'))
            .Where(l => l.Length > 0).ToList();
        var hebrew = (language ?? Languages.Current) == AppLanguage.Hebrew;
        return lines.Find(l => l.HasHebrew() == hebrew) ?? lines.FirstOrDefault() ?? "";
    }
}
