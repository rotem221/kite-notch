import Foundation

/// When the screen is ready for the next step. Pure, so it can be tested; the
/// app feeds it the time of the last change it saw.
public enum ScreenSettling {
    /// After an action at `start`: nil means keep watching, true that the
    /// screen changed and is still again, false that nothing changed.
    public static func settled(now: Date, start: Date, lastChange: Date, quiet: Double, idle: Double, maximum: Double) -> Bool? {
        let changed = lastChange > start
        if changed, now.timeIntervalSince(lastChange) >= quiet { return true }
        if !changed, now.timeIntervalSince(start) >= idle { return false }
        if now.timeIntervalSince(start) >= maximum { return changed }
        return nil
    }

    /// From when a wait counts the stillness. A short wait right after an
    /// action goes on from that action (Kitte has watched the screen since), and
    /// does not begin the half second again. A longer one is for something that
    /// loads and may not have begun, and one after a look is for what was seen:
    /// both count from now.
    public static func waitCounts(from now: Date, maximum: Double, actionAt: Date?, watchedUntil: Date?) -> Date {
        guard maximum <= 1, let actionAt, let watchedUntil, now.timeIntervalSince(watchedUntil) < 0.15 else { return now }
        return actionAt
    }

    /// Along with a talk the hands do not linger: the brain looks every few
    /// blocks, not after each step. What opens something (a click, Return, a
    /// shortcut) still gets a moment, so that the next step does not come before it.
    public static func brief(after action: ComputerAction) -> (quiet: Double, idle: Double) {
        switch action {
        case .type: return (0.05, 0.08)
        case .drag, .scroll: return (0.06, 0.12)
        case .key(let combo, _, _):
            let name = combo.canonicalName?.lowercased() ?? ""
            let opens = !combo.modifiers.isEmpty && !(combo.modifiers == .command && ["a", "c"].contains(name)) || ["return", "enter", "space", "tab"].contains(name)
            return opens ? (0.1, 0.18) : (0.05, 0.08)
        default: return (0.1, 0.18)
        }
    }

    /// Ordinary work, by what each action can do. Typing, a drag, scrolling and
    /// moving with the keys show at once or not at all; what may open or load
    /// something (a click, Return, a shortcut) keeps the whole wait for a change
    /// that has not come yet, and only a screen that did change and is still
    /// again lets the next step go sooner.
    public static func work(after action: ComputerAction) -> (minimum: Double, quiet: Double, idle: Double) {
        guard Pace.quick else { return (0.25, 0.2, idle(after: action)) }
        switch action {
        case .type: return (0.05, 0.12, 0.3)
        case .scroll: return (0.1, 0.16, 0.35)
        case .drag: return (0.1, 0.16, 0.4)
        case .key(let combo, _, _):
            let name = combo.canonicalName?.lowercased() ?? ""
            let moves = combo.modifiers.subtracting(.shift).isEmpty && ["tab", "left", "right", "up", "down", "home", "end", "pageup", "pagedown", "backspace", "delete", "escape"].contains(name)
            return moves ? (0.05, 0.12, 0.3) : (0.1, 0.16, idle(after: action))
        default: return (0.1, 0.16, 0.6)
        }
    }

    /// How long to wait for a change that may never come. Keys that mostly
    /// change nothing (copy, select all, escape, arrows) get less.
    public static func idle(after action: ComputerAction) -> Double {
        guard case .key(let combo, _, _) = action else { return 0.6 }
        let name = combo.canonicalName?.lowercased() ?? ""
        if combo.modifiers.isEmpty { return ["escape", "left", "right", "up", "down"].contains(name) ? 0.35 : 0.6 }
        return combo.modifiers == .command && ["a", "c"].contains(name) ? 0.35 : 0.6
    }
}
