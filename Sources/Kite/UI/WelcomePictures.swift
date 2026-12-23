import AppKit
import KiteKit
import SwiftUI

/// The pictures of the first-run screens: Kite's own interface, moving
/// (`KiteScene`), and Kite beside the brains to choose from.
struct WelcomePicture: View {
    enum Kind: String, CaseIterable { case talk, work, approve, brain }
    let kind: Kind
    /// The picture of the brains is also where one is chosen.
    var chosen: ProviderKind = .claudeCode
    var choose: (ProviderKind) -> Void = { _ in }
    @Environment(\.accessibilityReduceMotion) private var still

    private static let ink = Color(hex: "#101C35")
    private static let blue = Color(hex: "#6589FF")

    static let size = CGSize(width: 444, height: 277)

    var body: some View {
        switch kind {
        case .talk: KiteScenePlayer(kind: .talk, width: Self.size.width)
        case .work: KiteScenePlayer(kind: .work, width: Self.size.width)
        case .approve: KiteScenePlayer(kind: .approve, width: Self.size.width)
        case .brain:
            ZStack {
                LinearGradient(colors: [Color(hex: "#DDF5FF"), Color(hex: "#B5D8FF"), Self.blue], startPoint: .topLeading, endPoint: .bottomTrailing)
                link
            }
            .frame(width: Self.size.width, height: Self.size.height)
            .clipShape(.rect(cornerRadius: 18, style: .continuous))
            .environment(\.layoutDirection, .leftToRight)
        }
    }

    // MARK: Kite and its brain

    private var link: some View {
        HStack(spacing: 18) {
            KiteShape().fill(Self.ink).frame(width: 74, height: 62)
                .frame(width: 112, height: 112).background(.white.opacity(0.75), in: .rect(cornerRadius: 26, style: .continuous))
                .accessibilityHidden(true)
            TimelineView(.animation(minimumInterval: 1 / 20, paused: still)) { time in
                let now = Int(time.date.timeIntervalSinceReferenceDate * 3) % 3
                HStack(spacing: 6) { ForEach(0..<3, id: \.self) { i in Circle().fill(Self.ink.opacity(i == now ? 0.9 : 0.3)).frame(width: 7, height: 7) } }
            }
            .accessibilityHidden(true)
            VStack(spacing: 12) { ForEach(ProviderKind.allCases, id: \.self, content: tile) }
        }
        .frame(maxHeight: .infinity)
    }

    private func tile(_ kind: ProviderKind) -> some View {
        let on = kind == chosen
        return Button { choose(kind) } label: {
            HStack(spacing: 10) {
                Brand.icon(kind).resizable().scaledToFit().frame(width: 44, height: 44)
                VStack(alignment: .leading, spacing: 1) {
                    Text(Brand.name(kind)).font(.system(size: 17, weight: .semibold))
                    Text(say("מפתח API", "API key")).font(.system(size: 12)).opacity(0.65)
                }
                Spacer(minLength: 0)
            }
            .foregroundStyle(Self.ink)
            .padding(.horizontal, 14)
            .frame(width: 172, height: 78)
            .background(.white.opacity(on ? 0.92 : 0.45), in: .rect(cornerRadius: 22, style: .continuous))
            .overlay { RoundedRectangle(cornerRadius: 22, style: .continuous).strokeBorder(Self.ink, lineWidth: on ? 2.5 : 0) }
            .contentShape(.rect(cornerRadius: 22))
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// How each brain looks. The pictures are the icons of the apps installed on
/// this Mac: Kite does not carry other companies' logos.
enum Brand {
    static func name(_ kind: ProviderKind) -> String { kind == .codex ? "Codex" : "Claude" }
    static func maker(_ kind: ProviderKind) -> String { kind == .codex ? "OpenAI" : "Anthropic" }

    static func icon(_ kind: ProviderKind, size: CGFloat = 64) -> Image {
        let (ids, symbol): ([String], String) = switch kind {
        case .claudeCode: (["com.anthropic.claudefordesktop"], "brain.head.profile")
        case .codex: (["com.openai.codex", "com.openai.chat"], "terminal")
        }
        #if KITE_TEST_HOOKS
        // Pictures for the documents show no company's logo.
        if CommandLine.arguments.contains("--plain-icons") { return Image(systemName: symbol) }
        #endif
        guard let app = ids.lazy.compactMap({ NSWorkspace.shared.urlForApplication(withBundleIdentifier: $0) }).first else { return Image(systemName: symbol) }
        let icon = NSWorkspace.shared.icon(forFile: app.path)
        icon.size = NSSize(width: size, height: size)
        return Image(nsImage: icon)
    }
}
