using System.Runtime.CompilerServices;

namespace Kitte.Tests;

public static class KeptNamesTests
{
    /// <summary>Whoever installs over a Kitte from when it was called Kite keeps the key, the memory and the choices.</summary>
    [Test] public static void WhatIsOnPeoplesPCsIsStillFound()
    {
        Same(KeptNames.Folder, "Kite");
        Same(KeptNames.Keys, "Kite/");
        Same(KeptNames.StartsWithWindows, "Kite");
        Same(KeptNames.OneKitte, "KiteForWindows");
    }

    [Test] public static void TheInstallerHasTheSameNames()
    {
        var setup = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "installer", "Kitte.iss"));
        foreach (var name in new[]
        {
            $"OneKitte = '{KeptNames.OneKitte}'", $"'/delete:{KeptNames.Keys}'", $@"{{localappdata}}\{KeptNames.Folder}\Speech", $@"{{userappdata}}\{KeptNames.Folder}'",
            $"ValueName: \"{KeptNames.StartsWithWindows}\"", $"Run + 'Run', '{KeptNames.StartsWithWindows}'",
        }) Expect(setup.Contains(name, StringComparison.Ordinal), name);
    }

    private static string Here([CallerFilePath] string file = "") => file;
}
