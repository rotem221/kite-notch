using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>Whether Kitte ended by itself the last time, and opening again when it did not.
///
/// A fault inside a part that is not .NET (the recogniser, the graphics driver) ends the
/// program with no word to it. Windows opens it again, and at the next start
/// the log gets what Windows wrote down about it: which part and which code.</summary>
internal static partial class LastRun
{
    /// <summary>Given to the one that opens after a mishap.</summary>
    public const string Argument = "--after-mishap";
    private const string Running = "RunningSince", Opened = "OpenedAfterMishap", Software = "DrawnWithoutCardUntil";

    private static double Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
    private static bool ended;

    private static IEnumerable<double> Openings => (Preferences.String(Opened) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Number() ?? 0);

    /// <summary>At the start, before any window.</summary>
    /// <returns>True when this one opened by itself after a mishap.</returns>
    public static bool Begin(string[] args)
    {
        var again = args.Contains(Argument);
        // (The lines have only the hour: the day and the version stand here.)
        VoiceLog.Write($"Kitte {typeof(LastRun).Assembly.GetName().Version?.ToString(3)} opened, {DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        if (again) Preferences.Set(Opened, Openings.Where(t => Now - t < 600).Append(Now).Select(t => t.ToString("F0", CultureInfo.InvariantCulture)).Joined(" "));
        if (Preferences.Double(Running) is > 0 and var since)
        {
            VoiceLog.Write("the last run did not end by itself" + (again ? ": opened again" : ""));
            if (LastWords.Take() is { } words) VoiceLog.Write("its last words:\n" + words);
            _ = Task.Run(() => Tell(since));
        }
        Preferences.Set(Running, Now);
        LastWords.Keep();
        // (Windows does it only for a program that ran for a minute, so it cannot go round and round fast.)
        if (Mishaps.MayOpenAgain(Openings, Now)) _ = RegisterApplicationRestart(Argument, NotAfterHang | NotAfterPatch | NotAfterReboot);
        // The graphics card failed lately: for a week Windows draws without it.
        if (Preferences.Double(Software) > Now)
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            VoiceLog.Write("drawing without the graphics card");
        }
        return again;
    }

    /// <summary>Kitte quits as it should.</summary>
    public static void End()
    {
        ended = true;
        VoiceLog.Write("Kitte quits");
        Preferences.Remove(Running);
    }

    /// <summary>The graphics card stopped drawing for Kitte.</summary>
    public static void LeaveTheCard() => Preferences.Set(Software, Now + 7 * 24 * 3600);

    /// <summary>Opens another Kitte, which waits for this one to be gone. False when it did so too
    /// often lately, or Kitte is quitting anyway.</summary>
    public static bool OpenAgain()
    {
        if (ended || !Mishaps.MayOpenAgain(Openings, Now) || Environment.ProcessPath is not { } program) return false;
        try
        {
            // Not twice: Windows' own way is for what Kitte cannot see.
            _ = UnregisterApplicationRestart();
            Process.Start(new ProcessStartInfo(program, Argument) { UseShellExecute = false })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return false; }
    }

    /// <summary>What Windows wrote down since then about Kitte: the part that failed and its code.
    /// No text of the error itself, which may quote something.</summary>
    private static void Tell(double since)
    {
        try
        {
            var from = DateTimeOffset.FromUnixTimeSeconds((long)since).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture);
            var ask = new EventLogQuery("Application", PathType.LogName,
                $"*[System[Provider[@Name='Application Error' or @Name='Application Hang' or @Name='.NET Runtime'] and TimeCreated[@SystemTime>='{from}']]]") { ReverseDirection = true };
            var program = Path.GetFileName(Environment.ProcessPath) ?? "Kitte.exe";
            var told = 0;
            using var reader = new EventLogReader(ask);
            for (var read = 0; read < 200 && told < 3; read++)
            {
                using var entry = reader.ReadEvent();
                if (entry is null) break;
                var parts = entry.Properties.Select(p => p.Value?.ToString() ?? "").ToList();
                if (Said(entry.ProviderName, entry.Id, parts, program) is not { } line) continue;
                VoiceLog.Write("Windows noted: " + line);
                told++;
            }
            if (told == 0) VoiceLog.Write("Windows noted nothing about it (closed from outside, or the PC lost its power)");
        }
        catch (Exception e) { VoiceLog.Write($"Windows' own log could not be read: {e.GetType().Name}"); }
    }

    /// <summary>One line about an entry of Windows' log, when it is about this program.</summary>
    internal static string? Said(string provider, int id, IReadOnlyList<string> parts, string program)
    {
        if (!parts.Any(p => p.Contains(program, StringComparison.OrdinalIgnoreCase))) return null;
        string At(int i) => i < parts.Count ? parts[i] : "?";
        if (provider == "Application Error") return $"stopped in {Path.GetFileName(At(3))} {At(4)}, code {At(6)}, at {At(7)}";
        if (provider == "Application Hang") return "it did not answer, and was closed";
        // (.NET's entry is one text; the type of the error and the first places are taken from it, not its message.)
        var lines = parts.SelectMany(p => p.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToList();
        const string kind = "Exception Info: ";
        var type = lines.FirstOrDefault(l => l.StartsWith(kind, StringComparison.Ordinal))?[kind.Length..].Split(':', ' ')[0] ?? $"entry {id}";
        return $"{type}\n{lines.Where(l => l.StartsWith("at ", StringComparison.Ordinal)).Take(8).Joined("\n")}";
    }

    private const uint NotAfterHang = 2, NotAfterPatch = 4, NotAfterReboot = 8;
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int RegisterApplicationRestart(string arguments, uint flags);
    [LibraryImport("kernel32.dll")] private static partial int UnregisterApplicationRestart();
}

/// <summary>A main thread that is held up leaves no error anywhere: the person sees a Kitte that
/// does not move, and closes it. So the log says that it happened, and for how long.</summary>
internal static class Stillness
{
    private const int Every = 5000;
    private static long asked, answered, looked;
    private static bool told;
    private static Timer? timer;

    public static void Watch() => timer = new Timer(_ => { try { Look(); } catch (Exception e) { MainActor.Report(e); } }, null, Every, Every);

    private static void Look()
    {
        var now = Environment.TickCount64;
        // (The clock goes on while the PC sleeps, and then this look is late itself: it says nothing about Kitte.)
        var slept = looked != 0 && now - looked > 2 * Every;
        looked = now;
        if (slept) { Volatile.Write(ref asked, now); told = false; return; }
        // The question before this one has its answer: the next one.
        if (Volatile.Read(ref answered) >= asked)
        {
            told = false;
            Volatile.Write(ref asked, now);
            MainActor.Post(() =>
            {
                var late = Environment.TickCount64 - Volatile.Read(ref asked);
                Volatile.Write(ref answered, Environment.TickCount64);
                if (late > Every) VoiceLog.Write($"Kitte did not move for {late / 1000} s");
            });
        }
        // (Told already while it lasts: it may never end.)
        else if (!told && now - asked >= Every) { told = true; VoiceLog.Write("Kitte does not move"); }
    }
}

/// <summary>Work that is done with every picture on the screen: when it fails it stops,
/// instead of failing again with the next one.</summary>
internal static class Frames
{
    public static void Run(Action work, Action stop)
    {
        try { work(); }
        catch (Exception e) when (!Mishaps.IsDrawingGone(e))
        {
            Safety.Log("an animation stopped", e);
            stop();
        }
    }
}
