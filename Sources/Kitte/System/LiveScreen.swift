import CoreGraphics
import CoreImage
import CoreMedia
import Foundation
import ScreenCaptureKit
import KitteKit

/// A live video view of one display (ScreenCaptureKit stream, a few frames a
/// second, Kitte's own windows excluded). ScreenCaptureKit only delivers a
/// new frame when something on the screen changed, so the stream doubles as a
/// change detector:
/// - the newest frame is handed to the model at once instead of taking a
///   fresh screenshot (no capture delay),
/// - after an action the agent waits for the screen to react and settle
///   instead of a fixed pause.
final class LiveScreen {
    /// Frames and changes, shared with the stream's background queue.
    nonisolated final class FrameBox: @unchecked Sendable {
        private let lock = NSLock()
        /// The newest frame as it came; a picture is made of it only when one is needed.
        private var pixels: CVPixelBuffer?
        private var image: CGImage?
        private let context = CIContext(options: [.cacheIntermediates: false])
        private var imageTime: Date = .distantPast
        private var grid: LumaGrid?
        private var log = ChangeLog()

        func put(_ pixels: CVPixelBuffer, grid: LumaGrid?, at time: Date) {
            lock.lock(); defer { lock.unlock() }
            self.pixels = pixels
            image = nil
            imageTime = time
            if let grid, let previous = self.grid {
                if let rect = LumaGrid.changedRect(previous, grid) { log.add(rect, at: time) }
            } else {
                log.add(CGRect(x: 0, y: 0, width: 1, height: 1), at: time)
            }
            if let grid { self.grid = grid }
        }

        var latest: (image: CGImage, time: Date)? {
            lock.lock(); defer { lock.unlock() }
            if image == nil, let pixels {
                let ci = CIImage(cvPixelBuffer: pixels)
                image = context.createCGImage(ci, from: ci.extent)
            }
            return image.map { ($0, imageTime) }
        }

        /// Latest change touching `region` (normalized to the display), or anywhere.
        func lastChange(in region: CGRect? = nil, area: Double = 0) -> Date {
            lock.lock(); defer { lock.unlock() }
            return log.lastChange(in: region, area: area)
        }

        func reset() {
            lock.lock(); defer { lock.unlock() }
            image = nil
            pixels = nil
            imageTime = .distantPast
            grid = nil
            log.reset()
        }
    }

    private nonisolated final class Output: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
        let box: FrameBox
        var onStop: (@Sendable () -> Void)?
        init(box: FrameBox) { self.box = box }

        func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
            guard type == .screen, sampleBuffer.isValid,
                  let attachments = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]],
                  let raw = attachments.first?[.status] as? Int,
                  SCFrameStatus(rawValue: raw) == .complete,
                  let pixels = sampleBuffer.imageBuffer else { return }
            let grid = Self.grid(pixels)
            box.put(pixels, grid: grid, at: Date())
        }

        /// 96×60 brightness samples of a BGRA frame.
        static func grid(_ pixels: CVPixelBuffer, cols: Int = 96, rows: Int = 60) -> LumaGrid? {
            guard CVPixelBufferGetPixelFormatType(pixels) == kCVPixelFormatType_32BGRA else { return nil }
            CVPixelBufferLockBaseAddress(pixels, .readOnly)
            defer { CVPixelBufferUnlockBaseAddress(pixels, .readOnly) }
            guard let base = CVPixelBufferGetBaseAddress(pixels) else { return nil }
            let w = CVPixelBufferGetWidth(pixels), h = CVPixelBufferGetHeight(pixels)
            let stride = CVPixelBufferGetBytesPerRow(pixels)
            let bytes = base.assumingMemoryBound(to: UInt8.self)
            var values = [UInt8](repeating: 0, count: cols * rows)
            for r in 0..<rows {
                let y = min(h - 1, (2 * r + 1) * h / (2 * rows))
                for c in 0..<cols {
                    let x = min(w - 1, (2 * c + 1) * w / (2 * cols))
                    let p = bytes + y * stride + x * 4
                    let luma = (Int(p[2]) * 77 + Int(p[1]) * 150 + Int(p[0]) * 29) >> 8
                    values[r * cols + c] = UInt8(luma)
                }
            }
            return LumaGrid(cols: cols, rows: rows, values: values)
        }

        func stream(_ stream: SCStream, didStopWithError error: Error) {
            onStop?()
        }
    }

    let box = FrameBox()
    private(set) var display: DisplayInfo?
    private var stream: SCStream?
    private var output: Output?
    private let queue = DispatchQueue(label: "Kitte.LiveScreen", qos: .userInteractive)

    var isRunning: Bool { stream != nil }

    /// Starts (or moves) the live view to `display`, sized like the model's screenshots.
    /// The frame size the stream was started for (a new size restarts it).
    private var streamLimits: ImageLimits?

    func start(display: DisplayInfo, limits: ImageLimits, fps: Double = 15) async {
        // A running view that is at least as large serves as is (scaled down).
        if self.display == display, stream != nil, let streamLimits,
           streamLimits == limits || Self.width(display, streamLimits) >= Self.width(display, limits) { return }
        await stop()
        streamLimits = limits
        guard CGPreflightScreenCaptureAccess() else { return }
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
            guard let scDisplay = content.displays.first(where: { $0.displayID == display.id }) else { return }
            let me = Bundle.main.bundleIdentifier
            let own = content.applications.filter { $0.bundleIdentifier == me || $0.processID == ProcessInfo.processInfo.processIdentifier }
            let filter = SCContentFilter(display: scDisplay, excludingApplications: own, exceptingWindows: [])
            let size = ScreenshotSizing.fit(width: display.pixelWidth, height: display.pixelHeight, limits: limits)
            let config = SCStreamConfiguration()
            config.width = size.width
            config.height = size.height
            config.minimumFrameInterval = CMTime(value: 1, timescale: CMTimeScale(max(1, fps)))
            config.queueDepth = 5 // (the newest one is kept)
            // The user's pointer jumps back after every click: leave it out, so
            // a new frame means the content changed.
            config.showsCursor = false
            config.capturesAudio = false
            config.pixelFormat = kCVPixelFormatType_32BGRA

            box.reset()
            let output = Output(box: box)
            let stream = SCStream(filter: filter, configuration: config, delegate: output)
            try stream.addStreamOutput(output, type: .screen, sampleHandlerQueue: queue)
            try await stream.startCapture()
            output.onStop = { [weak self] in
                Task { @MainActor in self?.stream = nil; self?.display = nil }
            }
            self.output = output
            self.stream = stream
            self.display = display
        } catch {
            stream = nil
            self.display = nil
        }
    }

    private static func width(_ d: DisplayInfo, _ limits: ImageLimits) -> Int {
        ScreenshotSizing.fit(width: d.pixelWidth, height: d.pixelHeight, limits: limits).width
    }

    func stop() async {
        guard let stream else { return }
        self.stream = nil
        display = nil
        output = nil
        box.reset()
        try? await stream.stopCapture()
        // (Unless a new view started meanwhile: its frames stay.)
        if self.stream == nil { box.reset() }
    }

    /// The newest frame of `display`, if the screen has been quiet for at
    /// least `quiet` seconds. The stream sends nothing while the screen is
    /// still, so an older frame is still the current picture while it runs.
    func frame(for display: DisplayInfo, focus: CGRect? = nil, quiet: Double = 0.12) -> CGImage? {
        guard isRunning, self.display == display, let latest = box.latest else { return nil }
        let region = focus.map { ChangeLog.normalize($0, in: display.frame) }
        guard Date().timeIntervalSince(box.lastChange(in: region)) >= quiet else { return nil }
        return latest.image
    }

    /// Waits for the screen to react to an action that ran at `start`:
    /// returns once it changed and then stayed quiet for `quiet` seconds, or
    /// once nothing changed for `idle` seconds, or after `maximum`.
    /// Returns whether the screen changed.
    /// `focus` (global points) limits this to changes there, so motion in
    /// other windows does not keep the agent waiting.
    @discardableResult
    func settle(since start: Date, focus: CGRect? = nil, quiet: Double = 0.2, idle: Double = 0.6, maximum: Double = 2.0) async -> Bool {
        guard isRunning, let display else { return false }
        let region = focus.map { ChangeLog.normalize($0, in: display.frame) }
        while true {
            let last = box.lastChange(in: region)
            if let done = ScreenSettling.settled(now: Date(), start: start, lastChange: last, quiet: quiet, idle: idle, maximum: maximum) { return done }
            try? await Task.sleep(nanoseconds: UInt64(min(0.04, quiet / 4) * 1e9))
            if Task.isCancelled { return last > start }
        }
    }
}
