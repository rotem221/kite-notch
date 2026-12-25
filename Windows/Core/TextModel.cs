using System.Diagnostics;
using System.Text;

namespace Kitte.Core;

/// <summary>One question, one text answer, from the brain chosen in Settings. Side
/// answers and research use it. Main actor.</summary>
public static class TextModel
{
    /// <param name="config">Which brain, model and effort.</param>
    /// <param name="system">The instructions.</param>
    /// <param name="prompt">The question.</param>
    /// <param name="webTools">Let it search and read the web itself.</param>
    /// <param name="images">Pictures that go with the question.</param>
    /// <param name="keepReady">Start a process for the next such question right away.</param>
    /// <param name="timeout">The longest the answer may take, in seconds.</param>
    /// <param name="cancel">Nobody waits for the answer any more: null comes back.</param>
    public static async Task<string?> Complete(ProviderConfig config, string system, string prompt, IReadOnlyList<ImagePayload>? images = null, bool webTools = false, bool keepReady = true, double timeout = 60, CancellationToken cancel = default)
    {
        // Too long: the process is stopped, and the exchange ends with nothing.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(timeout));
        var line = ClaudeCodeSession.Line(prompt, images ?? []);
        if (config.Kind == ProviderKind.Codex)
        {
            var server = webTools ? CodexServer.ForWeb() : CodexServer.Shared;
            var runner = new CodexRunner(config, system, webTools, server);
            IReadOnlyList<JSONValue>? events = null;
            try { events = await runner.Exchange(line, limit.Token); }
            catch (Exception) { } // whoever asked goes on without the answer
            runner.Close();
            if (webTools) server.Stop();
            else if (keepReady) Prewarm(config, system);
            if (events is null) return null;
            try { return Clean(ClaudeCodeSession.ParseEvents(events).Text.LastOrDefault() ?? ""); }
            catch (ProviderError) { return null; }
        }
        if (ClaudeCodeProcess.FindExecutable() is not { } exe) return null;
        if (!webTools)
        {
            // A process started ahead of time with these flags: the question goes
            // in on stdin, without the seconds Claude Code takes to start.
            var dir = QuickDirectory();
            var args = ClaudeCodeProcess.Arguments(config, system);
            var proc = new ClaudeCodeProcess(exe, args, dir);
            string? reply = null;
            try
            {
                var result = (await proc.Exchange(line, limit.Token))[^1];
                if (result["is_error"]?.BoolValue != true) reply = result["result"]?.StringValue;
            }
            catch (Exception) { } // whoever asked goes on without the answer
            proc.Stop();
            if (keepReady) ClaudeCodeProcess.Prewarm(exe, args, dir);
            return Clean(reply ?? "");
        }
        Dictionary<string, string> environment;
        try { environment = ClaudeCodeProcess.Environment(); }
        catch (ProviderError) { return null; }
        // Not in the bare mode, which has no web tools. Given a key, Claude
        // Code uses it and nothing else; without one it would look for the
        // person's own sign-in, so Environment() never leaves it out.
        List<string> flags =
        [
            "-p", "--output-format", "text", "--strict-mcp-config", "--setting-sources", "",
            "--disable-slash-commands", "--no-session-persistence", "--system-prompt", system, "--model", config.Model,
            "--tools", "WebSearch,WebFetch", "--allowedTools", "WebSearch,WebFetch",
        ];
        if (config.Effort.Length > 0) flags.AddRange(["--effort", config.Effort]);
        return await OneShotProcess.Run(exe, flags, QuickDirectory(), environment, timeout, prompt, cancel);
    }

    /// <summary>null for an empty answer.</summary>
    internal static string? Clean(string text) => text.Trim() is { Length: > 0 } t ? t : null;

    /// <summary>Where quick one-question sessions run (kept apart from the task brain's).</summary>
    internal static string QuickDirectory()
    {
        var dir = Path.Combine(JSONFileStore.ApplicationSupport().Directory, "side");
        try { Directory.CreateDirectory(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return dir;
    }

    /// <summary>Starts a quick process for this model and system prompt now, so the
    /// next question to it is answered without the start-up wait.</summary>
    public static void Prewarm(ProviderConfig config, string system)
    {
        if (config.Kind == ProviderKind.Codex) CodexServer.Shared.Prewarm(new CodexServer.Role(system, config.Model));
        if (config.Kind != ProviderKind.ClaudeCode || ClaudeCodeProcess.FindExecutable() is not { } exe) return;
        ClaudeCodeProcess.Prewarm(exe, ClaudeCodeProcess.Arguments(config, system), QuickDirectory());
    }
}

/// <summary>Runs a command once and returns what it printed (null on failure or timeout).</summary>
public static class OneShotProcess
{
    public static Task<string?> Run(string executable, IReadOnlyList<string> arguments, string directory, IReadOnlyDictionary<string, string> environment, double timeout, string? input = null, CancellationToken cancel = default, bool evenFailed = false) => Task.Run(async () =>
    {
        var (flags, told) = PrivatePrompt.Hidden(arguments, directory);
        try
        {
            Process p;
            try { p = ChildProcesses.Start(BrainProgram.StartInfo(executable, flags, environment, directory)); }
            catch (Exception) { return null; }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(timeout));
            using var stop = limit.Token.Register(() => ChildProcesses.End(p));
            // The question goes in through the pipe, which nobody else can read.
            // (The Mac's Kitte hands over a file; .NET cannot.) Closed at once
            // when there is none, so that nothing waits for it.
            var asked = Task.Run(async () =>
            {
                try
                {
                    if (input is not null) await p.StandardInput.BaseStream.WriteAsync(Encoding.UTF8.GetBytes(input));
                    p.StandardInput.Close();
                }
                catch (Exception) { } // it is gone already
            }, CancellationToken.None);
            var said = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var ignored = p.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
            try
            {
                await p.WaitForExitAsync(limit.Token);
                // (Something it started may still hold the pipe.)
                var text = await said.WaitAsync(limit.Token);
                return p.ExitCode == 0 || evenFailed ? TextModel.Clean(text) : null;
            }
            catch (OperationCanceledException) { return null; }
        }
        finally { PrivatePrompt.Drop(told); }
    }, CancellationToken.None);
}
