using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Kitte.Core;

/// <summary>Whoever starts a program tells it here. The shell puts each one in a job
/// object, so that none of them outlives Kitte, however it ends.</summary>
public static class ChildProcesses
{
    /// <summary>Called right after every start, on any thread.</summary>
    public static Action<Process>? Started { get; set; }

    /// <summary>Starts it and tells the shell.</summary>
    public static Process Start(ProcessStartInfo info)
    {
        var process = Process.Start(info) ?? throw new InvalidOperationException("The program did not start");
        try { Started?.Invoke(process); }
        catch (Exception) { } // (one that is already gone needs no job)
        return process;
    }

    /// <summary>Ends it with everything it started, off the calling thread (looking for
    /// its children takes a while on Windows). Windows has no polite way to
    /// end a program without a window: it is ended at once.</summary>
    public static void End(Process process) => Task.Run(() =>
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception) { } // it ended by itself
    });
}

/// <summary>An installed program and how it is really started. On Windows npm installs a
/// <c>.cmd</c> file that starts the program. Such a file only runs through
/// <c>cmd.exe</c>, which reads its arguments as commands: Kitte reads the file
/// instead and starts what it names (a <c>.exe</c>, or <c>node.exe</c> with a script).</summary>
public sealed partial record BrainProgram(string File, ValueList<string> Before)
{
    // Paths of Windows are put together by hand, so the same code is tested on a Mac.
    private static string Under(string folder, string name) => folder.TrimEnd('\\', '/') + (folder.Has(@"\") ? '\\' : '/') + name;

    /// <summary>Where <paramref name="name"/> may be installed, the likeliest first.</summary>
    internal static List<string> Places(string name, bool windows, string home, Func<string, string?> variable)
    {
        var places = new List<string>();
        var path = (variable("PATH") ?? "").Split(windows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (windows)
        {
            void Add(string? folder, string rest) { if (!string.IsNullOrEmpty(folder)) places.Add(Under(folder, rest)); }
            string? roaming = variable("APPDATA"), local = variable("LOCALAPPDATA");
            if (name == "claude")
            {
                Add(home, @".local\bin\claude.exe");
                Add(roaming, @"npm\claude.cmd");
                Add(local, @"Programs\claude\claude.exe");
                Add(home, @".bun\bin\claude.exe");
                Add(home, @".bun\bin\claude.cmd");
            }
            else
            {
                Add(roaming, $@"npm\{name}.cmd");
                Add(local, $@"Programs\{name}\{name}.exe");
                foreach (var folder in new[] { $@".{name}\bin", @".cargo\bin" }) { Add(home, $@"{folder}\{name}.exe"); Add(home, $@"{folder}\{name}.cmd"); }
                Add(local, $@"Microsoft\WinGet\Links\{name}.exe");
            }
            foreach (var folder in path.Select(p => p.Trim('"')))
            {
                // The Claude desktop app answers to the same name in these two.
                if (name == "claude" && (folder.TrimEnd('\\').EndsWith(@"\Microsoft\WindowsApps", StringComparison.OrdinalIgnoreCase) || folder.Contains(@"\AnthropicClaude", StringComparison.OrdinalIgnoreCase))) continue;
                Add(folder, name + ".exe");
                Add(folder, name + ".cmd");
            }
            return places;
        }
        // Not Windows: only the tests run there. (The folders of the Mac's own Kitte.)
        places.Add($"{home}/.local/bin/{name}");
        if (name == "claude") places.Add($"{home}/.claude/local/claude");
        places.AddRange([$"/opt/homebrew/bin/{name}", $"/usr/local/bin/{name}", $"{home}/.npm-global/bin/{name}", $"{home}/.bun/bin/{name}"]);
        if (name == "codex") places.AddRange(new[] { "Codex", "ChatGPT" }.Select(app => $"/Applications/{app}.app/Contents/Resources/codex-cli/bin/codex"));
        if (name == "claude") places.AddRange(path.Select(folder => $"{folder}/claude"));
        return places;
    }

    internal static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    internal static string? Find(string name) =>
        Places(name, OperatingSystem.IsWindows(), Home, Environment.GetEnvironmentVariable).FirstOrDefault(p => CanRun(p) && Resolve(p) is not null);

    private static bool CanRun(string path)
    {
        if (!System.IO.File.Exists(path)) return false;
        return OperatingSystem.IsWindows() || (System.IO.File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    /// <summary>The program itself; null for a <c>.cmd</c> that does not say what it starts.</summary>
    public static BrainProgram? Resolve(string executable) => Resolve(executable, path =>
    {
        try { return System.IO.File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }, System.IO.File.Exists, Environment.GetEnvironmentVariable);

    // The line that starts the program ends with %* (all the arguments):
    //   … & "%_prog%"  "%dp0%\node_modules\@openai\codex\bin\codex.js" %*
    //   "%dp0%\node_modules\@anthropic-ai\claude-code\bin\claude.exe"   %*
    //   node  "%~dp0\..\claude-code\cli.js" %*
    [GeneratedRegex("""(?:^|[\s@])(?<prog>"[^"\r\n]*"|node(?:\.exe)?)?(?<flags>(?:[ \t]+--?[^\s"%&|<>^]+)*)[ \t]*"%(?:~dp0|dp0%)\\?(?<target>[^"%\r\n]+)"[ \t]*%\*""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex ShimLine();
    [GeneratedRegex("""_prog=(?:node|%(?:~dp0|dp0%)\\?node\.exe)"?\s*$""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex NodeIsMeant();
    [GeneratedRegex("""^"%(?:~dp0|dp0%)\\?node\.exe"\z|^"?node(?:\.exe)?"?\z""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsNode();

    /// <summary>The same, on what is given: the text of files, which files there are, and the
    /// variables of the environment.</summary>
    internal static BrainProgram? Resolve(string executable, Func<string, string?> read, Func<string, bool> exists, Func<string, string?> variable)
    {
        static bool Ends(string path, params string[] any) => any.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        if (!Ends(executable, ".cmd", ".bat")) return new BrainProgram(executable, []);
        if (read(executable) is not { } text || ShimLine().Matches(text).LastOrDefault() is not { } line) return null;
        var folder = executable[..Math.Max(0, executable.LastIndexOfAny(['\\', '/']))];
        var target = Under(folder, line.Groups["target"].Value);
        if (Ends(target, ".cmd", ".bat", ".ps1") || !exists(target)) return null;
        var flags = line.Groups["flags"].Value.Words();
        var prog = line.Groups["prog"].Value;
        if (prog.Length == 0) return Ends(target, ".exe") ? new BrainProgram(target, flags) : null;
        if (!IsNode().IsMatch(prog) && !(prog.Trim('"').Equals("%_prog%", StringComparison.OrdinalIgnoreCase) && NodeIsMeant().IsMatch(text))) return null;
        var nodes = new List<string> { Under(folder, "node.exe") };
        nodes.AddRange((variable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => p.Trim('"')).Where(p => p.Length > 0).Select(p => Under(p, "node.exe")));
        if (variable("ProgramFiles") is { Length: > 0 } programs) nodes.Add(Under(programs, @"nodejs\node.exe"));
        return nodes.FirstOrDefault(exists) is { } node ? new BrainProgram(node, [.. flags, target]) : null;
    }

    /// <summary>How to start an installed program: without a window and without a shell,
    /// each argument by itself, all three streams as UTF-8.</summary>
    public static ProcessStartInfo StartInfo(string executable, IEnumerable<string> arguments, IReadOnlyDictionary<string, string> environment, string folder)
    {
        var program = Resolve(executable) ?? throw new FileNotFoundException("Not a program Kitte can start", executable);
        var plain = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var info = new ProcessStartInfo(program.File)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = plain,
            StandardOutputEncoding = plain,
            StandardErrorEncoding = plain,
        };
        foreach (var a in program.Before) info.ArgumentList.Add(a);
        foreach (var a in arguments) info.ArgumentList.Add(a);
        info.Environment.Clear();
        foreach (var (name, value) in environment) info.Environment[name] = value;
        return info;
    }

    /// <summary>The variables Kitte itself was started with.</summary>
    public static Dictionary<string, string> OwnEnvironment()
    {
        var own = new Dictionary<string, string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) own[(string)e.Key] = (string?)e.Value ?? "";
        return own;
    }
}
