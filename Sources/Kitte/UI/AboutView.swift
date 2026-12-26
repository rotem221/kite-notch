import KitteKit
import SwiftUI
import AppKit

/// Who made Kitte, in the words the settings page and the menu share.
enum About {
    static var made: String { say("נוצר באהבה על ידי רותם ועמית דדון, מתוך צורך אמיתי.", "Made with love by Rotem and Amit Dadon, out of a real need.") }
    static var shared: String { say("פורסם לציבור כקוד פתוח, לשימוש של כולם.", "Released to the public as open source, for everyone.") }
    static var wish: String { say("שהמחשב יקשיב לך, ולא להפך.", "So the computer listens to you, and not the other way around.") }
    static var legal: String { say("© 2026 יוצרי Kitte. בלי אחריות. פרויקט עצמאי, לא של Anthropic,\u{200F} OpenAI או Apple.", "© 2026 the Kitte authors. Without warranty. An independent project, not of Anthropic, OpenAI or Apple.") }

    static let site = URL(string: "https://kitte.app")!
    static let siteName = "kitte.app"
    static let makers = URL(string: "https://dnp.co.il")!
    static let makersName = "dnp.co.il"
    private static let code = "https://github.com/rotem221/kite-notch"
    /// The site has the same page in both languages.
    private static func page(_ name: String) -> URL { URL(string: "https://kitte.app/" + say("he/", "") + name)! }

    struct Line: Identifiable {
        let title: String, symbol: String, detail: String, url: URL
        var id: String { symbol }
    }
    static var links: [Line] {
        [Line(title: say("האתר של Kitte", "The Kitte site"), symbol: "globe", detail: siteName, url: page("")),
         Line(title: say("היוצרים", "The makers"), symbol: "person.2", detail: makersName, url: makers),
         Line(title: say("הקוד", "The code"), symbol: "chevron.left.forwardslash.chevron.right", detail: "GitHub", url: URL(string: code)!)]
    }
    /// The license and the notices travel inside the public app; else they are on the web.
    static var papers: [Line] {
        [Line(title: say("רישיון", "License"), symbol: "doc.text", detail: "GPL-3.0", url: Bundle.main.url(forResource: "LICENSE", withExtension: "txt") ?? URL(string: code + "/blob/main/LICENSE")!),
         Line(title: say("קרדיטים", "Credits"), symbol: "star", detail: "", url: Bundle.main.url(forResource: "CREDITS", withExtension: "txt") ?? URL(string: code + "/blob/main/docs/CREDITS.md")!),
         Line(title: say("תנאי שימוש", "Terms"), symbol: "checkmark.seal", detail: "", url: page("terms.html")),
         Line(title: say("פרטיות", "Privacy"), symbol: "lock", detail: "", url: page("privacy.html"))]
    }

    /// The panel macOS shows for "About Kitte" in the menu, with the same words.
    static func showPanel() {
        let center = NSMutableParagraphStyle()
        center.alignment = .center
        let font = NSFont.systemFont(ofSize: 12)
        let words = NSMutableAttributedString(string: made + "\n" + shared + "\n", attributes: [.font: font, .foregroundColor: NSColor.labelColor, .paragraphStyle: center])
        words.append(NSAttributedString(string: siteName, attributes: [.font: font, .link: site, .paragraphStyle: center]))
        NSApp.activate()
        NSApp.orderFrontStandardAboutPanel(options: [.credits: words])
    }
}

/// The About page in Settings.
struct AboutView: View {
    var body: some View {
        Form {
            Section {
                VStack(spacing: 0) {
                    Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 64, height: 64).accessibilityHidden(true)
                    Text("Kitte").font(.system(size: 24, weight: .bold)).padding(.top, 6)
                    Text(say("גרסה \(Updater.shared.version)", "Version \(Updater.shared.version)")).foregroundStyle(.secondary).padding(.top, 1)
                    Text(About.made).fontWeight(.medium).padding(.top, 10)
                    Text(About.wish).foregroundStyle(.secondary).padding(.top, 3)
                }
                .multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity)
                .listRowBackground(Color.clear)
            }
            Section { ForEach(About.links) { row($0) } }
            Section { ForEach(About.papers) { row($0) } } footer: {
                VStack(spacing: 2) {
                    Text(About.shared)
                    Text(AppLanguage.mark + About.legal)
                }
                .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center).frame(maxWidth: .infinity).padding(.top, 4)
            }
        }
        .formStyle(.grouped)
    }

    private func row(_ line: About.Line) -> some View {
        Link(destination: line.url) {
            HStack(spacing: 8) {
                Image(systemName: line.symbol).foregroundStyle(.secondary).frame(width: 20)
                Text(line.title).foregroundStyle(.primary)
                Spacer()
                Text(verbatim: line.detail).foregroundStyle(.secondary)
                Image(systemName: "arrow.up.forward").font(.caption.weight(.semibold)).foregroundStyle(.tertiary)
            }
            .contentShape(.rect)
        }
        .buttonStyle(.plain).pointerStyle(.link)
    }
}
