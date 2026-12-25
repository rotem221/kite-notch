import AppKit
import CoreGraphics
import ScreenCaptureKit
import KitteKit

/// "תגיד לי כש…": looks at a place on the screen every couple of seconds, on
/// this Mac, and asks the brain only about a picture that is new. The window
/// is captured by itself, so other windows may cover it. Nothing here runs
/// when nothing is being watched.
final class ScreenWatcher {
    enum Ending { case happened(String), windowClosed, timeUp }

    /// Told when it is over (the watch is already gone).
    var onEnd: ((ScreenWatch, Ending) -> Void)?
    /// The thing itself is no longer shown there (said once).
    var onOutOfSight: ((ScreenWatch) -> Void)?
    /// Not looking now: a password field, a locked screen.
    var mayLook: (() -> Bool)?
    var config: (() -> ProviderConfig)?

    private(set) var watches: [ScreenWatch] = []
    private var tasks: [Int: Task<Void, Never>] = [:]
    private var count = 0

    /// Where to look: one window, or a place on a display (menu bar, desktop).
    private struct Place {
        var window: CGWindowID?
        var filter: SCContentFilter
        /// In the filter's own points.
        var rect: CGRect
        var scale: Double
    }

    /// Nil when it began, else why not.
    func start(event: String, title: String, region: CGRect?, minutes: Double?, window: CGWindowID? = nil) async -> String? {
        guard watches.count < ScreenWatch.maxAtOnce else { return "Already watching \(ScreenWatch.maxAtOnce) things (\(watches.map(\.title).joined(separator: ", "))): stop them first." }
        guard let place = try? await find(region, window: window) else { return "There is no window there to watch." }
        guard let grid = try? await small(place), let picture = try? await full(place) else { return "Could not look at that place." }
        count += 1
        let watch = ScreenWatch(id: count, event: event, title: title.isEmpty ? String(event.prefix(40)) : title, region: region, minutes: minutes)
        watches.append(watch)
        VoiceLog.write("watching the screen (\(watches.count) now)")
        tasks[watch.id] = Task { [weak self] in await self?.run(watch, place, grid, picture) }
        return nil
    }

    func stopAll() {
        guard !watches.isEmpty else { return }
        VoiceLog.write("stopped watching the screen")
        tasks.values.forEach { $0.cancel() }
        tasks = [:]
        watches = []
    }

    private func end(_ watch: ScreenWatch, _ how: Ending) {
        guard watches.contains(where: { $0.id == watch.id }) else { return }
        watches.removeAll { $0.id == watch.id }
        tasks[watch.id] = nil
        onEnd?(watch, how)
    }

    private func run(_ watch: ScreenWatch, _ first: Place, _ grid: LumaGrid, _ before: ImagePayload) async {
        var pace = WatchPace(start: grid)
        var place = first
        var looks = 0, asks = 0, misses = 0, toldGone = false
        let began = Date()
        if mayLook?() != false, let config = config?() {
            let reply = await TextModel.complete(config: config, system: ScreenWatch.system, prompt: watch.firstPrompt(language: AppLanguage.current),
                                                 images: [before], keepReady: false, timeout: 20)
            guard !Task.isCancelled else { return }
            if case .happened(let what) = ScreenWatch.parse(reply) {
                VoiceLog.write("watched event had already happened")
                return end(watch, .happened(what))
            }
        }
        while !Task.isCancelled {
            // Every two seconds; after ten quiet minutes, every four.
            let slow = Date().timeIntervalSince(began) > 600
            try? await Task.sleep(for: .seconds(slow ? 4 : 2), tolerance: .seconds(0.7))
            guard !Task.isCancelled else { return }
            guard Date() < watch.until else { return end(watch, .timeUp) }
            guard mayLook?() != false else { continue }
            if let id = place.window, !Self.exists(id) { return end(watch, .windowClosed) }
            guard let now = try? await small(place) else {
                misses += 1
                // The window was resized or moved to another display.
                if let again = try? await find(watch.region, window: place.window) { place = again }
                if misses > 150 { return end(watch, .windowClosed) }
                continue
            }
            misses = 0
            looks += 1
            guard pace.look(now), let picture = try? await full(place), let config = config?() else { continue }
            asks += 1
            let reply = await TextModel.complete(config: config, system: ScreenWatch.system, prompt: watch.prompt(language: AppLanguage.current),
                                                 images: [before, picture], keepReady: false, timeout: 40)
            guard !Task.isCancelled else { return }
            guard let reply else { pace.failed(); continue }
            pace.asked(now)
            switch ScreenWatch.parse(reply) {
            case .notYet: break
            case .outOfSight:
                if !toldGone { toldGone = true; onOutOfSight?(watch) }
            case .happened(let what):
                VoiceLog.write("watched event happened after \(Int(Date().timeIntervalSince(began))) s: \(looks) looks, \(asks) questions")
                return end(watch, .happened(what))
            }
        }
    }

    // MARK: Pictures

    private static func exists(_ id: CGWindowID) -> Bool {
        ((CGWindowListCopyWindowInfo([.optionIncludingWindow], id) as? [[String: Any]]) ?? []).isEmpty == false
    }

    private func find(_ region: CGRect?, window known: CGWindowID? = nil) async throws -> Place {
        guard CGPreflightScreenCaptureAccess() else { throw CaptureError.noPermission }
        let content = try await Self.answered { try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: known == nil) }
        let area = region ?? WindowLookup.windowInUse()
        let entry = area.flatMap { WindowLookup.entry(containing: CGPoint(x: $0.midX, y: $0.midY)) }
        if let id = known ?? entry?.id, let window = content.windows.first(where: { $0.windowID == id }) {
            let filter = SCContentFilter(desktopIndependentWindow: window)
            let whole = CGRect(origin: .zero, size: window.frame.size)
            // (Known: the window may have moved since; the place in it has not.)
            let origin = known == nil ? window.frame.origin : placeOrigin[id] ?? window.frame.origin
            placeOrigin[id] = origin
            let rect = region.map { $0.offsetBy(dx: -origin.x, dy: -origin.y).intersection(whole) } ?? whole
            return Place(window: id, filter: filter, rect: rect.width > 8 && rect.height > 8 ? rect : whole, scale: Double(filter.pointPixelScale))
        }
        guard known == nil, let area, let display = content.displays.first(where: { $0.frame.contains(CGPoint(x: area.midX, y: area.midY)) }) else { throw CaptureError.displayNotFound }
        let own = content.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
        let filter = SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
        return Place(window: nil, filter: filter, rect: area.intersection(display.frame).offsetBy(dx: -display.frame.minX, dy: -display.frame.minY), scale: Double(filter.pointPixelScale))
    }
    /// Where a window was when its watch began.
    private var placeOrigin: [CGWindowID: CGPoint] = [:]

    private func capture(_ place: Place, width: Int, height: Int) async throws -> CGImage {
        let c = SCStreamConfiguration()
        c.sourceRect = place.rect
        c.width = width
        c.height = height
        c.showsCursor = false
        c.ignoreShadowsSingleWindow = true
        return try await Self.answered { try await SCScreenshotManager.captureImage(contentFilter: place.filter, configuration: c) }
    }

    /// macOS sometimes never answers a request for a picture: after a few
    /// seconds it counts as failed, and nothing waits for it.
    static func answered<T>(_ work: @escaping () async throws -> T) async throws -> T {
        try await withCheckedThrowingContinuation { continuation in
            var waiting: CheckedContinuation<T, Error>? = continuation
            let limit = Task {
                try? await Task.sleep(for: .seconds(8))
                waiting?.resume(throwing: CaptureError.encodeFailed)
                waiting = nil
            }
            Task {
                do {
                    let value = try await work()
                    waiting?.resume(returning: value)
                } catch { waiting?.resume(throwing: error) }
                waiting = nil
                limit.cancel()
            }
        }
    }

    /// A tiny picture for telling whether anything changed.
    private func small(_ place: Place) async throws -> LumaGrid {
        let cols = 96, rows = 60
        // Twice the grid, so that a short new line of text still shows.
        let image = try await capture(place, width: cols * 4, height: rows * 4)
        guard let grid = Self.grid(image, cols: cols, rows: rows) else { throw CaptureError.encodeFailed }
        return grid
    }

    static func grid(_ image: CGImage, cols: Int, rows: Int) -> LumaGrid? {
        var values = [UInt8](repeating: 0, count: cols * rows)
        let drawn = values.withUnsafeMutableBytes { raw -> Bool in
            guard let ctx = CGContext(data: raw.baseAddress, width: cols, height: rows, bitsPerComponent: 8, bytesPerRow: cols,
                                      space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return false }
            ctx.interpolationQuality = .medium // averages, so thin text counts
            ctx.draw(image, in: CGRect(x: 0, y: 0, width: cols, height: rows))
            return true
        }
        return drawn ? LumaGrid(cols: cols, rows: rows, values: values) : nil
    }

    private func full(_ place: Place) async throws -> ImagePayload {
        let w = place.rect.width * place.scale, h = place.rect.height * place.scale
        let fit = min(1, 1100 / max(w, h))
        let image = try await capture(place, width: max(1, Int(w * fit)), height: max(1, Int(h * fit)))
        return try ScreenCapturer.encode(image, quality: 0.75)
    }
}

#if KITTE_TEST_HOOKS
extension ScreenWatcher {
    /// Watches windows (never others) for real, and prints how each ended and
    /// what it cost.
    static func check(_ wanted: [(CGWindowID, String)]) -> Never {
        _ = NSApplication.shared
        setvbuf(stdout, nil, _IONBF, 0)
        let watcher = ScreenWatcher(), began = Date()
        func cpu() -> Double { var u = rusage(); getrusage(RUSAGE_SELF, &u); return Double(u.ru_utime.tv_sec + u.ru_stime.tv_sec) + Double(u.ru_utime.tv_usec + u.ru_stime.tv_usec) / 1e6 }
        func line(_ text: String) { print(text, "after", Int(Date().timeIntervalSince(began)), "s; cpu", String(format: "%.2f s", cpu()), "still watching:", watcher.watches.count) }
        watcher.config = { var c = ProviderConfig(); c.model = c.quickModel; c.effort = "low"; return c }
        watcher.onOutOfSight = { print($0.title, "out of sight") }
        watcher.onEnd = { watch, how in line("\(watch.title) ended: \(how)"); if watcher.watches.isEmpty { exit(0) } }
        for (i, one) in wanted.enumerated() {
            Task { line("\(i + 1) " + (await watcher.start(event: one.1, title: "\(i + 1)", region: nil, minutes: 0.9, window: one.0).map { "not started: \($0)" } ?? "started")) }
        }
        RunLoop.main.run(until: Date().addingTimeInterval(62))
        line("no ending")
        exit(1)
    }
}
#endif
