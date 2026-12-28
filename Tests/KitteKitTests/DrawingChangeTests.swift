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
        delegate.onScreen = [ScreenCardInfo(id: "cat", text: "", frame: .zero, isDrawing: true)]
        #expect(await loop.run("תצייר חתול") == .completed("done"))
        #expect(delegate.cards.count == 3 && delegate.cards.allSatisfy { $0.id == "cat" })
        #expect(delegate.cards[0].pen == nil && delegate.cards[1].pen == [] && delegate.cards[1].placement == delegate.cards[0].placement)
        let answer = session.inputs[2].toolResults[0]
        #expect(!answer.isError && answer.content.contains { if case .image = $0 { true } else { false } })
        #expect(session.inputs[3].toolResults[0].isError)
        // Drawn whole once more: only what differs is drawn.
        #expect(delegate.cards[2].pen?.contains(5) == true)
    }

    private func box(_ d: Drawing, _ part: String) -> [Int] { d.bounds(of: part).map { [$0.minX, $0.minY, $0.maxX, $0.maxY].map { Int($0.rounded()) } } ?? [] }

    @Test func aPartInsideANamelessGroupStillTakesItsPlace() throws {
        let new = try change(["svg": "<g stroke-width='2'><circle id='head' cx='0' cy='60' r='30'/></g>"]).drawing
        #expect(new.elements.count == cat.elements.count && box(new, "head") == [70, 30, 130, 90])
        // A group and a shape in it with one name: the place counts once.
        let twice = Drawing(svg: "<svg viewBox='0 0 200 200'><g id='a' transform='translate(90 0)'><circle id='a' r='5'/></g></svg>")!
        #expect(box(try twice.changed(DrawingChange(["svg": "<g id='a' transform='translate(90 0)'><circle id='a' r='5'/></g>"])).drawing, "a") == [85, -5, 95, 5])
    }

    @Test func oneStepIsTheSameAsTwo() throws {
        let ears: JSONValue = "<g id='ears'><path d='M-15 45L-10 20L15 45z'/></g>"
        let move: JSONValue = [["part": "cat", "move": [50, 0]]]
        let two = try change(["adjust": move]).drawing.changed(DrawingChange(["svg": ears])).drawing
        let one = try change(["adjust": move, "svg": ears]).drawing
        #expect(box(one, "ears") == [135, 20, 165, 45] && box(one, "ears") == box(two, "ears"))
        let both = try change(["adjust": [["part": "cat", "move": [50, 0]], ["part": "ears", "scale": 2]]]).drawing
        #expect(box(both, "ears").first == 120 && box(both, "ears")[2] == 180)
    }

    @Test func whatIsAskedOddlyIsAnsweredOrStillRight() throws {
        #expect(throws: Drawing.ChangeError.self) { try change(["adjust": [["part": "head", "fill": "url(#sun)"]]]) }
        #expect(throws: Drawing.ChangeError.self) { try change(["adjust": [["part": "head", "fill": "none"]]]) }
        #expect(try change(["adjust": [["part": "head", "fill": "gold"]]]).drawing.elements.count == 6)
        #expect(try change(["under": "", "svg": "<circle id='dot' r='4'/>"]).pen == [6])
        #expect(try change(["remove": ["head"], "under": "head", "svg": "<circle id='nose' cx='100' cy='60' r='4'/>"]).pen == [1])
        // Turned words stay where they are.
        let turned = try change(["adjust": [["part": "name", "turn": 90]]]).drawing
        #expect(box(turned, "name") == box(cat, "name"))
        // Numbers out of this world do not end the app.
        for v: JSONValue in [["adjust": [["part": "cat", "move": [1e19, 0]]]], ["sheet": [0, 0, 1e20, 1e20]],
                             ["svg": "<rect id='head' width='9' height='900' transform='skewX(90)'/>"],
                             ["svg": "<g transform='scale(1000000)'><g transform='scale(1000000)'><g transform='scale(1000000)'><circle r='9'/></g></g></g>"]] {
            #expect(!(try change(v).drawing.partsText.isEmpty))
        }
    }

    @Test func thePenGoesOnWithWhatItHadNotComeTo() throws {
        var plan = PenPlan()
        plan.take([Double](repeating: 750, count: 6), now: 10, complete: true)
        let new = try change(["remove": ["ground"], "adjust": [["part": "ears", "scale": 1.1]], "svg": "<circle id='dot' r='4'/>"])
        let was = new.drawing.was(in: cat, pen: new.pen)
        #expect(was == [1, 2, 3, 4, 5, nil])
        let next = PenPlan([Double](repeating: 750, count: 6), pen: new.pen, now: 11.5, before: plan, was: was)
        #expect(next.progress(0, at: 11.5) == plan.progress(1, at: 11.5) && (1...5).allSatisfy { next.progress($0, at: 11.5) == 0 })
        #expect((0...5).allSatisfy { next.progress($0, at: 30) == 1 })
    }

    private func draw(_ id: String, _ v: JSONValue) -> ToolCall { ToolCall(id: id, name: "draw", toolset: nil, input: v) }

    @Test func aClosedDrawingIsDrawnAnewAndNoneTakesItsName() async {
        let old = AgentLoopTests().makeLoop([toolTurn(draw("a", ["svg": .string(Self.svg)])), toolTurn(draw("b", ["id": "drawing-1", "svg": .string(Self.svg)])),
                                             toolTurn(draw("c", ["svg": "<svg viewBox='0 0 9 9'><circle r='3'/></svg>"])), endTurn("done"), endTurn("=")])
        #expect(await old.0.run("תצייר") == .completed("done"))
        #expect(old.3.cards.map(\.id) == ["drawing-1", "drawing-1", "drawing-3"] && old.3.cards[1].pen == nil)
        let (loop, _, _, delegate, _) = AgentLoopTests().makeLoop([toolTurn(draw("d", ["svg": "<svg viewBox='0 0 9 9'><circle r='3'/></svg>"])), endTurn("done"), endTurn("=")])
        delegate.showCard(old.3.cards[1])
        #expect(await loop.run("תצייר כלב") == .completed("done"))
        #expect(delegate.cards.last?.id == "drawing-2")
    }

    /// Its picture shows the drawing, and not what the click before it did.
    @Test func theLookAtADrawingIsNotALookAtTheScreen() async {
        let click = ToolCall(id: "k", name: "left_click", toolset: "computer", input: ["coordinate": [100, 50]])
        let fix = ToolCall(id: "c", name: "change_drawing", toolset: nil, input: ["adjust": [["part": "ears", "scale": 1.5]]])
        let session = FakeSession([toolTurn(draw("d", ["id": "cat", "svg": .string(Self.svg)])), toolTurn(click, fix), endTurn("done"), endTurn("=")]), delegate = FakeDelegate()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: delegate, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
        #expect(await loop.run("תתקן") == .completed("done"))
        let pictures = session.inputs[2].toolResults.flatMap(\.content).filter { if case .image = $0 { true } else { false } }
        #expect(pictures.count == 2)
        // The screen after the click comes with the last answer, and is told apart.
        #expect(pictures.map { if case .image(let i) = $0 { i.ofDrawing } else { false } } == [true, false])
        #expect(delegate.cards.count == 2)
    }

    @Test func aNewConversationSeesTheScreenAndNotJustADrawing() async throws {
        let brain = LongConversationTests.Brain(); brain.notes = false
        let s = ClaudeCodeSession(config: .claudeCodeDefault, customTools: [], runner: brain)
        let picture = ImagePayload(base64: "AQ==", mediaType: "image/png", width: 10, height: 10)
        var drawn = picture; drawn.ofDrawing = true
        func answer(_ t: ModelTurn, _ i: Int, _ c: ImagePayload...) -> TurnInput { TurnInput(toolResults: [ToolResult(toolUseID: t.toolCalls[i].id, toolset: nil, content: [.text("OK")] + c.map { .image($0) })]) }
        brain.calls = "{\"tool\":\"change_drawing\",\"remove\":[\"hat\"]},{\"tool\":\"screenshot\"}"
        let first = try await s.send(TurnInput(userText: ["draw"], images: [ImagePayload](repeating: picture, count: ClaudeCodeSession.renewFrom + 1)))
        let second = try await s.send(answer(first, 0, drawn))
        #expect(brain.renewedAt.isEmpty && s.renewals == 0 && brain.lines[1].contains("not the screen") && !brain.lines[1].contains("[screenshot"))
        _ = try await s.send(answer(second, 0, drawn, picture))
        #expect(brain.renewedAt == [3] && s.renewals == 1 && brain.lines[2].contains("[screenshot"))
    }
}
