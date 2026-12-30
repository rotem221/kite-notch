import ApplicationServices
import Foundation
import KitteKit

/// Reads an app's menus through Accessibility, without opening them.
nonisolated enum MenuReader {
    static func list(pid: pid_t, app: String, find: String?) -> String {
        let ax = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(ax, 0.5)
        guard let bar = axElement(AXElementReader.attr(ax, kAXMenuBarAttribute)) else { return "\(app) has no menu bar." }
        let end = Date().addingTimeInterval(2.5)
        var menus: [MenuList.Menu] = []
        // (The first is the Apple menu: the Mac's, not the app's.)
        for top in kids(bar).dropFirst() {
            guard Date() < end else { break }
            var items: [MenuList.Item] = []
            read(top, [], &items, depth: 0, end: end)
            menus.append(.init(title: title(top), items: items))
        }
        return MenuList.text(app: app, menus: menus, find: find)
    }

    private static func read(_ e: AXUIElement, _ path: [String], _ out: inout [MenuList.Item], depth: Int, end: Date) {
        guard depth < 3, out.count < 250 else { return }
        for item in kids(e).flatMap({ kids($0) }) {
            guard Date() < end, out.count < 250 else { return }
            let t = title(item)
            guard !t.isEmpty else { continue }
            let key = (AXElementReader.attr(item, kAXMenuItemCmdCharAttribute) as? String) ?? ""
            let inside = kids(item)
            if inside.isEmpty {
                out.append(.init(path: path + [t], key: key, modifiers: (AXElementReader.attr(item, kAXMenuItemCmdModifiersAttribute) as? Int) ?? 0,
                                 enabled: (AXElementReader.attr(item, kAXEnabledAttribute) as? Bool) ?? true))
            } else { read(item, path + [t], &out, depth: depth + 1, end: end) }
        }
    }
    private static func kids(_ e: AXUIElement) -> [AXUIElement] { (AXElementReader.attr(brief(e), kAXChildrenAttribute) as? [AXUIElement]) ?? [] }
    /// (Each element has a patience of its own: an app that hangs is not waited for.)
    private static func brief(_ e: AXUIElement) -> AXUIElement { AXUIElementSetMessagingTimeout(e, 0.5); return e }
    private static func title(_ e: AXUIElement) -> String { (AXElementReader.attr(brief(e), kAXTitleAttribute) as? String) ?? "" }
}
