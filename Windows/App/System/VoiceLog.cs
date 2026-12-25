using System.Globalization;
using System.IO;
using System.Text;

namespace Kitte.App;

/// <summary>A small timestamped log of what was heard and done with it
/// (%APPDATA%\Kite\voice.log), for checking timing: when a request started
/// relative to when the user stopped talking. No words, only how many. From any
/// thread: here the recogniser and the microphone have threads of their own.</summary>
public static class VoiceLog
{
    public static readonly string Url = Place();

    private static string Place()
    {
#if KITTE_TEST_HOOKS
        // A test run can write to its own file (synthetic speech only).
        if (Environment.GetEnvironmentVariable("KITTE_VOICE_LOG") is { Length: > 0 } path) return path;
#endif
        var dir = JSONFileStore.ApplicationSupport().Directory;
        try { Directory.CreateDirectory(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.Combine(dir, "voice.log");
    }

    /// <summary>Full text in the log only when turned on by hand
    /// (<c>"VoiceDebug": true</c> in %APPDATA%\Kite\preferences.json).</summary>
    public static bool Debug => Preferences.Bool("VoiceDebug");
    public static string Said(string text) => LogPrivacy.Spoken(text, debug: Debug);
    public static string Described(object value) => LogPrivacy.Described(value, debug: Debug);

    private static readonly Lock gate = new();
    private static int lines;

    /// <summary>Past 5 MB the log moves aside and a new one starts; one older file
    /// is kept (all of them with <c>"KeepVoiceLog": true</c>, in the same place).</summary>
    private static void Rotate()
    {
        try
        {
            if (new FileInfo(Url) is not { Exists: true, Length: > 5_000_000 }) return;
            var keepAll = Preferences.Bool("KeepVoiceLog");
            var name = keepAll ? $"voice-{DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}.log" : "voice-previous.log";
            File.Move(Url, Path.Combine(Path.GetDirectoryName(Url)!, name), overwrite: !keepAll);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>(Only this user reads it: Windows keeps the folder it is in to its owner.)</summary>
    public static void Write(string line)
    {
        var text = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line + "\n";
        lock (gate)
        {
            if (lines++ % 500 == 0) Rotate();
            try { File.AppendAllText(Url, text, new UTF8Encoding(false)); }
            // (Open in another program, a full disk: a line is lost, nothing else.)
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
