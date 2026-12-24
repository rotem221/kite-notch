import Foundation

/// A key with modifiers, by its place on the keyboard: the same key in any
/// language the user types in.
public struct KeyShortcut: Sendable, Codable, Hashable {
    public struct Modifiers: OptionSet, Sendable, Codable, Hashable {
        public let rawValue: Int
        public init(rawValue: Int) { self.rawValue = rawValue }
        public static let control = Modifiers(rawValue: 1)
        public static let option = Modifiers(rawValue: 2)
        public static let shift = Modifiers(rawValue: 4)
        public static let command = Modifiers(rawValue: 8)
    }

    public var key: Int
    public var modifiers: Modifiers

    public init(_ key: Int, _ modifiers: Modifiers) {
        self.key = key
        self.modifiers = modifiers
    }

    public static let space = 49, escape = 53

    /// Keys that write a letter or a sign (their place on an ANSI keyboard).
    static let letters: [Int: String] = [
        0: "A", 1: "S", 2: "D", 3: "F", 4: "H", 5: "G", 6: "Z", 7: "X", 8: "C", 9: "V", 11: "B", 12: "Q", 13: "W", 14: "E", 15: "R", 16: "Y", 17: "T",
        18: "1", 19: "2", 20: "3", 21: "4", 22: "6", 23: "5", 24: "=", 25: "9", 26: "7", 27: "-", 28: "8", 29: "0", 30: "]", 31: "O", 32: "U", 33: "[",
        34: "I", 35: "P", 37: "L", 38: "J", 39: "'", 40: "K", 41: ";", 42: "\\", 43: ",", 44: "/", 45: "N", 46: "M", 47: ".", 50: "`",
    ]
    static let functionKeys: [Int: String] = [
        122: "F1", 120: "F2", 99: "F3", 118: "F4", 96: "F5", 97: "F6", 98: "F7", 100: "F8", 101: "F9", 109: "F10", 103: "F11", 111: "F12",
        105: "F13", 107: "F14", 113: "F15", 106: "F16", 64: "F17", 79: "F18", 80: "F19", 90: "F20",
    ]
    static let others: [Int: String] = [36: "↩", 48: "⇥", 51: "⌫", 117: "⌦", 115: "↖", 119: "↘", 116: "⇞", 121: "⇟", 123: "←", 124: "→", 125: "↓", 126: "↑"]

    /// The letter for a menu, which shows the shortcut by itself. Empty for
    /// keys a menu has no letter for.
    public var menuKey: String { key == Self.space ? " " : (Self.letters[key]?.lowercased() ?? "") }

    /// "⌃⌥L", in the order macOS writes them.
    public var title: String {
        let signs = [(Modifiers.control, "⌃"), (.option, "⌥"), (.shift, "⇧"), (.command, "⌘")].filter { modifiers.contains($0.0) }.map(\.1).joined()
        let name = key == Self.space ? say("רווח", "Space") : Self.letters[key] ?? Self.functionKeys[key] ?? Self.others[key] ?? "?"
        return signs + name
    }

    /// Would not get in the way of typing or of other apps' own shortcuts:
    /// two of ⌃ ⌥ ⌘, or one of them with the space bar, or a function key.
    public var isSafe: Bool {
        guard key != Self.escape, key == Self.space || Self.letters[key] != nil || Self.functionKeys[key] != nil || Self.others[key] != nil else { return false }
        if Self.functionKeys[key] != nil { return true }
        let strong = [Modifiers.control, .option, .command].filter(modifiers.contains).count
        return strong >= 2 || (strong == 1 && key == Self.space)
    }
}

public enum ShortcutAction: String, Sendable, CaseIterable {
    case listen, write, draw, stop

    /// What each has. Only the one of listening can be changed: it is the one
    /// used all day. ⌃⌥Space is not used: with two keyboard languages macOS
    /// takes it.
    public var original: KeyShortcut {
        switch self {
        case .listen: KeyShortcut(37, [.control, .option])
        case .write: KeyShortcut(40, [.control, .option])
        case .draw: KeyShortcut(2, [.control, .option])
        case .stop: KeyShortcut(47, [.option, .command])
        }
    }
}

extension KeyShortcut {
    public enum Problem: Sendable, Equatable { case unsafe, taken }

    /// Why this cannot turn listening on and off; nil when it can.
    public func problem(takenByMac: Set<KeyShortcut> = []) -> Problem? {
        if !isSafe { return .unsafe }
        return takenByMac.contains(self) || ShortcutAction.allCases.contains { $0 != .listen && $0.original == self } ? .taken : nil
    }
}

extension AppSettings {
    public func shortcut(_ action: ShortcutAction) -> KeyShortcut { action == .listen ? listenShortcut : action.original }
}
