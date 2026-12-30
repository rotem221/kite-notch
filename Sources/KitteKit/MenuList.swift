import Foundation

/// An app's menus as the brain reads them: one line for each menu.
public enum MenuList {
    public struct Item: Sendable {
        var path: [String], key: String, modifiers: Int, enabled: Bool
        public init(path: [String], key: String, modifiers: Int, enabled: Bool) {
            self.path = path; self.key = key; self.modifiers = modifiers; self.enabled = enabled
        }
        /// The bits as Accessibility gives them: 1 Shift, 2 Option, 4 Control, 8 without Command.
        var shortcut: String {
            guard !key.isEmpty, key.unicodeScalars.allSatisfy({ $0.value > 32 && $0.value < 0xF700 && $0.value != 127 }) else { return "" }
            return " " + (modifiers & 4 != 0 ? "⌃" : "") + (modifiers & 2 != 0 ? "⌥" : "") + (modifiers & 1 != 0 ? "⇧" : "") + (modifiers & 8 == 0 ? "⌘" : "") + key
        }
        var text: String { path.joined(separator: " > ") + shortcut + (enabled ? "" : " (off now)") }
    }
    public struct Menu: Sendable {
        var title: String, items: [Item]
        public init(title: String, items: [Item]) { self.title = title; self.items = items }
    }

    public static func text(app: String, menus: [Menu], find: String?, limit: Int = 7000) -> String {
        let word = find?.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() ?? ""
        var out = "Menus of \(app):"
        for m in menus {
            let items = word.isEmpty ? m.items : m.items.filter { ([m.title] + $0.path).contains { $0.lowercased().contains(word) } }
            if !items.isEmpty { out += "\n\(m.title): " + items.map(\.text).joined(separator: " · ") }
        }
        if !out.contains("\n") { return word.isEmpty ? "\(app) shows no menu commands." : "No command with \"\(find ?? "")\" in the menus of \(app). Its menus: \(menus.map(\.title).joined(separator: ", "))." }
        return out.count > limit ? out.prefix(limit) + "… (more: use find)" : out
    }
}
