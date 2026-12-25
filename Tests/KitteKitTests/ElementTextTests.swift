import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

@Suite struct ElementTextTests {
    @Test func listsControlsInScreenshotPixels() {
        // FakeScreen.display: 1000x500 pt at x = 100; screenshot 500x250 px (half size).
        let geo = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 500, imageHeight: 250)
        let snap = UISnapshot(app: "Safari", window: "Wikipedia", url: "https://he.wikipedia.org", elements: [
            UIElement(role: "link", label: "Tel Aviv", frame: CGRect(x: 300, y: 100, width: 100, height: 20)),
            UIElement(role: "search field", label: "Search", frame: CGRect(x: 200, y: 40, width: 200, height: 20), value: "", focused: true),
            UIElement(role: "button", label: "Off screen", frame: CGRect(x: 2000, y: 40, width: 20, height: 20)),
            UIElement(role: "link", label: "Tel Aviv", frame: CGRect(x: 300, y: 100, width: 100, height: 20)), // duplicate
        ])
        let text = ElementText.describe(snap, geometry: geo)!
        #expect(text.contains("Front app: Safari, window \"Wikipedia\", page https://he.wikipedia.org"))
        #expect(text.contains("search field \"Search\" (100,25) focused"))   // centre (300,50) pt -> (100,25) px
        #expect(text.contains("link \"Tel Aviv\" (125,55)"))
        #expect(!text.contains("Off screen"))
        #expect(text.components(separatedBy: "Tel Aviv").count == 2)        // listed once
        // Top to bottom: the search field (y 40) comes before the link (y 100).
        #expect(text.range(of: "search field")!.lowerBound < text.range(of: "link")!.lowerBound)
    }
}
