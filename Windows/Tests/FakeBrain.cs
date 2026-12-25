using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Kitte.Tests;

/// <summary>Made-up brains. On the Mac they are shell scripts; here this very program
/// plays them when it is started with <c>--fake-brain name</c>, so the same tests
/// run on Windows, where there is no such shell.</summary>
internal static class FakeBrain
{
    private const string Flag = "--fake-brain";
    private const string Result = """{"type":"result","subtype":"success","result":"ok"}""";

    /// <summary>What to start, and its first flags.</summary>
    public static (string Executable, string[] Arguments) Of(string name)
    {
        var program = Environment.ProcessPath ?? "";
        // (Started as "dotnet Kitte.Tests.dll" the program is dotnet.)
        return Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? (program, [typeof(FakeBrain).Assembly.Location, Flag, name]) : (program, [Flag, name]);
    }

    /// <summary>A brain that says nothing fails the test after seconds, not minutes.</summary>
    public static ClaudeCodeProcess Quick(string name, string folder)
    {
        var (exe, arguments) = Of(name);
        return new ClaudeCodeProcess(exe, arguments, folder, key: () => "sk-test") { SilenceLimit = 15 };
    }

    public static string NewFolder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kite-test-brain-" + Guid.NewGuid())).FullName;

    public static void Drop(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a program that is just ending still holds it
    }

    /// <summary>What a brain wrote down there, line by line.</summary>
    public static string[] Lines(string folder, string file) => File.ReadAllText(Path.Combine(folder, file)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    // Before Main, and only in a program that was started as a brain. (Nothing
    // here may wait for another thread: the others wait for this to end.)
    [ModuleInitializer]
    internal static void Play()
    {
        var flags = Environment.GetCommandLineArgs()[1..];
        var at = Array.IndexOf(flags, Flag);
        if (at < 0) return;
        Environment.Exit(Be(flags[at + 1], flags));
    }

    private static int Be(string name, string[] flags)
    {
        using var heard = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var said = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        switch (name)
        {
            case "slow":
                Thread.Sleep(3000);
                while (heard.ReadLine() is not null) said.WriteLine(Result);
                return 0;
            case "dying":
                Thread.Sleep(1000);
                return 1;
            case "silent":
                Thread.Sleep(30_000);
                return 0;
            case "silent after one":
                heard.ReadLine();
                said.WriteLine(Result);
                Thread.Sleep(30_000);
                return 0;
            case "dies while answering":
                heard.ReadLine();
                said.WriteLine(Result);
                heard.ReadLine();
                said.WriteLine("""{"type":"stream_event","event":{}}""");
                return 1;
            case "exits at its second line":
            {
                // Start 1 answers turn 1, then exits at turn 2. Every start logs its flags.
                Note("starts", string.Join(' ', flags));
                var n = Count("starts");
                heard.ReadLine();
                said.WriteLine(Result);
                heard.ReadLine();
                if (n == 1) return 1;
                said.WriteLine(Result);
                return 0;
            }
            case "cannot be resumed":
            {
                Note("starts", "x");
                var n = Count("starts");
                if (flags.Contains("--resume")) return 1;
                Note("heard", heard.ReadLine() ?? "");
                said.WriteLine(Result);
                if (n == 1) { heard.ReadLine(); return 1; }
                return 0;
            }
            case "second start fails":
                Note("starts", string.Join(' ', flags));
                if (Count("starts") == 2) return 1;
                while (heard.ReadLine() is { } line)
                {
                    Note("heard", line);
                    said.WriteLine("""{"type":"assistant","message":{"content":[{"type":"text","text":"ok"}]}}""");
                    said.WriteLine("""{"type":"result","subtype":"success"}""");
                }
                return 0;
            case "out of reach":
                heard.ReadLine();
                foreach (var (n, status) in new[] { ("1", "null"), ("2", "null"), ("3", "529") })
                    said.WriteLine("""{"type":"system","subtype":"api_retry","attempt":""" + n + ""","max_retries":10,"error_status":""" + status + "}");
                said.WriteLine("""{"type":"stream_event","event":{"type":"message_start"}}""");
                said.WriteLine(Result);
                return 0;
            case "never ends":
            {
                // With one that it started itself, which holds the same pipe.
                var (exe, own) = Of("sleeps");
                Process.Start(new ProcessStartInfo(exe, own) { UseShellExecute = false });
                Thread.Sleep(8000);
                return 0;
            }
            case "sleeps":
                Thread.Sleep(8000);
                return 0;
            case "tells":
            {
                // How it was started, what is in the file it was given, and what it was asked.
                var file = Array.IndexOf(flags, "--system-prompt-file") is var i and >= 0 ? flags[i + 1] : null;
                var mode = file is null || OperatingSystem.IsWindows() ? "" : Convert.ToString((int)File.GetUnixFileMode(file), 8);
                var told = file is null ? "" : File.ReadAllText(file);
                said.WriteLine("flags: " + string.Join(' ', flags));
                said.WriteLine("mode: " + mode);
                said.WriteLine("told: " + told);
                said.WriteLine("asked: " + heard.ReadLine());
                return 0;
            }
            default: return 2;
        }
    }

    // (It works in the folder of the test.)
    private static void Note(string file, string line) => File.AppendAllText(file, line + "\n");
    private static int Count(string file) => File.ReadAllLines(file).Length;
}
