import Foundation

/// Modifier keys, independent of AppKit/CoreGraphics flag types.
public struct Modifiers: OptionSet, Sendable, Hashable, Codable {
    public let rawValue: Int
    public init(rawValue: Int) { self.rawValue = rawValue }

    public static let shift = Modifiers(rawValue: 1 << 0)
    public static let control = Modifiers(rawValue: 1 << 1)
    public static let option = Modifiers(rawValue: 1 << 2)
    public static let command = Modifiers(rawValue: 1 << 3)
    public static let function = Modifiers(rawValue: 1 << 4)

    /// Order in which modifiers are pressed (and reversed on release).
    public static let pressOrder: [Modifiers] = [.command, .control, .option, .shift, .function]

    public var keyCodes: [UInt16] {
        Modifiers.pressOrder.filter { contains($0) }.compactMap { KeyMapping.modifierKeyCode[$0] }
    }

    public var displayString: String {
        var s = ""
        if contains(.control) { s += "⌃" }
        if contains(.option) { s += "⌥" }
        if contains(.shift) { s += "⇧" }
        if contains(.command) { s += "⌘" }
        if contains(.function) { s += "fn" }
        return s
    }
}

/// A parsed key combination such as "cmd+shift+t" or "Return".
public struct KeyCombo: Sendable, Equatable, Hashable {
    public var modifiers: Modifiers
    /// Virtual key code (Carbon kVK_*), nil for a modifiers-only combo ("shift").
    public var keyCode: UInt16?
    /// Normalized name of the main key, for display and risk checks.
    public var keyName: String?

    public init(modifiers: Modifiers, keyCode: UInt16?, keyName: String?) {
        self.modifiers = modifiers
        self.keyCode = keyCode
        self.keyName = keyName
    }

    /// One name per physical key, whatever the brain called it ("delete" and
    /// "BackSpace" are the same key). Risk is judged by this name.
    public var canonicalName: String? {
        switch keyCode {
        case 0x24, 0x4C: "return"
        case 0x33: "backspace"
        case 0x35: "escape"
        default: keyName
        }
    }

    /// What the key writes: a plain letter, digit or sign goes with its own
    /// character. By its place on the keyboard alone, "r" comes out as "ר"
    /// while the keyboard is in Hebrew, and a page that picks a tool by the
    /// letter does not know it. (With ⌘ the system itself reads it in English.)
    public var character: String? {
        guard let name = keyName, name.count == 1, name != " ", modifiers.subtracting(.shift).isEmpty else { return nil }
        guard modifiers.contains(.shift) else { return name }
        if name.first?.isLetter == true { return name.uppercased() }
        return KeyMapping.shiftedCharacters[name] != nil ? name : KeyMapping.shiftedCharacters.first { $0.value == name }?.key
    }

    public var displayString: String {
        modifiers.displayString + (keyName.map { $0.count == 1 ? $0.uppercased() : $0 } ?? "")
    }
}

public enum KeyMappingError: Error, Equatable, LocalizedError {
    case empty
    case unknownKey(String)

    public var errorDescription: String? {
        switch self {
        case .empty: return "Empty key combination"
        case .unknownKey(let k): return "Unknown key name: \(k)"
        }
    }
}

/// Parses xdotool-style key names (what computer-use models emit) into macOS
/// virtual key codes. Key codes are positions on an ANSI keyboard, so
/// shortcuts work whatever input source (Hebrew, English) is active.
public enum KeyMapping {
    static let modifierKeyCode: [Modifiers: UInt16] = [
        .command: 0x37, .shift: 0x38, .option: 0x3A, .control: 0x3B, .function: 0x3F,
    ]

    static let modifierNames: [String: Modifiers] = [
        "cmd": .command, "command": .command, "super": .command, "meta": .command, "win": .command,
        "windows": .command, "⌘": .command,
        "ctrl": .control, "control": .control, "⌃": .control,
        "alt": .option, "option": .option, "opt": .option, "⌥": .option,
        "shift": .shift, "⇧": .shift,
        "fn": .function, "function": .function,
    ]

    static let keyCodes: [String: UInt16] = {
        var m: [String: UInt16] = [
            "a": 0x00, "s": 0x01, "d": 0x02, "f": 0x03, "h": 0x04, "g": 0x05, "z": 0x06, "x": 0x07,
            "c": 0x08, "v": 0x09, "b": 0x0B, "q": 0x0C, "w": 0x0D, "e": 0x0E, "r": 0x0F, "y": 0x10,
            "t": 0x11, "1": 0x12, "2": 0x13, "3": 0x14, "4": 0x15, "6": 0x16, "5": 0x17, "=": 0x18,
            "9": 0x19, "7": 0x1A, "-": 0x1B, "8": 0x1C, "0": 0x1D, "]": 0x1E, "o": 0x1F, "u": 0x20,
            "[": 0x21, "i": 0x22, "p": 0x23, "l": 0x25, "j": 0x26, "'": 0x27, "k": 0x28, ";": 0x29,
            "\\": 0x2A, ",": 0x2B, "/": 0x2C, "n": 0x2D, "m": 0x2E, ".": 0x2F, "`": 0x32,
            "return": 0x24, "enter": 0x24, "kp_enter": 0x4C,
            "tab": 0x30, "space": 0x31, " ": 0x31,
            "backspace": 0x33, "delete": 0x33,
            "forwarddelete": 0x75, "del": 0x75,
            "escape": 0x35, "esc": 0x35,
            "capslock": 0x39, "caps_lock": 0x39,
            "home": 0x73, "end": 0x77,
            "pageup": 0x74, "page_up": 0x74, "prior": 0x74,
            "pagedown": 0x79, "page_down": 0x79, "next": 0x79,
            "left": 0x7B, "right": 0x7C, "down": 0x7D, "up": 0x7E,
            "help": 0x72, "insert": 0x72,
            "f1": 0x7A, "f2": 0x78, "f3": 0x63, "f4": 0x76, "f5": 0x60, "f6": 0x61, "f7": 0x62,
            "f8": 0x64, "f9": 0x65, "f10": 0x6D, "f11": 0x67, "f12": 0x6F, "f13": 0x69, "f14": 0x6B,
            "f15": 0x71, "f16": 0x6A, "f17": 0x40, "f18": 0x4F, "f19": 0x50, "f20": 0x5A,
            "minus": 0x1B, "equal": 0x18, "plus": 0x18, "comma": 0x2B, "period": 0x2F, "slash": 0x2C,
            "backslash": 0x2A, "semicolon": 0x29, "apostrophe": 0x27, "quote": 0x27, "grave": 0x32,
            "bracketleft": 0x21, "bracketright": 0x1E,
            "volumeup": 0x48, "volumedown": 0x49, "mute": 0x4A,
        ]
        // xdotool aliases.
        m["arrowleft"] = 0x7B; m["arrowright"] = 0x7C; m["arrowup"] = 0x7E; m["arrowdown"] = 0x7D
        m["back_space"] = 0x33
        return m
    }()

    /// Keys that need Shift on a US layout when named by their character.
    static let shiftedCharacters: [String: String] = [
        "!": "1", "@": "2", "#": "3", "$": "4", "%": "5", "^": "6", "&": "7", "*": "8", "(": "9", ")": "0",
        "_": "-", "+": "=", "{": "[", "}": "]", "|": "\\", ":": ";", "\"": "'", "<": ",", ">": ".", "?": "/",
        "~": "`",
    ]

    public static func modifier(named name: String) -> Modifiers? {
        let n = name.lowercased()
        if let m = modifierNames[n] { return m }
        // "shift_l", "control_r", "super_l", "alt_l"
        if let underscore = n.firstIndex(of: "_") { return modifierNames[String(n[..<underscore])] }
        return nil
    }

    public static func keyCode(named name: String) -> UInt16? {
        keyCodes[name.lowercased()] ?? keyCodes[name.lowercased().replacingOccurrences(of: "_", with: "")]
    }

    /// Parses "cmd+shift+t", "ctrl+s", "Return", "alt+Tab", "cmd++", "shift".
    public static func parse(_ text: String) throws -> KeyCombo {
        let trimmed = text.trimmingCharacters(in: .whitespaces)
        guard !trimmed.isEmpty else { throw KeyMappingError.empty }
        var parts = trimmed.split(separator: "+", omittingEmptySubsequences: false).map(String.init)
        // "cmd++" -> ["cmd", "", ""]: the key is "+".
        if parts.count >= 2, parts.last == "", parts[parts.count - 2] == "" {
            parts.removeLast(2)
            parts.append("+")
        } else if trimmed == "+" {
            parts = ["+"]
        }
        parts = parts.map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty || $0 == " " }

        var modifiers: Modifiers = []
        var main: String?
        for part in parts {
            if let m = modifier(named: part) {
                modifiers.insert(m)
            } else {
                guard main == nil else { throw KeyMappingError.unknownKey(part) }
                main = part
            }
        }
        guard let name = main else {
            return KeyCombo(modifiers: modifiers, keyCode: nil, keyName: nil)
        }
        if let code = keyCode(named: name) {
            // An uppercase single letter means Shift+letter ("A").
            if name.count == 1, let ch = name.first, ch.isLetter, ch.isUppercase, modifiers.isEmpty {
                modifiers.insert(.shift)
            }
            return KeyCombo(modifiers: modifiers, keyCode: code, keyName: name.lowercased())
        }
        if let base = shiftedCharacters[name], let code = keyCodes[base] {
            return KeyCombo(modifiers: modifiers.union(.shift), keyCode: code, keyName: name)
        }
        throw KeyMappingError.unknownKey(name)
    }
}
