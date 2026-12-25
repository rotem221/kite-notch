import Foundation
import Testing
@testable import KitteKit

struct DrawingFileTests {
    let home = URL(filePath: "/Users/someone", directoryHint: .isDirectory)

    @Test(arguments: [
        (nil, "Pictures/Kitte"), ("", "Pictures/Kitte"), ("Desktop", "Desktop"), ("downloads", "Downloads"), ("documents", "Documents"),
        ("~/Documents/Drawings", "Documents/Drawings"), ("/Users/someone/Desktop/a", "Desktop/a"), ("Projects", "Projects"),
    ] as [(String?, String)])
    func usualFolders(asked: String?, inside: String) throws {
        #expect(try DrawingFile.folder(asked, home: home).path == "/Users/someone/" + inside)
    }

    @Test(arguments: ["/etc", "/Users/other/Desktop", "~/../other", "/Users/someone2", "~/Library/LaunchAgents", "~/.ssh", "~/Desktop/../.config"])
    func neverOutsideOrHidden(_ asked: String) {
        #expect(throws: DrawingFile.SaveError.self) { try DrawingFile.folder(asked, home: home) }
    }

    @Test func namesAreSafe() {
        #expect(DrawingFile.name("חתול ישן") == "חתול ישן")
        #expect(DrawingFile.name("cat.png") == "cat")
        #expect(DrawingFile.name("../../a:b\nc") == "a b c" || !DrawingFile.name("../../a:b\nc").contains("/"))
        #expect(!DrawingFile.name("..hidden").hasPrefix("."))
        #expect(DrawingFile.name(String(repeating: "א", count: 300)).count == 60)
        let utc = TimeZone(secondsFromGMT: 0)!
        #expect(DrawingFile.name("  ", at: Date(timeIntervalSince1970: 0), timeZone: utc).hasSuffix("1970-01-01 00.00.00"))
        #expect(DrawingFile.name("...", at: Date(timeIntervalSince1970: 0), timeZone: utc).hasSuffix("1970-01-01 00.00.00"))
    }

    @Test func neverOverAnotherFile() {
        let taken: Set = ["cat.png", "cat 2.png"]
        #expect(DrawingFile.free("cat", in: home) { taken.contains($0.lastPathComponent) }.lastPathComponent == "cat 3.png")
        #expect(DrawingFile.free("dog", in: home) { taken.contains($0.lastPathComponent) }.lastPathComponent == "dog.png")
    }

    @Test func largeEnoughToPrint() {
        #expect(DrawingFile.scale(for: CGSize(width: 480, height: 300)) * 480 == 2400)
        #expect(DrawingFile.shown(home.appending(path: "Pictures/Kitte/a.png"), home: home) == "~/Pictures/Kitte/a.png")
    }
}

@MainActor @Suite struct SaveDrawingTests {
    @Test func theBrainSavesTheDrawing() async throws {
        let (loop, _, _, delegate, _) = AgentLoopTests().makeLoop([
            toolTurn(call("save_drawing", ["name": "cat", "folder": "desktop"], toolset: nil)),
            endTurn("done"),
        ])
        _ = await loop.run("save the drawing on my desktop")
        let save = try #require(delegate.saves.first)
        #expect(save.id == nil && save.name == "cat" && save.folder == "desktop")
        #expect(delegate.confirmations.isEmpty)
        #expect(KitteTools.all.contains { $0.name == KitteTools.saveDrawing })
    }
}
