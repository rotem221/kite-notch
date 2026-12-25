import SwiftUI

/// Kitte's own buttons in its floating windows. macOS turns its prominent
/// button gray in a window without the keyboard, and these windows never take
/// it: "Approve" then looked just like "Deny".
struct SolidButton: ButtonStyle {
    /// nil: the quiet one beside the main one.
    var fill: Color?
    var wide = false
    @Environment(\.isEnabled) private var on
    @Environment(\.colorSchemeContrast) private var contrast

    static let blue = Color(hex: "#2F6BFF")
    static let red = Color(hex: "#D92D20")

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12, weight: fill == nil ? .medium : .semibold))
            .lineLimit(1)
            .foregroundStyle(fill == nil ? AnyShapeStyle(.primary) : AnyShapeStyle(.white))
            .padding(.horizontal, 13)
            .frame(maxWidth: wide ? .infinity : nil)
            .frame(height: 24)
            .background(fill ?? Color.primary.opacity(contrast == .increased ? 0.28 : 0.14), in: .capsule)
            .contentShape(.capsule)
            .opacity(!on ? 0.4 : configuration.isPressed ? 0.7 : 1)
            .scaleEffect(configuration.isPressed ? 0.97 : 1)
            .animation(.easeOut(duration: 0.1), value: configuration.isPressed)
    }
}

extension View {
    /// A field for typing starts at the side its words are read from, also
    /// when macOS is in another language than Kitte.
    func typedByLanguage() -> some View {
        multilineTextAlignment(strategy: .layoutBased).multilineTextAlignment(.leading)
    }

    /// A small picture that is a button: room to hit it, without moving
    /// anything around it.
    func roomToHit(_ side: CGFloat = 24) -> some View {
        frame(width: side, height: side).contentShape(.rect).padding(-(side - 14) / 2)
    }
}
