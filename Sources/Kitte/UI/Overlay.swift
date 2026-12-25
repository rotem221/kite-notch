import AppKit
import Observation
import KitteKit
import SwiftUI

/// What the overlay shows. All points are global Quartz points (top-left origin).
@Observable
final class OverlayModel {
    struct Preview: Identifiable, Equatable {
        let id = UUID()
        var point: CGPoint
        var label: String
        var symbol: String
    }

    enum Tool: String, CaseIterable, Identifiable {
        case pen, rect, circle, arrow, text
        var id: String { rawValue }
        var symbol: String {
            switch self {
            case .pen: return "pencil.tip"
            case .rect: return "rectangle"
            case .circle: return "circle"
            case .arrow: return "arrow.up.right"
            case .text: return "textformat"
            }
        }
        var title: String {
            switch self {
            case .pen: return say("עט", "Pen")
            case .rect: return say("מלבן", "Rectangle")
            case .circle: return say("עיגול", "Circle")
            case .arrow: return say("חץ", "Arrow")
            case .text: return say("טקסט", "Text")
            }
        }
    }

    /// A reply drawn right on the screen: next to the result it talks
    /// about, or (with no result to point at) in the upper middle of the
    /// screen the user is on. Never inside Kitte's own windows.
    struct Callout: Identifiable, Equatable {
        let id = UUID()
        var text: String
        /// Global rect of the result (a zoom region, or a small box around a point).
        var anchor: CGRect?
        /// The display to use when there is no anchor (global Quartz frame).
        var display: CGRect
        var isError = false
    }

    /// Look of on-screen replies and notes.
    var answerStyle: AnswerStyle = .dark

    /// Kitte's own cursor (global point). nil = hidden.
    var agentCursor: CGPoint?
    var cursorVisible = false
    /// While Kitte types: the cursor is a small dot that follows the text.
    var writing = false
    /// What the cursor is doing right now ("לחיצה", "הקלדה: …").
    var cursorLabel: String?
    /// The assistant's latest words, shown in a small bubble by the cursor.
    /// Changes on every click, to play the ripple.
    var clickTick = 0
    var callout: Callout?

    var assistantMarks: [Annotation] = []
    /// Kitte draws its marks live, one after another: when each starts, and for how long.
    var drawSchedule: [UUID: (start: Date, duration: Double)] = [:]
    private(set) var scheduleEnd = Date.distantPast
    private var scheduleTask: Task<Void, Never>?

    /// How long a mark takes to draw: by the length of its line.
    static func drawDuration(_ m: Annotation) -> Double {
        m.kind == .text || NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? 0 : min(1.6, max(0.25, Drawing.Element(m).length / 650))
    }
    var userMarks: [Annotation] = []
    var preview: Preview?
    var confirmTarget: CGPoint?
    var drawing = false
    var tool: Tool = .pen
    var inProgress: Annotation?
    var textDraft: (point: CGPoint, text: String)?

    @ObservationIgnored private var clearTask: Task<Void, Never>?
    @ObservationIgnored private var calloutTask: Task<Void, Never>?
    @ObservationIgnored private var hideCursorTask: Task<Void, Never>?

    /// Glides the agent cursor to `point`. The first move starts from `from`
    /// (the user's real cursor), so it looks like it peels off from it.
    func moveCursor(to point: CGPoint, from start: CGPoint, label: String?, quick: Bool = false) {
        hideCursorTask?.cancel()
        if agentCursor == nil || !cursorVisible {
            var t = Transaction()
            t.disablesAnimations = true
            withTransaction(t) { agentCursor = start }
        }
        cursorVisible = true
        cursorLabel = label
        withAnimation(.spring(response: quick ? 0.14 : 0.2, dampingFraction: 0.9)) { agentCursor = point }
    }

    /// Moves the cursor with the stroke, without a spring (it is already there).
    func followCursor(to point: CGPoint) {
        hideCursorTask?.cancel()
        var t = Transaction()
        t.disablesAnimations = true
        withTransaction(t) { agentCursor = point }
        cursorVisible = true
    }

    func setCursorLabel(_ label: String?) {
        hideCursorTask?.cancel()
        cursorLabel = label
        if agentCursor != nil { cursorVisible = true }
    }

    func click() { clickTick += 1 }

    func dismissCallout() {
        guard callout != nil else { return }
        calloutTask?.cancel()
        withAnimation(.easeOut(duration: 0.25)) { callout = nil }
    }

    /// Reading time: 6 s plus ~70 ms a character, at most 40 s.
    static func readingTime(_ text: String) -> Double { min(40, 6 + Double(text.count) * 0.07) }

    func showCallout(_ text: String, at anchor: CGRect?, display: CGRect, isError: Bool = false, seconds: Double? = nil) {
        let seconds = seconds ?? Self.readingTime(text)
        withAnimation(.spring(response: 0.4, dampingFraction: 0.8)) {
            callout = Callout(text: text, anchor: anchor, display: display, isError: isError)
        }
        calloutTask?.cancel()
        calloutTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            guard !Task.isCancelled else { return }
            withAnimation(.easeOut(duration: 0.4)) { self?.callout = nil }
        }
    }

    /// Task over: after a pause the cursor flies home (to the kite in the
    /// notch) and fades there.
    func retireCursor(after seconds: Double = 3, home: CGPoint? = nil) {
        hideCursorTask?.cancel()
        hideCursorTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            guard !Task.isCancelled, let self else { return }
            self.cursorLabel = nil
            if let home, self.cursorVisible, self.agentCursor != nil {
                withAnimation(.spring(response: 0.55, dampingFraction: 0.9)) { self.agentCursor = home }
                try? await Task.sleep(nanoseconds: 520_000_000)
                guard !Task.isCancelled else { return }
            }
            withAnimation(.easeOut(duration: 0.35)) { self.cursorVisible = false }
            self.cursorLabel = nil
        }
    }

    func showAssistant(_ marks: [Annotation], clearPrevious: Bool, seconds: Double) {
        if clearPrevious { assistantMarks = []; drawSchedule = [:]; scheduleEnd = .distantPast }
        assistantMarks += marks
        var t = max(Date(), scheduleEnd)
        for m in marks {
            let d = Self.drawDuration(m)
            drawSchedule[m.id] = (t, d)
            t = t.addingTimeInterval(d + (d > 0 ? 0.08 : 0))
        }
        scheduleEnd = t
        scheduleTask?.cancel()
        scheduleTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(max(0, t.timeIntervalSinceNow + 0.1) * 1_000_000_000))
            guard !Task.isCancelled else { return }
            self?.drawSchedule = [:]
        }
        // A mark on a window belongs to it: it moves with it and goes behind
        // whatever window comes over it.
        for mark in marks {
            guard let p = mark.points.first, let w = WindowLookup.entry(containing: p) else { continue }
            anchors[mark.id] = (w.id, w.frame.origin)
        }
        trackMarks()
        clearTask?.cancel()
        guard seconds > 0 else { return }
        // Counted from the end of the drawing, not from its first stroke.
        let stay = seconds + max(0, t.timeIntervalSinceNow)
        clearTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(stay * 1_000_000_000))
            guard !Task.isCancelled else { return }
            self?.assistantMarks = []
        }
    }

    /// Where a mark's window is now: how far it moved, and what covers it.
    struct MarkClip: Equatable {
        var offset: CGSize = .zero
        var holes: [CGRect] = []
        var hidden = false

        func hides(_ p: CGPoint) -> Bool { hidden || holes.contains { $0.contains(p) } }
    }

    var clips: [UUID: MarkClip] = [:]
    /// The mark under the pointer: it shows a small X that removes it.
    var hoveredMark: UUID?

    /// A mark's place now (global points), moved with its window.
    func bounds(of mark: Annotation) -> CGRect? {
        guard !mark.points.isEmpty else { return nil }
        let clip = clips[mark.id] ?? .init()
        if clip.hidden { return nil }
        let xs = mark.points.map(\.x), ys = mark.points.map(\.y)
        var r = CGRect(x: xs.min()!, y: ys.min()!, width: xs.max()! - xs.min()!, height: ys.max()! - ys.min()!)
        r = r.offsetBy(dx: clip.offset.width, dy: clip.offset.height).insetBy(dx: -8, dy: -8)
        return r
    }

    /// The X of a mark: on its upper-left corner.
    func closeRect(of mark: Annotation) -> CGRect? {
        bounds(of: mark).map { CGRect(x: $0.minX - 4, y: $0.minY - 4, width: 22, height: 22) }
    }

    /// The assistant's mark under `p` (not where another window covers it).
    func mark(at p: CGPoint) -> Annotation? {
        assistantMarks.reversed().first { m in
            guard let b = bounds(of: m), b.insetBy(dx: -10, dy: -10).contains(p) else { return false }
            return !(clips[m.id]?.hides(p) ?? false)
        }
    }

    func removeMark(_ id: UUID) {
        // An arrow or label that points at this mark goes with it.
        var gone: Set<UUID> = [id]
        if let mark = assistantMarks.first(where: { $0.id == id }), mark.kind != .arrow, let b = bounds(of: mark) {
            let near = b.insetBy(dx: -30, dy: -30)
            for m in assistantMarks where m.id != id && (m.kind == .arrow || m.kind == .text) {
                guard let end = m.points.last else { continue }
                let off = clips[m.id]?.offset ?? .zero
                if near.contains(CGPoint(x: end.x + off.width, y: end.y + off.height)) { gone.insert(m.id) }
            }
        }
        withAnimation(.easeOut(duration: 0.15)) { assistantMarks.removeAll { gone.contains($0.id) } }
        if hoveredMark == id { hoveredMark = nil }
    }
    @ObservationIgnored private var anchors: [UUID: (id: CGWindowID, origin: CGPoint)] = [:]
    @ObservationIgnored private var trackTask: Task<Void, Never>?

    private func trackMarks() {
        guard trackTask == nil else { return }
        trackTask = Task { [weak self] in
            while let self, !Task.isCancelled {
                let live = Set(self.assistantMarks.map(\.id))
                self.anchors = self.anchors.filter { live.contains($0.key) }
                if self.anchors.isEmpty { break }
                let stack = WindowLookup.stack()
                var next: [UUID: MarkClip] = [:]
                for (id, a) in self.anchors {
                    guard let i = stack.firstIndex(where: { $0.id == a.id }) else {
                        next[id] = MarkClip(hidden: true)  // closed or minimised
                        continue
                    }
                    let w = stack[i]
                    let holes = stack[..<i].filter { $0.solid && $0.frame.intersects(w.frame) }.map(\.frame)
                    next[id] = MarkClip(offset: CGSize(width: w.frame.minX - a.origin.x, height: w.frame.minY - a.origin.y), holes: holes)
                }
                if next != self.clips { self.clips = next }
                try? await Task.sleep(nanoseconds: 150_000_000)
            }
            self?.clips = [:]
            self?.trackTask = nil
        }
    }

    func showPreview(_ point: CGPoint, label: String, symbol: String) {
        preview = Preview(point: point, label: label, symbol: symbol)
        let id = preview?.id
        Task { [weak self] in
            try? await Task.sleep(nanoseconds: 1_400_000_000)
            if self?.preview?.id == id { self?.preview = nil }
        }
    }

    func clearAll() {
        callout = nil
        cursorLabel = nil
        cursorVisible = false
        agentCursor = nil
        assistantMarks = []
        drawSchedule = [:]
        scheduleEnd = .distantPast
        userMarks = []
        preview = nil
        confirmTarget = nil
        inProgress = nil
        textDraft = nil
    }
}

/// One transparent, click-through window per display, above everything.
final class OverlayController {
    let model: OverlayModel
    private var windows: [OverlayWindow] = []
    private var observer: Any?

    private var hoverMonitors: [Any] = []

    init(model: OverlayModel) {
        self.model = model
        rebuild()
        // Under the pointer a mark shows its X; the layer takes the click only there.
        let track: (NSEvent) -> Void = { [weak self] _ in MainActor.assumeIsolated { self?.trackHover() } }
        if let g = NSEvent.addGlobalMonitorForEvents(matching: [.mouseMoved], handler: track) { hoverMonitors.append(g) }
        if let l = NSEvent.addLocalMonitorForEvents(matching: [.mouseMoved], handler: { e in track(e); return e }) { hoverMonitors.append(l) }
        observer = NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.rebuild() }
        }
    }

    func rebuild() {
        windows.forEach { $0.orderOut(nil) }
        windows = NSScreen.screens.compactMap { screen in
            guard let id = (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value else { return nil }
            let window = OverlayWindow(screen: screen)
            let view = OverlayView(model: model, displayFrame: CGDisplayBounds(id))
            window.contentView = NSHostingView(rootView: view)
            window.orderFrontRegardless()
            return window
        }
        setDrawing(model.drawing)
    }

    private func trackHover() {
        guard !model.drawing else { return }
        guard !model.assistantMarks.isEmpty, let primary = NSScreen.screens.first else {
            if model.hoveredMark != nil { model.hoveredMark = nil; windows.forEach { $0.ignoresMouseEvents = true } }
            return
        }
        let m = NSEvent.mouseLocation
        let p = CGPoint(x: m.x, y: primary.frame.height - m.y)
        let hit = model.mark(at: p)
        if model.hoveredMark != hit?.id { model.hoveredMark = hit?.id }
        let onX = hit.flatMap { model.closeRect(of: $0) }?.insetBy(dx: -3, dy: -3).contains(p) ?? false
        for w in windows where w.ignoresMouseEvents == onX { w.ignoresMouseEvents = !onX }
    }

    func setVisibleInCapture(_ visible: Bool) {
        windows.forEach { $0.sharingType = visible ? .readOnly : .none }
    }

    func setDrawing(_ on: Bool) {
        model.drawing = on
        for w in windows {
            w.ignoresMouseEvents = !on
            if on { w.makeKeyAndOrderFront(nil) } else { w.orderFrontRegardless() }
        }
    }
}

final class OverlayWindow: NSPanel {
    init(screen: NSScreen) {
        super.init(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .screenSaver
        ignoresMouseEvents = true
        isReleasedWhenClosed = false
        hidesOnDeactivate = false
        collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        // Visible to screenshots and screen sharing unless the user turns that off.
        // The model's own screenshots exclude this app either way (ScreenCapturer).
        sharingType = .readOnly
        setFrame(screen.frame, display: false)
    }

    override var canBecomeKey: Bool { true }
}

struct OverlayView: View {
    @Bindable var model: OverlayModel
    /// This display's frame in global Quartz points.
    let displayFrame: CGRect

    private func local(_ p: CGPoint) -> CGPoint {
        CGPoint(x: p.x - displayFrame.minX, y: p.y - displayFrame.minY)
    }

    private func global(_ p: CGPoint) -> CGPoint {
        CGPoint(x: p.x + displayFrame.minX, y: p.y + displayFrame.minY)
    }

    var body: some View {
        ZStack(alignment: .topLeading) {
            if model.drawing {
                Color.black.opacity(0.06)
                    .contentShape(Rectangle())
                    .gesture(drawGesture)
            }
            // Read here, in the body, so the drawing follows every change
            // (what the Canvas closure reads is not watched).
            let clips = model.clips
            let marks = model.assistantMarks + model.userMarks + [model.inProgress].compactMap({ $0 })
            let schedule = model.drawSchedule
            TimelineView(.animation(minimumInterval: nil, paused: schedule.isEmpty)) { timeline in
            let now = timeline.date
            Canvas { ctx, _ in
                for mark in marks {
                    var progress = 1.0
                    if let s = schedule[mark.id], s.duration > 0 {
                        progress = min(1, max(0, now.timeIntervalSince(s.start) / s.duration))
                        if progress <= 0 { continue }
                    }
                    var c = ctx
                    if let clip = clips[mark.id] {
                        if clip.hidden { continue }
                        for hole in clip.holes {
                            c.clip(to: Path(hole.offsetBy(dx: -displayFrame.minX, dy: -displayFrame.minY)), options: .inverse)
                        }
                        c.translateBy(x: clip.offset.width, y: clip.offset.height)
                    }
                    draw(mark, in: &c, progress: progress)
                }
            }
            // A label comes once its mark is drawn.
            ForEach(marks.filter { !$0.byUser && !($0.text ?? "").isEmpty }) { mark in
                let clip = clips[mark.id] ?? .init()
                let drawn = schedule[mark.id].map { now >= $0.start.addingTimeInterval($0.duration) } ?? true
                if drawn, let spot = MarkLabel.spot(mark, offset: clip.offset, on: displayFrame), !clip.hides(CGPoint(x: spot.midX, y: spot.midY)) {
                    MarkLabel(text: mark.text ?? "", hex: mark.colorHex).position(local(CGPoint(x: spot.midX, y: spot.midY)))
                }
            }
            }
            .allowsHitTesting(false)

            if let id = model.hoveredMark, let mark = model.assistantMarks.first(where: { $0.id == id }),
               let x = model.closeRect(of: mark), displayFrame.intersects(x) {
                Button { model.removeMark(id) } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 9, weight: .bold))
                        .foregroundStyle(.white)
                        .frame(width: 20, height: 20)
                        .background(Color.black.opacity(0.75), in: .circle)
                        .overlay(Circle().strokeBorder(.white.opacity(0.5), lineWidth: 1))
                }
                .buttonStyle(.plain)
                .help(say("הסר את הסימון", "Remove this mark")).accessibilityLabel(say("הסר את הסימון", "Remove this mark"))
                .position(x: x.midX - displayFrame.minX, y: x.midY - displayFrame.minY)
                .transition(.opacity)
            }

            if let callout = model.callout, callout.isOn(displayFrame) {
                ScreenAnswer(callout: callout, style: model.answerStyle, displayFrame: displayFrame)
                    .allowsHitTesting(false)
                    .transition(.scale(scale: 0.9).combined(with: .opacity))
            }

            if let p = model.agentCursor, model.cursorVisible, displayFrame.insetBy(dx: -1, dy: -1).contains(p) {
                if model.writing {
                    Circle().fill(.black)
                        .overlay(Circle().strokeBorder(.white.opacity(0.9), lineWidth: 1.5))
                        .frame(width: 12, height: 12)
                        .shadow(color: .black.opacity(0.25), radius: 3)
                        .position(local(p))
                        .allowsHitTesting(false)
                        .transition(.scale.combined(with: .opacity))
                } else {
                Color.clear.frame(width: 1, height: 1)
                    .overlay(alignment: .topLeading) {
                        AgentCursorView(clickTick: model.clickTick)
                            .fixedSize()
                    }
                    .position(local(p))
                    .allowsHitTesting(false)
                    .transition(.opacity)
                }
            } else if let preview = model.preview, displayFrame.contains(preview.point) {
                ActionPulse(label: preview.label, symbol: preview.symbol)
                    .position(local(preview.point))
                    .allowsHitTesting(false)
            }
            if let target = model.confirmTarget, displayFrame.contains(target) {
                Circle().strokeBorder(.orange, style: StrokeStyle(lineWidth: 4, dash: [8, 6]))
                    .frame(width: 64, height: 64)
                    .position(local(target))
                    .allowsHitTesting(false)
            }
            if let draft = model.textDraft, displayFrame.contains(draft.point) {
                TextNoteField(model: model)
                    .position(x: local(draft.point).x + 120, y: local(draft.point).y)
            }
            if model.drawing, displayFrame.contains(CGPoint(x: displayFrame.midX, y: displayFrame.midY)) {
                DrawToolbar(model: model)
                    .environment(\.layoutDirection, AppLanguage.current.direction)
                    .padding(.top, 40)
                    .frame(maxWidth: .infinity, alignment: .top)
            }
        }
        .frame(width: displayFrame.width, height: displayFrame.height, alignment: .topLeading)
        // Geometry stays left-to-right; only the toolbar text is RTL.
        .environment(\.layoutDirection, .leftToRight)
    }

    private var drawGesture: some Gesture {
        DragGesture(minimumDistance: 0)
            .onChanged { value in
                let p = global(value.location)
                let start = global(value.startLocation)
                switch model.tool {
                case .pen:
                    if model.inProgress == nil { model.inProgress = Annotation(kind: .freehand, points: [start], colorHex: "#FF2D95", byUser: true) }
                    model.inProgress?.points.append(p)
                case .rect, .circle, .arrow:
                    let kind: Annotation.Kind = model.tool == .rect ? .rect : model.tool == .circle ? .circle : .arrow
                    model.inProgress = Annotation(kind: kind, points: [start, p], colorHex: "#FF2D95", byUser: true)
                case .text:
                    break
                }
            }
            .onEnded { value in
                if model.tool == .text {
                    model.textDraft = (global(value.location), "")
                } else if let mark = model.inProgress {
                    model.userMarks.append(mark)
                }
                model.inProgress = nil
            }
    }

    private func draw(_ mark: Annotation, in ctx: inout GraphicsContext, progress: Double = 1) {
        if mark.kind == .text {
            if mark.byUser, let text = mark.text, let at = mark.points.first {
                ctx.draw(Text(text).font(.system(size: 18, weight: .bold)).foregroundStyle(Color(hex: mark.colorHex)), at: local(at), anchor: .leading)
            }
            return
        }
        var moved = mark
        moved.points = mark.points.map(local)
        let element = Drawing.Element(moved)
        let tip = Pen.paint(element, progress: progress, in: ctx, ink: .black)
        if progress < 1, let tip { Pen.pencil(at: tip, color: Color(hex: mark.colorHex), in: ctx) }
    }
}

/// The words that go with a mark: beside it, never on it, always on the screen.
struct MarkLabel: View {
    let text: String
    let hex: String
    private static let font = NSFont.systemFont(ofSize: 15, weight: .semibold)

    /// Where it goes (global points): at an arrow's tail, on a text mark's
    /// point, else above the mark, or below it when there is no room.
    static func spot(_ mark: Annotation, offset: CGSize, on display: CGRect) -> CGRect? {
        guard let first = mark.points.first else { return nil }
        let words = ((mark.text ?? "") as NSString).size(withAttributes: [.font: font])
        let size = CGSize(width: ceil(words.width) + 22, height: ceil(words.height) + 12)
        let box = mark.bounds.offsetBy(dx: offset.width, dy: offset.height)
        let start = CGPoint(x: first.x + offset.width, y: first.y + offset.height)
        guard display.intersects(box.insetBy(dx: -1, dy: -1)) else { return nil }
        var r = CGRect(origin: .zero, size: size)
        switch mark.kind {
        case .text: r.origin = start
        case .arrow:
            let end = mark.points.last ?? first
            let across = abs(end.x - first.x) > abs(end.y - first.y)
            r.origin = across ? CGPoint(x: end.x > first.x ? start.x - size.width - 8 : start.x + 8, y: start.y - size.height / 2)
                              : CGPoint(x: start.x - size.width / 2, y: end.y > first.y ? start.y - size.height - 8 : start.y + 8)
        default:
            r.origin = CGPoint(x: box.midX - size.width / 2, y: box.minY - size.height - 14)
            if r.minY < display.minY + 34 { r.origin.y = box.maxY + 14 }
        }
        r.origin.x = min(max(r.minX, display.minX + 8), display.maxX - size.width - 8)
        r.origin.y = min(max(r.minY, display.minY + 34), display.maxY - size.height - 8)
        return r
    }

    var body: some View {
        Text(text)
            .font(Font(Self.font))
            .fixedSize()
            .padding(.horizontal, 10).padding(.vertical, 6)
            .foregroundStyle(CardView.luminance(hex) > 0.55 ? Color.black : .white)
            .background(Color(hex: hex), in: .rect(cornerRadius: 9, style: .continuous))
            .shadow(color: .black.opacity(0.25), radius: 4, y: 2)
            .environment(\.layoutDirection, text.isHebrew ? .rightToLeft : .leftToRight)
    }
}

/// Kitte's own cursor: a sky-blue arrow with its tip on the target, a
/// ripple on each click, the current action, and the assistant's words.
private struct AgentCursorView: View {
    let clickTick: Int
    @State private var ripple = false
    @State private var pressed = false

    var body: some View {
        ZStack(alignment: .topLeading) {
            // Click: a soft ring spreads from the tip.
            Circle()
                .strokeBorder(Color(hex: "#6589FF"), lineWidth: 2.5)
                .background(Circle().fill(Color(hex: "#6589FF").opacity(ripple ? 0 : 0.2)))
                .shadow(color: .black.opacity(0.35), radius: 2)
                .frame(width: ripple ? 46 : 6, height: ripple ? 46 : 6)
                .opacity(ripple ? 0 : 1)
                .offset(x: ripple ? -23 : -3, y: ripple ? -23 : -3)

            // A rounded arrowhead with a thick white outline (design "B").
            ZStack(alignment: .topLeading) {
                CursorArrow()
                    .stroke(.white, style: StrokeStyle(lineWidth: 6, lineCap: .round, lineJoin: .round))
                CursorArrow()
                    .fill(LinearGradient(colors: [Color(hex: "#22325A"), Color(hex: "#101C35")], startPoint: .topLeading, endPoint: .bottomTrailing))
            }
            .frame(width: 19, height: 19)
            .shadow(color: Color(hex: "#101C35").opacity(0.25), radius: 1, y: 0.5)
            .shadow(color: Color(hex: "#101C35").opacity(0.4), radius: 6, x: 1, y: 4)
            .scaleEffect(pressed ? 0.86 : 1, anchor: .topLeading)

            // Just the pointer: no name tag, no action text under it.
        }
        .onChange(of: clickTick) {
            ripple = false
            withAnimation(.easeOut(duration: 0.55)) { ripple = true }
            withAnimation(.spring(response: 0.12, dampingFraction: 0.6)) { pressed = true }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.12) {
                withAnimation(.spring(response: 0.25, dampingFraction: 0.55)) { pressed = false }
            }
        }
    }

}

/// The agent's pointer: a rounded arrowhead without a tail, tip at the
/// top-left corner. Drawn in an 18-unit square scaled to the frame.
nonisolated struct CursorArrow: Shape {
    /// Never mirrored: SwiftUI flips shapes in right-to-left windows, and the
    /// cursor would then point the other way.
    var layoutDirectionBehavior: LayoutDirectionBehavior { .fixed }

    func path(in r: CGRect) -> Path {
        let k = min(r.width, r.height) / 18
        func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: r.minX + x * k, y: r.minY + y * k) }
        var path = Path()
        path.move(to: p(0.6, 0.3))
        path.addLine(to: p(16.4, 6.7))
        path.addQuadCurve(to: p(16.5, 7.5), control: p(17.3, 7.1))
        path.addLine(to: p(10.5, 9.1))
        path.addQuadCurve(to: p(9.1, 10.5), control: p(9.4, 9.4))
        path.addLine(to: p(7.5, 16.5))
        path.addQuadCurve(to: p(6.7, 16.4), control: p(7.1, 17.3))
        path.addLine(to: p(0.3, 0.6))
        path.addQuadCurve(to: p(0.6, 0.3), control: p(0, 0))
        path.closeSubpath()
        return path
    }
}

extension OverlayModel.Callout {
    func isOn(_ displayFrame: CGRect) -> Bool {
        if let anchor { return displayFrame.intersects(anchor.insetBy(dx: -2, dy: -2)) }
        return displayFrame == display
    }
}

/// Text drawn straight on the screen: white on black, black
/// on white, or bare text with a shadow that reads on any background.
struct ScreenText: View {
    let text: String
    let style: AnswerStyle
    var size: CGFloat = 15
    var maxWidth: CGFloat = 380
    var lineLimit: Int = 12
    var isError = false

    var body: some View {
        let rtl = text.isHebrew
        Text(Self.attributed(text))
            .font(.system(size: size, weight: style == .bare ? .semibold : .medium))
            .lineSpacing(2)
            .lineLimit(lineLimit)
            .multilineTextAlignment(rtl ? .trailing : .leading)
            .foregroundStyle(foreground)
            .environment(\.layoutDirection, rtl ? .rightToLeft : .leftToRight)
            .frame(maxWidth: maxWidth, alignment: rtl ? .trailing : .leading)
            .fixedSize(horizontal: false, vertical: true)
            .padding(.horizontal, style == .bare ? 2 : 12)
            .padding(.vertical, style == .bare ? 1 : 8)
            .background { card }
            .shadow(color: .black.opacity(style == .bare ? 0.9 : 0.14), radius: 1.5, y: style == .bare ? 0.5 : 1)
            .shadow(color: .black.opacity(style == .bare ? 0.6 : 0.16), radius: style == .bare ? 6 : 10, y: style == .bare ? 2 : 6)
            .fixedSize()
    }

    private var foreground: Color {
        if isError { return style == .light ? Color(hex: "#C62828") : Color(hex: "#FF6B6B") }
        return style == .light ? .black : .white
    }

    @ViewBuilder private var card: some View {
        switch style {
        case .dark:
            RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color.black.opacity(0.86))
                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(.white.opacity(0.1)))
        case .light:
            RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color.white.opacity(0.96))
                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(.black.opacity(0.08)))
        case .bare:
            EmptyView()
        }
    }

    /// Inline Markdown (bold, code, links shown as text); headings and list marks dropped.
    static func attributed(_ text: String) -> AttributedString {
        let cleaned = text
            .replacingOccurrences(of: #"(?m)^#{1,6}\s*"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(?m)^\s*[-*]\s+"#, with: "• ", options: .regularExpression)
            .rtlLines
        let opts = AttributedString.MarkdownParsingOptions(interpretedSyntax: .inlineOnlyPreservingWhitespace)
        return (try? AttributedString(markdown: cleaned, options: opts)) ?? AttributedString(cleaned)
    }
}

/// The reply, on the screen: next to the result it is about (below it, or
/// above it near the bottom edge), with a thin ring around the result.
private struct ScreenAnswer: View {
    let callout: OverlayModel.Callout
    let style: AnswerStyle
    let displayFrame: CGRect

    var body: some View {
        let ring = style == .light ? Color.black.opacity(0.55) : Color.white.opacity(0.9)
        ZStack(alignment: .topLeading) {
            if let anchor = callout.anchor {
                let a = anchor.offsetBy(dx: -displayFrame.minX, dy: -displayFrame.minY)
                let below = a.maxY + 160 < displayFrame.height
                let x = min(max(a.midX, 200), displayFrame.width - 200)
                if a.width > 4 && a.height > 4 {
                    RoundedRectangle(cornerRadius: 8)
                        .stroke(ring, lineWidth: 2)
                        .shadow(color: .black.opacity(0.5), radius: 3)
                        .frame(width: a.width + 8, height: a.height + 8)
                        .offset(x: a.minX - 4, y: a.minY - 4)
                }
                if !callout.text.isEmpty {
                    Color.clear.frame(width: 1, height: 1)
                        .overlay(alignment: below ? .top : .bottom) {
                            ScreenText(text: callout.text, style: style, isError: callout.isError)
                        }
                        .offset(x: x, y: below ? a.maxY + 12 : a.minY - 12)
                }
            } else if !callout.text.isEmpty {
                // Nothing to point at: upper middle of the screen.
                Color.clear.frame(width: 1, height: 1)
                    .overlay(alignment: .top) {
                        ScreenText(text: callout.text, style: style, size: 16, maxWidth: 520, isError: callout.isError)
                    }
                    .offset(x: displayFrame.width / 2, y: displayFrame.height * 0.22)
            }
        }
        .frame(width: displayFrame.width, height: displayFrame.height, alignment: .topLeading)
    }
}

extension String {
    var isHebrew: Bool { unicodeScalars.contains { (0x0590...0x05FF).contains($0.value) } }

    /// Every line with Hebrew in it reads right to left, even when it starts
    /// with an English word ("Outlook פתוח"): a right-to-left mark (U+200F)
    /// at its start sets the line's direction, which would otherwise follow
    /// its first letter and scramble the order.
    var rtlLines: String {
        guard isHebrew else { return self }
        return split(separator: "\n", omittingEmptySubsequences: false).map { line -> String in
            var l = String(line)
            guard l.isHebrew else { return l }
            // English curly quotes do not turn around in Hebrew: plain ones do.
            l = l.replacingOccurrences(of: "“", with: "\"").replacingOccurrences(of: "”", with: "\"")
            // A comma, colon or full stop right after English or a number
            // belongs to the Hebrew sentence, not to the English words next to it.
            l = l.replacingOccurrences(of: #"([A-Za-z0-9"')\]])([,.;:!?])(\s+)(?=["'(\[]*[\u0590-\u05FF])"#, with: "$1$2\u{200F}$3", options: .regularExpression)
            return l.hasPrefix("\u{200F}") ? l : AppLanguage.mark + l
        }.joined(separator: "\n")
    }
}

private struct ActionPulse: View {
    let label: String
    let symbol: String
    @State private var animate = false

    var body: some View {
        ZStack {
            Circle()
                .stroke(Color.accentColor, lineWidth: 3)
                .frame(width: animate ? 70 : 24, height: animate ? 70 : 24)
                .opacity(animate ? 0 : 1)
            Circle().fill(Color.accentColor.opacity(0.85)).frame(width: 12, height: 12)
            Label(label, systemImage: symbol)
                .font(.system(size: 12, weight: .medium))
                .padding(.horizontal, 8).padding(.vertical, 4)
                .background(.ultraThickMaterial, in: .capsule)
                .offset(y: 36)
                .fixedSize()
        }
        .onAppear {
            withAnimation(.easeOut(duration: 0.9).repeatForever(autoreverses: false)) { animate = true }
        }
    }
}

struct DrawToolbar: View {
    @Bindable var model: OverlayModel

    var body: some View {
        HStack(spacing: 8) {
            Text(say("סמן על המסך כדי להראות לעוזר", "Mark the screen to show Kitte something"))
                .font(.callout.weight(.medium))
            Divider().frame(height: 20)
            ForEach(OverlayModel.Tool.allCases) { tool in
                Button {
                    model.tool = tool
                } label: {
                    Image(systemName: tool.symbol)
                        .frame(width: 28, height: 28)
                        .background(model.tool == tool ? Color.accentColor.opacity(0.25) : .clear, in: .circle)
                        .contentShape(.circle)
                }
                .buttonStyle(.plain)
                .help(tool.title).accessibilityLabel(tool.title)
                .accessibilityAddTraits(model.tool == tool ? .isSelected : [])
            }
            Divider().frame(height: 20)
            Button(say("נקה", "Clear")) { model.userMarks = [] }.buttonStyle(SolidButton()).disabled(model.userMarks.isEmpty)
            Button(say("סיום", "Done")) { NotificationCenter.default.post(name: .kitteEndDrawing, object: nil) }
                .buttonStyle(SolidButton(fill: SolidButton.blue))
                .keyboardShortcut(.defaultAction)
        }
        .padding(.leading, 18).padding(.trailing, 10).padding(.vertical, 8)
        .glassEffect(.regular, in: .capsule)
    }
}

private struct TextNoteField: View {
    @Bindable var model: OverlayModel
    @State private var text = ""
    @FocusState private var focused: Bool

    var body: some View {
        TextField(say("כתוב הערה…", "Write a note…"), text: $text)
            .textFieldStyle(.roundedBorder)
            .typedByLanguage()
            .frame(width: 220)
            .focused($focused)
            .onAppear { focused = true }
            .onSubmit {
                if let p = model.textDraft?.point, !text.isEmpty {
                    model.userMarks.append(Annotation(kind: .text, points: [p], text: text, colorHex: "#FF2D95", byUser: true))
                }
                model.textDraft = nil
            }
            .onExitCommand { model.textDraft = nil }
    }
}

extension Notification.Name {
    static let kitteEndDrawing = Notification.Name("KitteEndDrawing")
}

extension Color {
    init(hex: String) {
        let s = hex.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        let v = UInt64(s, radix: 16) ?? 0xFF2D55
        self.init(red: Double((v >> 16) & 0xFF) / 255, green: Double((v >> 8) & 0xFF) / 255, blue: Double(v & 0xFF) / 255)
    }
}
