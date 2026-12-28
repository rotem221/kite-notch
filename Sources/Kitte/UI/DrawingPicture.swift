import AppKit
import KitteKit
import SwiftUI

/// A drawing as a picture file: on its paper, or see-through when it was
/// drawn right on the screen.
enum DrawingPicture {
    /// For the brain: large enough to see what is wrong, small enough to be quick.
    static func look(_ card: ScreenCard) -> ImagePayload? {
        guard let png = png(card, longSide: 720), let rep = NSBitmapImageRep(data: png) else { return nil }
        return ImagePayload(base64: png.base64EncodedString(), mediaType: "image/png", width: rep.pixelsWide, height: rep.pixelsHigh)
    }

    static func png(_ card: ScreenCard, longSide: Double = 2400) -> Data? {
        guard let picture = card.picture else { return nil }
        let size = card.pictureSize, paper = card.backgroundHex == "none" ? nil : card.backgroundHex ?? "#FFFFFF"
        let margin = paper == nil ? 0 : max(size.width, size.height) * 0.04
        let ink: Color = paper.map { CardView.luminance($0) < 0.5 } == true ? .white : .black
        let view = Canvas { context, _ in
            var ctx = context
            ctx.clip(to: Path(CGRect(origin: .zero, size: size)))
            ctx.scaleBy(x: size.width / picture.box.width, y: size.width / picture.box.width)
            ctx.translateBy(x: -picture.box.minX, y: -picture.box.minY)
            for element in picture.elements { Pen.paint(element, in: ctx, ink: ink) }
        }
            .frame(width: size.width, height: size.height)
            .padding(margin)
            .background(paper.map { Color(hex: $0) } ?? .clear)
            .environment(\.layoutDirection, .leftToRight)
        let renderer = ImageRenderer(content: view)
        renderer.scale = DrawingFile.scale(for: CGSize(width: size.width + 2 * margin, height: size.height + 2 * margin), longSide: longSide)
        renderer.isOpaque = paper != nil
        return renderer.cgImage.flatMap { NSBitmapImageRep(cgImage: $0).representation(using: .png, properties: [:]) }
    }

    static func save(_ card: ScreenCard, name: String?, folder: String?, home: URL = .homeDirectory) -> Result<URL, DrawingFile.SaveError> {
        guard let png = png(card) else { return .failure(.init("The drawing could not be made into a picture.")) }
        do throws(DrawingFile.SaveError) {
            let place = try DrawingFile.folder(folder, home: home)
            let files = FileManager.default
            if folder == nil || place.lastPathComponent == "Kitte" { try? files.createDirectory(at: place, withIntermediateDirectories: true) }
            guard files.fileExists(atPath: place.path) else { return .failure(.init("There is no folder \(DrawingFile.shown(place, home: home)).")) }
            let words = name.flatMap { $0.isEmpty ? nil : $0 } ?? card.text
            let url = DrawingFile.free(DrawingFile.name(words), in: place) { files.fileExists(atPath: $0.path) }
            do { try png.write(to: url, options: .withoutOverwriting) } catch {
                return .failure(.init("Could not save there: \(error.localizedDescription)"))
            }
            return .success(url)
        } catch { return .failure(error) }
    }
}
