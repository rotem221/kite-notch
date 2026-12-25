import AppKit
import CoreGraphics
import ImageIO
import ScreenCaptureKit
import KitteKit
import UniformTypeIdentifiers

enum CaptureError: LocalizedError {
    case noPermission
    case displayNotFound
    case encodeFailed
    case notLooking

    var errorDescription: String? {
        switch self {
        case .noPermission: return say("אין הרשאת הקלטת מסך. אשר את Kitte בהגדרות המערכת › פרטיות ואבטחה › הקלטת מסך ושמע.", "No Screen Recording permission. Allow Kitte in System Settings › Privacy & Security › Screen & System Audio Recording.")
        case .displayNotFound: return say("המסך לא נמצא (אולי נותק).", "The display was not found (maybe it was disconnected).")
        case .notLooking: return say("לא מסתכל על המסך", "Not looking at the screen")
        case .encodeFailed: return say("קידוד צילום המסך נכשל.", "Could not encode the screenshot.")
        }
    }
}

/// Screenshots through ScreenCaptureKit. Kitte's own windows (panel,
/// overlay) are excluded, so the model sees the user's work, not the assistant.
final class ScreenCapturer: ScreenProvider {
    var jpegQuality: Double = 0.8
    /// When set and running on the display, its newest frame is used instead
    /// of a new screenshot, and actions wait for the screen to settle.
    var live: LiveScreen?
    /// False while the user asked not to look: no picture is taken, and a task
    /// that needs one waits.
    var mayLook: () -> Bool = { true }

    /// A picture that is still wanted when it is ready; one taken just before
    /// the user asked not to look is thrown away.
    private func looking(_ take: () async throws -> ImagePayload) async throws -> ImagePayload {
        while true {
            while !mayLook() { try await Task.sleep(nanoseconds: 200_000_000) }
            let picture = try await take()
            if mayLook() { return picture }
        }
    }
    /// Frames served from the live view (for the self-test and logs).
    private(set) var liveFramesUsed = 0
    /// Where the latest action happened (global points): the window it hit,
    /// or nil for the whole screen. Settling only watches this area.
    var focus: CGRect?

    /// The latest action, and until when the screen was watched after it.
    private var actionAt: Date?
    private var watchedUntil: Date?

    func waitForScreen(since start: Date, minimum: Double) async -> Bool? {
        await waitForScreen(since: start, minimum: minimum, idle: 0.6)
    }
    func waitForScreen(since start: Date, minimum: Double, idle: Double) async -> Bool? {
        await waitForScreen(since: start, minimum: minimum, idle: idle, quiet: 0.2)
    }

    func waitForScreen(since start: Date, minimum: Double, idle: Double, quiet: Double) async -> Bool? {
        guard let live, live.isRunning else {
            if minimum > 0 { try? await Task.sleep(nanoseconds: UInt64(minimum * 1_000_000_000)) }
            return nil
        }
        // A short floor so the event reaches the app before we look.
        try? await Task.sleep(nanoseconds: UInt64(min(0.06, quiet) * 1e9))
        let changed = await live.settle(since: start, focus: focus, quiet: quiet, idle: idle)
        actionAt = start
        watchedUntil = Date()
        return changed
    }

    func waitUntilQuiet(maximum: Double) async -> Bool {
        guard let live, live.isRunning else {
            if maximum > 0 { try? await Task.sleep(nanoseconds: UInt64(maximum * 1_000_000_000)) }
            return false
        }
        // Still for half a second (or nothing moving at all): loaded.
        let from = ScreenSettling.waitCounts(from: Date(), maximum: maximum, actionAt: actionAt, watchedUntil: watchedUntil)
        let passed = Date().timeIntervalSince(from)
        _ = await live.settle(since: from, focus: nil, quiet: 0.5, idle: 0.5, maximum: passed + maximum)
        if from == actionAt { watchedUntil = Date() }
        return true
    }

    func displays() async throws -> [DisplayInfo] {
        Self.currentDisplays()
    }

    static func currentDisplays() -> [DisplayInfo] {
        var count: UInt32 = 0
        CGGetActiveDisplayList(0, nil, &count)
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        CGGetActiveDisplayList(count, &ids, &count)
        let screens = NSScreen.screens
        return ids.prefix(Int(count)).map { id in
            let screen = screens.first { ($0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value == id }
            let bounds = CGDisplayBounds(id)
            let mode = CGDisplayCopyDisplayMode(id)
            let scale = screen?.backingScaleFactor ?? (mode.map { Double($0.pixelWidth) / max(1, Double($0.width)) } ?? 1)
            return DisplayInfo(
                id: id,
                name: screen?.localizedName ?? "Display \(id)",
                frame: bounds,
                scaleFactor: scale,
                isMain: CGDisplayIsMain(id) != 0
            )
        }
    }

    private func filter(for display: DisplayInfo) async throws -> (SCContentFilter, SCDisplay) {
        guard CGPreflightScreenCaptureAccess() else { throw CaptureError.noPermission }
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        guard let scDisplay = content.displays.first(where: { $0.displayID == display.id }) else {
            throw CaptureError.displayNotFound
        }
        let me = Bundle.main.bundleIdentifier
        let ownApps = content.applications.filter { $0.bundleIdentifier == me || $0.processID == ProcessInfo.processInfo.processIdentifier }
        return (SCContentFilter(display: scDisplay, excludingApplications: ownApps, exceptingWindows: []), scDisplay)
    }

    func capture(display: DisplayInfo, limits: ImageLimits, marks: [Annotation]) async throws -> ImagePayload {
        try await looking { try await take(display: display, limits: limits, marks: marks) }
    }

    private func take(display: DisplayInfo, limits: ImageLimits, marks: [Annotation]) async throws -> ImagePayload {
        let size = ScreenshotSizing.fit(width: display.pixelWidth, height: display.pixelHeight, limits: limits)
        if let full = live?.frame(for: display, focus: focus), let frame = Self.scaled(full, to: size) {
            liveFramesUsed += 1
            let final = marks.isEmpty ? frame : Self.draw(marks: marks, on: frame, display: display) ?? frame
            return try encode(final)
        }
        let (filter, _) = try await filter(for: display)
        let config = SCStreamConfiguration()
        config.width = size.width
        config.height = size.height
        config.showsCursor = true
        config.capturesAudio = false
        let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        let final = marks.isEmpty ? image : Self.draw(marks: marks, on: image, display: display) ?? image
        return try encode(final)
    }

    func captureRegion(_ rect: CGRect, display: DisplayInfo, limits: ImageLimits) async throws -> ImagePayload {
        try await looking { try await takeRegion(rect, display: display, limits: limits) }
    }

    private func takeRegion(_ rect: CGRect, display: DisplayInfo, limits: ImageLimits) async throws -> ImagePayload {
        let (filter, _) = try await filter(for: display)
        // sourceRect is in the display's own point space.
        let local = rect.offsetBy(dx: -display.frame.minX, dy: -display.frame.minY)
        let pxW = Int(local.width * display.scaleFactor), pxH = Int(local.height * display.scaleFactor)
        let size = ScreenshotSizing.fit(width: max(1, pxW), height: max(1, pxH), limits: limits)
        let config = SCStreamConfiguration()
        config.sourceRect = local
        config.width = size.width
        config.height = size.height
        config.showsCursor = false
        let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        return try encode(image)
    }

    /// A screen area (global points) at full resolution, without Kitte's own windows.
    func captureImage(_ rect: CGRect) async throws -> CGImage {
        guard mayLook() else { throw CaptureError.notLooking }
        let all = Self.currentDisplays()
        let mid = CGPoint(x: rect.midX, y: rect.midY)
        guard let display = all.first(where: { $0.frame.contains(mid) }) ?? all.first else { throw CaptureError.displayNotFound }
        let (filter, _) = try await filter(for: display)
        let local = rect.intersection(display.frame).offsetBy(dx: -display.frame.minX, dy: -display.frame.minY)
        let config = SCStreamConfiguration()
        config.sourceRect = local
        config.width = max(1, Int(local.width * display.scaleFactor))
        config.height = max(1, Int(local.height * display.scaleFactor))
        config.showsCursor = false
        return try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
    }

    /// The live frame at the size the model gets; nil when it is too small.
    static func scaled(_ image: CGImage, to size: (width: Int, height: Int)) -> CGImage? {
        if image.width == size.width, image.height == size.height { return image }
        guard image.width > size.width, image.height > size.height,
              let ctx = CGContext(data: nil, width: size.width, height: size.height, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: image.colorSpace ?? CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue) else { return nil }
        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: size.width, height: size.height))
        return ctx.makeImage()
    }

    private func encode(_ image: CGImage) throws -> ImagePayload { try Self.encode(image, quality: jpegQuality) }

    static func encode(_ image: CGImage, quality: Double) throws -> ImagePayload {
        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(data, UTType.jpeg.identifier as CFString, 1, nil) else {
            throw CaptureError.encodeFailed
        }
        CGImageDestinationAddImage(dest, image, [kCGImageDestinationLossyCompressionQuality: quality] as CFDictionary)
        guard CGImageDestinationFinalize(dest) else { throw CaptureError.encodeFailed }
        return ImagePayload(base64: (data as Data).base64EncodedString(), mediaType: "image/jpeg", width: image.width, height: image.height)
    }

    /// Draws the user's on-screen marks into the screenshot so the model sees
    /// what the user circled or wrote.
    static func draw(marks: [Annotation], on image: CGImage, display: DisplayInfo) -> CGImage? {
        let w = image.width, h = image.height
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue) else { return nil }
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        let sx = Double(w) / display.frame.width, sy = Double(h) / display.frame.height
        // Global top-left points -> bitmap bottom-left pixels.
        func p(_ g: CGPoint) -> CGPoint {
            CGPoint(x: (g.x - display.frame.minX) * sx, y: Double(h) - (g.y - display.frame.minY) * sy)
        }
        ctx.setStrokeColor(CGColor(red: 1, green: 0.1, blue: 0.6, alpha: 1))
        ctx.setLineWidth(max(3, 3 * sx))
        ctx.setLineCap(.round)
        ctx.setLineJoin(.round)
        for m in marks {
            switch m.kind {
            case .freehand, .arrow:
                guard let first = m.points.first else { continue }
                ctx.beginPath()
                ctx.move(to: p(first))
                m.points.dropFirst().forEach { ctx.addLine(to: p($0)) }
                ctx.strokePath()
            case .rect, .highlight:
                guard m.points.count >= 2 else { continue }
                let a = p(m.points[0]), b = p(m.points[1])
                ctx.stroke(CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y)))
            case .circle:
                guard m.points.count >= 2 else { continue }
                let a = p(m.points[0]), b = p(m.points[1])
                ctx.strokeEllipse(in: CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y)))
            case .text:
                guard let anchor = m.points.first, let text = m.text, !text.isEmpty else { continue }
                let attr = NSAttributedString(string: text, attributes: [
                    .font: NSFont.boldSystemFont(ofSize: 18 * sx),
                    .foregroundColor: NSColor(red: 1, green: 0.1, blue: 0.6, alpha: 1),
                    .backgroundColor: NSColor.white.withAlphaComponent(0.85),
                ])
                let line = CTLineCreateWithAttributedString(attr)
                let pos = p(anchor)
                ctx.textPosition = CGPoint(x: pos.x, y: pos.y - 18 * sx)
                CTLineDraw(line, ctx)
            }
        }
        return ctx.makeImage()
    }
}
