#if KITTE_TEST_HOOKS
import AppKit
import SwiftUI
import KitteKit

/// `--reel <folder>`: draws the README's animations and pictures, frame by
/// frame, with the app's own shapes and cards on a made-up desktop. Nothing
/// is taken from the screen.
enum Reel {
    static let fps = 15.0

    static func render(to folder: String) {
        // `--only text,tell`: these scenes alone. `--smooth`: twice the frames, for the web page.
        let args = CommandLine.arguments
        let only = args.firstIndex(of: "--only").flatMap { $0 + 1 < args.count ? args[$0 + 1].split(separator: ",").map(String.init) : nil }
        let smooth = args.contains("--smooth"), fps = smooth ? 2 * Self.fps : Self.fps
        for scene in KitteScene.Kind.allCases where only?.contains(scene.rawValue) ?? true {
            let dir = URL(fileURLWithPath: folder).appendingPathComponent(scene.rawValue)
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            for i in 0..<Int(scene.seconds * fps) {
                write(KitteScene(kind: scene, t: Double(i) / fps), scale: smooth ? 2 : 1.5, to: dir.appendingPathComponent(String(format: "%03d.png", i)))
            }
        }
        guard only == nil else { return }
        write(InstallerBackground(), scale: 2, to: URL(fileURLWithPath: folder).appendingPathComponent("installer.png"))
        for dark in [false, true] {
            write(ArchitecturePicture(dark: dark), scale: 2, to: URL(fileURLWithPath: folder).appendingPathComponent("architecture\(dark ? "-dark" : "").png"))
        }
    }

    private static func write(_ view: some View, scale: CGFloat, to url: URL) {
        let r = ImageRenderer(content: view)
        r.scale = scale
        guard let cg = r.cgImage else { return }
        try? NSBitmapImageRep(cgImage: cg).representation(using: .png, properties: [:])?.write(to: url)
    }
}

private let ink = Color(hex: "#101C35")
private let blue = Color(hex: "#3A7BFF")

/// The picture behind the two icons of the disk image (640 x 400 points),
/// in both languages: one installer serves everyone.
/// The Finder draws the icons themselves on top of it.
private struct InstallerBackground: View {
    var body: some View {
        ZStack {
            LinearGradient(colors: [Color(hex: "#F3FAFF"), Color(hex: "#DCEBFF"), Color(hex: "#B9CFFF")], startPoint: .topLeading, endPoint: .bottomTrailing)
            VStack(spacing: 3) {
                Text("\u{200F}גוררים את Kitte לתיקיית היישומים").font(.system(size: 21, weight: .bold))
                Text("Drag Kitte into the Applications folder").font(.system(size: 14, weight: .medium)).opacity(0.7)
            }
            .foregroundStyle(ink).position(x: 320, y: 56)
            Image(systemName: "arrow.right").font(.system(size: 42, weight: .semibold)).foregroundStyle(blue).position(x: 320, y: 170)
        }
        .frame(width: 640, height: 400)
        .environment(\.layoutDirection, .leftToRight)
        .environment(\.colorScheme, .light)
    }
}

/// Who does what, and what leaves the Mac.
struct ArchitecturePicture: View {
    let dark: Bool

    private var fg: Color { dark ? .white : ink }
    private var box: Color { dark ? Color(hex: "#1D2740") : .white }

    var body: some View {
        VStack(spacing: 0) {
            part("person.fill", say("המשתמש", "The person"), [say("מדבר או כותב", "Talks or types"), say("מאשר, מתקן ועוצר", "Approves, corrects, stops")], width: 300)
            arrow(say("בקשה", "Request"), say("תשובה", "Answer"))
            VStack(spacing: 14) {
                Text(AppLanguage.mark + say("Kitte על המק", "Kitte on the Mac")).font(.system(size: 15, weight: .bold)).foregroundStyle(fg.opacity(0.65))
                part("macwindow", say("הממשק", "The interface"), [say("העפיפון בנוטש · כרטיסי תשובה · סמן משלו", "The kite in the notch · answer cards · its own cursor")], width: 560)
                part("arrow.triangle.2.circlepath", say("הליבה", "The core"), [say("לולאה: רואה, מחליט, פועל, בודק", "The loop: see, decide, act, check"), say("בטיחות: מה דורש אישור ומה חסום", "Safety: what needs approval, what is blocked"), say("זיכרון: העדפות ודרכים שעבדו", "Memory: preferences and ways that worked")], width: 560, strong: true)
                HStack(spacing: 14) {
                    part("cursorarrow.rays", say("הידיים", "The hands"), [say("עכבר ומקלדת", "Mouse and keyboard")], width: 177)
                    part("eye.fill", say("העיניים", "The eyes"), [say("צילום מסך וכפתורים", "Screenshot and buttons")], width: 178)
                    part("waveform", say("האוזניים", "The ears"), [say("דיבור לטקסט", "Speech to text")], width: 177)
                }
            }
            .padding(20)
            .background(RoundedRectangle(cornerRadius: 28, style: .continuous).fill(blue.opacity(dark ? 0.14 : 0.09)))
            .overlay(RoundedRectangle(cornerRadius: 28, style: .continuous).strokeBorder(blue.opacity(0.5), lineWidth: 1.5))
            arrow(say("טקסט וצילומי מסך", "Text and screenshots"), say("הצעד הבא", "The next step"))
            part("brain.head.profile.fill", say("המוח", "The brain"), [say("Claude, עם מפתח API", "Claude, with an API key"), say("או Codex, עם מנוי ChatGPT או מפתח API", "or Codex, with a ChatGPT plan or an API key")], width: 380)
        }
        .padding(28)
        .frame(width: 720)
        .background(dark ? Color(hex: "#0D1117") : Color(hex: "#F6FAFF"))
        .environment(\.layoutDirection, AppLanguage.current.direction)
        .environment(\.colorScheme, dark ? .dark : .light)
    }

    private func part(_ symbol: String, _ title: String, _ lines: [String], width: CGFloat, strong: Bool = false) -> some View {
        VStack(spacing: 5) {
            HStack(spacing: 8) {
                Image(systemName: symbol).foregroundStyle(strong ? .white : blue)
                Text(title).fontWeight(.bold)
            }
            .font(.system(size: 18))
            ForEach(lines, id: \.self) { Text(AppLanguage.mark + $0).font(.system(size: 14)).opacity(0.8).multilineTextAlignment(.center) }
        }
        .foregroundStyle(strong ? .white : fg)
        .padding(.vertical, 14)
        .frame(width: width)
        .background(strong ? blue : box, in: .rect(cornerRadius: 18, style: .continuous))
        .shadow(color: ink.opacity(dark ? 0 : 0.1), radius: 8, y: 3)
    }

    private func arrow(_ down: String, _ up: String) -> some View {
        HStack(spacing: 14) {
            Text(down).frame(width: 250, alignment: .trailing)
            Image(systemName: "arrow.down").foregroundStyle(blue)
            Image(systemName: "arrow.up").foregroundStyle(blue)
            Text(up).frame(width: 250, alignment: .leading)
        }
        .font(.system(size: 14, weight: .semibold)).foregroundStyle(fg.opacity(0.75))
        .frame(height: 56)
    }
}
#endif
