#if KITTE_TEST_HOOKS
import AppKit
import SwiftUI
import KitteKit

/// `--film <wallpaper> <cat.json> <folder>`: draws the film of the web page, one
/// folder of frames per chapter, with the app's own shapes and cards on a
/// made-up desktop. Nothing is taken from the screen.
enum Film {
    static let fps = 30.0

    static func render(wallpaper: String, cat: String, to folder: String, only: String?) {
        let paper = NSImage(contentsOfFile: wallpaper) ?? NSImage()
        for chapter in FilmScene.Chapter.allCases where only == nil || only == chapter.rawValue {
            let dir = URL(fileURLWithPath: folder).appendingPathComponent(chapter.rawValue)
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let replay = chapter == .draw ? DrawingReplay(cat, speed: 3) : nil
            for i in 0..<Int(chapter.seconds * fps) {
                let t = Double(i) / fps
                replay?.move(to: t - FilmScene.drawStart)
                autoreleasepool { write(FilmScene(chapter: chapter, t: t, wallpaper: paper, drawing: replay?.state), scale: 2, to: dir.appendingPathComponent(String(format: "%04d.jpg", i))) }
            }
        }
        if only == nil || only == "boards" {
            let dir = URL(fileURLWithPath: folder)
            write(Laptop(), scale: 2, to: dir.appendingPathComponent("laptop.png"))
            for chapter in FilmScene.Chapter.allCases { write(FilmBoard(chapter: chapter), scale: 1, to: dir.appendingPathComponent("board-\(chapter.rawValue).png")) }
            let icon = NSImage(contentsOf: URL(fileURLWithPath: cat).appendingPathComponent("../../../docs/media/icon.png").standardized) ?? NSImage()
            let cover = FilmCover(end: false, wallpaper: paper, icon: icon)
            write(cover, scale: 1, to: dir.appendingPathComponent("cover.png"))
            write(FilmCover(end: true, wallpaper: paper, icon: icon), scale: 1, to: dir.appendingPathComponent("end.png"))
            write(cover.frame(width: 1920, height: 1008).clipped(), scale: 0.625, to: dir.appendingPathComponent("share.png"))
            for (name, card) in CardsDemo.samples where ["3-done-list", "5-steps", "10-table"].contains(name) {
                let state = CardState(card: card, style: .dark)
                state.shown = true
                write(CardView(state: state, actions: .init(close: {}, togglePin: {}, bigger: {}, smaller: {}, copy: {}, sizeChanged: {})), scale: 2, to: dir.appendingPathComponent("card-\(name.drop { $0 != "-" }.dropFirst()).png"))
            }
        }
    }

    static func write(_ view: some View, scale: CGFloat, to url: URL) {
        let r = ImageRenderer(content: view.environment(\.layoutDirection, AppLanguage.current.direction).environment(\.colorScheme, .light))
        r.scale = scale
        guard let cg = r.cgImage else { return }
        let jpg = url.pathExtension == "jpg"
        try? NSBitmapImageRep(cgImage: cg).representation(using: jpg ? .jpeg : .png, properties: jpg ? [.compressionFactor: 0.95] : [:])?.write(to: url)
    }
}

/// A drawing a brain really made, stroke by stroke, at `speed` times its pace.
final class DrawingReplay {
    private let steps: [JSONValue], speed: Double, first: Double
    private var next = 0
    private(set) var state: CardState?
    private let geo = ScreenshotGeometry(display: .init(id: 1, name: "", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: true), imageWidth: 1440, imageHeight: 900)

    init(_ file: String, speed: Double) {
        steps = FileManager.default.contents(atPath: file).flatMap { try? JSONValue.decode($0) }?["steps"]?.arrayValue ?? []
        self.speed = speed
        first = steps.first?["at"]?.doubleValue ?? 0
    }

    func move(to t: Double) {
        guard t >= 0 else { return }
        let now = first + t * speed
        while next < steps.count, let at = steps[next]["at"]?.doubleValue, at <= now {
            let done = steps[next]["done"]?.boolValue == true
            if let card = try? ScreenCard.drawing(["svg": steps[next]["svg"] ?? "", "width": 480], geometry: geo, defaultID: "d", complete: done) {
                if let state { state.card = card; state.drawOn(now: at) } else {
                    let s = CardState(card: card, style: .dark)
                    s.plan = PenPlan(); s.drawOn(now: at); s.shown = true
                    state = s
                }
            }
            next += 1
        }
        state?.moment = now
        state?.drawing = !(next == steps.count && now >= (state?.plan.end ?? 0))
    }
}

private let ink = Color(hex: "#101C35")
private let blue = Color(hex: "#3A7BFF")

private func ease(_ t: Double, _ a: Double, _ b: Double) -> Double {
    let x = min(1, max(0, (t - a) / (b - a)))
    return x * x * x * (x * (6 * x - 15) + 10)
}
/// A spring without overshoot that starts at `a`.
private func spring(_ t: Double, _ a: Double, _ response: Double = 0.32) -> Double {
    guard t > a else { return 0 }
    let w = 2 * Double.pi / response * (t - a)
    return 1 - (1 + w) * exp(-w)
}
/// From one point to the other along a slight arc, as a hand moves.
private func arc(_ a: CGPoint, _ b: CGPoint, _ k: Double, _ bend: Double = 0.12) -> CGPoint {
    let dx = b.x - a.x, dy = b.y - a.y, h = sin(k * .pi) * bend
    return CGPoint(x: a.x + dx * k - dy * h, y: a.y + dy * k + dx * h)
}

/// One chapter of the film as a pure function of the time. Laid out from left
/// to right; Hebrew is its mirror image, words and pictures excepted.
struct FilmScene: View {
    static let size = CGSize(width: 896, height: 560)
    static let drawStart = 3.4

    enum Chapter: String, CaseIterable {
        case ask, work, approve, draw
        var seconds: Double {
            switch self {
            case .ask: 8
            case .work: 12
            case .approve: 9.5
            case .draw: 13
            }
        }
        var title: String {
            switch self {
            case .ask: say("שואלים בקול", "Ask out loud")
            case .work: say("הוא עובד על המסך", "It works on your screen")
            case .approve: say("ההחלטה שלך", "You have the last word")
            case .draw: say("ומצייר מול העיניים", "It draws as you watch")
            }
        }
    }
    let chapter: Chapter
    let t: Double
    let wallpaper: NSImage
    var drawing: CardState?

    var body: some View {
        ZStack(alignment: .topLeading) {
            Image(nsImage: wallpaper).resizable().interpolation(.high).frame(width: Self.size.width, height: Self.size.height)
            menuBar
            switch chapter {
            case .ask: ask
            case .work: work
            case .approve: approve
            case .draw: draw
            }
        }
        .frame(width: Self.size.width, height: Self.size.height)
        .clipped()
    }

    // MARK: Parts

    private var menuBar: some View {
        HStack(spacing: 17) {
            Text("Finder").fontWeight(.bold)
            ForEach(say("קובץ,עריכה,תצוגה,מעבר", "File,Edit,View,Go").split(separator: ",").map(String.init), id: \.self) { Text($0) }
            Spacer()
            Image(systemName: "battery.75percent"); Image(systemName: "wifi"); Image(systemName: "magnifyingglass")
            Text(say("יום ג׳ 9:41", "Tue 9:41"))
        }
        .font(.system(size: 12.5, weight: .medium)).foregroundStyle(ink.opacity(0.85))
        .padding(.horizontal, 20).frame(width: Self.size.width, height: 34)
    }

    private func island(listening: Double, working: Bool) -> some View {
        HStack(spacing: 0) {
            ZStack {
                if working {
                    RoundedRectangle(cornerRadius: 3).fill(ink).frame(width: 9, height: 9).frame(width: 22, height: 22).background(.white, in: .circle)
                } else {
                    KiteShape().fill(Color.white.opacity(0.75).mix(with: Color(hex: "#8FB0FF"), by: listening)).frame(width: 25, height: 21)
                        .shadow(color: Color(hex: "#3A6BFF").opacity(0.9 * listening), radius: 5)
                }
            }
            .frame(width: 48)
            Spacer()
            ZStack {
                Image(systemName: "mic.slash.fill").font(.system(size: 11, weight: .semibold)).foregroundStyle(Color.muted).opacity(1 - listening)
                HStack(spacing: 2.6) {
                    ForEach(0..<4, id: \.self) { i in
                        Capsule().fill(Color(hex: "#6E93FF")).frame(width: 3, height: 5 + 10 * abs(sin(t * 5 + Double(i) * 1.1)))
                    }
                }
                .opacity(listening)
            }
            .frame(width: 48)
        }
        .frame(width: 236, height: 34)
        .background(NotchShape(bottom: 13, flare: 7).fill(.black).padding(.horizontal, -7))
        .position(x: 448, y: 17)
    }

    /// What Kitte says under the notch, from `a` to `b`.
    @ViewBuilder private func message(_ text: String, _ a: Double, _ b: Double) -> some View {
        let k = spring(t, a) * (1 - ease(t, b - 0.18, b))
        if k > 0.001 {
            Text(AppLanguage.mark + text).font(.system(size: 15, weight: .medium)).monospacedDigit().foregroundStyle(.white)
                .padding(.horizontal, 17).padding(.top, 10 + MessageShape.tip).padding(.bottom, 10)
                .background(MessageShape(radius: 18).fill(Color(hex: "#0B0B0C")))
                .fixedSize()
                .scaleEffect(0.7 + 0.3 * k, anchor: .top)
                .opacity(min(1, k * 1.4))
                .position(x: 448, y: 66)
        }
    }

    /// What the person says: every word appears as it is heard.
    @ViewBuilder private func said(_ text: String, from a: Double, to b: Double, gone: Double) -> some View {
        let words = text.split(separator: " ").map(String.init)
        let step = (b - a) / Double(words.count)
        let k = spring(t, a - 0.25) * (1 - ease(t, gone, gone + 0.3))
        let line = words.enumerated().reduce(Text(AppLanguage.mark)) { line, w in
            Text("\(line)\(Text((w.offset == 0 ? "" : " ") + w.element).foregroundStyle(ink.opacity(ease(t, a + step * Double(w.offset), a + step * Double(w.offset) + 0.22))))")
        }
        if k > 0.001 {
            HStack(spacing: 12) {
                HStack(spacing: 3) {
                    ForEach(0..<4, id: \.self) { i in
                        Capsule().fill(blue).frame(width: 3.5, height: 5 + (t < b + 0.1 ? 13 : 2) * abs(sin(t * 6.3 + Double(i) * 1.3)))
                    }
                }
                .frame(width: 24, height: 22)
                line.font(.system(size: 20, weight: .semibold))
            }
            .padding(.leading, 20).padding(.trailing, 26).padding(.vertical, 14)
            .background(.white, in: .capsule)
            .shadow(color: ink.opacity(0.28), radius: 18, y: 8)
            .fixedSize()
            .scaleEffect(0.94 + 0.06 * k)
            .opacity(k)
            .position(x: 448, y: 500 + 14 * (1 - k))
        }
    }

    @ViewBuilder private func card(_ text: String, size: Double, y: Double, from a: Double) -> some View {
        let k = spring(t, a, 0.4)
        if k > 0.001 {
            let state = CardState(card: ScreenCard(id: "film", text: text, fontSize: size, bold: false, maxWidth: 460, placement: .place(.top), display: .zero), style: .dark)
            let _ = { state.shown = true }()
            CardView(state: state, actions: .init(close: {}, togglePin: {}, bigger: {}, smaller: {}, copy: {}, sizeChanged: {}))
                .fixedSize()
                .scaleEffect(0.86 + 0.14 * k, anchor: .top)
                .opacity(min(1, k * 1.3))
                .position(x: 448, y: y - 12 * (1 - k))
        }
    }

    private static var side: Double { AppLanguage.current == .hebrew ? -1 : 1 }

    private func ring(_ p: CGPoint, _ at: Double, _ color: Color) -> some View {
        let k = (t - at) / 0.5
        return Circle().strokeBorder(color, lineWidth: 2.5).frame(width: 10 + 46 * max(0, k), height: 10 + 46 * max(0, k))
            .opacity(k > 0 && k < 1 ? 1 - k : 0).position(p)
    }

    /// Kitte's own pointer, its tip at `p`.
    private func pointer(_ p: CGPoint, clicks: [Double] = []) -> some View {
        ZStack(alignment: .topLeading) {
            ForEach(clicks, id: \.self) { ring(p, $0, Color(hex: "#6589FF")) }
            ZStack {
                CursorArrow().stroke(.white, style: StrokeStyle(lineWidth: 6, lineCap: .round, lineJoin: .round))
                CursorArrow().fill(ink)
            }
            .frame(width: 24, height: 24)
            .shadow(color: ink.opacity(0.4), radius: 5, y: 3)
            .position(x: p.x + 12 * Self.side, y: p.y + 12)
        }
    }

    /// The person's own mouse.
    private func mouse(_ p: CGPoint, click: Double) -> some View {
        Image(systemName: "cursorarrow").font(.system(size: 23)).foregroundStyle(.black)
            .shadow(color: .white, radius: 0.8).shadow(color: .white, radius: 0.8).shadow(color: ink.opacity(0.3), radius: 3, y: 2)
            .scaleEffect(t > click && t < click + 0.14 ? 0.85 : 1, anchor: .topLeading)
            .position(x: p.x + 6 * Self.side, y: p.y + 10)
    }

    private func window(_ title: String, _ f: CGRect, @ViewBuilder _ content: () -> some View) -> some View {
        VStack(spacing: 0) {
            HStack(spacing: 7) {
                ForEach(["#FF5F57", "#FEBC2E", "#28C840"], id: \.self) { Circle().fill(Color(hex: $0)).frame(width: 11, height: 11) }
                Spacer()
            }
            .overlay { Text(title).font(.system(size: 13, weight: .semibold)).foregroundStyle(ink.opacity(0.75)) }
            .padding(.horizontal, 14).frame(height: 38)
            content().frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        }
        .frame(width: f.width, height: f.height)
        .background(.white, in: .rect(cornerRadius: 15, style: .continuous))
        .compositingGroup()
        .shadow(color: ink.opacity(0.12), radius: 3, y: 1)
        .shadow(color: ink.opacity(0.30), radius: 30, y: 16)
        .position(x: f.midX, y: f.midY)
    }

    // MARK: Chapters

    private var ask: some View {
        let kite = CGPoint(x: 354, y: 20), click = 1.15
        return ZStack(alignment: .topLeading) {
            island(listening: ease(t, click, click + 0.2), working: t > 4.4 && t < 5.2)
            ring(kite, click, .white.opacity(0.9))
            message(say("מה עושים היום?", "What can I do for you?"), click + 0.15, 4.35)
            message(say("עובד על זה…", "On it…"), 4.4, 5.25)
            card(say("# 248 ₪ לכל אחד\n- 1,240 חלקי 5", "# $248 each\n- 1,240 divided by 5"), size: 24, y: 206, from: 5.3)
            said(say("קייט, תחלק 1,240 שקל בין חמישה חברים", "Kitte, split 1,240 dollars between five friends"), from: 1.9, to: 3.9, gone: 4.9)
            mouse(arc(CGPoint(x: 210, y: 300), kite, ease(t, 0.15, 1.05)), click: click).opacity(1 - ease(t, 1.7, 2.1))
        }
    }

    private static var mails: [(String, String)] { [
        (say("דנה", "Dana"), say("המדפסת בקומה 2 לא עובדת", "Floor 2 printer is down")), (say("אבי", "Avi"), say("בקשה לעכבר חדש", "Request for a new mouse")),
        (say("רונית", "Ronit"), say("אין לי גישה לתיקייה", "I can’t open a folder")), (say("נועם", "Noam"), say("עדכון תוכנה למחשב", "Software update needed"))] }
    private static var tasks: [String] { [say("לתקן את המדפסת", "Fix the printer"), say("להזמין עכבר", "Order a mouse"), say("לתת גישה לתיקייה", "Give folder access"), say("לעדכן תוכנה", "Update the software")] }

    private var work: some View {
        let start = 2.7, step = 1.55, n = Self.mails.count
        let end = start + step * Double(n) + 0.25
        let i = max(0, min(n - 1, Int((t - start) / step)))
        let k = (t - start) / step - Double(i)
        let done = (0..<n).filter { t > start + step * (Double($0) + 0.78) }.count
        func mail(_ i: Int) -> CGPoint { CGPoint(x: 292, y: 192 + 58 * Double(i)) }
        func task(_ i: Int) -> CGPoint { CGPoint(x: 588, y: 192 + 58 * Double(i)) }
        let rest = CGPoint(x: 448, y: 60)
        let from = i == 0 ? rest : task(i - 1)
        let tip = t < start ? rest : k < 0.46 ? arc(from, mail(i), ease(k, 0, 0.34)) : arc(mail(i), task(i), ease(k, 0.46, 0.74))
        let clicks = (0..<n).flatMap { [start + step * (Double($0) + 0.36), start + step * (Double($0) + 0.76)] }
        let faded = ease(t, end, end + 0.4)
        return ZStack(alignment: .topLeading) {
            window(say("דואר ומשימות", "Mail and Tasks"), CGRect(x: 138, y: 104, width: 620, height: 316)) {
                HStack(alignment: .top, spacing: 18) {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(say("דואר נכנס", "Inbox")).font(.system(size: 12, weight: .semibold)).foregroundStyle(ink.opacity(0.5)).padding(.leading, 4)
                        ForEach(0..<n, id: \.self) { j in
                            let read = t > start + step * (Double(j) + 0.36)
                            HStack(spacing: 10) {
                                Circle().fill(blue).frame(width: 8, height: 8).opacity(read ? 0 : 1)
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(Self.mails[j].0).font(.system(size: 13, weight: read ? .medium : .bold))
                                    Text(AppLanguage.mark + Self.mails[j].1).font(.system(size: 13)).opacity(0.7)
                                }
                                Spacer(minLength: 0)
                            }
                            .foregroundStyle(ink.opacity(j < done ? 0.55 : 1))
                            .padding(.horizontal, 12).frame(height: 50)
                            .background(read && j >= done ? blue.opacity(0.18) : ink.opacity(0.045), in: .rect(cornerRadius: 11, style: .continuous))
                        }
                    }
                    .frame(width: 286)
                    VStack(alignment: .leading, spacing: 8) {
                        Text(say("משימות", "Tasks")).font(.system(size: 12, weight: .semibold)).foregroundStyle(ink.opacity(0.5)).padding(.leading, 4)
                        ForEach(0..<n, id: \.self) { j in
                            let a = spring(t, start + step * (Double(j) + 0.78))
                            HStack(spacing: 10) {
                                Image(systemName: "circle").foregroundStyle(blue).font(.system(size: 16))
                                Text(AppLanguage.mark + Self.tasks[j]).font(.system(size: 14, weight: .medium))
                                Spacer(minLength: 0)
                            }
                            .foregroundStyle(ink)
                            .padding(.horizontal, 12).frame(height: 50)
                            .background(blue.opacity(0.10), in: .rect(cornerRadius: 11, style: .continuous))
                            .scaleEffect(0.94 + 0.06 * a).opacity(a)
                        }
                    }
                    .frame(maxWidth: .infinity)
                }
                .padding(.horizontal, 16).padding(.top, 2)
            }
            .opacity(1 - faded)
            island(listening: 1, working: t > 2.2 && t < end)
            message(say("מוסיף משימות · \(min(n, done + 1))/\(n)", "Adding tasks · \(min(n, done + 1))/\(n)"), 2.25, end + 0.1)
            pointer(tip, clicks: clicks).opacity(ease(t, 2.3, 2.5) * (1 - faded))
            card(say("# סיימתי\n- 4 מיילים נקראו\n- 4 משימות נוספו", "# Done\n- 4 emails read\n- 4 tasks added"), size: 23, y: 226, from: end + 0.15)
            said(say("קייט, תהפוך את המיילים האלה למשימות", "Kitte, turn these emails into tasks"), from: 0.4, to: 1.8, gone: 2.5)
        }
    }

    private var approve: some View {
        let send = CGPoint(x: 640, y: 390), yes = CGPoint(x: 356, y: 121)
        let asked = 4.7, approved = 7.0
        let text = say("היי דנה, אני מאחר בעשר דקות. אפשר להתחיל בלעדיי?", "Hi Dana, I’m ten minutes late. Can you start without me?")
        let typed = String(text.prefix(Int(ease(t, 2.4, 4.0) * Double(text.count))))
        let sent = t > approved + 0.55
        return ZStack(alignment: .topLeading) {
            window(say("הודעה חדשה", "New Message"), CGRect(x: 198, y: 186, width: 500, height: 246)) {
                VStack(alignment: .leading, spacing: 12) {
                    HStack(spacing: 6) { Text(say("אל:", "To:")).opacity(0.5); Text(say("דנה", "Dana")).fontWeight(.medium).padding(.horizontal, 9).padding(.vertical, 3).background(blue.opacity(0.14), in: .capsule) }.font(.system(size: 14))
                    Divider()
                    Text(AppLanguage.mark + typed).font(.system(size: 17)).multilineTextAlignment(.leading).frame(maxWidth: .infinity, minHeight: 74, alignment: .topLeading)
                    HStack {
                        Spacer()
                        Text(sent ? say("נשלח", "Sent") : say("שליחה", "Send")).font(.system(size: 14, weight: .semibold)).foregroundStyle(.white)
                            .padding(.horizontal, 20).padding(.vertical, 8).background(sent ? Color(hex: "#28A745") : blue, in: .capsule)
                    }
                }
                .foregroundStyle(ink).padding(.horizontal, 22).padding(.top, 8)
            }
            island(listening: 1, working: t > 2.0 && t < approved + 0.9)
            message(say("כותב לדנה", "Writing to Dana"), 2.05, asked)
            approval(from: asked, pressed: approved)
            pointer(arc(CGPoint(x: 470, y: 330), send, ease(t, 4.0, 4.6)), clicks: [approved + 0.45]).opacity(ease(t, 2.2, 2.4) * (1 - ease(t, 8, 8.3)))
            mouse(arc(CGPoint(x: 120, y: 300), yes, ease(t, 5.7, 6.75)), click: approved).opacity(ease(t, 5.5, 5.8) * (1 - ease(t, 7.6, 7.9)))
            message(say("ההודעה לדנה נשלחה", "Sent to Dana"), approved + 1.0, 99)
            said(say("קייט, תכתוב לדנה שאני מאחר", "Kitte, tell Dana I’m running late"), from: 0.4, to: 1.7, gone: 2.2)
        }
    }

    @ViewBuilder private func approval(from a: Double, pressed: Double) -> some View {
        let k = spring(t, a, 0.38) * (1 - ease(t, pressed + 0.15, pressed + 0.35))
        if k > 0.001 {
            VStack(alignment: .leading, spacing: 11) {
                HStack(spacing: 7) { Image(systemName: "hand.raised.fill"); Text(AppLanguage.mark + say("לשלוח את ההודעה לדנה?", "Send the message to Dana?")) }
                    .font(.system(size: 16, weight: .semibold)).foregroundStyle(.orange)
                HStack(spacing: 9) {
                    Text(say("אשר", "Approve")).padding(.horizontal, 19).padding(.vertical, 7).background(blue, in: .capsule)
                        .scaleEffect(t > pressed && t < pressed + 0.14 ? 0.92 : 1)
                    Text(say("דחה", "Deny")).padding(.horizontal, 17).padding(.vertical, 7).background(.white.opacity(0.18), in: .capsule)
                    Spacer()
                    Text(say("או אמור ״כן״ / ״לא״", "or say “yes” / “no”")).font(.system(size: 12)).foregroundStyle(.white.opacity(0.5))
                }
                .font(.system(size: 14, weight: .medium)).foregroundStyle(.white).lineLimit(1)
            }
            .frame(width: 304)
            .padding(.horizontal, 18).padding(.top, 13 + MessageShape.tip).padding(.bottom, 15)
            .background(MessageShape(radius: 20).fill(Color(hex: "#0B0B0C")))
            .scaleEffect(0.7 + 0.3 * k, anchor: .top).opacity(min(1, k * 1.4))
            .position(x: 448, y: 96)
        }
    }

    private var draw: some View {
        let k = spring(t, Self.drawStart, 0.45)
        let drawn = drawing.map { !$0.drawing } ?? false
        return ZStack(alignment: .topLeading) {
            if let drawing {
                CardView(state: drawing, actions: .init(close: {}, togglePin: {}, bigger: {}, smaller: {}, copy: {}, sizeChanged: {}))
                    .fixedSize()
                    .scaleEffect(0.70 * (0.9 + 0.1 * k)).opacity(min(1, k * 1.3))
                    .position(x: 448, y: 322)
            }
            island(listening: 1, working: t > 2.2 && !drawn)
            message(say("מצייר…", "Drawing…"), 2.25, drawn ? 0 : 99)
            said(say("קייט, תצייר לי חתול", "Kitte, draw me a cat"), from: 0.4, to: 1.5, gone: 2.3)
        }
    }
}

// MARK: The film around the chapters

/// A laptop with a hole where its screen is: 1160 x 700 points, the hole
/// 1000 x 625 at (80, 20).
struct Laptop: View {
    static let size = CGSize(width: 1160, height: 700), screen = CGRect(x: 80, y: 20, width: 1000, height: 625)

    var body: some View {
        ZStack(alignment: .topLeading) {
            let hole = Self.screen, lid = hole.insetBy(dx: -15, dy: -15).union(CGRect(x: hole.minX, y: hole.maxY, width: 10, height: 26))
            Path { p in
                p.addPath(UnevenRoundedRectangle(topLeadingRadius: 30, bottomLeadingRadius: 6, bottomTrailingRadius: 6, topTrailingRadius: 30, style: .continuous).path(in: lid.insetBy(dx: -3, dy: -3)))
                p.addPath(UnevenRoundedRectangle(topLeadingRadius: 17, topTrailingRadius: 17, style: .continuous).path(in: hole))
            }
            .fill(LinearGradient(colors: [Color(hex: "#8D939E"), Color(hex: "#3C4048"), Color(hex: "#6B717C")], startPoint: .topLeading, endPoint: .bottomTrailing), style: FillStyle(eoFill: true))
            Path { p in
                p.addPath(UnevenRoundedRectangle(topLeadingRadius: 28, bottomLeadingRadius: 5, bottomTrailingRadius: 5, topTrailingRadius: 28, style: .continuous).path(in: lid))
                p.addPath(UnevenRoundedRectangle(topLeadingRadius: 17, topTrailingRadius: 17, style: .continuous).path(in: hole))
            }
            .fill(Color(hex: "#060709"), style: FillStyle(eoFill: true))
            // The deck, seen from the front.
            UnevenRoundedRectangle(topLeadingRadius: 4, bottomLeadingRadius: 20, bottomTrailingRadius: 20, topTrailingRadius: 4, style: .continuous)
                .fill(LinearGradient(stops: [.init(color: Color(hex: "#F4F6FA"), location: 0), .init(color: Color(hex: "#C9CED8"), location: 0.16), .init(color: Color(hex: "#A7AEBB"), location: 0.62), .init(color: Color(hex: "#6E7583"), location: 1)], startPoint: .top, endPoint: .bottom))
                .overlay { LinearGradient(stops: [.init(color: .black.opacity(0.35), location: 0), .init(color: .clear, location: 0.05), .init(color: .clear, location: 0.95), .init(color: .black.opacity(0.35), location: 1)], startPoint: .leading, endPoint: .trailing).clipShape(UnevenRoundedRectangle(topLeadingRadius: 4, bottomLeadingRadius: 20, bottomTrailingRadius: 20, topTrailingRadius: 4, style: .continuous)) }
                .frame(width: 1160, height: 27).position(x: 580, y: 684)
            UnevenRoundedRectangle(bottomLeadingRadius: 10, bottomTrailingRadius: 10, style: .continuous)
                .fill(LinearGradient(colors: [Color(hex: "#7D8492"), Color(hex: "#B9C0CC")], startPoint: .top, endPoint: .bottom))
                .frame(width: 168, height: 11).position(x: 580, y: 676)
        }
        .frame(width: Self.size.width, height: Self.size.height)
        .environment(\.layoutDirection, .leftToRight)
    }
}

/// The picture around one chapter (1920 x 1080), with a hole for the screen:
/// 1376 x 860 at (272, 236), cut at the bottom of the picture.
struct FilmBoard: View {
    let chapter: FilmScene.Chapter
    var body: some View {
        ZStack(alignment: .topLeading) {
            Canvas { c, size in
                c.fill(Path(CGRect(origin: .zero, size: size)), with: .linearGradient(Gradient(colors: [Color(hex: "#FFFFFF"), Color(hex: "#DCE8FF")]), startPoint: .zero, endPoint: CGPoint(x: 0, y: size.height)))
                c.blendMode = .clear
                c.fill(UnevenRoundedRectangle(topLeadingRadius: 23, topTrailingRadius: 23, style: .continuous).path(in: CGRect(x: 272, y: 236, width: 1376, height: 860)), with: .color(.black))
            }
            Laptop().scaleEffect(1.376, anchor: .topLeading).offset(x: 272 - 80 * 1.376, y: 236 - 20 * 1.376)
            Text(AppLanguage.mark + chapter.title).font(.system(size: 92, weight: .bold)).tracking(AppLanguage.current == .hebrew ? -1 : -3.4).foregroundStyle(ink).position(x: 960, y: 118)
        }
        .frame(width: 1920, height: 1080).clipped()
    }
}

/// The first and the last picture of the film.
struct FilmCover: View {
    let end: Bool
    let wallpaper: NSImage, icon: NSImage
    var body: some View {
        ZStack {
            Image(nsImage: wallpaper).resizable().scaledToFill().frame(width: 1920, height: 1080)
            VStack(spacing: end ? 26 : 40) {
                if end {
                    Image(nsImage: icon).resizable().frame(width: 210, height: 210)
                    Text(AppLanguage.mark + say("חינם, ובקוד פתוח.", "Free, and open source.")).font(.system(size: 104, weight: .bold)).tracking(AppLanguage.current == .hebrew ? -1 : -4)
                    Text(AppLanguage.mark + say("העוזר שחי בנוטש של המק", "The assistant that lives in your Mac’s notch")).font(.system(size: 42, weight: .medium)).opacity(0.75)
                } else {
                    HStack(spacing: 34) {
                        Image(nsImage: icon).resizable().frame(width: 230, height: 230)
                        Text("Kitte").font(.system(size: 210, weight: .bold)).tracking(-9)
                    }
                    .environment(\.layoutDirection, .leftToRight)
                    Text(AppLanguage.mark + say("הקול שלך. בתנועה.", "Your voice. In motion.")).font(.system(size: 62, weight: .semibold)).tracking(-1)
                }
            }
            .foregroundStyle(ink).offset(y: -110)
        }
        .frame(width: 1920, height: 1080).clipped()
    }
}
#endif
