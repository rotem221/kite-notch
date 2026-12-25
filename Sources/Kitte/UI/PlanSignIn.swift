import AppKit
import KitteKit
import SwiftUI

/// Signing in with ChatGPT, from the first-run window or from Settings: the
/// browser opens, and Kitte waits until the person comes back from it.
@MainActor @Observable
final class PlanSignIn {
    private(set) var waiting = false
    private(set) var problem: String?
    @ObservationIgnored private var work: Task<Void, Never>?

    /// (Pressed again: OpenAI's page opens again.)
    func begin(_ plan: ChatGPTPlan = .shared, done: @escaping () -> Void) {
        work?.cancel()
        waiting = true
        problem = nil
        work = Task {
            let told = await plan.signIn { NSWorkspace.shared.open($0) }
            guard !Task.isCancelled else { return }
            waiting = false
            problem = told
            NSApp.activate()
            if told == nil { done() }
        }
    }

    func cancel() {
        work?.cancel()
        work = nil
        waiting = false
        problem = nil
    }
}

/// The plan in Settings: one row, for signing in or for what is in use now.
struct PlanRow: View {
    let model: AppModel
    var plan = ChatGPTPlan.shared
    let changed: () -> Void
    @State private var signIn = PlanSignIn()
    @State private var explain = false
    @State private var leaving = false
    @State private var note: String?

    private static let told = "ChatGPTPlanTold"

    var body: some View {
        Group {
            if signIn.waiting {
                LabeledContent(say("ממשיכים בדפדפן", "Go on in the browser")) {
                    HStack(spacing: 8) {
                        ProgressView().controlSize(.small)
                        Button(say("ביטול", "Cancel")) { signIn.cancel() }
                    }
                }
            } else if plan.isWanted {
                LabeledContent {
                    HStack(spacing: 8) {
                        if plan.isOn { Link(say("ניהול השימוש", "Manage usage"), destination: ChatGPTPlan.usagePage).pointerStyle(.link) } else {
                            Button(say("התחברות מחדש", "Sign In Again"), action: begin)
                        }
                        Button(say("התנתקות", "Sign Out"), action: leave).disabled(leaving)
                    }
                } label: {
                    Text(plan.isOn ? say("בשימוש: מנוי ChatGPT", "Using ChatGPT plan") : say("ההתחברות ל-ChatGPT הסתיימה", "The ChatGPT sign-in has ended"))
                    if let email = plan.email { Text(verbatim: email) }
                }
            } else {
                LabeledContent {
                    Button(say("המשך עם ChatGPT", "Continue with ChatGPT"), action: begin)
                } label: {
                    Text(say("שימוש במנוי ChatGPT שלך", "Use your ChatGPT plan"))
                    Text(say("בלי מפתח, לפי המגבלות של המנוי", "No key; the limits of your plan apply"))
                }
            }
            if let told = signIn.problem ?? note { Text(AppLanguage.mark + told).font(.callout).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true) }
        }
        // (A task that is running keeps what it began with.)
        .disabled(model.isRunning)
        .alert(say("Kitte משתמש במנוי ChatGPT שלך", "You’re using your ChatGPT plan"), isPresented: $explain) {
            Button(say("הבנתי", "Got it")) {}
        } message: { Text(Self.meaning) }
        .onDisappear { signIn.cancel() }
    }

    static var meaning: String {
        say("הבקשות ל-Codex נספרות במנוי שלך, לפי המגבלות שלו. אפשר לראות ולהגביל את השימוש של Kitte בהגדרות של ChatGPT.", "What Kitte asks Codex counts toward your plan and its limits. You can see and limit Kitte’s use in ChatGPT’s settings.")
    }

    private func begin() {
        note = nil
        signIn.begin(plan) {
            explain = !UserDefaults.standard.bool(forKey: Self.told)
            Self.wasTold()
            use()
        }
    }
    /// Shown once, here or at the first run.
    static func wasTold() { UserDefaults.standard.set(true, forKey: told) }

    private func use() {
        model.brainKeyChanged()
        changed()
    }

    private func leave() {
        leaving = true
        Task {
            let confirmed = await plan.signOut()
            leaving = false
            note = confirmed ? nil : say("Kitte מנותק, אבל OpenAI לא אישרה את זה. אפשר לנתק אותו גם בהגדרות של ChatGPT.", "Kitte is signed out, but OpenAI did not confirm it. You can also disconnect it in ChatGPT’s settings.")
            use()
        }
    }
}
