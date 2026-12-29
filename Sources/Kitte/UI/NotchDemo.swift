#if KITTE_TEST_HOOKS
import AppKit
import KitteKit
import SwiftUI

/// `--notch-demo <folder>`: every state of the notch and every message under
/// it, drawn to files (made-up words, nothing from the screen).
enum NotchDemo {
    /// `--no-notch`: as on a Mac or a screen without one.
    private static let size = CommandLine.arguments.contains("--no-notch") ? NotchSize.none : NotchSize(width: 185, height: 32, real: true)
    /// Arriving and leaving, one picture per moment, and how wide the island
    /// was. Leaving runs the way it does while macOS waits for Kitte to quit.
    private static func motion(to folder: String) {
        let model = AppModel()
        model.settings.notchLook = "black"
        model.pillAsKitte = true
        let state = NotchState()
        state.notch = size
        let host = NSHostingView(rootView: NotchView(model: model, state: state).inLanguage(of: model)
            .background(LinearGradient(colors: [Color(hex: "#7FA6D9"), Color(hex: "#C9D8EC")], startPoint: .top, endPoint: .bottom)))
        host.safeAreaRegions = []
        host.frame = NSRect(origin: .zero, size: BubbleController.canvas)
        let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = host
        host.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.5))
        let area = NSRect(x: 130, y: 0, width: 360, height: 90)
        var trace = ""
        for (name, motion, mode) in [("open", NotchMotion.arriving, RunLoop.Mode.default), ("close", .leaving, .modalPanel)] {
            let start = Date()
            state.pulse = NotchPulse(motion: motion, start: start)
            model.pillAsKitte = motion == .leaving
            var i = 0
            while Date().timeIntervalSince(start) < motion.length + 0.1 {
                RunLoop.main.run(mode: mode, before: Date().addingTimeInterval(0.01))
                let t = Date().timeIntervalSince(start)
                guard t >= Double(i) * (motion == .arriving ? 0.12 : 0.06) else { continue }
                trace += String(format: "%@ %.2f width %.0f\n", name, t, state.islandRect.width)
                if let rep = host.bitmapImageRepForCachingDisplay(in: area) {
                    host.cacheDisplay(in: area, to: rep)
                    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: folder).appendingPathComponent(String(format: "motion-%@-%02d.png", name, i)))
                }
                i += 1
            }
            state.pulse = nil
        }
        try? trace.write(toFile: folder + "/motion.txt", atomically: true, encoding: .utf8)
    }

    static func render(to folder: String) {
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        let english = CommandLine.arguments.contains("--english")
        func shot(_ name: String, hover: Bool = false, _ set: (AppModel) -> Void) {
            let model = AppModel()
            model.settings.language = english ? .english : .hebrew
            model.settings.notchLook = "black"
            set(model)
            let state = NotchState()
            state.notch = size
            state.hover = hover
            let view = NotchView(model: model, state: state).inLanguage(of: model)
                .background(LinearGradient(colors: [Color(hex: "#7FA6D9"), Color(hex: "#C9D8EC")], startPoint: .top, endPoint: .bottom))
            let host = NSHostingView(rootView: view)
            host.safeAreaRegions = []
            host.frame = NSRect(origin: .zero, size: BubbleController.canvas)
            let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
            window.contentView = host
            host.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(0.7))
            guard let rep = host.bitmapImageRepForCachingDisplay(in: NSRect(x: 100, y: 0, width: 420, height: 190)) else { return }
            host.cacheDisplay(in: NSRect(x: 100, y: 0, width: 420, height: 190), to: rep)
            try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: folder).appendingPathComponent(name + ".png"))
        }
        motion(to: folder)
        func running(_ model: AppModel) { model.isRunning = true; model.phase = .acting }
        shot("01-quiet") { _ in }
        shot("02-pointer-over", hover: true) { _ in }
        shot("03-listening") { $0.bubbleLine = AppModel.greeting }
        shot("04-on-it") { running($0) }
        shot("05-step") { running($0); $0.hearing = true }
        shot("06-adjusting") { running($0); $0.correcting = true }
        shot("06b-stopping") { running($0); $0.handsHeld = true }
        shot("06c-learning") { $0.teaching = true }
        shot("07-yielding") { running($0); $0.userYielding = true }
        shot("08-paused") { running($0); $0.isPaused = true }
        shot("09-approve") {
            running($0)
            $0.pendingConfirmation = ConfirmationRequest(title: say("שליחת הודעה לדנה", "Send a message to Dana"), detail: "", reasons: [SafetyPolicy.commitReason(say("שלח", "Send")) ?? ""], risk: .sensitive, source: .policy)
        }
        shot("10-approve-dangerous") {
            running($0)
            $0.pendingConfirmation = ConfirmationRequest(title: say("להריץ במסוף: rm -rf ~/Demo", "Run in Terminal: rm -rf ~/Demo"), detail: "", reasons: [say("מחיקת קבצים במסוף (rm)", "Deletes files in Terminal (rm)")], risk: .dangerous, source: .policy)
        }
        shot("11-question") { running($0); $0.pendingQuestion = "?" }
        shot("12-for-me") { $0.pendingMaybe = say("תפתח את המצגת של מחר", "open tomorrow’s slides") }
        shot("13-typing") { $0.bubbleExpanded = true }
        shot("14-typing-while-working") { running($0); $0.bubbleExpanded = true }
        shot("15-done") { $0.bubbleLine = say("סיימתי", "Done") }
        shot("16-short-answer") { $0.bubbleLine = say("פגישה אחת היום, בשעה 15:00 עם דנה", "One meeting today, at 3 PM with Dana") }
        shot("17-stopped") { $0.bubbleLine = say("נעצר", "Stopped") }
        shot("18-microphone-off") { $0.bubbleLine = say("המיקרופון כבוי · לחיצה על העפיפון מפעילה", "The microphone is off · click the kite to turn it on") }
        shot("19-not-looking") { $0.bubbleLine = say("לא מסתכל על המסך · אמור ״אפשר להסתכל״", "Not looking at the screen · say “you can look”") }
        shot("20-password") { $0.bubbleLine = say("שדה סיסמה · Kitte לא מסתכל ולא מקשיב", "Password field · Kitte is not looking or listening") }
        shot("21-locked") { $0.bubbleLine = say("המסך נעול", "The screen is locked") }
        shot("22-usage-over") { $0.bubbleLine = "⚠︎ " + say("נגמר השימוש ב-Codex לעת עתה. אפשר לחכות לאיפוס או לבחור מוח אחר בהגדרות.", "Codex usage has run out for now. Wait for it to reset, or choose another brain in Settings.") }
        shot("23-no-answer") { $0.bubbleLine = "⚠︎ " + (ProviderError.silent(minutes: 5).errorDescription ?? "") }
        shot("24-permissions") { $0.bubbleLine = "⚠︎ " + say("אין הרשאת הקלטת מסך. אשר את Kitte בהגדרות המערכת › פרטיות ואבטחה › הקלטת מסך ושמע.", "No Screen Recording permission. Allow Kitte in System Settings › Privacy & Security › Screen & System Audio Recording.") }
        shot("25-long-answer") { $0.bubbleLine = say("המסמך נשמר בתיקיית המסמכים בשם \"סיכום\", ונשלח עותק לתיקייה המשותפת", "The document is saved in Documents as “Summary”, with a copy in the shared folder") }
    }
}
#endif
