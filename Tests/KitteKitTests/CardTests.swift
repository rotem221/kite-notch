import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

@Suite struct CardTests {
    // FakeScreen.display: 1000x500 pt at x = 100; screenshot 500x250 px (2 pt a pixel).
    let geo = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 500, imageHeight: 250)

    func json(_ s: String) -> JSONValue { try! JSONDecoder().decode(JSONValue.self, from: Data(s.utf8)) }

    @Test func sizeColoursAndPlacement() throws {
        let card = try ScreenCard.parse(json("""
        {"id": "warn", "text": "# זהירות", "size": "huge", "text_color": "red", "background": "#fff", "opacity": 0.5,
         "near": [10, 20, 60, 40], "ring": true, "seconds": 0}
        """), geometry: geo, defaultID: "card-1")
        #expect(card.id == "warn")
        #expect(card.fontSize == 38)
        #expect(card.textHex == "#FF3B30")
        #expect(card.backgroundHex == "#FFFFFF")
        #expect(card.opacity == 0.5)
        #expect(card.ring)
        #expect(card.seconds == 0)
        #expect(card.placement == .near(CGRect(x: 120, y: 40, width: 100, height: 40)))
    }

    @Test func transparentAndExactFontSize() throws {
        let card = try ScreenCard.parse(json(#"{"text": "hi", "background": "none", "font_size": 300, "at": [100, 50]}"#),
                                        geometry: geo, defaultID: "card-2")
        #expect(!card.hasBackground)
        #expect(card.fontSize > 60 && card.fontSize <= 300)
        #expect(card.placement == .at(CGPoint(x: 300, y: 100)))
        #expect(card.id == "card-2")
        #expect(card.seconds == ScreenCard.readingTime("hi"))
    }

    @Test func namedPlaceAndBadColour() throws {
        let card = try ScreenCard.parse(json(#"{"text": "x", "place": "bottom_right", "text_color": "not-a-colour"}"#),
                                        geometry: geo, defaultID: "c")
        #expect(card.placement == .place(.bottomRight))
        #expect(card.textHex == nil)
    }

    @Test func aDrawingIsASheetOfPaper() throws {
        let svg = "<svg viewBox='0 0 200 100'><circle cx='50' cy='50' r='40' fill='red'/></svg>"
        let sheet = try ScreenCard.drawing(["svg": .string(svg), "width": 400], geometry: geo, defaultID: "drawing-1")
        #expect(sheet.pictureSize == CGSize(width: 400, height: 200) && sheet.backgroundHex == "#FFFFFF")
        #expect(sheet.placement == .place(.center) && sheet.seconds == 0 && sheet.text.isEmpty)
        // In a region: exactly there, on the screen itself, its shape kept.
        let there = try ScreenCard.drawing(["svg": .string(svg), "region": [0, 0, 100, 100]], geometry: geo, defaultID: "d")
        let a = geo.toGlobal(.zero), b = geo.toGlobal(CGPoint(x: 100, y: 100))
        #expect(there.pictureSize == CGSize(width: b.x - a.x, height: (b.x - a.x) / 2) && !there.hasBackground)
        #expect(there.placement == .at(CGPoint(x: a.x, y: a.y + (b.y - a.y - there.pictureSize.height) / 2)))
    }

    @Test func aDrawingStartsBeforeItIsWritten() throws {
        let begun = try ScreenCard.drawing(["svg": "<svg viewBox='0 0 9 9'><circle"], geometry: geo, defaultID: "d", complete: false)
        #expect(begun.picture?.elements.isEmpty == true && begun.picture?.complete == false)
        #expect(throws: ScreenCard.ParseError.self) { try ScreenCard.drawing(["svg": "<svg viewBox='0 0 9 9'><circle"], geometry: self.geo, defaultID: "d") }
        // Left without its end, it is still finished.
        let cut = try ScreenCard.drawing(["svg": "<svg viewBox='0 0 9 9'><circle r='3'/>"], geometry: geo, defaultID: "d")
        #expect(cut.picture?.complete == true)
    }

    @Test func emptyCardIsRefused() {
        #expect(throws: ScreenCard.ParseError.self) {
            try ScreenCard.parse(self.json(#"{"text": "  "}"#), geometry: self.geo, defaultID: "e")
        }
    }

    @Test func blocks() {
        let blocks = CardBlock.parse("# Title\nfirst line\nsecond line\n\n- one\n2. two\n```\ncode()\n```")
        #expect(blocks == [
            .heading("Title", level: 1),
            .paragraph("first line\nsecond line"),
            .bullet("one"),
            .step(2, "two"),
            .code("code()"),
        ])
    }
}

/// "Say hello, big, on the screen."
@Suite struct BigWordsTests {
    let geo = ScreenshotGeometry(display: .init(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: true), imageWidth: 1440, imageHeight: 900)
    func card(_ text: String, _ size: Double) throws -> ScreenCard {
        try ScreenCard.parse(["text": .string(text), "font_size": .number(size), "place": "center"], geometry: geo, defaultID: "big")
    }

    @Test func oneWordFillsTheScreen() throws {
        #expect(try card("שלום", 300).fontSize > 260)
        #expect(try card("שלום אביב", 160).fontSize == 160)
        #expect(try card("שלום אביב", 160).maxWidth > 1000)
    }

    @Test func whatDoesNotFitIsMadeSmaller() throws {
        for text in ["בוקר טוב לכולם, הפגישה מתחילה בעשר בחדר הגדול", "supercalifragilisticexpialidocious", "# בוקר טוב\nהיום יום שלישי"] {
            let c = try card(text, 300)
            let longest = text.split(whereSeparator: \.isWhitespace).map(\.count).max()!
            #expect(c.fontSize < 300 && c.fontSize >= 60)
            #expect(Double(longest) * 0.62 * c.fontSize <= c.maxWidth)
            #expect(c.maxWidth + c.fontSize * 1.6 <= 1440)
        }
    }

    @Test func answersStayAsTheyWere() throws {
        #expect(try card("18", 38).fontSize == 38)
        #expect(try card("18", 38).maxWidth == 640)
    }
}

@MainActor
@Suite struct CardToolTests {
    @Test func showCardReachesTheDelegate() async throws {
        let (loop, _, _, delegate, _) = AgentLoopTests().makeLoop([
            toolTurn(call("show_card", ["text": "שלום", "size": "large", "background": "none"], toolset: nil)),
            endTurn("done"),
        ])
        _ = await loop.run("show a card")
        let card = try #require(delegate.cards.first)
        #expect(card.text == "שלום")
        #expect(card.fontSize == 26)
        #expect(!card.hasBackground)
        #expect(loop.shownCards)
    }
}

@Suite struct CondenseTests {
    @Test func shortTextStays() {
        #expect(ScreenCard.condense("# תל אביב\n- 497,454 תושבים") == "# תל אביב\n- 497,454 תושבים")
    }

    @Test func longListIsCut() {
        let text = (1...20).map { "- נקודה \($0)" }.joined(separator: "\n")
        let out = ScreenCard.condense(text)
        #expect(out.split(separator: "\n").count == 7) // 6 lines and "…"
        #expect(out.hasSuffix("…"))
    }

    @Test func oneLongParagraphIsShortened() {
        let out = ScreenCard.condense(String(repeating: "מילה ", count: 200))
        #expect(out.count <= 362)
        #expect(out.hasSuffix("…"))
    }
}

/// The brain can move one of its blocks (content kept), and knows where they are.
@MainActor @Suite struct MoveCardTests {
    @Test func movesAnExistingBlockAside() async throws {
        let (loop, _, _, delegate, _) = AgentLoopTests().makeLoop([
            toolTurn(call("move_card", ["id": "answer", "away_from": [100, 100, 600, 400]], toolset: nil)),
            endTurn("done"),
        ])
        delegate.onScreen = [ScreenCardInfo(id: "answer", text: "# תשובה\n- שורה", frame: CGRect(x: 200, y: 150, width: 300, height: 120))]
        _ = await loop.run("move your answer aside")
        let move = try #require(delegate.moves.first)
        #expect(move.0 == "answer")
        if case .near = move.1 {} else { Issue.record("expected beside the area") }
        #expect(delegate.cards.isEmpty) // not shown again, not replaced
    }

    @Test func anUnknownBlockIsAnError() async {
        let (loop, _, _, delegate, _) = AgentLoopTests().makeLoop([
            toolTurn(call("move_card", ["id": "nope", "place": "bottom_left"], toolset: nil)),
            endTurn("done"),
        ])
        _ = await loop.run("move it")
        #expect(delegate.moves.isEmpty)
    }

    @Test func toolIsListed() {
        #expect(KitteTools.all.contains { $0.name == "move_card" })
    }
}

/// A markdown table in a card is a table, not lines of "|".
@Suite struct CardTables {
    @Test func headerAndRows() {
        let blocks = CardBlock.parse("# הזמנות\n| מספר | לקוח | סכום |\n|---|---|---|\n| 1001 | אבי לוי | 1,250 |\n| 1002 | רונית כהן | 560 |\nסך הכול: 1,810")
        #expect(blocks.count == 3)
        #expect(blocks[1] == .table(header: ["מספר", "לקוח", "סכום"], rows: [["1001", "אבי לוי", "1,250"], ["1002", "רונית כהן", "560"]]))
        #expect(blocks[2] == .paragraph("סך הכול: 1,810"))
    }
    @Test func aSinglePipeLineStaysText() {
        #expect(CardBlock.parse("| רק שורה אחת |") == [.paragraph("| רק שורה אחת |")])
        #expect(CardBlock.parse("| a | b |\n| 1 | 2 |") == [.table(header: nil, rows: [["a", "b"], ["1", "2"]])])
        #expect(CardBlock.parse("text\n```\n  # not a title\n\n| x | y |") == [.paragraph("text"), .code("  # not a title\n\n| x | y |")])
        #expect(CardBlock.parse("#### four\n#tag\n-5 degrees") == [.paragraph("#### four\n#tag\n-5 degrees")])
        #expect(CardBlock.parse("") == [])
    }
}
