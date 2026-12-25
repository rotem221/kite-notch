namespace Kitte.Tests;

/// <summary>New on Windows: finding the brains' programs, and starting them without cmd.exe.</summary>
public sealed class BrainProgramTests
{
    private const string Npm = @"C:\Users\me\AppData\Roaming\npm";

    // As npm (cmd-shim) writes them today.
    private const string NodeShim = """
        @ECHO off
        GOTO start
        :find_dp0
        SET dp0=%~dp0
        EXIT /b
        :start
        SETLOCAL
        CALL :find_dp0

        IF EXIST "%dp0%\node.exe" (
          SET "_prog=%dp0%\node.exe"
        ) ELSE (
          SET "_prog=node"
          SET PATHEXT=%PATHEXT:;.JS;=;%
        )

        endLocal & goto #_undefined_# 2>NUL || title %COMSPEC% & "%_prog%"  "%dp0%\node_modules\@openai\codex\bin\codex.js" %*
        """;
    private const string ExeShim = """
        @ECHO off
        GOTO start
        :find_dp0
        SET dp0=%~dp0
        EXIT /b
        :start
        SETLOCAL
        CALL :find_dp0
        "%dp0%\node_modules\@anthropic-ai\claude-code\bin\claude.exe"   %*
        """;
    // And as it wrote them years ago.
    private const string OldShim = """
        @IF EXIST "%~dp0\node.exe" (
          "%~dp0\node.exe"  "%~dp0\node_modules\@anthropic-ai\claude-code\cli.js" %*
        ) ELSE (
          @SETLOCAL
          @SET PATHEXT=%PATHEXT:;.JS;=;%
          node  "%~dp0\node_modules\@anthropic-ai\claude-code\cli.js" %*
        )
        """;

    private static BrainProgram? Resolve(string shim, string[] files, params (string Name, string Value)[] variables) =>
        BrainProgram.Resolve(Npm + @"\brain.cmd", _ => shim, f => files.Contains(f), v => variables.Where(p => p.Name == v).Select(p => p.Value).FirstOrDefault());

    [Test] public void AProgramIsItself() => Same(BrainProgram.Resolve(@"C:\x\claude.exe", _ => null, _ => true, _ => null), new BrainProgram(@"C:\x\claude.exe", []));

    [Test] public void NpmsShimIsReadInsteadOfRun()
    {
        const string script = Npm + @"\node_modules\@openai\codex\bin\codex.js", node = @"C:\Program Files\nodejs\node.exe";
        var wanted = new BrainProgram(node, [script]);
        foreach (var shim in new[] { NodeShim, NodeShim.With("\n", "\r\n") })
        {
            Same(Resolve(shim, [script, node], ("ProgramFiles", @"C:\Program Files")), wanted);
            Same(Resolve(shim, [script, node], ("PATH", @"C:\Windows;""C:\Program Files\nodejs"";")), wanted);
        }
        // The node beside the shim comes first.
        Same(Resolve(NodeShim, [script, node, Npm + @"\node.exe"], ("ProgramFiles", @"C:\Program Files"))?.File, Npm + @"\node.exe");
        // No node, or no script: not installed.
        Expect(Resolve(NodeShim, [script]) is null);
        Expect(Resolve(NodeShim, [node], ("ProgramFiles", @"C:\Program Files")) is null);
    }

    [Test] public void AShimOfAProgramNeedsNoNode()
    {
        const string exe = Npm + @"\node_modules\@anthropic-ai\claude-code\bin\claude.exe";
        Same(Resolve(ExeShim, [exe]), new BrainProgram(exe, []));
        Same(Resolve(ExeShim.With("\n", "\r\n"), [exe]), new BrainProgram(exe, []));
    }

    [Test] public void OlderShims()
    {
        const string script = Npm + @"\node_modules\@anthropic-ai\claude-code\cli.js";
        Same(Resolve(OldShim, [script, @"C:\node\node.exe"], ("PATH", @"C:\node")), new BrainProgram(@"C:\node\node.exe", [script]));
        // Flags of node itself stay in front of the script.
        Same(Resolve("""node --no-warnings "%~dp0\cli.js" %*""", [Npm + @"\cli.js", Npm + @"\node.exe"]), new BrainProgram(Npm + @"\node.exe", ["--no-warnings", Npm + @"\cli.js"]));
    }

    [Test] public void OtherBatchFilesAreNotStarted()
    {
        Expect(Resolve("""python "%~dp0\x.py" %*""", [Npm + @"\x.py", Npm + @"\node.exe"]) is null);
        Expect(Resolve("""call "%~dp0\other.cmd" %*""", [Npm + @"\other.cmd"]) is null);
        Expect(Resolve("echo hello", []) is null);
        Expect(BrainProgram.Resolve(@"C:\x.cmd", _ => null, _ => true, _ => null) is null);
    }

    [Test] public void WhereTheProgramsAre()
    {
        string? Variable(string name) => name switch
        {
            "APPDATA" => @"C:\Users\me\AppData\Roaming",
            "LOCALAPPDATA" => @"C:\Users\me\AppData\Local",
            "PATH" => @"C:\Users\me\AppData\Local\Microsoft\WindowsApps;C:\Users\me\AppData\Local\AnthropicClaude;D:\tools\",
            _ => null,
        };
        var claude = BrainProgram.Places("claude", windows: true, @"C:\Users\me", Variable);
        Same(claude.Take(2), [@"C:\Users\me\.local\bin\claude.exe", Npm + @"\claude.cmd"]);
        Same(claude.TakeLast(2), [@"D:\tools\claude.exe", @"D:\tools\claude.cmd"]);
        // The desktop app of the same name is not the one.
        Expect(!claude.Any(p => p.Has("WindowsApps") || p.Has("AnthropicClaude")));
        var codex = BrainProgram.Places("codex", windows: true, @"C:\Users\me", Variable);
        Same(codex[0], Npm + @"\codex.cmd");
        Expect(codex.Contains(@"C:\Users\me\AppData\Local\Microsoft\WindowsApps\codex.exe"));
        // Nothing is looked for in a folder that is not known.
        Expect(BrainProgram.Places("claude", windows: true, @"C:\Users\me", _ => null).All(p => p.Starts(@"C:\Users\me\")));
    }

    [Test] public void WhatTheBrainGetsOnWindows()
    {
        // The names of variables are the same in any case there.
        var from = new Dictionary<string, string>
        {
            ["Path"] = @"C:\x", ["SystemRoot"] = @"C:\Windows", ["APPDATA"] = @"C:\r", ["ProgramFiles"] = @"C:\p", ["anthropic_api_key"] = "other",
            ["Claude_Code_Oauth_Token"] = "o", ["CLAUDE_CODE_GIT_BASH_PATH"] = @"D:\git\bash.exe", ["OPENAI_API_KEY"] = "theirs", ["Codex_Home"] = "h",
        };
        var claude = ClaudeCodeProcess.ChildEnvironment(from, "mine", @"C:\k", onWindows: true);
        Same(claude["ANTHROPIC_API_KEY"], "mine");
        Same(claude["CLAUDE_CODE_GIT_BASH_PATH"], @"D:\git\bash.exe");
        Expect(!claude.ContainsKey("CLAUDE_CODE_OAUTH_TOKEN"));
        Expect(claude["PATH"].Starts(@"C:\x;") && claude["PATH"].Has(@"C:\r\npm") && claude["PATH"].Ends(@"C:\Windows\System32"));
        var home = FakeBrain.NewFolder();
        var codex = CodexProcess.ChildEnvironment(from, home, onWindows: true);
        Same(codex["CODEX_HOME"], home);
        Expect(!codex.ContainsKey("OPENAI_API_KEY") && !codex.ContainsKey("ANTHROPIC_API_KEY") && !codex.ContainsKey("CLAUDE_CODE_GIT_BASH_PATH"));
        FakeBrain.Drop(home);
    }

    [Test] public void NothingIsPutTogetherIntoOneLine()
    {
        var info = BrainProgram.StartInfo("/bin/x", ["a \"b\" & c", ""], new Dictionary<string, string> { ["A"] = "1" }, "/");
        Same(info.ArgumentList, ["a \"b\" & c", ""]);
        Expect(info.Arguments.Length == 0 && !info.UseShellExecute && info.CreateNoWindow);
        Same(info.Environment.Keys, ["A"]);
        Same(info.StandardInputEncoding?.GetPreamble().Length, 0);
    }
}
