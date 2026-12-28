import CoreGraphics
import Testing
@testable import KitteKit

/// A correction changes the part it is about, and nothing else.
@MainActor @Suite struct DrawingChangeTests {
    static let svg = """
    <svg viewBox='0 0 200 200' id='all'><linearGradient id='sun'><stop offset='0' stop-color='gold'/><stop offset='1' stop-color='red'/></linearGradient>
    <rect id='ground' y='150' width='200' height='50' fill='green'/>
    <g id='cat' transform='translate(100 0)' stroke='black'><circle id='head' cx='0' cy='60' r='20' fill='gray'/>
    <g id='ears'><path d='M-15 45L-10 30L-5 42z' fill='pink'/><path d='M5 42L10 30L15 45z' fill='pink'/></g></g>
    <text id='name' x='100' y='190' text-anchor='middle' font-size='20'>מיצי</text><circle cx='5' cy='5' r='2'/></svg>
    """
    let cat = Drawing(svg: Self.svg)!
    func change(_ v: JSONValue) throws -> (drawing: Drawing, pen: Set<Int>) { try cat.changed(DrawingChange(v)) }

    @Test func partsHaveNamesAndPlaces() {
        #expect(cat.elements.count == 6 && cat.parts == ["ground", "cat", "head", "ears", "name"])
        #expect(cat.elements[2].parts == ["cat", "ears"])
        #expect(cat.bounds(of: "ears") == CGRect(x: 85, y: 30, width: 30, height: 15))
        #expect(cat.partsText.hasPrefix("ground 0,150,200,200 · cat 80,30,120,80"))
    }

    @Test func aPartWrittenAnewTakesItsPlace() throws {
        let (d, pen) = try change(["svg": "<g id='ears'><path d='M-15 45L-10 5L-5 42z' fill='red'/></g>"])
        // In its old group (moved by 100, a black line), where it lay before; the rest is the very same.
        #expect(d.elements.count == 5 && pen == [2])
        #expect(d.elements[2].parts == ["cat", "ears"] && d.elements[2].path[1] == .line(CGPoint(x: 90, y: 5)) && d.elements[2].stroke != nil)
        #expect(Array(d.elements[0..<2]) == Array(cat.elements[0..<2]) && Array(d.elements[3...]) == Array(cat.elements[4...]))
        // Once more, on top of that.
        let again = try d.changed(DrawingChange(["svg": "<circle id='head' cx='0' cy='60' r='30'/>"]))
        #expect(again.pen == [1] && again.drawing.elements[2] == d.elements[2] && again.drawing.bounds(of: "head") == CGRect(x: 70, y: 30, width: 60, height: 60))
    }

    @Test func partsMoveGrowAndTakeColour() throws {
        let (d, pen) = try change(["adjust": [["part": "ears", "move": [10, -5], "scale": 2, "fill": "blue"]]])
        #expect(pen.isEmpty && d.elements.count == 6)
        #expect(d.bounds(of: "ears") == CGRect(x: 80, y: 17.5, width: 60, height: 30))
        #expect(d.elements[2].fill == .ink(.init(hex: "#007AFF", alpha: 1)) && d.elements[2].width == 2)
        #expect(d.elements[1] == cat.elements[1])
        // A line has no inside to colour.
        let line = Drawing(svg: "<svg viewBox='0 0 9 9'><path id='l' d='M0 0L5 5' fill='none' stroke='red'/></svg>")!
        #expect(try line.changed(DrawingChange(["adjust": [["part": "l", "fill": "blue"]]])).drawing.elements[0].fill == nil)
        let turned = try change(["adjust": [["part": "ground", "turn": 90]]]).drawing.bounds(of: "ground")!
        #expect(abs(turned.width - 50) < 0.01 && abs(turned.height - 200) < 0.01 && abs(turned.midX - 100) < 0.01)
        let text = try change(["adjust": [["part": "name", "scale": 1.5, "move": [0, -10]]]]).drawing
        #expect(text.elements[4].words?.size == 30 && text.elements[4].words?.text == "מיצי")
    }

    @Test func partsComeAndGo() throws {
        let hat: JSONValue = "<rect id='hat' x='90' y='10' width='20' height='20' fill='url(#sun)'/>"
        // On top, with a gradient that was written for the first drawing.
        let (top, pen) = try change(["svg": hat])
        #expect(pen == [6] && top.elements[6].parts == ["hat"])
        if case .linear = top.elements[6].fill {} else { Issue.record("no gradient") }
        let (under, below) = try change(["svg": hat, "under": "cat"])
        #expect(below == [1] && under.elements[1].parts == ["hat"] && under.elements[2] == cat.elements[1])
        let (less, none) = try change(["remove": ["ears", "name"]])
        #expect(none.isEmpty && less.parts == ["ground", "cat", "head"])
        // Taken away and written anew in one step: it keeps its place.
        let (swap, at) = try change(["remove": ["ground"], "svg": "<rect id='ground' y='140' width='200' height='60'/>"])
        #expect(at == [0] && swap.elements.count == 6)
    }

    @Test func aWrongNameIsAnsweredWithTheRightOnes() {
        do { _ = try change(["remove": ["tail"]]); Issue.record("no error") } catch {
            #expect((error as? Drawing.ChangeError)?.message.contains("\"tail\"") == true && (error as? Drawing.ChangeError)?.message.contains("ears 85,30") == true)
        }
        #expect(throws: Drawing.ChangeError.self) { try self.change(["svg": "longer ears"]) }
        #expect(throws: Drawing.ChangeError.self) { try self.change(["remove": ["ground", "cat", "name"], "svg": ""]).drawing.changed(DrawingChange(["remove": ["cat"]])) }
    }

    @Test func thePenDrawsOnlyWhatIsNew() {
        let plan = PenPlan([750, 750, 375, 750], pen: [2, 1], now: 10)
        #expect(plan.progress(0, at: 10) == 1 && plan.progress(3, at: 10) == 1 && plan.progress(1, at: 10) == 0)
        #expect(plan.strokes[1].start == 10 && plan.strokes[2].start == 11 && plan.end == 11.5)
        #expect(PenPlan([750, 750], pen: [], now: 10).end == 0)
    }

    @Test func aWholeDrawingWrittenOnceMoreKeepsWhatIsTheSame() {
        let more = Drawing(svg: Self.svg.replacingOccurrences(of: "r='20' fill='gray'", with: "r='22' fill='gray'"))!
        #expect(more.differs(from: cat) == [1])
        #expect(Drawing(svg: "<svg viewBox='0 0 200 200'><circle r='9'/></svg>")!.differs(from: cat) == nil)
    }

    @Test func theSheetGrowsAroundWhatIsThere() throws {
        let geo = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 1000, imageHeight: 500)
        let card = try ScreenCard.drawing(["svg": .string(Self.svg), "region": [100, 100, 200, 200]], geometry: geo, defaultID: "d")
        #expect(card.pictureSize == CGSize(width: 100, height: 100) && card.placement == .at(CGPoint(x: 200, y: 100)))
        let wide = card.changed(try change(["sheet": [-40, 0, 300, 200], "svg": "<rect id='box' x='220' y='20' width='60' height='60'/>"]))
        #expect(wide.pictureSize == CGSize(width: 170, height: 100) && wide.placement == .at(CGPoint(x: 180, y: 100)) && wide.pen == [6])
        #expect(wide.picture?.elements.first == cat.elements.first)
        #expect(card.changed(try change(["remove": ["name"]])).pictureSize == card.pictureSize)
    }

    @Test func kitteCorrectsItInPlace() async {
        let (loop, session, _, delegate, _) = AgentLoopTests().makeLoop([
            toolTurn(ToolCall(id: "d", name: "draw", toolset: nil, input: ["id": "cat", "svg": .string(Self.svg)])),
            toolTurn(ToolCall(id: "c", name: "change_drawing", toolset: nil, input: ["adjust": [["part": "ears", "scale": 1.5]]])),
            toolTurn(ToolCall(id: "e", name: "change_drawing", toolset: nil, input: ["id": "dog", "remove": ["ears"]])),
            toolTurn(ToolCall(id: "f", name: "draw", toolset: nil, input: ["id": "cat", "svg": .string(Self.svg.replacingOccurrences(of: "r='2'", with: "r='3'"))])),
            endTurn("done"), endTurn("="),
        ])
        #expect(await loop.run("תצייר חתול") == .completed("done"))
        #expect(delegate.cards.count == 3 && delegate.cards.allSatisfy { $0.id == "cat" })
        #expect(delegate.cards[0].pen == nil && delegate.cards[1].pen == [] && delegate.cards[1].placement == delegate.cards[0].placement)
        let answer = session.inputs[2].toolResults[0]
        #expect(!answer.isError && answer.content.contains { if case .image = $0 { true } else { false } })
        #expect(session.inputs[3].toolResults[0].isError)
        // Drawn whole once more: only what differs is drawn.
        #expect(delegate.cards[2].pen?.contains(5) == true)
    }
}
