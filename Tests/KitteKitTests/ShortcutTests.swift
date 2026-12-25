import Foundation
import Testing
@testable import KitteKit

@Suite struct ShortcutTests {
    /// What macOS uses for the next keyboard language.
    let space = KeyShortcut(KeyShortcut.space, [.control, .option])

    @Test func theOriginalOnesAreFree() {
        #expect(AppSettings().listenShortcut.title == "⌃⌥L" && AppSettings().shortcut(.stop).title == "⌥⌘.")
        #expect(Set(ShortcutAction.allCases.map(\.original)).count == ShortcutAction.allCases.count)
        for a in ShortcutAction.allCases { #expect(a.original != space && a.original.isSafe) }
    }

    @Test func whatIsTakenIsRefused() {
        #expect(ShortcutAction.listen.original.problem() == nil)
        #expect(ShortcutAction.stop.original.problem() == .taken && ShortcutAction.write.original.problem() == .taken)
        #expect(space.problem(takenByMac: [space]) == .taken && space.problem() == nil)
    }

    @Test func keysOfTypingAndOfOtherAppsAreRefused() {
        #expect(!KeyShortcut(8, .command).isSafe && !KeyShortcut(8, .control).isSafe && !KeyShortcut(37, []).isSafe && !KeyShortcut(37, .option).isSafe)
        #expect(!KeyShortcut(1, [.shift, .command]).isSafe && !KeyShortcut(KeyShortcut.space, []).isSafe && !KeyShortcut(KeyShortcut.space, .shift).isSafe)
        #expect(!KeyShortcut(KeyShortcut.escape, [.control, .option]).isSafe && !KeyShortcut(999, [.control, .option]).isSafe)
        #expect(KeyShortcut(96, []).isSafe && KeyShortcut(KeyShortcut.space, .option).isSafe && KeyShortcut(37, [.control, .command]).isSafe)
    }

    @Test func savedAndReadBack() throws {
        var settings = AppSettings()
        settings.listenShortcut = KeyShortcut(46, [.control, .shift, .command])
        let back = try JSONDecoder().decode(AppSettings.self, from: JSONEncoder().encode(settings))
        #expect(back == settings && back.listenShortcut.title == "⌃⇧⌘M")
        // Settings of an earlier version, and one that would get in the way.
        #expect(try JSONDecoder().decode(AppSettings.self, from: Data("{}".utf8)).listenShortcut == ShortcutAction.listen.original)
        #expect(try JSONDecoder().decode(AppSettings.self, from: Data(#"{"listenShortcut":{"key":8,"modifiers":8}}"#.utf8)).listenShortcut == ShortcutAction.listen.original)
    }
}
