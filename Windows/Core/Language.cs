using System.Globalization;
using System.Runtime.CompilerServices;

namespace Kitte.Core;

/// <summary>The language Kitte speaks: its windows, its messages and its answers.</summary>
public enum AppLanguage { Hebrew, English }

public static class Languages
{
    private static volatile int chosen = (int)AppLanguage.Hebrew;
    /// <summary>The language now in use, for every text written with <c>Say</c>.</summary>
    public static AppLanguage Current { get => (AppLanguage)chosen; set => chosen = (int)value; }

    public static string Code(this AppLanguage l) => l == AppLanguage.Hebrew ? "he" : "en";
    public static AppLanguage? From(string? code) => code switch { "he" => AppLanguage.Hebrew, "en" => AppLanguage.English, _ => null };
    public static string Title(this AppLanguage l) => l == AppLanguage.Hebrew ? "עברית" : "English";

    /// <summary>What this PC is set to: Hebrew, or English for everything else.</summary>
    public static AppLanguage OfThisPC => Preferred.StartsWith("he", StringComparison.Ordinal) || Preferred.StartsWith("iw", StringComparison.Ordinal) ? AppLanguage.Hebrew : AppLanguage.English;
    /// <summary>The one that was chosen in the installer.</summary>
    public static AppLanguage? Installed { get; set; }
    /// <summary>What the first run begins with. (Every page of it can change it.)</summary>
    public static AppLanguage First => Installed ?? OfThisPC;
    public static AppLanguage Other(this AppLanguage l) => l == AppLanguage.Hebrew ? AppLanguage.English : AppLanguage.Hebrew;
    private static string Preferred => CultureInfo.InstalledUICulture.Name.ToLowerInvariant() is { Length: > 0 } n && CultureInfo.CurrentUICulture.Name.Length == 0 ? n : CultureInfo.CurrentUICulture.Name.ToLowerInvariant();

    /// <summary>Put before a Hebrew line, so that one starting with an English
    /// word still reads from the right.</summary>
    public static string Mark => Current == AppLanguage.Hebrew ? "\u200F" : "";
    /// <summary>The speech language that goes with it.</summary>
    public static string VoiceLocale(this AppLanguage l) => l == AppLanguage.Hebrew ? "he-IL" : "en-US";
}

public static class Speak
{
    /// <summary>A text in both languages, side by side; the one in use is shown.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string Say(string hebrew, string english) => Languages.Current == AppLanguage.Hebrew ? hebrew : english;
}
