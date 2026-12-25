import Foundation
import Testing
@testable import KitteKit

/// Every tool of Kitte with each brain, on the real plans and without touching
/// the screen: a request that calls for the tool, and the call that comes back.
/// The quick tier answers, the lightest model a request can get.
///   KITTE_LIVE=1 swift test --filter LiveToolbox
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_LIVE"] == "1"))
struct LiveToolbox {
    static let requests: [(ask: String, tools: Set<String>)] = [
        ("תלחץ על ביטול", ["left_click"]),
        ("Click Save", ["left_click"]),
        ("תלחץ לחיצה ימנית על שמירה", ["right_click"]),
        ("תגלול למטה בחלון", ["scroll"]),
        ("תגרור את כפתור ביטול לפינה השמאלית העליונה", ["left_click_drag", "left_mouse_down"]),
        ("תקליד: שלום לכולם", ["type"]),
        ("תלחץ cmd+f", ["key"]),
        ("תעשה זום על הכפתורים ותבדוק מה כתוב בהם", ["zoom"]),
        ("תפתח את Safari", [KitteTools.openApp]),
        ("Quit the Notes app", [KitteTools.quitApp]),
        ("תיכנס לאתר example.com", [KitteTools.openURL]),
        ("תחקור באינטרנט איזה עציץ מתאים לחדר חשוך", [KitteTools.research]),
        ("תבחר בתפריט View את Show Sidebar", [KitteTools.chooseMenu]),
        ("תסמן לי בחץ איפה כפתור השמירה", [KitteTools.annotate]),
        ("Draw me a small red apple", [KitteTools.draw]),
        ("תשמור לי על שולחן העבודה את הציור של החתול שציירת קודם", [KitteTools.saveDrawing]),
        ("Save the drawing you just made", [KitteTools.saveDrawing]),
        ("תציג לי כרטיס עם רשימת קניות: חלב, לחם, ביצים", [KitteTools.showCard]),
        ("תזכור שאני שותה קפה בלי סוכר", [KitteTools.remember]),
        ("Remember that my standing meeting is on Tuesday", [KitteTools.remember]),
        ("תשנה את הבועות שלך ללבן", [KitteTools.setBubbleStyle]),
        ("תסתכל במצלמה ותגיד מה אני מחזיק", [KitteTools.lookCamera]),
        ("תעתיק ללוח את התמונה של אזור הכפתורים", [KitteTools.copyScreenArea]),
        ("כמה סוללה נשארה במחשב?", [KitteTools.macInfo]),
        ("תעבור למסך השני", [KitteTools.switchDisplay, KitteTools.listDisplays]),
    ]

    @Test(arguments: ProviderKind.allCases) func everyTool(kind: ProviderKind) async throws {
        // KITTE_ENGLISH=1: as Kitte runs for a person who works in English.
        if ProcessInfo.processInfo.environment["KITTE_ENGLISH"] == "1" { AppLanguage.current = .english }
        let shot = try drawnWindow(1440, 900, button: CGRect(x: 1040, y: 742, width: 96, height: 30))
        let display = DisplayInfo(id: 1, name: "Built-in", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: true)
        let second = DisplayInfo(id: 2, name: "Second", frame: CGRect(x: 1440, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: false)
        let geometry = ScreenshotGeometry(display: display, imageWidth: 1440, imageHeight: 900)
        let choice = RequestTier.quick.choice(base: .defaults(for: kind))
        let config = ProviderConfig(kind: kind, model: choice.model, effort: choice.effort)
        let system = SystemPrompt.build(contextNotes: [], displays: [display, second], activeIndex: 0)

        func ask(_ i: Int) async -> String? {
            let r = Self.requests[i]
            let session = SessionFactory.make(config: config, system: system, tools: KitteTools.all)
            do {
                let turn = try await session.send(TurnInput(userText: [SystemPrompt.taskMessage(r.ask, geometry: geometry)], images: [shot]))
                let names = turn.toolCalls.map(\.name)
                return r.tools.isDisjoint(with: names) ? "\(r.ask) -> \(names) \(turn.text)" : nil
            } catch { return "\(r.ask) -> \(error.localizedDescription)" }
        }
        // Five at a time.
        let queues = (0..<5).map { q in
            Task { @MainActor in
                var wrong: [String] = []
                for i in stride(from: q, to: Self.requests.count, by: 5) { if let problem = await ask(i) { wrong.append(problem) } }
                return wrong
            }
        }
        var wrong: [String] = []
        for q in queues { wrong += await q.value }
        print("LIVE \(kind) \(Self.requests.count - wrong.count) of \(Self.requests.count)")
        for w in wrong { print("LIVE \(kind) other: \(w)") }
        #expect(wrong.count <= 2)
    }

    /// With Kitte in English the answers come in English. (The window in the picture is in Hebrew: a question about it may quote it.)
    @Test(arguments: ProviderKind.allCases) func answersInEnglish(kind: ProviderKind) async throws {
        AppLanguage.current = .english
        let choice = RequestTier.quick.choice(base: .defaults(for: kind))
        let display = DisplayInfo(id: 1, name: "Built-in", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: true)
        let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0)
        let shot = try drawnWindow(1440, 900, button: CGRect(x: 1040, y: 742, width: 96, height: 30))
        let geometry = ScreenshotGeometry(display: display, imageWidth: 1440, imageHeight: 900)
        for ask in ["How many days are there in a leap year?", "Give me three short tips for a tidy desk"] {
            let session = SessionFactory.make(config: .init(kind: kind, model: choice.model, effort: choice.effort), system: system, tools: KitteTools.all)
            let turn = try await session.send(TurnInput(userText: [SystemPrompt.taskMessage(ask, geometry: geometry)], images: [shot]))
            let said = turn.text.joined(separator: " ")
            let shown = said + turn.toolCalls.map { "\($0)" }.joined()
            print("LIVE \(kind) says: \(shown.prefix(400))")
            #expect(!shown.unicodeScalars.contains { (0x05D0...0x05EA).contains($0.value) })
        }
    }
}
