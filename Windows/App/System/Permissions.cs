using System.Diagnostics;
using Microsoft.Win32;

namespace Kitte.App;

public enum PermissionState { Granted, Denied, NotDetermined }

/// <summary>The two Kitte needs, in the order it asks. (The Mac's <c>Permissions.Kind</c>;
/// a list of its own here, because C# finds the members added to it only so.)</summary>
public enum PermissionKind { Microphone, Speech }

/// <summary>What Kitte may do. Windows asks for less than macOS: seeing the screen
/// and controlling the mouse and keyboard need no permission (only a window that
/// runs as administrator stays out of reach). The microphone and the camera have
/// one switch in Settings for all desktop apps together: Windows asks no question
/// that Kitte could bring up, so a refusal is only told, and Settings opened.</summary>
public static class Permissions
{
    public static PermissionState Microphone => Consent("microphone", "LetAppsAccessMicrophone");
    public static PermissionState Camera => Consent("webcam", "LetAppsAccessCamera");

    /// <summary>Speech is recognised by files on this PC: given when they are here.</summary>
    public static PermissionState Speech => SpeechModels.Current.IsReady ? PermissionState.Granted : PermissionState.NotDetermined;

    public static IReadOnlyList<PermissionKind> AllKinds { get; } = Enum.GetValues<PermissionKind>();
    /// <summary>Those that stand like this now.</summary>
    public static IReadOnlyList<PermissionKind> Missing(params PermissionState[] states) => AllKinds.Where(k => states.Contains(k.State())).ToList();

    public static string Title(this PermissionKind kind) => kind switch
    {
        PermissionKind.Microphone => Say("מיקרופון", "Microphone"),
        _ => Say("זיהוי דיבור", "Speech Recognition"),
    };
    public static string Why(this PermissionKind kind) => kind switch
    {
        PermissionKind.Microphone => Say("כדי לשמוע אותך", "To hear you"),
        _ => Say("כדי להפוך דיבור לטקסט", "To turn speech into text"),
    };
    /// <summary>What has to be done, where that is not obvious.</summary>
    public static string Explained(this PermissionKind kind) => kind switch
    {
        PermissionKind.Microphone => State(kind) == PermissionState.Denied
            ? Say("מדליקים את הגישה למיקרופון, גם לאפליקציות שולחן העבודה", "Turn on microphone access, also for desktop apps") : Why(kind),
        _ => Say($"מורידים פעם אחת {SpeechModels.Current.SizeText}. הקול לא יוצא מהמחשב", $"A single download of {SpeechModels.Current.SizeText}. Sound never leaves the PC"),
    };
    public static string Symbol(this PermissionKind kind) => kind switch { PermissionKind.Microphone => "mic", _ => "waveform" };

    public static PermissionState State(this PermissionKind kind)
    {
#if KITTE_TEST_HOOKS
        if (DrawAllGiven) return PermissionState.Granted;
#endif
        return kind == PermissionKind.Microphone ? Microphone : Speech;
    }

    /// <summary>The page of Settings where it is changed. The speech files have none.</summary>
    public static string? Anchor(this PermissionKind kind) => kind switch { PermissionKind.Microphone => MicrophonePage, _ => null };
    public const string MicrophonePage = "ms-settings:privacy-microphone";
    public const string CameraPage = "ms-settings:privacy-webcam";

    /// <summary>Called when the user presses the button for it.</summary>
    public static void Request(this PermissionKind kind)
    {
        if (kind == PermissionKind.Speech) SpeechModels.Current.Download();
        else if (Microphone != PermissionState.Granted) OpenSettings(MicrophonePage);
    }

#if KITTE_TEST_HOOKS
    /// <summary>Only for drawing the end of the first run in checks.</summary>
    public static bool DrawAllGiven;
#endif

    /// <summary>(On the Mac this brings up the questions. Here there is nothing to
    /// wait for, and nothing is downloaded without the user.)</summary>
    public static Task<bool> RequestMicrophoneAndSpeech() =>
        Task.FromResult(Microphone == PermissionState.Granted && Speech == PermissionState.Granted);

    public static void OpenSettings(string anchor)
    {
        try { Process.Start(new ProcessStartInfo(anchor) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { VoiceLog.Write("a page of Settings did not open"); }
    }

    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    /// <summary>The switches of Settings › Privacy &amp; security: for the whole PC, for
    /// the user, for the user's desktop apps, and an organisation's rule over
    /// them. What is not written down is allowed.</summary>
    private static PermissionState Consent(string what, string policy)
    {
        // 2: refused by the organisation.
        if (Value(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", policy) is 2) return PermissionState.Denied;
        var refused = Value(Registry.LocalMachine, Store + what, "Value") is "Deny"
            || Value(Registry.CurrentUser, Store + what, "Value") is "Deny"
            || Value(Registry.CurrentUser, Store + what + @"\NonPackaged", "Value") is "Deny";
        return refused ? PermissionState.Denied : PermissionState.Granted;
    }

    private static object? Value(RegistryKey root, string path, string name)
    {
        try { using var key = root.OpenSubKey(path); return key?.GetValue(name); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { return null; }
    }
}
