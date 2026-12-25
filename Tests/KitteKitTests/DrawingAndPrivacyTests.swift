import CoreGraphics
import Testing
@testable import KitteKit

/// The drawing tool is general: a smiley is circles and a curved path in the
/// colours asked for, not a special case.
@MainActor @Suite struct GeneralDrawingTests {
    let geo = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 1000, imageHeight: 500)

    @Test func aSmileyIsBuiltFromGeneralShapes() {
        let input: JSONValue = ["shapes": [
            ["kind": "circle", "region": [400, 150, 600, 350], "color": "black", "fill": "yellow", "width": 6],
            ["kind": "circle", "region": [450, 200, 470, 220], "fill": "black", "color": "black"],
            ["kind": "path", "points": [[440, 280], [470, 305], [500, 312], [530, 305], [560, 280]], "color": "#000000", "width": 8],
        ]]
        let marks = AgentLoop.annotations(from: input, geometry: geo)
        #expect(marks.count == 3)
        #expect(marks[0].kind == .circle && marks[0].fillHex == "#FFCC00" && marks[0].colorHex == "#000000" && marks[0].lineWidth == 6)
        #expect(marks[2].kind == .freehand && marks[2].points.count == 5 && marks[2].lineWidth == 8)
        // Screenshot pixels map to global points on the display (x offset 100).
        #expect(marks[2].points[0] == CGPoint(x: 540, y: 280))
    }

    @Test func badShapesAreDroppedNotCrashing() {
        let input: JSONValue = ["shapes": [
            ["kind": "path", "points": [[1, 2]]],          // one point is not a line
            ["kind": "spiral", "region": [0, 0, 10, 10]],  // unknown kind
            ["kind": "line", "points": [[0, 0], [10, 10]], "width": 500, "color": "no-such-colour"],
        ]]
        let marks = AgentLoop.annotations(from: input, geometry: geo)
        #expect(marks.count == 1)
        #expect(marks[0].lineWidth == 30)          // clamped
        #expect(marks[0].colorHex == "#FF2D55")    // unknown colour keeps the default
    }
}

/// The voice log keeps timings and decisions, never the words (synthetic text only).
@Suite struct LogPrivacyTests {
    @Test func spokenTextBecomesALength() {
        #expect(LogPrivacy.spoken("\u{200F}תשלח לדני שאני מאחר", debug: false) == "[4 words]")
        #expect(LogPrivacy.spoken("תשלח לדני", debug: true) == "תשלח לדני")
    }

    @Test func decisionsKeepTheirKindButNotTheText() {
        let v = AddressVerdict.addressed("תפתח את המייל של אמא")
        let logged = LogPrivacy.described(v, debug: false)
        #expect(logged.contains("addressed"))
        #expect(!logged.contains("אמא"))
        #expect(LogPrivacy.described(UtteranceTracker.Step.complete("סיסמה 1234"), debug: false).contains("1234") == false)
    }

    @Test func actionsKeepTheirKindButNotTypedText() {
        #expect(LogPrivacy.action("לחיצה (284, 1200)", debug: false) == "לחיצה (284, 1200)")
        #expect(!LogPrivacy.action("הקלדה: שלום דני, מצורף החוזה", debug: false).contains("דני"))
        #expect(!LogPrivacy.action("הקלדה ״הכתובת שלי״", debug: false).contains("הכתובת"))
    }
}

@Suite struct FreeSpotTests {
    let display = CGRect(x: 0, y: 0, width: 1800, height: 1100)

    @Test func answerGoesBesideTheWindowInUse() {
        let calculator = CGRect(x: 700, y: 300, width: 240, height: 400)
        let size = CGSize(width: 300, height: 120)
        let o = FreeSpot.origin(size: size, display: display, avoid: [calculator], preferred: CGPoint(x: 670, y: 400))
        #expect(!CGRect(origin: o, size: size).intersects(calculator))
    }

    @Test func freeSpotStaysWhereItWasAsked() {
        let window = CGRect(x: 1200, y: 600, width: 400, height: 300)
        let p = CGPoint(x: 100, y: 100)
        #expect(FreeSpot.origin(size: CGSize(width: 300, height: 100), display: display, avoid: [window], preferred: p) == p)
    }

    @Test func aMarkSnapsToTheButtonUnderIt() {
        let button = CGRect(x: 500, y: 500, width: 60, height: 40)
        let rough = CGRect(x: 510, y: 495, width: 70, height: 40)
        #expect(FreeSpot.snap(rough, to: [button], pad: 6) == button.insetBy(dx: -6, dy: -6))
    }

    @Test func aBigDrawingDoesNotSnap() {
        let field = CGRect(x: 400, y: 400, width: 600, height: 40)
        let face = CGRect(x: 550, y: 300, width: 300, height: 300)
        #expect(FreeSpot.snap(face, to: [field]) == face)
    }
}
