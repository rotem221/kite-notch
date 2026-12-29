#if KITTE_TEST_HOOKS
import AppKit
import SwiftUI
import KitteKit

/// `--cards-demo <folder>`: draws every kind of result card to PNG files
/// (synthetic text, nothing from the screen), to check the design.
enum CardsDemo {
    static var samples: [(String, ScreenCard)] {
        let d = CGRect(x: 0, y: 0, width: 1440, height: 900)
        func c(_ id: String, _ text: String, size: Double = 21, bold: Bool = false, width: Double = 480, bg: String? = nil, error: Bool = false) -> ScreenCard {
            ScreenCard(id: id, text: text, fontSize: size, bold: bold, backgroundHex: bg, maxWidth: width, placement: .place(.top), display: d, isError: error)
        }
        let geo = ScreenshotGeometry(display: .init(id: 1, name: "", frame: d, scaleFactor: 2, isMain: true), imageWidth: 1440, imageHeight: 900)
        // Words asked for big, as the brain sends them.
        func big(_ text: String, _ size: Double) -> ScreenCard {
            return try! ScreenCard.parse(["text": .string(text), "font_size": .number(size), "place": "center", "bold": true], geometry: geo, defaultID: "big")
        }
        return [
            ("14-fonts", try! ScreenCard.parse(["text": .string(say("# שלום ב-Arial\nשלום ב-Times New Roman\nשלום ב-Courier New\nשלום ב-Raanana\nשלום ב-Corsiva Hebrew", "# Hello in Arial\nHello in Times New Roman\nHello in Courier New\nHello in Snell Roundhand\nHello in Chalkboard")),
                "fonts": .array((AppLanguage.current == .hebrew ? ["Arial", "Times New Roman", "Courier New", "Raanana", "Corsiva Hebrew"] : ["Arial", "Times New Roman", "Courier New", "Snell Roundhand", "Chalkboard"]).map { .string($0) }), "size": "large"], geometry: geo, defaultID: "fonts")),
            ("15-font-big", try! ScreenCard.parse(["text": .string(say("שלום", "Hello")), "fonts": [.string(say("Times New Roman", "Snell Roundhand"))], "font_size": 260, "background": "none"], geometry: geo, defaultID: "font")),
            ("11-big-one", big(say("שלום", "Hello"), 300)),
            ("12-big-few", big(say("שלום אביב, מה שלומך?", "Hello Aviv, how are you?"), 160)),
            ("13-big-many", big(say("# בוקר טוב לכולם!\nהפגישה מתחילה בעשר, בחדר הגדול בקומה השנייה", "# Good morning everyone!\nThe meeting starts at ten, in the big room upstairs"), 200)),
            ("1-brief", c("brief", say("כן, שומע אותך בבירור! מה קורה?", "Yes, I hear you clearly! What’s up?"), size: 20, bold: true, width: 460)),
            ("2-answer", c("answer", say("18 כפול 23 זה 414", "18 times 23 is 414"))),
            ("3-done-list", c("answer", say("# סיימתי את המיילים\n- 12 מיילים סווגו לפי קטגוריה\n- 4 משימות נוספו ל־To Do\n- 2 סומנו בדגל למחר", "# The emails are done\n- 12 emails sorted by category\n- 4 tasks added to To Do\n- 2 flagged for tomorrow"))),
            ("4-research", c("answer", say("# הטיסה הזולה ביותר: 1,240 ₪\n- אל על, יציאה 08:15, ישירה\n- ויזאייר, 06:40, עם עצירה בבודפשט\n- המחירים עולים אחרי יום חמישי\nמקורות: Google Flights, Kayak", "# Cheapest flight: $340\n- El Al, leaves 08:15, direct\n- Wizz Air, 06:40, one stop in Budapest\n- Prices go up after Thursday\nSources: Google Flights, Kayak"))),
            ("5-steps", c("answer", say("# איך מחברים מדפסת\n1. פותחים הגדרות מערכת\n2. מדפסות וסורקים › הוסף\n3. בוחרים את HP LaserJet", "# How to add a printer\n1. Open System Settings\n2. Printers & Scanners › Add\n3. Choose HP LaserJet"))),
            ("6-error", c("answer", say("לא הצלחתי לפתוח את Outlook: צריך להתחבר מחדש", "I couldn’t open Outlook: it needs you to sign in again"), error: true)),
            ("7-mixed", c("answer", say("הקובץ Report_2026.xlsx נשמר בתיקייה Downloads, 2.4MB", "Report_2026.xlsx is saved in Downloads, 2.4 MB"))),
            ("9-mixA", c("answer", say("Outlook פתוח, ויש 12 מיילים שלא נקראו.", "Outlook is open, with 12 unread emails."))),
            ("9-mixB", c("answer", say("# Google Flights: הטיסה הכי זולה\n- El Al (LY315): 1,240 ₪, יציאה 08:15.\n- Wizz Air עם עצירה ב-Budapest (6 שעות).\n- iPhone 17 Pro עולה $999 בארה\"ב.\nמקורות: Kayak, Skyscanner", "# Google Flights: the cheapest one\n- El Al (LY315): $340, leaves 08:15.\n- Wizz Air with a stop in Budapest (6 hours).\n- iPhone 17 Pro costs $999 in the US.\nSources: Kayak, Skyscanner"))),
            ("9-mixC", c("answer", say("שמרתי את הקובץ (Report_Q4.xlsx) ב-Downloads. גודל: 2.4MB!", "I saved Report_Q4.xlsx in Downloads. Size: 2.4 MB!"))),
            ("9-mixD", c("answer", say("Done. הוספתי 4 משימות ל-To Do: “Fix printer”, “VPN לדנה”.", "Done. I added 4 tasks to To Do: “Fix printer”, “VPN for Dana”."))),
            ("10-table", c("summary", say("# הזמנות מעל 500 ₪\n| מספר | לקוח | סכום ₪ |\n|---|---|---|\n| 1001 | אבי לוי | 1,250 |\n| 1002 | רונית כהן | 560 |\n| 1004 | דנה שגיא | 505 |\n| 1009 | נועם זיו | 1,250 |\n**סך הכול: 4 הזמנות · 3,565 ₪**", "# Orders over $500\n| No. | Customer | Total $ |\n|---|---|---|\n| 1001 | Avi Levi | 1,250 |\n| 1002 | Ronit Cohen | 560 |\n| 1004 | Dana Sagi | 505 |\n| 1009 | Noam Ziv | 1,250 |\n**Total: 4 orders · $3,565**"))),
            ("8-long", c("answer", say("כן, יש מחר שתי פגישות: בעשר עם דנה על המצגת, ובשתיים עם אבי על התקציב. בין לבין היומן פנוי", "Yes, two meetings tomorrow: at ten with Dana about the slides, and at two with Avi about the budget. In between you are free"))),
        ]
    }

    static func render(to folder: String) {
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        for (name, card) in samples {
            let state = CardState(card: card, style: .dark)
            state.shown = true
            let view = CardView(state: state, actions: .init(close: {}, togglePin: {}, bigger: {}, smaller: {}, copy: {}, sizeChanged: {}))
                .background(LinearGradient(colors: [Color(white: 0.55), Color(white: 0.75)], startPoint: .top, endPoint: .bottom))
            let r = ImageRenderer(content: view)
            r.scale = 2
            if let img = r.nsImage, let tiff = img.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
               let png = rep.representation(using: .png, properties: [:]) {
                try? png.write(to: URL(fileURLWithPath: folder).appendingPathComponent(name + ".png"))
            }
        }
    }

    /// `--save-demo <json> <home>`: the finished drawing saved as Kitte saves
    /// it, on paper and without, and its card under the pointer.
    static func save(_ file: String, home: String) {
        guard let data = FileManager.default.contents(atPath: file), let json = try? JSONValue.decode(data), let svg = json["steps"]?.arrayValue?.last?["svg"] else { return print("cannot read \(file)") }
        let geo = ScreenshotGeometry(display: .init(id: 1, name: "", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: true), imageWidth: 1440, imageHeight: 900)
        for paper in ["#FFFFFF", "none"] {
            guard let card = try? ScreenCard.drawing(["svg": svg, "paper": .string(paper), "caption": .string(say("חתול: ציור/בדיקה", "Cat: a drawing/test"))], geometry: geo, defaultID: "d") else { continue }
            for folder in [nil, "desktop", "~/Library", "nowhere"] as [String?] {
                print(paper, folder ?? "-", DrawingPicture.save(card, name: nil, folder: folder, home: URL(filePath: home, directoryHint: .isDirectory)))
            }
            for saved in [false, true] {
                let state = CardState(card: card, style: .dark)
                (state.shown, state.drawing, state.hovering) = (true, false, true)
                if saved { state.saved = URL(filePath: home) }
                let r = ImageRenderer(content: CardView(state: state, actions: .init(close: {}, togglePin: {}, bigger: {}, smaller: {}, copy: {}, sizeChanged: {})).background(Color(white: 0.7)))
                r.scale = 2
                if let cg = r.cgImage { try? NSBitmapImageRep(cgImage: cg).representation(using: .png, properties: [:])?.write(to: URL(filePath: home + "/card-\(paper == "none" ? "bare" : "paper")-\(saved ? "saved" : "new").png")) }
            }
        }
    }

    /// `--draw-demo <json> <folder>`: what a brain wrote for a drawing, shown
    /// as the user would have seen it: a picture every `1/fps` seconds from
    /// the moment they asked. Marks of `annotate` are shown finished.
    static func draw(_ file: String, to folder: String, fps: Double = 10) {
        guard let data = FileManager.default.contents(atPath: file), let json = try? JSONValue.decode(data) else { return print("cannot read \(file)") }
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        let geo = ScreenshotGeometry(display: .init(id: 1, name: "", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: true), imageWidth: 1440, imageHeight: 900)
        let steps = json["steps"]?.arrayValue ?? []
        func save(_ view: some View, _ name: String) {
            let r = ImageRenderer(content: view.frame(width: 560, height: 600).background(Color(white: 0.8)))
            r.scale = 1.5
            if let cg = r.cgImage, let png = NSBitmapImageRep(cgImage: cg).representation(using: .png, properties: [:]) {
                try? png.write(to: URL(fileURLWithPath: folder).appendingPathComponent(name))
            }
        }
        if steps.isEmpty {
            let marks = (json["calls"]?.arrayValue ?? []).filter { $0["name"]?.stringValue == KitteTools.annotate }
                .flatMap { AgentLoop.annotations(from: $0["input"] ?? [:], geometry: geo) }
            let box = marks.map(\.bounds).reduce(CGRect.null) { $0.union($1) }.insetBy(dx: -30, dy: -30)
            let k = min(560 / max(1, box.width), 600 / max(1, box.height))
            save(Canvas { ctx, _ in
                var c = ctx
                c.scaleBy(x: k, y: k); c.translateBy(x: -box.minX, y: -box.minY)
                for m in marks { Pen.paint(.init(m), in: c, ink: .black) }
            }, "last.png")
            return print("\(marks.count) marks")
        }
        var state: CardState?, next = 0, frame = 0, now = steps[0]["at"]?.doubleValue ?? 0
        let first = now
        while frame < 1200 {
            while next < steps.count, let at = steps[next]["at"]?.doubleValue, at <= now {
                let done = steps[next]["done"]?.boolValue == true
                // A correction of it, as change_drawing does it.
                if let input = steps[next]["change"], let s = state, let picture = s.card.picture {
                    do { let new = try picture.changed(.init(input)); (s.card.picture, s.card.pen) = (new.drawing, new.pen); s.drawOn(after: picture, now: at) } catch { print("not changed: \(error.message)") }
                    next += 1
                    continue
                }
                if let card = try? ScreenCard.drawing(["svg": steps[next]["svg"] ?? "", "width": 480], geometry: geo, defaultID: "d", complete: done) {
                    if let state { state.card = card; state.drawOn(now: at) } else {
                        let s = CardState(card: card, style: .dark)
                        s.plan = PenPlan(); s.drawOn(now: at); s.shown = true
                        state = s
                    }
                }
                next += 1
            }
            if let state {
                let over = next == steps.count && now >= state.plan.end
                state.moment = now
                state.drawing = !over
                save(CardView(state: state, actions: .init(close: {}, togglePin: {}, bigger: {}, smaller: {}, copy: {}, sizeChanged: {})), String(format: "f%04d.png", frame))
                frame += 1
                if over { break }
            }
            now += 1 / fps
        }
        print("\(state?.card.picture?.elements.count ?? 0) shapes, asked at 0, paper at \(first), last stroke \(state?.plan.end ?? 0), written by \(steps.last?["at"]?.doubleValue ?? 0), \(frame) frames")
    }
}
#endif
