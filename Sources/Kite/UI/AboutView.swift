import KiteKit
import SwiftUI
import AppKit

/// Who made Kite, in the words the settings page and the menu share.
enum About {
    static var made: String { say("נוצר באהבה על ידי רותם, מתוך צורך אמיתי.", "Made with love by Rotem, out of a real need.") }
    static var shared: String { say("פורסם לציבור כקוד פתוח, לשימוש של כולם.", "Released to the public as open source, for everyone.") }
    static let site = URL(string: "https://dnp.co.il")!
    static let siteName = "dnp.co.il"

    /// The panel macOS shows for "About Kite" in the menu, with the same words.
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
            Text("Kite").font(.system(size: 26, weight: .bold)).padding(.top, 10)
            Text(say("גרסה \(Updater.shared.version)", "Version \(Updater.shared.version)")).foregroundStyle(.secondary).padding(.top, 2)
            VStack(spacing: 4) {
                Text(About.made).fontWeight(.medium)
                Text(About.shared).foregroundStyle(.secondary)
            }
            .font(.title3).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true).padding(.top, 28)
            Link(About.siteName, destination: About.site).font(.title3).padding(.top, 14).pointerStyle(.link)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(.horizontal, 30).padding(.bottom, 30)
    }
}
