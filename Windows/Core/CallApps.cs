using System.Text.RegularExpressions;

namespace Kitte.Core;

/// <summary>Which apps that use the microphone mean a talk with another person. Others
/// (dictation, a recorder, a work app that keeps the microphone open) do not:
/// what the user says meanwhile may well be for Kitte.</summary>
public static partial class CallApps
{
    internal static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "zoom", "teams", "facetime", "slack", "discord", "whatsapp", "telegram", "signal", "skype", "webex", "phone", "messenger", "viber", "gather", "around",
        // Meetings in a browser.
        "chrome", "safari", "firefox", "edge", "arc", "brave", "opera", "vivaldi", "dia", "chromium", "orion",
        // The same ones as Windows names them, by a program's file or a Store
        // package ("msedge.exe", "MSTeams_8wekyb3d8bbwe").
        "msedge", "msteams", "whatsappdesktop", "telegramdesktop", "webexhost", "ciscocollabhost", "atmgr", "lync", "phoneexperiencehost", "yourphone",
    };

    [GeneratedRegex(@"[^\p{L}\p{M}]+", RegexOptions.CultureInvariant)]
    private static partial Regex NotLetters();

    public static bool IsCall(string app) => NotLetters().Split(app.Lower()).Any(Names.Contains);
}
