namespace Kitte.Tests;

public sealed class PrivatePromptTests
{
    private static int Left(string folder) => Directory.Exists(Path.Combine(folder, "prompts")) ? Directory.GetFiles(Path.Combine(folder, "prompts")).Length : 0;

    [Test] public async Task TheInstructionsOfTheBrainAreNotOnItsCommandLine()
    {
        var folder = FakeBrain.NewFolder();
        var (exe, first) = FakeBrain.Of("tells");
        var (box, lines) = ClaudeCodeProcess.Spawn(exe, [.. first, "-p", "--system-prompt", "secret memory", "--model", "m"], folder, BrainProgram.OwnEnvironment());
        box.Send("hello");
        var said = new List<string>();
        await foreach (var l in lines.ReadAllAsync()) said.Add(l.TrimEnd('\r'));
        Expect(said.Count > 0 && !said[0].Has("secret") && said[0].Has("--model m"));
        Expect(said.Contains("told: secret memory") && said.Contains("asked: hello"));
        // (On Windows the folder's own permissions keep others out.)
        if (!OperatingSystem.IsWindows()) Expect(said.Contains("mode: 600"));
        Same(Left(folder), 0);
        FakeBrain.Drop(folder);
    }

    [Test] public async Task AShortQuestionIsNotOnTheCommandLineEither()
    {
        var folder = FakeBrain.NewFolder();
        var (exe, first) = FakeBrain.Of("tells");
        var said = await OneShotProcess.Run(exe, [.. first, "-p", "--system-prompt", "secret memory"], folder, BrainProgram.OwnEnvironment(), timeout: 20, input: "a private question");
        var lines = (said ?? "").Split('\n');
        Expect(!lines[0].Has("secret") && !lines[0].Has("private"));
        Expect(lines.Contains("told: secret memory") && lines.Contains("asked: a private question"));
        Same(Left(folder), 0);
        FakeBrain.Drop(folder);
    }

    [Test] public void WhatAnOlderRunLeftGoesAway()
    {
        var folder = FakeBrain.NewFolder();
        var old = Require(PrivatePrompt.Write("old", folder));
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddSeconds(-7200));
        var now = Require(PrivatePrompt.Write("new", folder));
        Expect(!File.Exists(old) && File.Exists(now));
        FakeBrain.Drop(folder);
    }
}
