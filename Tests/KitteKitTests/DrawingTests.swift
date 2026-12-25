import CoreGraphics
import Testing
@testable import KitteKit

@Suite struct PictureTests {
    func ends(_ d: String) -> [CGPoint] {
        SVGReader.path(d).compactMap { switch $0 { case .move(let p), .line(let p): p; case .curve(_, _, let p): p; case .close: nil } }
    }
    func near(_ a: CGPoint, _ x: Double, _ y: Double) -> Bool { hypot(a.x - x, a.y - y) < 0.01 }

    @Test func pathsInEveryCommand() {
        #expect(ends("M10 10 20 10h5v5l-5-5z") == [CGPoint(x: 10, y: 10), CGPoint(x: 20, y: 10), CGPoint(x: 25, y: 10), CGPoint(x: 25, y: 15), CGPoint(x: 20, y: 10)])
        #expect(SVGReader.path("M0 0C1 1 2 1 3 0S5-1 6 0") == [.move(.zero), .curve(CGPoint(x: 1, y: 1), CGPoint(x: 2, y: 1), CGPoint(x: 3, y: 0)), .curve(CGPoint(x: 4, y: -1), CGPoint(x: 5, y: -1), CGPoint(x: 6, y: 0))])
        #expect(ends("M0 0q5 5 10 0t10 0") == [.zero, CGPoint(x: 10, y: 0), CGPoint(x: 20, y: 0)])
        #expect(ends("M1.5.5-2-3e1") == [CGPoint(x: 1.5, y: 0.5), CGPoint(x: -2, y: -30)])
        // After a z, a relative move starts from where the shape started.
        #expect(ends("M10 10h10v10zm5 5h1").last == CGPoint(x: 16, y: 15))
    }

    @Test func arcsKeepTheirRadius() {
        // Flags may touch the next number.
        let half = SVGReader.path("M0 0a10 10 0 0120 0")
        #expect(half.count == 3)
        guard case .curve(_, _, let top) = half[1] else { Issue.record("no curve"); return }
        #expect(near(top, 10, -10))
        #expect(ends("M0 0a10 10 0 0120 0").last.map { near($0, 20, 0) } == true)
        #expect(SVGReader.path("M0 0A0 5 0 0 1 9 9").last == .line(CGPoint(x: 9, y: 9)))
    }

    @Test func aWholeDrawing() throws {
        let p = try #require(Drawing(svg: """
        <?xml version="1.0"?><svg viewBox="0 0 200 100"><defs><linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stop-color="skyblue"/><stop offset="1" stop-color="#fff"/></linearGradient></defs>
        <rect width="200" height="100" fill="url(#sky)"/><!-- a <sun> -->
        <g transform="translate(10,20) scale(2)" fill="none" stroke="rgb(255, 0,0)" stroke-width="3"><circle cx="5" cy="5" r="5"/></g>
        <path d="M0 0L5 5" style="stroke:navy;fill:none"/><text x="100" y="50" text-anchor="middle" font-size="20">שלום &amp; ברכה</text></svg>
        """))
        #expect(p.box == CGRect(x: 0, y: 0, width: 200, height: 100) && p.complete && p.elements.count == 4)
        #expect(p.elements[0].fill == .linear([.init(at: 0, ink: .init(hex: "#87CEEB", alpha: 1)), .init(at: 1, ink: .init(hex: "#FFFFFF", alpha: 1))], from: .zero, to: CGPoint(x: 0, y: 100)))
        #expect(p.elements[1].stroke == .ink(.init(hex: "#FF0000", alpha: 1)) && p.elements[1].fill == nil && p.elements[1].width == 6)
        #expect(p.elements[1].path.first == .move(CGPoint(x: 10, y: 30)))
        #expect(p.elements[2].stroke == .ink(.init(hex: "#000080", alpha: 1)))
        #expect(p.elements[3].words?.text == "שלום & ברכה" && p.elements[3].words?.anchor == .middle)
    }

    @Test func oneStillBeingWrittenGrows() throws {
        let svg = #"<svg viewBox="0 0 10 10"><circle cx="5" cy="5" r="4"/><g fill="red"><rect width="2" height="2"/></g><text x="1" y="1">היי</text></svg>"#
        var before: [Drawing.Element] = []
        for n in 0...svg.count {
            guard let p = Drawing(svg: String(svg.prefix(n))) else { continue }
            // What is drawn already never changes.
            #expect(Array(p.elements.prefix(before.count)) == before)
            #expect(p.complete == (n == svg.count))
            before = p.elements
        }
        #expect(before.count == 3)
        #expect(Drawing(svg: "<svg viewB") == nil)
    }

    @Test func whatIsNotADrawingIsLeftOut() throws {
        let p = try #require(Drawing(svg: ##"<svg viewBox="0 0 9 9"><style>.a{fill:red}</style><script>x("<rect width='1' height='1'/>")</script><image href="https://example.com/a.png"/><clipPath id="c"><rect width="1" height="1"/></clipPath><path d="M0 0 oops"/><path d=""/><rect width="3" height="3" fill="none"/><line x1="0" y1="0" x2="3" y2="3" stroke="#0008"/></svg>"##))
        #expect(p.elements.count == 1)
    }

    @Test func colours() {
        #expect(SVGReader.color("hsl(120, 100%, 25%)") == .init(hex: "#008000", alpha: 1))
        #expect(SVGReader.color("rgba(10,20,30,.5)") == .init(hex: "#0A141E", alpha: 0.5))
        #expect(SVGReader.color("#f00") == .init(hex: "#FF0000", alpha: 1))
        #expect(SVGReader.color("currentColor") == .init(hex: nil, alpha: 1))
        #expect(SVGReader.color("none") == nil)
    }

    @Test func aRotationTurnsAroundItsPoint() {
        let p = CGPoint(x: 20, y: 10).applying(SVGReader.transform("translate(5 0) rotate(90 10 10)"))
        #expect(near(p, 15, 20))
    }
}

@Suite struct PenTests {
    @Test func drawingGetsTheStrongModel() {
        #expect(RequestTier.classify("תצייר לי חתול") == .standard && RequestTier.classify("draw a cat") == .standard)
        #expect(RequestTier.classify("תפתח מחשבון") == .quick)
    }

    @Test func thePenKeepsAHandsPace() {
        var plan = PenPlan()
        plan.take([750, 375], now: 10, complete: false)
        #expect(plan.strokes.map(\.start) == [10, 11] && plan.end == 11.5)
        #expect(plan.progress(0, at: 9.9) == 0 && plan.progress(0, at: 11) == 1 && plan.progress(1, at: 10.9) == 0)
        // More came in: what has begun keeps its time.
        plan.take([750, 375, 750], now: 10.5, complete: true)
        #expect(plan.strokes[0].start == 10 && plan.strokes.map(\.start) == [10, 11, 11.5])
        // It had finished and waited: the next stroke starts now, not in the past.
        plan.take([750, 375, 750, 75], now: 20, complete: true)
        #expect(plan.strokes[3].start == 20)
    }

    @Test func itHurriesWhenBehind() {
        var plan = PenPlan()
        plan.take(Array(repeating: 750, count: 100), now: 0, complete: true)
        #expect(abs(plan.end - 9) < 0.001)
        var still = PenPlan()
        still.take([750, 750], now: 5, complete: true, instant: true)
        #expect(still.progress(1, at: 5) == 1)
    }

    @Test func marksBecomeStrokes() {
        // A wave runs smoothly; a diamond keeps its corners.
        let wave = Drawing.Element.through([CGPoint(x: 0, y: 0), CGPoint(x: 10, y: 3), CGPoint(x: 20, y: 0), CGPoint(x: 30, y: 3)], closed: false)
        #expect(wave.dropFirst().allSatisfy { if case .curve = $0 { true } else { false } })
        let diamond = Drawing.Element.through([CGPoint(x: 5, y: 0), CGPoint(x: 10, y: 5), CGPoint(x: 5, y: 10), CGPoint(x: 0, y: 5)], closed: true)
        #expect(diamond.dropFirst().dropLast().allSatisfy { if case .line = $0 { true } else { false } } && diamond.last == .close)
        let ring = Drawing.Element(Annotation(kind: .circle, points: [CGPoint(x: 0, y: 0), CGPoint(x: 20, y: 20)]))
        #expect(ring.bounds.minX == -6 && ring.fill == nil && abs(ring.length - 2 * .pi * 16) < 1)
        let arrow = Drawing.Element(Annotation(kind: .arrow, points: [CGPoint(x: 0, y: 0), CGPoint(x: 100, y: 0)]))
        #expect(arrow.path.contains(.line(CGPoint(x: 100, y: 0))))
    }

    @Test func aDrawingIsReadWhileItIsWritten() {
        let text = #"מצייר ```json {"calls": [{"tool": "left_click", "coordinate": [1, 2]}, {"tool": "draw", "paper": "none", "svg": "<svg viewBox='0 0 9 9'><path d=\"M0 0\"/><circle r='3'/></svg>"}]} ```"#
        var stream = CallStream(), seen: [String] = [], calls = 0
        for c in text {
            calls += stream.feed(String(c)).count
            if c == ">", let raw = stream.unfinished("draw") { seen.append(raw["svg"]?.stringValue ?? "") }
        }
        #expect(calls == 2 && seen.count == 4)
        #expect(seen.first == "<svg viewBox='0 0 9 9'>" && seen[1].hasSuffix("<path d=\"M0 0\"/>"))
        #expect(stream.unfinished("draw") == nil)
    }
}
