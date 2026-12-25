import KitteKit
import SwiftUI
import AppKit

/// Who made Kitte, in the words the settings page and the menu share.
enum About {
    static var made: String { say("נוצר באהבה על ידי רותם, מתוך צורך אמיתי.", "Made with love by Rotem, out of a real need.") }
    static var shared: String { say("פורסם לציבור כקוד פתוח, לשימוש של כולם.", "Released to the public as open source, for everyone.") }
    static let site = URL(string: "https://dnp.co.il")!
    static let siteName = "dnp.co.il"
    static var legal: String { say("© 2026 יוצרי Kitte. רישיון GPL-3.0, בלי אחריות. פרויקט עצמאי, לא של Anthropic,\u{200F} OpenAI או Apple.", "© 2026 the Kitte authors. GPL-3.0, without warranty. An independent project, not of Anthropic, OpenAI or Apple.") }
    /// The license and the notices travel inside the app; the rest is on the site.
    static var papers: [(String, URL)] {
        let page = "https://kitte.app/" + say("he/", "")
        return [(say("רישיון", "License"), Bundle.main.url(forResource: "LICENSE", withExtension: "txt") ?? URL(string: "https://www.gnu.org/licenses/gpl-3.0.html")!),
                (say("קרדיטים", "Credits"), Bundle.main.url(forResource: "CREDITS", withExtension: "txt") ?? URL(string: "https://github.com/\(Updater.repo)/blob/main/docs/CREDITS.md")!),
                (say("הקוד", "Code"), URL(string: "https://github.com/\(Updater.repo)")!),
                (say("תנאי שימוש", "Terms"), URL(string: page + "terms.html")!), (say("פרטיות", "Privacy"), URL(string: page + "privacy.html")!)]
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
        VStack(spacing: 0) {
            Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 96, height: 96).accessibilityHidden(true)
            Text("Kitte").font(.system(size: 26, weight: .bold)).padding(.top, 10)
            Text(say("גרסה \(Updater.shared.version)", "Version \(Updater.shared.version)")).foregroundStyle(.secondary).padding(.top, 2)
            VStack(spacing: 4) {
                Text(About.made).fontWeight(.medium)
                Text(About.shared).foregroundStyle(.secondary)
            }
            .font(.title3).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true).padding(.top, 28)
            Link(About.siteName, destination: About.site).font(.title3).padding(.top, 14).pointerStyle(.link)
            Text(AppLanguage.mark + About.legal).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true).padding(.top, 34)
            HStack(spacing: 16) { ForEach(About.papers, id: \.0) { Link($0.0, destination: $0.1).pointerStyle(.link) } }.font(.callout).padding(.top, 8)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(.horizontal, 30).padding(.bottom, 30)
    }
}
