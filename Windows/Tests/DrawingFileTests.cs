namespace Kitte.Tests;

public sealed class DrawingFileTests
{
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\Users" : "/Users";
    private readonly string home = Path.Combine(Root, "someone");
    private string In(string inside) => Path.Combine([home, .. inside.Parts("/")]);

    [Test] public void UsualFolders()
    {
        foreach (var (asked, inside) in new (string?, string)[]
        {
            (null, "Pictures/Kitte"), ("", "Pictures/Kitte"), ("Desktop", "Desktop"), ("downloads", "Downloads"), ("documents", "Documents"),
            ("~/Documents/Drawings", "Documents/Drawings"), (Path.Combine(Root, "someone", "Desktop", "a"), "Desktop/a"), ("Projects", "Projects"), ("desktop/a", "Desktop/a"),
        }) Same(DrawingFile.Folder(asked, home), In(inside), asked);
    }

    [Test] public void NeverOutsideOrHidden()
    {
        // (On the Mac the hidden folder is Library; on a PC it is AppData.)
        foreach (var asked in new[] { "/etc", Path.Combine(Root, "other", "Desktop"), "~/../other", Path.Combine(Root, "someone2"), "~/Library/LaunchAgents", "~/AppData/Roaming/Microsoft", "~/appdata", "~/.ssh", "~/Desktop/../.config", "//server/share", "Desktop/a:b" })
            Expect(Throws<DrawingFile.SaveError>(() => DrawingFile.Folder(asked, home)), asked);
    }

    [Test] public void NamesAreSafe()
    {
        Same(DrawingFile.Name("חתול ישן"), "חתול ישן");
        Same(DrawingFile.Name("cat.png"), "cat");
        Expect(!DrawingFile.Name("../../a:b\nc").Has("/") && !DrawingFile.Name("../../a:b\nc").Has(":"));
        Expect(!DrawingFile.Name("..hidden").Starts("."));
        Same(DrawingFile.Name(new string('א', 300)).CharCount(), 60);
        // Names that Windows keeps for devices.
        Expect(DrawingFile.Name("con") != "con" && DrawingFile.Name("LPT1.a") != "LPT1.a" && DrawingFile.Name("contact") == "contact");
        Expect(DrawingFile.Name("  ", DateTime.UnixEpoch, TimeZoneInfo.Utc).Ends("1970-01-01 00.00.00"));
        Expect(DrawingFile.Name("...", DateTime.UnixEpoch, TimeZoneInfo.Utc).Ends("1970-01-01 00.00.00"));
    }

    [Test] public void NeverOverAnotherFile()
    {
        var taken = new[] { "cat.png", "cat 2.png" };
        Same(Path.GetFileName(DrawingFile.Free("cat", home, p => taken.Contains(Path.GetFileName(p)))), "cat 3.png");
        Same(Path.GetFileName(DrawingFile.Free("dog", home, p => taken.Contains(Path.GetFileName(p)))), "dog.png");
    }

    [Test] public void LargeEnoughToPrint()
    {
        Same(DrawingFile.Scale(new CGSize(480, 300)) * 480, 2400);
        // (No "~" on a PC. The brain can say the same path again.)
        var shown = DrawingFile.Shown(In("Pictures/Kitte/a.png"), home);
        Same(shown, Path.Combine("Pictures", "Kitte", "a.png"));
        Same(DrawingFile.Folder(Path.GetDirectoryName(shown), home), In("Pictures/Kitte"));
    }

    [Test] public async Task TheBrainSavesTheDrawing()
    {
        var @delegate = new FakeDelegate();
        var session = new FakeSession([
            ToolTurn(Call("save_drawing", JSONValue.Object(("name", "cat"), ("folder", "desktop")), toolset: null)),
            EndTurn("done"),
        ]);
        var loop = new AgentLoop(session, new FakeScreen(), new FakeInput(), @delegate, new SafetyPolicy(), new AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false));
        await loop.Run("save the drawing on my desktop");
        Same(@delegate.Saves.Count, 1);
        var save = @delegate.Saves[0];
        Expect(save.Id is null && save.Name == "cat" && save.Folder == "desktop");
        Expect(@delegate.Confirmations.Count == 0);
        Expect(KitteTools.All.Any(t => t.Name == KitteTools.SaveDrawing));
    }
}
