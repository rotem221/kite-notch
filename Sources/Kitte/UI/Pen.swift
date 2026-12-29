import AppKit
import KitteKit
import SwiftUI

/// Draws strokes the way a hand does: the line grows from its start, the
/// inside is coloured in with a brush, words are written in their direction.
/// The same pen draws pictures and the marks on the screen.
enum Pen {
    static func path(_ steps: [Drawing.Step]) -> Path {
        var p = Path()
        for s in steps {
            switch s {
            case .move(let a): p.move(to: a)
            case .line(let a): p.addLine(to: a)
            case .curve(let a, let b, let c): p.addCurve(to: c, control1: a, control2: b)
            case .close: p.closeSubpath()
            }
        }
        return p
    }

    static func color(_ i: Drawing.Ink, _ ink: Color) -> Color { (i.hex.map { Color(hex: $0) } ?? ink).opacity(i.alpha) }

    private static func shading(_ p: Drawing.Paint, _ ink: Color) -> GraphicsContext.Shading {
        func gradient(_ stops: [Drawing.Stop]) -> Gradient { Gradient(stops: stops.sorted { $0.at < $1.at }.map { .init(color: color($0.ink, ink), location: $0.at) }) }
        switch p {
        case .ink(let i): return .color(color(i, ink))
        case .linear(let s, let a, let b): return .linearGradient(gradient(s), startPoint: a, endPoint: b)
        case .radial(let s, let c, let r): return .radialGradient(gradient(s), center: c, startRadius: 0, endRadius: r)
        }
    }

    /// Paints `e` as far as `progress` (0-1) and returns where the pen is.
    @discardableResult
    static func paint(_ e: Drawing.Element, progress: Double = 1, in context: GraphicsContext, ink: Color) -> CGPoint? {
        guard progress > 0 else { return nil }
        var ctx = context
        ctx.opacity *= e.opacity
        if let w = e.words { return write(w, e.fill, progress, ctx, ink) }
        let whole = path(e.path)
        var tip: CGPoint?
        // With an outline the colour goes in behind it, a little later.
        let line = e.stroke == nil ? 1 : min(1, progress / (e.fill == nil ? 1 : 0.55))
        let inside = e.stroke == nil ? progress : max(0, (progress - 0.4) / 0.6)
        func both(_ ctx: GraphicsContext) {
            if let fill = e.fill, inside > 0 {
                let style = FillStyle(eoFill: e.evenOdd)
                if inside >= 1 { ctx.fill(whole, with: shading(fill, ink), style: style) } else {
                    let brush = brushing(whole.boundingRect)
                    var c = ctx
                    c.clip(to: whole, style: style)
                    let part = brush.path.trimmedPath(from: 0, to: inside)
                    c.stroke(part, with: shading(fill, ink), style: StrokeStyle(lineWidth: brush.width, lineCap: .round, lineJoin: .round))
                    tip = part.currentPoint
                }
            }
            if let stroke = e.stroke {
                let style = StrokeStyle(lineWidth: e.width, lineCap: e.roundCap ? .round : .butt, lineJoin: e.roundJoin ? .round : .miter, dash: e.dash.map { CGFloat($0) })
                let part = line >= 1 ? whole : whole.trimmedPath(from: 0, to: line)
                ctx.stroke(part, with: shading(stroke, ink), style: style)
                if line < 1 { tip = part.currentPoint }
            }
        }
        // See-through as one shape, not where its line and its inside overlap.
        if e.opacity < 1, e.fill != nil, e.stroke != nil { ctx.drawLayer { both($0) } } else { both(ctx) }
        return tip ?? whole.currentPoint
    }

    /// Strokes from side to side that together cover `r`.
    private static func brushing(_ r: CGRect) -> (path: Path, width: CGFloat) {
        let tall = r.height >= r.width
        let long = tall ? r.height : r.width, short = tall ? r.width : r.height
        let passes = min(9, max(2, (long / max(1, short) * 3).rounded(.up)))
        let gap = long / passes
        var p = Path()
        for k in 0...Int(passes) {
            let along = CGFloat(k) * gap, across: CGFloat = k % 2 == 0 ? 0 : short
            let at = tall ? CGPoint(x: r.minX + across, y: r.minY + along) : CGPoint(x: r.minX + along, y: r.minY + across)
            if k == 0 { p.move(to: at) } else { p.addLine(to: at) }
        }
        return (p, max(1, gap * 2.3))
    }

    private static func write(_ w: Drawing.Words, _ fill: Drawing.Paint?, _ progress: Double, _ context: GraphicsContext, _ ink: Color) -> CGPoint? {
        var ctx = context
        let color: Color = if case .ink(let i) = fill { Pen.color(i, ink) } else { ink }
        let text = ctx.resolve(Text(w.text).font(Fonts.family(w.font).map { Font(NSFont.named($0, size: w.size, bold: w.bold)) } ?? .system(size: w.size, weight: w.bold ? .bold : .medium)).foregroundStyle(color))
        let size = text.measure(in: CGSize(width: 10_000, height: 10_000)), base = text.firstBaseline(in: size)
        let x = w.anchor == .start ? w.at.x : w.anchor == .middle ? w.at.x - size.width / 2 : w.at.x - size.width
        let r = CGRect(x: x, y: w.at.y - base, width: size.width, height: size.height)
        let done = size.width * progress, rtl = w.text.isHebrew
        if progress < 1 { ctx.clip(to: Path(CGRect(x: rtl ? r.maxX - done : r.minX, y: r.minY, width: done, height: r.height))) }
        ctx.draw(text, in: r)
        return CGPoint(x: rtl ? r.maxX - done : r.minX + done, y: w.at.y)
    }

    /// The pencil, its point on `tip` (in points, whatever the drawing's scale).
    static func pencil(at tip: CGPoint, color: Color, in context: GraphicsContext) {
        var c = context
        c.opacity = 1
        c.translateBy(x: tip.x, y: tip.y)
        c.rotate(by: .degrees(32))
        c.addFilter(.shadow(color: .black.opacity(0.28), radius: 2.5, x: 1, y: 2))
        c.drawLayer { l in
            var wood = Path()
            wood.move(to: .zero); wood.addLine(to: CGPoint(x: 4.5, y: -11)); wood.addLine(to: CGPoint(x: -4.5, y: -11)); wood.closeSubpath()
            l.fill(wood, with: .color(Color(hex: "#F3D9B1")))
            var lead = Path()
            lead.move(to: .zero); lead.addLine(to: CGPoint(x: 1.9, y: -4.6)); lead.addLine(to: CGPoint(x: -1.9, y: -4.6)); lead.closeSubpath()
            l.fill(lead, with: .color(color))
            l.fill(Path(CGRect(x: -4.5, y: -36, width: 9, height: 25.2)), with: .color(Color(hex: "#3A6BFF")))
            l.fill(Path(CGRect(x: -1.5, y: -36, width: 3, height: 25.2)), with: .color(Color(hex: "#8FB8FF")))
            l.fill(Path(roundedRect: CGRect(x: -4.5, y: -41, width: 9, height: 6), cornerRadius: 2.5), with: .color(Color(hex: "#22325A")))
        }
    }

    static func tipColor(_ e: Drawing.Element, _ ink: Color) -> Color {
        switch e.stroke ?? e.fill {
        case .ink(let i): color(i, ink)
        case .linear(let s, _, _), .radial(let s, _, _): s.first.map { color($0.ink, ink) } ?? ink
        case nil: ink
        }
    }

    /// A whole picture at a moment of its plan.
    static func paint(_ picture: Drawing, plan: PenPlan, at now: Double, size: CGSize, in context: GraphicsContext, ink: Color, holding: Bool) {
        let k = size.width / picture.box.width
        var ctx = context
        ctx.clip(to: Path(CGRect(origin: .zero, size: size)))
        ctx.scaleBy(x: k, y: k)
        ctx.translateBy(x: -picture.box.minX, y: -picture.box.minY)
        var tip: (CGPoint, Color)?, latest = 0.0
        for (i, e) in picture.elements.enumerated() {
            let p = plan.progress(i, at: now)
            // (In a corrected drawing what comes after may be there already.)
            guard p > 0 else { continue }
            let at = paint(e, progress: p, in: ctx, ink: ink)
            if let at, plan.strokes[i].start >= latest { latest = plan.strokes[i].start; tip = (at, tipColor(e, ink)) }
        }
        guard holding else { return }
        let (at, color) = tip ?? (CGPoint(x: picture.box.midX, y: picture.box.midY), ink)
        pencil(at: CGPoint(x: min(size.width, max(0, (at.x - picture.box.minX) * k)), y: min(size.height, max(0, (at.y - picture.box.minY) * k))), color: color, in: context)
    }
}

/// A drawing on its paper, drawn while the user looks.
struct PictureView: View {
    let picture: Drawing
    let plan: PenPlan
    let size: CGSize
    let ink: Color
    /// Still being drawn, or still being written.
    let drawing: Bool
    /// (A fixed moment, for pictures of it.)
    var moment: Double?

    var body: some View {
        TimelineView(.animation(minimumInterval: 1 / 60, paused: !drawing || moment != nil)) { time in
            let now = moment ?? (drawing ? time.date.timeIntervalSinceReferenceDate : .infinity)
            Canvas { ctx, _ in Pen.paint(picture, plan: plan, at: now, size: size, in: ctx, ink: ink, holding: drawing) }
        }
        .frame(width: size.width, height: size.height)
        .allowsHitTesting(false)
        .environment(\.layoutDirection, .leftToRight)
        .accessibilityElement()
        .accessibilityLabel(say("ציור", "Drawing"))
    }
}
