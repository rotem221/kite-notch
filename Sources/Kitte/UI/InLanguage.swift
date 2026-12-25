import KitteKit
import SwiftUI

extension AppLanguage {
    var direction: LayoutDirection { self == .hebrew ? .rightToLeft : .leftToRight }
}

/// The root of each window: laid out in Kitte's language, and drawn anew when
/// the person chooses the other one.
private struct InLanguage: ViewModifier {
    let model: AppModel
    func body(content: Content) -> some View {
        content.id(model.settings.language).environment(\.layoutDirection, model.settings.language.direction)
    }
}

extension View {
    func inLanguage(of model: AppModel) -> some View { modifier(InLanguage(model: model)) }
}
