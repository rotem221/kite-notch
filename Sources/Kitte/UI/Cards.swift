import AppKit
import Observation
import KitteKit
import SwiftUI

/// The cards on the screen, one small window each, so the user can select
/// their text, drag them anywhere, pin them, make the text bigger or
/// smaller, copy and close them.
@MainActor
final class CardWindows {
    /// Look used when the model leaves background and colours out.
    var style: AnswerStyle = .dark
    /// Colours the user asked for (through the agent); nil = from the style.
    var defaultBackground: String?
    var defaultText: String?
    /// True while a task runs: the agent's own clicks and keys must not close cards.
    var isBusy: () -> Bool = { false }
    /// Called when a card with a ring closes (the ring lives in the overlay).
    var onClose: (String) -> Void = { _ in }

    private var panels: [String: CardPanel] = [:]
    private var monitor: Any?
    /// The last drawings, whole: one can be saved after it was closed.
    private var drawings: [ScreenCard] = []

    var isEmpty: Bool { panels.isEmpty }

    func show(_ card: ScreenCard) {
        var card = card
        if card.backgroundHex == nil { card.backgroundHex = defaultBackground }
        if card.textHex == nil, card.backgroundHex == defaultBackground { card.textHex = defaultText }
        if card.picture?.complete == true {
            drawings.removeAll { $0.id == card.id }
            drawings = drawings.suffix(7) + [card]
        }
        // A few words never land on a drawing: they come under it.
        if card.id == "brief", let sheet = panels.values.first(where: { $0.state.card.picture != nil && $0.isVisible }) {
            card.placement = .near(sheet.quartzFrame().insetBy(dx: CardView.margin, dy: CardView.margin))
        }
        // (One that is on its way out cannot take new words: a new one does.)
        if let panel = panels[card.id], !panel.closing {
            panel.update(card, style: style)
        } else {
            let panel = CardPanel(card: card, style: style)
            panel.onClose = { [weak self, weak panel] id in self?.closed(id, panel) }
            panels[card.id] = panel
            panel.present()
        }
        installMonitor()
    }

    /// How long the pen still needs for what is on the screen.
    var drawingLeft: Double {
        panels.values.filter(\.state.drawing).map { $0.state.plan.end - Date().timeIntervalSinceReferenceDate }.max() ?? 0
    }

    /// A drawing as it is now, where the user has it (nil: the last one).
    func drawn(id: String?) -> ScreenCard? {
        guard let last = id.map({ id in drawings.last { $0.id == id } }) ?? drawings.last else { return nil }
        if let panel = panels[last.id], !panel.closing, panel.state.card.picture == last.picture { return panel.state.card }
        return last
    }

    /// Saves a drawing (nil: the last one) as a picture file.
    func save(id: String?, name: String?, folder: String?) -> Result<URL, DrawingFile.SaveError> {
        guard let card = id.map({ id in drawings.last { $0.id == id } }) ?? drawings.last else {
            return .failure(.init(drawings.isEmpty ? "There is no drawing to save." : "No drawing \"\(id ?? "")\". Drawings: \(drawings.map(\.id).joined(separator: ", "))."))
        }
        let result = DrawingPicture.save(card, name: name, folder: folder)
        if case .success(let url) = result, let panel = panels[card.id] { panel.state.saved = url }
        return result
    }

    func close(id: String?) {
        if let id {
            panels[id]?.dismiss()
        } else {
            panels.values.forEach { $0.dismiss() }
        }
    }

    /// Moves any card that covers `point` (global) out of the agent's way.
    func avoid(_ point: CGPoint) {
        for panel in panels.values where panel.covers(point) { panel.moveAway(from: point) }
    }

    /// The cards on the screen, for the brain (the status line is not one of its blocks).
    var infos: [ScreenCardInfo] {
        panels.values.filter { $0.isVisible && $0.state.card.id != "status" }
            .map { ScreenCardInfo(id: $0.state.card.id, text: $0.state.card.text, frame: $0.quartzFrame(), isDrawing: $0.state.card.picture != nil) }
    }

    /// Moves a card, its content kept (with the dashed "picked up" look).
    func move(id: String, to placement: ScreenCard.Placement) -> Bool {
        guard let panel = panels[id], panel.isVisible else { return false }
        panel.move(to: placement)
        return true
    }

    /// Global (Quartz) frames of the cards on the screen.
    var frames: [String: CGRect] { panels.mapValues { $0.quartzFrame() } }

    /// Closes the cards the user has not pinned or moved.
    func closeLoose() {
        panels.values.filter(\.isLoose).forEach { $0.dismiss() }
    }

    private func closed(_ id: String, _ panel: CardPanel?) {
        // Another card has its place already.
        guard panels[id] === panel else { return }
        panels[id] = nil
        onClose(id)
        if panels.isEmpty, let m = monitor {
            NSEvent.removeMonitor(m)
            monitor = nil
        }
    }

    /// A click elsewhere or Esc closes loose cards (not while the agent works:
    /// its own clicks would close them).
    private func installMonitor() {
        guard monitor == nil else { return }
        monitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown, .keyDown]) { [weak self] event in
            let isEscape = event.type == .keyDown && event.keyCode == 53
            let isClick = event.type != .keyDown
            MainActor.assumeIsolated {
                guard let self, !self.isBusy(), isEscape || isClick else { return }
                let now = Date()
                self.panels.values
                    .filter { $0.isLoose && now.timeIntervalSince($0.shownAt) > 0.6 }
                    .forEach { $0.dismiss() }
            }
        }
    }
}

@Observable
final class CardState {
    var card: ScreenCard
    var style: AnswerStyle
    var scale: Double = 1
    var pinned = false
    var hovering = false
    var copied = false
    /// Kitte is moving the card: a marching dashed frame while it glides.
    var moving = false
    /// When each stroke of the card's drawing is drawn, and whether the pen is at it.
    var plan = PenPlan()
    var drawing = false
    /// (A fixed moment of the drawing, for pictures of it.)
    var moment: Double?
    @ObservationIgnored private var penTask: Task<Void, Never>?
    /// Where the drawing was saved: its button then shows the file.
    var saved: URL?
    /// Drives the open / close spring (scale, blur, fade).
    var shown = false

    init(card: ScreenCard, style: AnswerStyle) {
        self.card = card
        self.style = style
        drawOn()
    }

    /// Gives the pen what the drawing has now (more of it may still be written).
    /// `before`: the picture that was there, when this is a correction of it.
    func drawOn(after before: Drawing? = nil, now: Double = Date().timeIntervalSinceReferenceDate) {
        guard let picture = card.picture else { return }
        let k = card.pictureSize.width / picture.box.width
        let lengths = picture.elements.map { $0.length * k }, instant = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        if let pen = card.pen {
            plan = PenPlan(lengths, pen: pen, now: now, instant: instant, before: drawing ? plan : nil, was: before.map { picture.was(in: $0, pen: pen) } ?? [])
        } else {
            plan.take(lengths, now: now, complete: picture.complete, instant: instant)
        }
        drawing = card.pen == nil || plan.end > now
        penTask?.cancel()
        // Finished; or nothing more came for a while (the brain broke off).
        let left = plan.end - now + (picture.complete ? 0.15 : 12)
        penTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(max(0, left)))
            if !Task.isCancelled { self?.drawing = false }
        }
    }
}

final class CardPanel: NSPanel {
    let state: CardState
    var onClose: (String) -> Void = { _ in }
    private(set) var shownAt = Date()
    private var hosting: NSHostingView<CardView>!
    private var remaining: Double
    private var timer: Timer?
    private var placing = false
    private(set) var closing = false

    init(card: ScreenCard, style: AnswerStyle) {
        state = CardState(card: card, style: style)
        remaining = card.seconds
        super.init(contentRect: NSRect(x: 0, y: 0, width: 200, height: 60), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .statusBar
        isMovableByWindowBackground = true
        isReleasedWhenClosed = false
        hidesOnDeactivate = false
        becomesKeyOnlyIfNeeded = true
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        sharingType = .readOnly
        hosting = NSHostingView(rootView: CardView(state: state, actions: actions))
        contentView = hosting
        NotificationCenter.default.addObserver(forName: NSWindow.didMoveNotification, object: self, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, !self.placing else { return }
                self.state.pinned = true // the user moved it: it stays
            }
        }
    }

    override var canBecomeKey: Bool { true }

    /// Closes on a click elsewhere: not pinned, not moved, and not meant to
    /// stay until closed (seconds 0).
    var isLoose: Bool { !state.pinned && state.card.seconds > 0 }

    private var actions: CardView.Actions {
        CardView.Actions(
            close: { [weak self] in self?.dismiss() },
            togglePin: { [weak self] in self?.state.pinned.toggle() },
            bigger: { [weak self] in self?.rescale(1.15) },
            smaller: { [weak self] in self?.rescale(1 / 1.15) },
            copy: { [weak self] in
                guard let self else { return }
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(self.state.card.text, forType: .string)
                self.state.copied = true
                DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) { self.state.copied = false }
            },
            save: { [weak self] in
                guard let state = self?.state else { return }
                if let url = state.saved, FileManager.default.fileExists(atPath: url.path) { return NSWorkspace.shared.activateFileViewerSelecting([url]) }
                switch DrawingPicture.save(state.card, name: nil, folder: nil) {
                case .success(let url): state.saved = url
                case .failure: NSSound.beep()
                }
            },
            sizeChanged: { [weak self] in self?.fitKeepingTop() }
        )
    }

    func present() {
        state.shown = false
        place()
        alphaValue = 1
        orderFrontRegardless()
        DispatchQueue.main.async { [weak self] in
            withAnimation(.spring(response: 0.42, dampingFraction: 0.78)) { self?.state.shown = true }
        }
        startTimer()
    }

    func update(_ card: ScreenCard, style: AnswerStyle) {
        let moved = state.pinned, old = state.card
        // Another picture in the same place is drawn from its first stroke.
        if card.pen == nil, let new = card.picture, let before = old.picture, !new.elements.starts(with: before.elements) { state.plan = PenPlan() }
        if card.picture != old.picture { state.saved = nil }
        state.card = card
        state.style = style
        state.drawOn(after: old.picture)
        remaining = card.seconds
        shownAt = Date()
        // The same sheet with more strokes on it: it stays where it is.
        if card.picture != nil, old.picture != nil, card.pictureSize == old.pictureSize, card.text == old.text, card.placement == old.placement { return }
        if moved { fitKeepingTop() } else { place() }
    }

    func move(to placement: ScreenCard.Placement) {
        var card = state.card
        card.placement = placement
        state.card = card
        state.pinned = false
        remaining = max(remaining, 8) // time to read it in its new place
        place()
    }

    private func rescale(_ f: Double) {
        state.scale = min(4, max(0.5, state.scale * f))
        state.pinned = true
        fitKeepingTop()
    }

    // MARK: Placement (global Quartz points → Cocoa)

    private static var primaryHeight: CGFloat { NSScreen.screens.first?.frame.height ?? 0 }

    private func cocoa(_ quartz: CGRect) -> NSRect {
        NSRect(x: quartz.minX, y: Self.primaryHeight - quartz.maxY, width: quartz.width, height: quartz.height)
    }

    func covers(_ p: CGPoint) -> Bool { quartzFrame().insetBy(dx: -28, dy: -28).contains(p) }

    /// Kitte takes the card and moves it, so the user sees it happen: a dashed
    /// frame runs around it, it glides to the new place, the frame lets go.
    private func glide(to origin: CGPoint, size: CGSize) {
        placing = true
        withAnimation(.easeOut(duration: 0.15)) { state.moving = true }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
            guard let self else { return }
            NSAnimationContext.runAnimationGroup { ctx in
                ctx.duration = 0.5
                ctx.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
                self.animator().setFrame(self.cocoa(CGRect(origin: origin, size: size)), display: true)
            } completionHandler: { [weak self] in
                MainActor.assumeIsolated {
                    guard let self else { return }
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
                        withAnimation(.easeIn(duration: 0.2)) { self.state.moving = false }
                        self.placing = false
                    }
                }
            }
        }
    }

    /// Slides the card to the free corner farthest from `p` on its display.
    func moveAway(from p: CGPoint) {
        let size = quartzFrame().size
        let d = state.card.display
        let m: CGFloat = 8
        let spots = [
            CGPoint(x: d.minX + m, y: d.minY + 50), CGPoint(x: d.maxX - size.width - m, y: d.minY + 50),
            CGPoint(x: d.minX + m, y: d.maxY - size.height - 100), CGPoint(x: d.maxX - size.width - m, y: d.maxY - size.height - 100),
        ]
        let best = spots.max { a, b in
            hypot(a.x + size.width / 2 - p.x, a.y + size.height / 2 - p.y) < hypot(b.x + size.width / 2 - p.x, b.y + size.height / 2 - p.y)
        }!
        glide(to: best, size: size)
    }

    func quartzFrame() -> CGRect {
        CGRect(x: frame.minX, y: Self.primaryHeight - frame.maxY, width: frame.width, height: frame.height)
    }

    private func place() {
        hosting.layoutSubtreeIfNeeded()
        let size = hosting.fittingSize
        let d = state.card.display
        let margin: CGFloat = 16
        var origin: CGPoint
        switch state.card.placement {
        case .near(let r):
            let x = r.midX - size.width / 2
            if r.maxY + 10 + size.height < d.maxY - 80 {
                origin = CGPoint(x: x, y: r.maxY + 10)
            } else if r.minY - 10 - size.height > d.minY + 30 {
                origin = CGPoint(x: x, y: r.minY - 10 - size.height)
            } else if r.maxX + 14 + size.width < d.maxX {
                origin = CGPoint(x: r.maxX + 14, y: r.midY - size.height / 2)
            } else {
                origin = CGPoint(x: r.minX - 14 - size.width, y: r.midY - size.height / 2)
            }
        case .at(let p):
            origin = CGPoint(x: p.x - CardView.margin, y: p.y - CardView.margin)
        case .place(let p):
            let cx = d.midX - size.width / 2
            switch p {
            case .top where state.card.id == "brief":
                // A short spoken reply: plain words a little lower, clear of the notch.
                origin = CGPoint(x: cx, y: d.minY + d.height * 0.22)
            case .top: origin = CGPoint(x: cx, y: d.minY + d.height * 0.12)
            case .center: origin = CGPoint(x: cx, y: d.midY - size.height / 2)
            case .bottom: origin = CGPoint(x: cx, y: d.maxY - size.height - 110)
            case .topLeft: origin = CGPoint(x: d.minX + margin, y: d.minY + 50)
            case .topRight: origin = CGPoint(x: d.maxX - size.width - margin, y: d.minY + 50)
            case .bottomLeft: origin = CGPoint(x: d.minX + margin, y: d.maxY - size.height - 110)
            case .bottomRight: origin = CGPoint(x: d.maxX - size.width - margin, y: d.maxY - size.height - 110)
            case .nearCursor: origin = CGPoint(x: cx, y: d.minY + d.height * 0.12)
            }
        }
        // Out of the way of the window in use (and of what it points at):
        // beside it, not on top of it.
        if case .at = state.card.placement {} else if state.card.id == "brief" {
            // A few spoken words stay where they were put: lower than the notch, for a moment.
        } else {
            var avoid: [CGRect] = []
            if case .near(let r) = state.card.placement {
                avoid.append(r.insetBy(dx: -8, dy: -8))
                if let w = WindowLookup.window(containing: CGPoint(x: r.midX, y: r.midY)) { avoid.append(w) }
            } else if state.card.id != "status", let w = WindowLookup.windowInUse() {
                avoid.append(w)
            }
            let fills = avoid.contains { $0.width >= d.width * 0.92 && $0.height >= d.height * 0.75 }
            avoid = avoid.filter { $0.intersects(d) && $0.width < d.width * 0.92 }
            if fills, state.card.id != "status" {
                // The window in use fills the screen: no free side. The
                // answer comes out under Kitte's pill, over the page's top
                // (its header), not over what is being worked on.
                let anchor = UserDefaults.standard.array(forKey: "BubbleAnchor") as? [Double]
                let cx = anchor.map { CGFloat($0[0]) } ?? d.midX
                let x = (cx >= d.minX && cx <= d.maxX) ? cx : d.midX
                origin = CGPoint(x: x - size.width / 2, y: d.minY + 128)
            } else if !avoid.isEmpty {
                origin = FreeSpot.origin(size: size, display: d, avoid: avoid, preferred: origin)
            }
        }
        if case .at = state.card.placement {
            // Where it was asked for, as long as all of it is on the screen.
            let m = CardView.margin
            origin.x = min(max(origin.x, d.minX - m), d.maxX - size.width + m)
            origin.y = min(max(origin.y, d.minY - m), d.maxY - size.height + m)
        } else {
            origin.x = min(max(origin.x, d.minX + 8), d.maxX - size.width - 8)
            origin.y = min(max(origin.y, d.minY + 30), d.maxY - size.height - 8)
        }
        let now = quartzFrame()
        if isVisible, state.shown, !placing, hypot(origin.x - now.minX, origin.y - now.minY) > 40 {
            setQuartz(CGRect(origin: now.origin, size: size))
            glide(to: origin, size: size)
        } else {
            setQuartz(CGRect(origin: origin, size: size))
        }
    }

    /// Every second: when the window in use now lies over the bubble (it
    /// moved, or another one came forward), the bubble slides aside.
    private func keepClear() {
        guard !state.pinned, !state.hovering, !state.drawing, !closing, isVisible, state.card.id != "status", state.card.id != "brief" else { return }
        if case .at = state.card.placement { return }
        guard let w = WindowLookup.windowInUse(), w.width < state.card.display.width * 0.92 else { return }
        let me = quartzFrame()
        guard FreeSpot.coverage(of: me, by: w) > 0.15 else { return }
        let target = FreeSpot.origin(size: me.size, display: state.card.display, avoid: [w], preferred: me.origin)
        guard hypot(target.x - me.minX, target.y - me.minY) > 20 else { return }
        glide(to: target, size: me.size)
    }
    private var clearTick = 0

    private func fitKeepingTop() {
        hosting.layoutSubtreeIfNeeded()
        let size = hosting.fittingSize
        let q = quartzFrame()
        setQuartz(CGRect(x: q.minX, y: q.minY, width: size.width, height: size.height))
    }

    private func setQuartz(_ q: CGRect) {
        placing = true
        setFrame(cocoa(q), display: true)
        placing = false
    }

    // MARK: Time

    private func startTimer() {
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 0.25, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.clearTick += 1
                if self.clearTick % 4 == 0 { self.keepClear() }
                guard self.state.card.seconds > 0, !self.state.pinned, !self.state.hovering else { return }
                self.remaining -= 0.25
                if self.remaining <= 0 { self.dismiss() }
            }
        }
    }

    func dismiss() {
        guard !closing else { return }
        closing = true
        timer?.invalidate()
        withAnimation(.easeIn(duration: 0.2)) { state.shown = false }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.22) { [weak self] in
            guard let self else { return }
            self.orderOut(nil)
            self.onClose(self.state.card.id)
        }
    }
}

extension NSFont {
    /// A font of a family that is installed, bold where the family has it.
    static func named(_ family: String, size: CGFloat, bold: Bool = false) -> NSFont {
        let manager = NSFontManager.shared
        return (bold ? manager.font(withFamily: family, traits: .boldFontMask, weight: 9, size: size) : nil)
            ?? manager.font(withFamily: family, traits: [], weight: 5, size: size)
            ?? NSFont(descriptor: NSFontDescriptor(fontAttributes: [.family: family]), size: size) ?? .systemFont(ofSize: size)
    }
}

// MARK: - The card

struct CardView: View {
    struct Actions {
        var close: () -> Void
        var togglePin: () -> Void
        var bigger: () -> Void
        var smaller: () -> Void
        var copy: () -> Void
        var save: () -> Void = {}
        var sizeChanged: () -> Void
    }

    @Bindable var state: CardState
    let actions: Actions

    /// Clear room around the card in its window.
    static let margin: CGFloat = 26

    private var card: ScreenCard { state.card }
    private var size: CGFloat { CGFloat(card.fontSize * state.scale) }
    private var rtl: Bool { card.text.isHebrew }

    var body: some View {
        content
            .padding(.horizontal, card.hasBackground ? size * 0.8 : card.picture == nil ? 4 : 0)
            .padding(.vertical, card.hasBackground ? size * (card.picture == nil ? 0.55 : 0.8) : card.picture == nil ? 2 : 0)
            .background { background }
            .overlay {
                if state.moving { MovingFrame(color: accent, radius: min(18, size * 0.8)).padding(-5) }
            }
            .overlay {
                // The X sits on the top-left corner, in Hebrew and English alike.
                if state.hovering {
                    ZStack(alignment: .topLeading) {
                        Color.clear
                        toolbar.offset(x: -7, y: -7)
                    }
                    .environment(\.layoutDirection, .leftToRight)
                }
            }
            // Open and close: a soft spring out of a slight blur.
            .scaleEffect(state.shown ? 1 : 0.92, anchor: .top)
            .offset(y: state.shown ? 0 : -10)
            .opacity(state.shown ? 1 : 0)
            .blur(radius: state.shown ? 0 : 5)
            .padding(Self.margin) // room for the X and the whole shadow (never clipped by the window)
            .onHover { state.hovering = $0 }
            .environment(\.layoutDirection, rtl ? .rightToLeft : .leftToRight)
            .fixedSize()
            .onChange(of: state.scale) { actions.sizeChanged() }
    }

    // MARK: Text and drawing

    @ViewBuilder private var content: some View {
        if let picture = card.picture {
            VStack(spacing: size * 0.5) {
                PictureView(picture: picture, plan: state.plan, size: CGSize(width: card.pictureSize.width * state.scale, height: card.pictureSize.height * state.scale),
                            ink: foreground, drawing: state.drawing, moment: state.moment)
                if !card.text.isEmpty { words }
            }
        } else { words }
    }

    @ViewBuilder private var words: some View {
        VStack(alignment: .leading, spacing: size * 0.45) {
            ForEach(Array(card.blocks.enumerated()), id: \.offset) { _, one in
                blockView(one.block, family: one.font)
            }
        }
        .foregroundStyle(foreground)
        .shadow(color: .black.opacity(card.hasBackground ? 0 : 0.9), radius: 1.5, y: 0.5)
        .shadow(color: .black.opacity(card.hasBackground ? 0 : 0.6), radius: 6, y: 2)
        // Bare words over a light page: a wide soft glow keeps them readable, with no bubble.
        .shadow(color: .black.opacity(card.hasBackground ? 0 : 0.55), radius: size * 0.45)
        .textSelection(.enabled)
        .frame(width: contentWidth, alignment: .leading)
        .frame(maxWidth: CGFloat(card.maxWidth) * max(1, state.scale), alignment: .leading)
        .fixedSize(horizontal: false, vertical: true)
    }

    /// The text's own width, measured, capped at the card's maximum: every
    /// line then wraps inside the bubble instead of running past it.
    private var contentWidth: CGFloat {
        let maxW = CGFloat(card.maxWidth) * max(1, state.scale)
        var w: CGFloat = 0
        for (block, family) in card.blocks {
            let text: String, scale: CGFloat, indent: CGFloat
            switch block {
            case .heading(let t, let level): (text, scale, indent) = (t, level == 1 ? 1.45 : 1.2, 0)
            case .bullet(let t): (text, scale, indent) = (t, 1, size * 0.9)
            case .step(_, let t): (text, scale, indent) = (t, 1, size * 1.9)
            case .code(let t): (text, scale, indent) = (t, 0.9, size)
            case .paragraph(let t): (text, scale, indent) = (t, 1, 0)
            case .table(let header, let rows):
                // Each column as wide as its widest cell, plus the gaps between them.
                let all = (header.map { [$0] } ?? []) + rows
                let font = family.map { NSFont.named($0, size: size, bold: true) } ?? NSFont.systemFont(ofSize: size, weight: .semibold)
                let columns = all.map(\.count).max() ?? 0
                var total: CGFloat = CGFloat(max(0, columns - 1)) * size * 1.1
                for c in 0..<columns {
                    total += all.map { $0.indices.contains(c) ? ($0[c].replacingOccurrences(of: "**", with: "") as NSString).size(withAttributes: [.font: font]).width : 0 }.max() ?? 0
                }
                w = max(w, total)
                continue
            }
            let heavy: Bool
            if case .heading = block { heavy = true } else { heavy = card.bold || !card.hasBackground }
            let font = family.map { NSFont.named($0, size: size * scale, bold: heavy) } ?? NSFont.systemFont(ofSize: size * scale, weight: heavy ? .bold : .regular)
            for line in text.split(whereSeparator: \.isNewline) {
                let plain = String(line).replacingOccurrences(of: "**", with: "")
                w = max(w, (plain as NSString).size(withAttributes: [.font: font]).width + indent)
            }
        }
        return min(maxW, ceil(w) + 6)
    }

    @ViewBuilder private func blockView(_ block: CardBlock, family: String?) -> some View {
        let weight: Font.Weight = card.bold || !card.hasBackground ? .semibold : .regular
        // A font the user asked for is shown as it is: bold only when that was asked too.
        let face = { (size: CGFloat, weight: Font.Weight) -> Font in
            guard let family else { return .system(size: size, weight: weight) }
            return Font(NSFont.named(family, size: size, bold: weight == .bold || card.bold))
        }
        switch block {
        case .heading(let t, let level):
            line(t, font: face(size * (level == 1 ? 1.45 : 1.2), .bold))
                .padding(.bottom, size * 0.15)
        case .bullet(let t):
            HStack(alignment: .top, spacing: size * 0.55) {
                // The dot sits in the middle of the first line, however the text wraps.
                Circle().fill(accent).frame(width: size * 0.36, height: size * 0.36)
                    .frame(height: size * 1.2)
                line(t, font: face(size, weight))
            }
        case .step(let n, let t):
            HStack(alignment: .firstTextBaseline, spacing: size * 0.5) {
                Text("\(n)")
                    .font(.system(size: size * 0.8, weight: .bold).monospacedDigit())
                    .foregroundStyle(.white)
                    .frame(width: size * 1.35, height: size * 1.35)
                    .background(Circle().fill(accent))
                line(t, font: face(size, weight))
            }
        case .code(let t):
            Text(t)
                .font(.system(size: size * 0.9, design: .monospaced))
                .padding(size * 0.5)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(RoundedRectangle(cornerRadius: 6).fill(foreground.opacity(0.1)))
                .environment(\.layoutDirection, .leftToRight)
        case .paragraph(let t) where Self.isSources(t):
            // "מקורות: …" under research: small and quiet.
            line(t, font: .system(size: size * 0.72, weight: .medium))
                .opacity(0.62)
                .padding(.top, size * 0.2)
        case .paragraph(let t):
            line(t, font: face(size, weight))
        case .table(let header, let rows):
            let columns = ((header.map { [$0] } ?? []) + rows).map(\.count).max() ?? 0
            Grid(alignment: .leading, horizontalSpacing: size * 1.1, verticalSpacing: size * 0.35) {
                if let header {
                    GridRow {
                        ForEach(0..<columns, id: \.self) { c in
                            Text(ScreenText.attributed(header.indices.contains(c) ? header[c] : ""))
                                .font(face(size * 0.82, .bold)).opacity(0.7)
                        }
                    }
                    Rectangle().fill(foreground.opacity(0.25)).frame(height: 1).gridCellUnsizedAxes(.horizontal)
                }
                ForEach(Array(rows.enumerated()), id: \.offset) { _, row in
                    GridRow {
                        ForEach(0..<columns, id: \.self) { c in
                            Text(ScreenText.attributed(row.indices.contains(c) ? row[c] : ""))
                                .font(face(size, weight))
                        }
                    }
                }
            }
            .padding(.vertical, size * 0.15)
        }
    }

    static func isSources(_ t: String) -> Bool {
        let s = t.trimmingCharacters(in: .whitespaces).lowercased()
        return s.hasPrefix("מקורות:") || s.hasPrefix("מקור:") || s.hasPrefix("sources:") || s.hasPrefix("source:")
    }

    private func line(_ text: String, font: Font) -> some View {
        Text(ScreenText.attributed(text))
            .font(font)
            .lineSpacing(size * 0.15)
            .multilineTextAlignment(.leading) // leading follows the card's direction (right in Hebrew)
            .frame(maxWidth: .infinity, alignment: .leading)
            .fixedSize(horizontal: false, vertical: true)
    }

    // MARK: Colours

    private var backgroundHex: String? {
        if let b = card.backgroundHex { return b == "none" ? nil : b }
        switch state.style {
        case .dark: return "#000000"
        case .light: return "#FFFFFF"
        case .bare: return nil
        }
    }

    private var backgroundOpacity: Double {
        if card.backgroundHex == nil, card.opacity >= 1 { return state.style == .light ? 0.98 : 0.95 }
        return card.opacity
    }

    private var foreground: Color {
        if card.isError { return isLight ? Color(hex: "#C62828") : Color(hex: "#FF6B6B") }
        if let t = card.textHex { return Color(hex: t) }
        return isLight ? .black : .white
    }

    /// True when the background is light enough to need dark text.
    private var isLight: Bool {
        guard card.hasBackground, let hex = backgroundHex else { return false }
        return Self.luminance(hex) * backgroundOpacity + (1 - backgroundOpacity) * 0.2 > 0.55
    }

    private var accent: Color {
        if let b = card.borderHex { return Color(hex: b) }
        // Kitte periwinkle: deeper on light bubbles, lighter on dark ones.
        return isLight ? Color(hex: "#3A5BD9") : Color(hex: "#8FA8FF")
    }

    static func luminance(_ hex: String) -> Double {
        let s = hex.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        let v = UInt64(s, radix: 16) ?? 0
        let r = Double((v >> 16) & 0xFF) / 255, g = Double((v >> 8) & 0xFF) / 255, b = Double(v & 0xFF) / 255
        return 0.2126 * r + 0.7152 * g + 0.0722 * b
    }

    @ViewBuilder private var background: some View {
        let radius = min(18, size * 0.8)
        if card.hasBackground, let hex = backgroundHex {
            RoundedRectangle(cornerRadius: radius, style: .continuous)
                .fill(Color(hex: hex).opacity(backgroundOpacity))
                .overlay {
                    RoundedRectangle(cornerRadius: radius, style: .continuous)
                        .strokeBorder(card.borderHex.map { Color(hex: $0) } ?? (isLight ? .black.opacity(0.08) : .white.opacity(0.1)),
                                      lineWidth: card.borderHex == nil ? 1 : 2)
                }
                .floatingShadow()
        } else if state.hovering {
            // No background: show where the card is while the pointer is over it.
            RoundedRectangle(cornerRadius: 8).strokeBorder(.white.opacity(0.6), style: StrokeStyle(lineWidth: 1, dash: [4, 3]))
                .padding(-4)
        }
    }

    // MARK: Hover: only a small X, and on a drawing a way to keep it

    private var toolbar: some View {
        HStack(spacing: 6) {
            button("xmark", say("סגור", "Close"), actions.close)
            if card.picture?.complete == true {
                if state.saved == nil {
                    button("arrow.down", say("שמור כתמונה", "Save as a picture"), actions.save)
                } else {
                    button("checkmark", say("נשמר. הצג ב-Finder", "Saved. Show in Finder"), actions.save)
                }
            }
        }
    }

    private func button(_ symbol: String, _ label: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 8, weight: .bold))
                .foregroundStyle(isLight ? Color.white : Color.black)
                .frame(width: 18, height: 18)
                .background(Circle().fill(isLight ? Color.black.opacity(0.75) : Color.white.opacity(0.92)))
                .shadow(color: .black.opacity(0.25), radius: 2, y: 1)
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .help(label)
        .accessibilityLabel(label)
    }
}

/// The "picked up" look while Kitte moves a card: a dashed frame that runs around it.
private struct MovingFrame: View {
    let color: Color
    let radius: CGFloat
    var body: some View {
        TimelineView(.animation) { t in
            let phase = CGFloat(t.date.timeIntervalSinceReferenceDate * 28).truncatingRemainder(dividingBy: 20)
            RoundedRectangle(cornerRadius: radius + 4, style: .continuous)
                .strokeBorder(color, style: StrokeStyle(lineWidth: 2, lineCap: .round, dash: [7, 5], dashPhase: -phase))
                .shadow(color: color.opacity(0.5), radius: 4)
        }
        .transition(.opacity)
    }
}

extension View {
    /// The one shadow of every floating bubble: a tight contact shadow and a
    /// wide, light one. Needs about 24 pt of room around it in its window.
    func floatingShadow(_ strength: Double = 1) -> some View {
        self.shadow(color: .black.opacity(0.14 * strength), radius: 1.5, y: 1)
            .shadow(color: .black.opacity(0.16 * strength), radius: 10, y: 6)
    }
}
