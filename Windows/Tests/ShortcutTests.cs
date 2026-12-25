using static Kitte.Core.KeyShortcutModifiers;

namespace Kitte.Tests;

public sealed class ShortcutTests
{
    /// <summary>What some programs use for their own search.</summary>
    private readonly KeyShortcut space = new(KeyShortcut.Space, Control | Alt);

    [Test] public void TheOriginalOnesAreFree()
    {
        Expect(new AppSettings().ListenShortcut.Title == "Ctrl+Alt+L" && new AppSettings().Shortcut(ShortcutAction.Stop).Title == "Ctrl+Alt+.");
        var all = Enum.GetValues<ShortcutAction>();
        Same(all.Select(a => a.Original()).Distinct().Count(), all.Length);
        foreach (var a in all) Expect(a.Original() != space && a.Original().IsSafe && !a.Original().IsOfWindows, a.RawValue());
    }

    [Test] public void WhatIsTakenIsRefused()
    {
        Expect(ShortcutAction.Listen.Original().Problem() is null);
        Expect(ShortcutAction.Stop.Original().Problem() == KeyShortcutProblem.Taken && ShortcutAction.Write.Original().Problem() == KeyShortcutProblem.Taken);
        Expect(space.Problem([space]) == KeyShortcutProblem.Taken && space.Problem() is null);
    }

    [Test] public void KeysOfTypingAndOfOtherAppsAreRefused()
    {
        foreach (var s in new KeyShortcut[]
        {
            new('C', Win), new('C', Control), new('L', None), new('L', Alt), new('S', Shift | Control), new(KeyShortcut.Space, None), new(KeyShortcut.Space, Shift),
            new(KeyShortcut.Escape, Control | Alt), new(999, Control | Alt),
            // F5 alone is a key of every browser.
            new(0x74, None),
            // The right Alt key and 4 write ₪.
            new('4', Control | Alt), new('E', Control | Alt | Shift),
        }) Expect(!s.IsSafe, s.Title);
        Expect(new KeyShortcut(0x74, Control).IsSafe && new KeyShortcut(KeyShortcut.Space, Control).IsSafe && new KeyShortcut('J', Control | Win).IsSafe);
    }

    /// <summary>On the Mac the system is asked; Windows has no list, so Kitte knows them.</summary>
    [Test] public void WhatWindowsUsesIsRefused()
    {
        foreach (var s in new KeyShortcut[]
        {
            new(KeyShortcut.Space, Win), new(KeyShortcut.Space, Alt), new(0x73, Alt), new('D', Control | Win), new(0x25, Control | Win), new('G', Win | Alt),
            new(0x2E, Control | Alt), new(0x09, Control | Alt), new('3', Win | Alt), new('W', Win | Control | Alt | Shift),
        }) Expect(s.Problem() == KeyShortcutProblem.Taken, s.Title);
    }

    [Test] public void SavedAndReadBack()
    {
        var settings = new AppSettings();
        settings.ListenShortcut = new('J', Control | Shift | Alt);
        var back = JSONFileStore.Decode<AppSettings>(JSONFileStore.Encode(settings));
        Expect(back == settings && back.ListenShortcut.Title == "Ctrl+Alt+Shift+J");
        // Settings of an earlier version, and one that would get in the way.
        Same(JSONFileStore.Decode<AppSettings>("{}").ListenShortcut, ShortcutAction.Listen.Original());
        Same(JSONFileStore.Decode<AppSettings>("""{"listenShortcut":{"key":67,"modifiers":1}}""").ListenShortcut, ShortcutAction.Listen.Original());
        Same(JSONFileStore.Decode<AppSettings>("""{"listenShortcut":{"key":74,"modifiers":3}}""").ListenShortcut, new KeyShortcut('J', Control | Alt));
    }
}
