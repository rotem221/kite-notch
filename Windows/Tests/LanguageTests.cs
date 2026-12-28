using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Kitte.Tests;

/// <summary>Kitte in Hebrew and in English.</summary>
public sealed class LanguageTests
{
    private static string Windows([CallerFilePath] string me = "") => Path.GetDirectoryName(Path.GetDirectoryName(me))!;

    /// <summary>Files whose Hebrew is what people say to Kitte, or names it listens for.</summary>
    private static readonly HashSet<string> Heard = new(StringComparer.Ordinal)
        { "Addressee", "Memory", "RequestTier", "RoomTalk", "SpeechIntent", "GuideTalk", "FollowTalk", "Teaching", "Utterance", "FirstStep", "Voice", "Language", "Prompts", "KitteTools", "VoiceCommands" };
    /// <summary>Lines of words Kitte recognises, in files that also show texts.</summary>
    private static readonly string[] Recognised =
    [
        "Done = [", "Refused = [", "(כיבוי|", "Starts = [", "Says(", "Starts(", "\"he-IL\"", "\"מחק\", \"מחיקה\", \"רוקן\"",
        "['k'] = ", "['s'] = ", "['p'] = ", "['a'] = ", "[GeneratedRegex(", "NotNotes = [", "\"אני מסתכל\"", "\\u200F",
        "\"Run\" or \"הפעלה\"", "\"settings\" or \"הגדרות\"", ".Append(\"קייט\")", "Has(\"הסרת\")",
    ];

    private static readonly Regex Comment = new(@"(^|\s)//.*$", RegexOptions.CultureInvariant);
    private static readonly Regex Both = new(@"Say\(\$?@?""(?:[^""\\]|\\.)*"", \$?@?""((?:[^""\\]|\\.)*)""", RegexOptions.CultureInvariant);

    private static IEnumerable<(string File, int Line, string Text)> Lines()
    {
        foreach (var part in new[] { "Core", "App" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Windows(), part), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var inside = Path.GetRelativePath(Windows(), file).Replace('\\', '/');
                // Made-up words of a check are not in the app.
                if (inside.Has("/obj/") || inside.Has("/bin/") || inside.Has("QuietChecks")) continue;
                var n = 0;
                foreach (var raw in File.ReadLines(file)) yield return (Path.GetFileName(file), ++n, Comment.Replace(raw, ""));
            }
    }

    /// <summary>No text on the screen is in Hebrew alone, and no English text has Hebrew in it.</summary>
    [Test] public void EveryTextIsInBothLanguages()
    {
        List<string> missing = [], mixed = [];
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (file, n, line) in Lines())
        {
            files.Add(file);
            if (!line.HasHebrew()) continue;
            var name = file[..file.At(".")]; // "AppModel.Voice.cs" is a part of AppModel
            if (!name.Ends("Demo") && Both.Matches(line).Select(m => m.Groups[1].Value).FirstOrDefault(e => e.HasHebrew()) is { } bad) mixed.Add($"{file}:{n} {bad}");
            if (!Heard.Contains(name) && !line.Has("Say(") && !Recognised.Any(line.Has) && !(name == "AppLauncher" && line.TrimStart().Starts("[\""))) missing.Add($"{file}:{n}");
        }
        Expect(files.Count > 40);
        Same(missing, []);
        Same(mixed, []);
    }

    /// <summary>Only here: what was ported must not speak of a Mac, its keys or its notch.</summary>
    [Test] public void NoTextOnTheScreenSpeaksOfAMac()
    {
        var mac = new Regex(@"\bMac\b|macOS|(^|[^א-ת])ב?מק([^א-ת]|$)|מגרעת|\b[Nn]otch\b|[⌘⌥⌃]|Finder|\bDock\b", RegexOptions.CultureInvariant);
        Same(Lines().Where(l => l.Text.Has("Say(") && mac.IsMatch(l.Text[l.Text.At("Say(")..])).Select(l => $"{l.File}:{l.Line}").ToList(), []);
    }

    [Test] public void SettingsKeepTheLanguage()
    {
        // Saved before there was a choice: Hebrew, as it was.
        Same(JSONFileStore.Decode<AppSettings>("{}").Language, AppLanguage.Hebrew);
        var s = AppSettings.FirstRun;
        Expect(s.Language == Languages.OfThisPC && s.VoiceLocale == s.Language.VoiceLocale());
        s.Language = AppLanguage.English;
        Same(JSONFileStore.Decode<AppSettings>(JSONFileStore.Encode(s)).Language, AppLanguage.English);
        Expect(AppLanguage.Hebrew.VoiceLocale() == "he-IL" && AppLanguage.English.VoiceLocale().Starts("en-"));
    }

    [Test] public void WhatIsNewInTheRightLanguage()
    {
        const string notes = "- מצייר בזמן אמת\n- גם באנגלית\n\n## English\n\n- Draws in real time\n- In English too";
        Same(AppRelease.Headline(notes, AppLanguage.Hebrew), "מצייר בזמן אמת");
        Same(AppRelease.Headline(notes, AppLanguage.English), "Draws in real time");
        Same(AppRelease.Headline(notes.With("\n", "\r\n"), AppLanguage.English), "Draws in real time");
        Same(AppRelease.Headline("- רק בעברית", AppLanguage.English), "רק בעברית");
        Same(AppRelease.Headline("", AppLanguage.English), "");
    }

    /// <summary>English requests are understood like Hebrew ones.</summary>
    [Test] public void CalledByName()
    {
        foreach (var text in new[] { "Kitte, open Safari", "Kitte, write an email to Dana", "Kate, turn up the volume" })
        {
            if (Addressee.Decide(text, new AddressContext()) is not AddressVerdict.Addressed heard) { Fail("not heard: " + text); continue; }
            Expect(!heard.Value.Lower().Starts("k"), text);
        }
    }

    [Test] public void EnglishControl()
    {
        Expect(VoiceCommands.IsStop("stop"));
        Expect(VoiceCommands.Confirmation("yes") == true && VoiceCommands.Confirmation("no") == false);
        Expect(VoiceCommands.IsLookAgain("you can look"));
        Expect(VoiceCommands.IsWait("wait"));
        Expect(VoiceCommands.IsStopListening("stop listening"));
        Expect(Addressee.Score("create a new folder on the desktop") >= 2);
        Expect(Addressee.Score("I love this song so much") < 2);
        Expect(RequestTier.Classify("draw me a cat") != RequestTier.Quick);
    }
}
