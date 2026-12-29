import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

/// A font the user asks for is the one that is shown.
@Suite struct FontTests {
    let geo = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 500, imageHeight: 250)

    @Test func namesAsPeopleWriteThem() {
        let all = ["Arial", "Arial Black", "Courier New", "Frank Ruhl Libre", "Helvetica", "Helvetica Neue", "Times New Roman"]
        #expect(Fonts.find("arial", in: all) == "Arial")
        #expect(Fonts.find("Arial-Black", in: all) == "Arial Black")
        #expect(Fonts.find("Frank Ruhl", in: all) == "Frank Ruhl Libre")
        #expect(Fonts.find("Helvetica Neue Light", in: all) == "Helvetica Neue")
        #expect(Fonts.find("Nothing Such, 'Courier New', monospace", in: all) == "Courier New")
        #expect(Fonts.find("serif", in: all) == "Times New Roman")
        // The regular font is Kitte's own, whatever is installed.
        #expect(Fonts.find("sans-serif", in: all + ["Sans Serif Collection"]) == nil)
        #expect(Fonts.find("Nothing Such, system-ui, Arial", in: all) == nil)
        #expect(Fonts.find("Nothing Such", in: all) == nil)
        #expect(Fonts.find("", in: all) == nil)
        #expect(Fonts.family(nil) == nil)
    }

    @Test func theFontsOfThisMac() {
        #expect(Fonts.family("times new roman") == "Times New Roman")
        #expect(Fonts.family("Nothing Such") == nil)
        #expect(Fonts.hasHebrew("Arial"))
        #expect(!Fonts.hasHebrew("Snell Roundhand"))
        #expect(!Fonts.families.contains { $0.hasPrefix(".") })
        #expect(Fonts.width("iiii", in: "Arial") < Fonts.width("WWWW", in: "Arial"))
    }

    @Test func oneForTheCardOrOneForEachLine() throws {
        let one = try ScreenCard.parse(["text": "# שלום\nמה שלומך\nהיום?", "fonts": ["Arial"]], geometry: geo, defaultID: "c")
        #expect(one.blocks.map(\.font) == ["Arial", "Arial"])
        // Written as one name, or under the name a model may guess.
        #expect(try ScreenCard.parse(["text": "a", "font": "Courier New"], geometry: geo, defaultID: "c").blocks.first?.font == "Courier New")
        let many = try ScreenCard.parse(["text": "Arial\nCourier New\n\nNothing Such\nlast", "fonts": ["Arial", "Courier New", "Nothing Such"]], geometry: geo, defaultID: "c")
        #expect(many.blocks.map(\.font) == ["Arial", "Courier New", nil, nil])
        #expect(many.blocks.map(\.block) == [.paragraph("Arial"), .paragraph("Courier New"), .paragraph("Nothing Such"), .paragraph("last")])
        #expect(try ScreenCard.parse(["text": "a\nb"], geometry: geo, defaultID: "c").blocks.map(\.font) == [nil])
    }

    @Test func linesThatAreOneThingStayTogether() throws {
        let table = try ScreenCard.parse(["text": "| a | b |\n|---|---|\n| 1 | 2 |", "fonts": ["Arial", "Courier New"]], geometry: geo, defaultID: "c")
        #expect(table.blocks.count == 1 && table.blocks[0].font == "Arial")
        // An empty one is a line in the regular font; one too many is nothing.
        #expect(try ScreenCard.parse(["text": "Fonts\none\ntwo", "fonts": ["", "Arial", "Courier New"]], geometry: geo, defaultID: "c").blocks.map(\.font) == [nil, "Arial", "Courier New"])
        #expect(try ScreenCard.parse(["text": "one\ntwo", "fonts": ["", "Arial", "Courier New"]], geometry: geo, defaultID: "c").blocks.map(\.font) == ["Arial", "Courier New"])
    }

    @Test func aWideFontIsMadeToFit() {
        let screen = CGSize(width: 1512, height: 982)
        let usual = ScreenCard.fitted(300, width: 1400, text: "Wonderful", display: screen), wide = ScreenCard.fitted(300, width: 1400, text: "WONDERFUL", fonts: ["Courier New"], display: screen)
        #expect(wide.size <= usual.size + 12)
        #expect(Fonts.width("WONDERFUL", in: "Courier New") * wide.size <= wide.width)
    }

    @Test func aDrawingHasItsFonts() throws {
        let d = try #require(Drawing(svg: "<svg viewBox='0 0 100 100'><g font-family=\"'Courier New', monospace\"><text x='1' y='20'>one</text><text x='1' y='40' font-family='Arial'>שתיים</text></g><text x='1' y='60'>three</text></svg>"))
        #expect(d.elements.map { Fonts.family($0.words?.font) } == ["Courier New", "Arial", nil])
        #expect(d.fontNews.isEmpty)
    }

    @Test func theModelHearsWhatIsNotHere() {
        #expect(Fonts.news([], text: "hello").isEmpty)
        #expect(Fonts.news(["Arial", ""], text: "שלום").isEmpty)
        let missing = Fonts.news(["Nothing Such"], text: "hello")
        #expect(missing.contains("Not installed here") && missing.contains("Nothing Such") && missing.contains("Courier New"))
        // With the regular font named after it, no list; the regular font alone, no word.
        #expect(Fonts.news(["Nothing Such, sans-serif"], text: "hello") == " Not installed here, so shown in the regular font: Nothing Such, sans-serif.")
        #expect(Fonts.news(["system-ui, sans-serif", "-apple-system"], text: "hello").isEmpty)
        let latin = Fonts.news(["Snell Roundhand"], text: "שלום")
        #expect(latin.contains("No Hebrew letters in: Snell Roundhand") && latin.contains("Arial"))
        #expect(Fonts.news(["Snell Roundhand"], text: "hello").isEmpty)
    }
}
