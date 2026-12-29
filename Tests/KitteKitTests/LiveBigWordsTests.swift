import Foundation
import Testing
@testable import KitteKit

/// "Say hello, big, on the screen": with the real brain of the user's tier,
/// on an empty made-up screen (KITTE_BIG=1, KITTE_LIVE_KIND=codex for Codex).
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_BIG"] != nil))
struct LiveBigWords {
    /// KITTE_BIG=fonts: the same with a font that was asked for.
    static let fonts = ProcessInfo.processInfo.environment["KITTE_BIG"] == "fonts"
    static let asks = fonts ? ["תכתוב לי בגדול על המסך שלום בפונט טיימס ניו רומן", "תראה לי את המילה שלום בכמה פונטים שונים בעברית", "write good morning on the screen in Courier New", "תכתוב על המסך שלום בגופן שבלול הקסם"]
        : ["תגיד לי שלום בגדול על המסך", "תכתוב בגדול על המסך שלום אביב", "תגיד היי בגדול על המסך", "write hello in huge letters on the screen", "תרשום לי באמצע המסך בוקר טוב הכי גדול שאפשר", "תגיד שלום לדנה בגדול על המסך"]

    @Test func areShownBig() async throws {
        let codex = ProcessInfo.processInfo.environment["KITTE_LIVE_KIND"] == "codex"
        let runs = Self.asks.enumerated().map { i, ask in
                Task {
                    var c = ProviderConfig.defaults(for: codex ? .codex : .claudeCode)
                    let tier = RequestTier.classify(ask), choice = tier.choice(base: c)
                    c.model = choice.model; c.effort = choice.effort
                    let screen = BlankScreen()
                    let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [BlankScreen.display], activeIndex: 0), tools: KitteTools.all,
                                                      workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kitte-live-big-\(i)"))
                    let loop = AgentLoop(session: session, screen: screen, input: FakeInput(), delegate: screen, policy: SafetyPolicy())
                    let began = Date()
                    let end = Task { try await Task.sleep(nanoseconds: 60_000_000_000); loop.stop() }
                    let outcome = await loop.run(ask + SpeechIntent.languageHint(ask))
                    end.cancel()
                    let card = screen.words
                    if Self.fonts { print("FONTS", ask, "|", card?.fonts ?? [], "|", card?.blocks.map { $0.font ?? "-" } ?? [], "| drawn:", card?.picture?.elements.compactMap { $0.words?.font } ?? []); return }
                    print(String(format: "BIG %@ %4.1f s", "\(tier)", Date().timeIntervalSince(began)), "size \(card?.fontSize ?? 0) width \(card?.maxWidth ?? 0) place \(card.map { "\($0.placement)" } ?? "-") |", card?.text ?? "NO CARD", "|", ask, "|", outcome)
                    #expect((card?.fontSize ?? 0) >= 90)
                }
        }
        for r in runs { await r.value }
    }
}
