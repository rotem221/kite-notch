import AppKit
import SwiftUI
import KitteKit

private let ink = Color(hex: "#101C35")
private let blue = Color(hex: "#3A7BFF")
private let glow = Color(hex: "#8FB0FF")

/// 0 before `a`, 1 after `b`, eased between.
private func ease(_ t: Double, _ a: Double, _ b: Double) -> Double {
    let x = min(1, max(0, (t - a) / (b - a)))
    return x * x * (3 - 2 * x)
}

private func mix(_ a: CGPoint, _ b: CGPoint, _ k: Double) -> CGPoint {
    CGPoint(x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k)
}

/// Short animations of Kitte at work, drawn with the app's own shapes and cards
/// on a made-up desktop: a pure function of the time, so the same scene plays in
/// the first-run screens, in the permission guide and in the README.
struct KitteScene: View {
    static let size = CGSize(width: 640, height: 400)

    enum Kind: String, CaseIterable {
        case talk, text, work, tell, teach, follow, approve, loop, permit, permitApps
        /// A moment that tells the story without motion (Reduce Motion).
        var still: Double {
            switch self {
            case .talk: 5.6
            case .text: 4.4
            case .tell: 7.6
            case .teach: 4.4
            case .follow: 10.8
            case .work: 5.4
            case .approve: 4.2
            case .loop: 0
            case .permit, .permitApps: 2.2
            }
        }
        var seconds: Double {
            switch self {
            case .talk: 7
            case .text: 9.5
            case .tell: 9.5
            case .teach: 12.5
            case .follow: 12.5
            case .work: 10
            case .approve: 8
            case .loop: 6
            case .permit, .permitApps: 6
            }
        }
    }
    let kind: Kind
    let t: Double

    var body: some View {
        ZStack(alignment: .topLeading) {
            LinearGradient(colors: [Color(hex: "#DDF5FF"), Color(hex: "#B5D8FF"), Color(hex: "#6589FF")], startPoint: .topLeading, endPoint: .bottomTrailing)
            switch kind {
            case .talk: talk
            case .text: selected
            case .tell: tell
            case .teach: teach
            case .follow: follow
            case .work: work
            case .approve: approve
            case .loop: loop
            case .permit: permit(toggles: true)
            case .permitApps: permit(toggles: false)
            }
        }
        .frame(width: Self.size.width, height: Self.size.height)
        .clipped()
        // Drawn for Hebrew, from right to left; in English the whole scene is
        // its mirror image, words and pictures excepted.
        .environment(\.layoutDirection, AppLanguage.current == .hebrew ? .leftToRight : .rightToLeft)
        .environment(\.colorScheme, .light)
    }

    // MARK: Parts

    /// The pictures look like the Mac they are shown on.
    private static var notch: Bool { NSScreen.screens.isEmpty || NSScreen.screens.contains { $0.safeAreaInsets.top > 0 } }

    private func island(listening: Bool, working: Bool) -> some View {
        HStack(spacing: 0) {
            Group {
                if listening {
                    HStack(spacing: 2.6) {
                        ForEach(0..<4, id: \.self) { i in
                            Capsule().fill(Color(hex: "#6E93FF")).frame(width: 3, height: 5 + 10 * abs(sin(t * 5 + Double(i) * 1.1)))
                        }
                    }
                } else {
                    Image(systemName: "mic.slash.fill").font(.system(size: 11, weight: .semibold)).foregroundStyle(Color.muted)
                }
            }
            .frame(width: 48)
            Spacer()
            Group {
                if working {
                    RoundedRectangle(cornerRadius: 3).fill(ink).frame(width: 9, height: 9)
                        .frame(width: 22, height: 22).background(.white, in: .circle)
                } else {
                    KiteShape().fill(listening ? glow : .white.opacity(0.75)).frame(width: 25, height: 21)
                        .shadow(color: Color(hex: "#3A6BFF").opacity(listening ? 0.9 : 0), radius: 5)
                }
            }
            .frame(width: 48)
        }
        .frame(width: Self.notch ? 230 : 112, height: Self.notch ? 34 : 32)
        .background { if Self.notch { NotchShape(bottom: 13, flare: 7).fill(.black).padding(.horizontal, -7) } else { Capsule().fill(.black) } }
        .position(x: 320, y: Self.notch ? 17 : 20)
    }

    /// What Kitte says under the notch.
    private func message(_ text: String, _ k: Double) -> some View {
        Text(AppLanguage.mark + text).font(.system(size: 14, weight: .medium)).foregroundStyle(.white)
            .padding(.horizontal, 16).padding(.top, 9 + MessageShape.tip).padding(.bottom, 9)
            .background(MessageShape(radius: 17).fill(Color(hex: "#0B0B0C")))
            .fixedSize()
            .scaleEffect(0.6 + 0.4 * k, anchor: .top)
            .opacity(k)
            .position(x: 320, y: 65)
    }

    /// What the person says, along the bottom.
    private func said(_ text: String, from a: Double, to b: Double, gone: Double) -> some View {
        let words = text.split(separator: " ")
        let n = Int((ease(t, a, b) * Double(words.count)).rounded(.up))
        return HStack(spacing: 9) {
            Text(AppLanguage.mark + words.prefix(n).joined(separator: " ")).font(.system(size: 17, weight: .semibold)).foregroundStyle(ink)
            Image(systemName: "person.wave.2.fill").font(.system(size: 14)).foregroundStyle(blue)
        }
        .padding(.horizontal, 18).padding(.vertical, 11)
        .background(.white, in: .capsule)
        .shadow(color: ink.opacity(0.18), radius: 10, y: 4)
        .fixedSize()
        .opacity(n == 0 ? 0 : 1 - ease(t, gone, gone + 0.35))
        .position(x: 320, y: 356)
    }

    private func card(_ text: String, size: Double, at p: CGPoint, from a: Double) -> some View {
        let state = CardState(card: ScreenCard(id: "reel", text: text, fontSize: size, bold: false, maxWidth: 420, placement: .place(.top), display: .zero), style: .dark)
        state.shown = true
        let k = ease(t, a, a + 0.35)
        return CardView(state: state, actions: .init(close: {}, togglePin: {}, bigger: {}, smaller: {}, copy: {}, sizeChanged: {}))
            .fixedSize()
            .scaleEffect(0.85 + 0.15 * k)
            .opacity(k)
            .position(p)
    }

    /// An arrow lies to the right of its tip, also in the mirror image.
    private static var side: Double { AppLanguage.current == .hebrew ? 1 : -1 }

    /// Kitte's own pointer, its tip at `p`.
    private func pointer(_ p: CGPoint, clicks: [Double] = []) -> some View {
        ZStack(alignment: .topLeading) {
            ForEach(clicks, id: \.self) { c in
                let k = (t - c) / 0.5
                if k >= 0, k < 1 {
                    Circle().strokeBorder(Color(hex: "#6589FF"), lineWidth: 2.5).frame(width: 8 + 46 * k, height: 8 + 46 * k)
                        .opacity(1 - k).position(p)
                }
            }
            ZStack(alignment: .topLeading) {
                CursorArrow().stroke(.white, style: StrokeStyle(lineWidth: 6, lineCap: .round, lineJoin: .round))
                CursorArrow().fill(ink)
            }
            .frame(width: 22, height: 22)
            .shadow(color: ink.opacity(0.4), radius: 5, y: 3)
            .position(x: p.x + 11 * Self.side, y: p.y + 11)
        }
    }

    /// The person's own mouse.
    private func mouse(_ p: CGPoint, click: Double) -> some View {
        ZStack(alignment: .topLeading) {
            Image(systemName: "cursorarrow").font(.system(size: 22, weight: .regular)).foregroundStyle(.black)
                .shadow(color: .white, radius: 0.8).shadow(color: .white, radius: 0.8)
                .scaleEffect(t > click && t < click + 0.15 ? 0.85 : 1)
                .position(x: p.x + 6 * Self.side, y: p.y + 10)
        }
    }

    private func window(_ title: String, _ frame: CGRect, @ViewBuilder _ content: () -> some View) -> some View {
        VStack(spacing: 0) {
            HStack(spacing: 6) {
                ForEach(["#FF5F57", "#FEBC2E", "#28C840"], id: \.self) { Circle().fill(Color(hex: $0)).frame(width: 10, height: 10) }
                Spacer()
            }
            .overlay { Text(title).font(.system(size: 12, weight: .semibold)).foregroundStyle(ink.opacity(0.7)) }
            .padding(.horizontal, 12).frame(height: 30)
            .environment(\.layoutDirection, .leftToRight)
            content().frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        }
        .frame(width: frame.width, height: frame.height)
        .background(.white, in: .rect(cornerRadius: 12, style: .continuous))
        .shadow(color: ink.opacity(0.22), radius: 16, y: 7)
        .position(x: frame.midX, y: frame.midY)
    }

    // MARK: Scenes

    private var talk: some View {
        let kite = Self.notch ? CGPoint(x: 411, y: 18) : CGPoint(x: 352, y: 20)
        let on = t > 1.1
        return ZStack(alignment: .topLeading) {
            island(listening: on, working: t > 3.6 && t < 4.5)
            if t < 3.6 { message(say("מה עושים היום?", "What can I do for you?"), ease(t, 1.2, 1.5)) } else if t < 4.6 { message(say("עובד על זה…", "On it…"), 1) }
            card(say("18 כפול 23 זה 414", "18 times 23 is 414"), size: 26, at: CGPoint(x: 320, y: 178), from: 4.6)
            said(say("קייט, כמה זה 18 כפול 23?", "Kitte, what is 18 times 23?"), from: 1.7, to: 3.1, gone: 4.4)
            mouse(mix(CGPoint(x: 520, y: 250), kite, ease(t, 0.1, 0.9)), click: 1.0).opacity(1 - ease(t, 1.6, 2))
        }
    }

    private static var mails: [String] { [say("המדפסת בקומה 2 לא עובדת", "Floor 2 printer is down"), say("בקשה לעכבר חדש", "Request for a new mouse"), say("אין גישה לתיקייה", "No access to a folder"), say("עדכון תוכנה למחשב", "Software update needed")] }
    private static var tasks: [String] { [say("לתקן את המדפסת", "Fix the printer"), say("להזמין עכבר", "Order a mouse"), say("לתת גישה לתיקייה", "Give folder access"), say("לעדכן תוכנה", "Update the software")] }

    private var work: some View {
        let start = 2.4, step = 1.25
        let n = Self.mails.count
        let done = max(0, min(n, Int((t - start - 0.95) / step + 1)))
        let i = max(0, min(n - 1, Int((t - start) / step)))
        let k = (t - start) / step - Double(i)
        func mail(_ i: Int) -> CGPoint { CGPoint(x: 452, y: 146 + 44 * Double(i)) }
        func task(_ i: Int) -> CGPoint { CGPoint(x: 206, y: 146 + 44 * Double(i)) }
        let from = i == 0 ? CGPoint(x: 330, y: 60) : task(i - 1)
        let tip = t < start ? CGPoint(x: 330, y: 60) : k < 0.45 ? mix(from, mail(i), ease(k, 0, 0.35)) : mix(mail(i), task(i), ease(k, 0.45, 0.72))
        let clicks = (0..<n).flatMap { [start + step * (Double($0) + 0.36), start + step * (Double($0) + 0.74)] }
        let end = start + step * Double(n) + 0.2
        return ZStack(alignment: .topLeading) {
            window(say("דואר ומשימות (הדגמה)", "Mail and Tasks (demo)"), CGRect(x: 70, y: 88, width: 500, height: 234)) {
                HStack(alignment: .top, spacing: 14) {
                    column(say("משימות", "Tasks")) {
                        ForEach(0..<n, id: \.self) { j in
                            HStack { Spacer(); Text(AppLanguage.mark + Self.tasks[j]); Image(systemName: "circle").foregroundStyle(blue) }
                                .font(.system(size: 13, weight: .medium)).foregroundStyle(ink)
                                .padding(.horizontal, 10).frame(height: 36)
                                .background(blue.opacity(0.1), in: .rect(cornerRadius: 8))
                                .opacity(j < done ? 1 : 0)
                        }
                    }
                    column(say("דואר נכנס", "Inbox")) {
                        ForEach(0..<n, id: \.self) { j in
                            HStack { Spacer(); Text(AppLanguage.mark + Self.mails[j]); Image(systemName: j < done ? "envelope.open" : "envelope.fill").foregroundStyle(j < done ? .gray : blue) }
                                .font(.system(size: 13)).foregroundStyle(ink.opacity(j < done ? 0.5 : 1))
                                .padding(.horizontal, 10).frame(height: 36)
                                .background((j == i && t > start + 0.3 && done <= j) ? blue.opacity(0.22) : ink.opacity(0.05), in: .rect(cornerRadius: 8))
                        }
                    }
                }
                .padding(.horizontal, 14)
            }
            .opacity(1 - 0.65 * ease(t, end, end + 0.4))
            island(listening: true, working: t > 1.9 && t < end)
            if t > 1.9 && t < end { message(say("מוסיף משימות · \(min(n, done + 1))/\(n)", "Adding tasks · \(min(n, done + 1))/\(n)"), ease(t, 1.9, 2.2)) }
            if t > 1.9 { pointer(tip, clicks: clicks).opacity(1 - ease(t, end, end + 0.3)) }
            card(say("# סיימתי\n- 4 מיילים נקראו\n- 4 משימות נוספו", "# Done\n- 4 emails read\n- 4 tasks added"), size: 21, at: CGPoint(x: 320, y: 205), from: end + 0.1)
            said(say("קייט, תהפוך את המיילים למשימות", "Kitte, turn these emails into tasks"), from: 0.2, to: 1.5, gone: 2.2)
        }
    }

    private func column(_ title: String, @ViewBuilder _ rows: () -> some View) -> some View {
        VStack(alignment: .trailing, spacing: 8) {
            Text(title).font(.system(size: 11, weight: .semibold)).foregroundStyle(ink.opacity(0.5))
            rows()
        }
        .frame(maxWidth: .infinity)
    }

    // Text is marked with the person's own mouse, and changes in its place.
    private var selected: some View {
        let long = [say("שלום לכולם, רציתי לעדכן אתכם שהמפגש", "Hi everyone, I wanted to let you know that"),
                    say("שתכננו ליום שלישי נדחה בסוף ליום חמישי,", "the meeting we planned for Tuesday has been"),
                    say("באותה שעה. נתראה!", "moved to Thursday, at the same time.")]
        let short = say("המפגש נדחה ליום חמישי, באותה שעה.", "The meeting moved to Thursday, same time.")
        let other = say("The meeting moved to Thursday, same time.", "La reunión pasa al jueves, a la misma hora.")
        let first = 3.7, second = 7.2
        let lines = t < first ? long : [t < second ? short : other]
        // The mark runs along the lines, then stays on what replaced them.
        func marked(_ i: Int) -> Double { t < first ? ease(t, 0.35 + 0.4 * Double(i), 0.75 + 0.4 * Double(i)) : 1 }
        let hand = t < 0.35 ? CGPoint(x: 508, y: 150) : t < 1.55 ? CGPoint(x: 508 - 290 * ease((t - 0.35).truncatingRemainder(dividingBy: 0.4), 0, 0.4), y: 150 + 30 * Double(min(2, Int((t - 0.35) / 0.4)))) : CGPoint(x: 350, y: 212)
        return ZStack(alignment: .topLeading) {
            window(say("מכתב (הדגמה)", "Letter (demo)"), CGRect(x: 110, y: 96, width: 420, height: 166)) {
                VStack(alignment: .trailing, spacing: 6) {
                    ForEach(lines.indices, id: \.self) { i in
                        Text(lines[i]).font(.system(size: 17)).foregroundStyle(ink).lineLimit(1).fixedSize()
                            .background(alignment: .trailing) {
                                GeometryReader { g in blue.opacity(0.28).frame(width: g.size.width * marked(i)).frame(width: g.size.width, alignment: .trailing) }
                            }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .trailing)
                .padding(.horizontal, 22).padding(.top, 14)
                .opacity(t < first ? 1 : t < second ? ease(t, first, first + 0.3) : ease(t, second, second + 0.3))
            }
            island(listening: true, working: (t > 2.7 && t < first) || (t > 6.2 && t < second))
            if t > 2.7, t < first { message(say("כותב מחדש", "Rewriting"), ease(t, 2.7, 2.95)) }
            if t > 6.2, t < second { message(say("מתרגם", "Translating"), ease(t, 6.2, 6.45)) }
            mouse(hand, click: 99).opacity(1 - ease(t, 2, 2.4))
            said(say("תקצר", "Make it shorter"), from: 1.8, to: 2.2, gone: 3.4)
            said(say("ועכשיו באנגלית", "Now in Spanish"), from: 5.2, to: 5.8, gone: 6.9)
        }
    }

    // A download goes on behind the person's own work; Kitte says when it is done.
    private var tell: some View {
        let done = 6.9
        let part = min(1, 0.32 + 0.68 * max(0, t) / done)
        let note = say("רשימת קניות: עגבניות, בזיליקום, לחם, זיתים וגבינה.", "Shopping list: tomatoes, basil, bread, olives and cheese.")
        let typed = String(note.prefix(Int(ease(t, 3.7, 6.7) * Double(note.count))))
        return ZStack(alignment: .topLeading) {
            window(say("הורדות (הדגמה)", "Downloads (demo)"), CGRect(x: 246, y: 92, width: 340, height: 128)) {
                VStack(alignment: .trailing, spacing: 9) {
                    HStack(spacing: 8) { Text("garden-video.mov").font(.system(size: 15, weight: .medium)); Image(systemName: "film").foregroundStyle(blue) }
                    ZStack(alignment: .trailing) {
                        Capsule().fill(ink.opacity(0.1)).frame(height: 8)
                        Capsule().fill(t > done ? Color(hex: "#28A745") : blue).frame(width: 296 * part, height: 8)
                    }
                    Text(AppLanguage.mark + (t > done ? say("ההורדה הסתיימה", "Completed") : say("\(Int(part * 980)) מתוך 980 מ״ב", "\(Int(part * 980)) of 980 MB"))).font(.system(size: 12)).opacity(0.6)
                }
                .foregroundStyle(ink).padding(.horizontal, 22).padding(.top, 8)
            }
            window(say("פתקים (הדגמה)", "Notes (demo)"), CGRect(x: 62, y: 184, width: 330, height: 138)) {
                Text(AppLanguage.mark + typed).font(.system(size: 15)).foregroundStyle(ink).multilineTextAlignment(.trailing)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing).padding(.horizontal, 20).padding(.top, 8)
            }
            .offset(y: 30 * (1 - ease(t, 3, 3.5))).opacity(ease(t, 3, 3.5))
            island(listening: true, working: false)
            if t > 1.9, t < 3.4 { message(say("אגיד לך", "I’ll tell you"), ease(t, 1.9, 2.2) * (1 - ease(t, 3.1, 3.4))) }
            card(say("ההורדה הסתיימה", "The download is done"), size: 24, at: CGPoint(x: 320, y: 128), from: done + 0.35)
            said(say("תגיד לי כשההורדה נגמרת", "Tell me when the download is done"), from: 0.2, to: 1.4, gone: 2.4)
        }
    }

    // The person does it once with their mouse; then Kitte does it with its own.
    private var teach: some View {
        let shown = [2.3, 3.1, 3.9], done = [9.0, 9.6, 10.2]
        let names = [say("דוח חדש", "New report"), say("השבוע שעבר", "Last week"), say("שמירה כ-PDF", "Save as PDF")]
        func at(_ i: Int) -> CGPoint { CGPoint(x: 452 - 132 * Double(i), y: 178) }
        let again = t > 6.9
        let clicks = again ? done : shown
        let n = clicks.count { t > $0 }
        func path(_ times: [Double], from: CGPoint) -> CGPoint {
            var p = from
            for (i, c) in times.enumerated() { p = mix(p, at(i), ease(t, c - 0.5, c - 0.08)) }
            return p
        }
        return ZStack(alignment: .topLeading) {
            window(say("דוחות (הדגמה)", "Reports (demo)"), CGRect(x: 104, y: 104, width: 432, height: 196)) {
                VStack(spacing: 18) {
                    HStack(spacing: 12) {
                        ForEach((0..<3).reversed(), id: \.self) { i in
                            Text(AppLanguage.mark + names[i]).font(.system(size: 13, weight: .semibold)).foregroundStyle(i < n ? .white : ink).lineLimit(1)
                                .frame(width: 120, height: 38)
                                .background(i < n ? blue : blue.opacity(0.12), in: .rect(cornerRadius: 10, style: .continuous))
                        }
                    }
                    HStack(spacing: 8) {
                        Text(AppLanguage.mark + say("דוח שבועי.pdf", "Weekly report.pdf")).font(.system(size: 14, weight: .medium))
                        Image(systemName: "doc.richtext.fill").foregroundStyle(blue)
                    }
                    .foregroundStyle(ink).opacity(n == 3 ? 1 : 0)
                }
                .padding(.top, 26)
            }
            island(listening: true, working: t > 8.3 && t < 10.5)
            if t > 1.7, t < 5.7 { message(say("מסתכל ולומד", "Watching and learning"), ease(t, 1.7, 2)) }
            if t > 8.3, t < 10.5 { message(say("מכין את הדוח", "Making the report"), ease(t, 8.3, 8.6)) }
            if again {
                pointer(path(done, from: CGPoint(x: 330, y: 60)), clicks: done).opacity(ease(t, 8.3, 8.5) * (1 - ease(t, 10.7, 11)))
            } else {
                mouse(path(shown, from: CGPoint(x: 540, y: 270)), click: shown[max(0, n - 1)]).opacity(1 - ease(t, 4.7, 5))
            }
            card(say("למדתי איך להכין דוח", "I learned how to make a report"), size: 21, at: CGPoint(x: 320, y: 88), from: 5.7).opacity(1 - ease(t, 6.7, 6.9))
            card(say("הדוח מוכן", "The report is ready"), size: 23, at: CGPoint(x: 320, y: 88), from: 10.8)
            said(say("תראה איך אני מכין דוח", "Watch how I make a report"), from: 0.2, to: 1.3, gone: 1.9)
            said(say("סיימתי", "I’m done"), from: 4.5, to: 4.8, gone: 5.6)
            said(say("תכין את הדוח השבועי", "Make the weekly report"), from: 7.1, to: 8, gone: 8.6)
        }
    }

    // The person explains to someone else, and Kitte draws it on the board meanwhile.
    private var follow: some View {
        let sun = CGPoint(x: 462, y: 152), cloud = CGPoint(x: 214, y: 142), sea = CGPoint(x: 400, y: 262)
        // What the hand is at: from, to, and where it goes meanwhile.
        let steps: [(a: Double, b: Double, p: CGPoint, r: CGSize)] = [
            (3.4, 4.1, sun, CGSize(width: 26, height: 26)), (4.7, 5.5, sea, CGSize(width: 120, height: 5)), (6.5, 7.2, CGPoint(x: 330, y: 206), CGSize(width: 14, height: 26)),
            (7.7, 8.6, cloud, CGSize(width: 44, height: 20)), (9.6, 10.4, CGPoint(x: 214, y: 196), CGSize(width: 30, height: 18)),
        ]
        func drawn(_ i: Int) -> Double { ease(t, steps[i].a, steps[i].b) }
        var tip = CGPoint(x: 330, y: 60)
        for s in steps {
            if t >= s.b { tip = CGPoint(x: s.p.x + s.r.width, y: s.p.y); continue }
            let there = CGPoint(x: s.p.x + s.r.width, y: s.p.y)
            if t < s.a { tip = mix(tip, there, ease(t, s.a - 0.45, s.a)) } else {
                let k = ease(t, s.a, s.b) * 2 * .pi
                tip = CGPoint(x: s.p.x + s.r.width * cos(k), y: s.p.y + s.r.height * sin(k))
            }
            break
        }
        let pen = StrokeStyle(lineWidth: 4, lineCap: .round, lineJoin: .round)
        func label(_ text: String, _ p: CGPoint, _ from: Double) -> some View {
            Text(AppLanguage.mark + text).font(.system(size: 14, weight: .semibold)).foregroundStyle(ink).fixedSize().opacity(ease(t, from, from + 0.25)).position(p)
        }
        return ZStack(alignment: .topLeading) {
            window(say("לוח ציור (הדגמה)", "Whiteboard (demo)"), CGRect(x: 92, y: 90, width: 456, height: 230)) { Color.clear }
            Circle().fill(Color(hex: "#FFC83D").opacity(0.35 * ease(t, 4, 4.3))).frame(width: 52, height: 52).position(sun)
            Circle().trim(from: 0, to: drawn(0)).stroke(Color(hex: "#F2A100"), style: pen).scaleEffect(x: Self.side).frame(width: 52, height: 52).position(sun)
            label(say("שמש", "Sun"), CGPoint(x: sun.x, y: sun.y + 42), 4.15)
            SceneWaves().trim(from: 0, to: drawn(1)).stroke(blue, style: pen).frame(width: 240, height: 12).position(sea)
            label(say("ים", "Sea"), CGPoint(x: sea.x, y: sea.y + 22), 5.55)
            ForEach(0..<3, id: \.self) { i in
                SceneArrow().trim(from: 0, to: ease(t, 6.5 + 0.2 * Double(i), 6.8 + 0.2 * Double(i))).stroke(Color(hex: "#6E93FF"), style: pen).frame(width: 12, height: 38).position(x: 372 - 28 * Double(i), y: 220 - 8 * Double(i))
            }
            label(say("אדים", "Vapor"), CGPoint(x: 344, y: 170), 7.25)
            SceneCloud().fill(Color(hex: "#DCE8FF").opacity(ease(t, 8.4, 8.7))).frame(width: 96, height: 50).position(cloud)
            SceneCloud().trim(from: 0, to: drawn(3)).stroke(ink.opacity(0.75), style: pen).frame(width: 96, height: 50).position(cloud)
            label(say("ענן", "Cloud"), CGPoint(x: cloud.x, y: cloud.y + 4), 8.65)
            ForEach(0..<4, id: \.self) { i in
                Capsule().fill(blue).frame(width: 4, height: 17 * ease(t, 9.6 + 0.18 * Double(i), 9.8 + 0.18 * Double(i))).position(x: 244 - 20 * Double(i), y: 192 + 9 * Double(i % 2))
            }
            label(say("גשם", "Rain"), CGPoint(x: cloud.x, y: 230), 10.45)
            island(listening: true, working: t > 2.1 && t < 11.4)
            if t > 2.1, t < 11.4 { message(say("מקשיב ומבצע", "Listening and working"), ease(t, 2.1, 2.4)) }
            if t > 2.6 { pointer(tip).opacity(ease(t, 2.6, 2.9) * (1 - ease(t, 11.2, 11.5))) }
            said(say("קייט, תצייר את מה שאני מסביר", "Kitte, draw while I explain"), from: 0.2, to: 1.4, gone: 1.9)
            said(say("אז השמש מחממת את הים", "So the sun warms the sea"), from: 2.6, to: 4.2, gone: 5.2)
            said(say("והמים עולים והופכים לענן", "The water rises and makes a cloud"), from: 5.7, to: 7.4, gone: 8.5)
            said(say("ואז יורד גשם", "And then it rains"), from: 9, to: 9.9, gone: 11.2)
        }
    }

    private var approve: some View {
        let send = CGPoint(x: 178, y: 296)
        let yes = CGPoint(x: 393, y: 112)
        let asked = 3.2, approved = 5.2
        let text = say("היי דנה, אני מאחר בעשר דקות. מתחילים בלעדיי?", "Hi Dana, I’m ten minutes late. Can you start without me?")
        let typed = String(text.prefix(Int(ease(t, 0.7, 2.3) * Double(text.count))))
        return ZStack(alignment: .topLeading) {
            window(say("הודעה חדשה (הדגמה)", "New Message (demo)"), CGRect(x: 120, y: 142, width: 400, height: 186)) {
                VStack(alignment: .trailing, spacing: 10) {
                    Text(AppLanguage.mark + say("אל: דנה", "To: Dana")).font(.system(size: 13)).foregroundStyle(ink.opacity(0.55))
                    Divider()
                    Text(AppLanguage.mark + typed).font(.system(size: 15)).foregroundStyle(ink).multilineTextAlignment(.trailing).frame(maxWidth: .infinity, minHeight: 58, alignment: .topTrailing)
                    HStack {
                        Text(t > approved + 0.7 ? say("נשלח ✓", "Sent ✓") : say("שליחה", "Send")).font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
                            .padding(.horizontal, 18).padding(.vertical, 7)
                            .background(t > approved + 0.7 ? Color(hex: "#28A745") : blue, in: .capsule)
                        Spacer()
                    }
                }
                .padding(.horizontal, 18).padding(.top, 4)
            }
            island(listening: true, working: t > 0.3 && t < approved + 1)
            if t < asked { message(say("כותב לדנה", "Writing to Dana"), ease(t, 0.3, 0.6)) }
            if t >= asked && t < approved + 0.35 {
                let k = ease(t, asked, asked + 0.35) * (1 - ease(t, approved + 0.1, approved + 0.35))
                VStack(alignment: .trailing, spacing: 9) {
                    HStack(spacing: 6) { Text(AppLanguage.mark + say("שליחת הודעה לדנה", "Send a message to Dana")); Image(systemName: "hand.raised.fill") }
                        .font(.system(size: 14, weight: .semibold)).foregroundStyle(.orange)
                    HStack(spacing: 8) {
                        Text(say("או אמור ״כן״ / ״לא״", "or say “yes” / “no”")).font(.system(size: 11)).foregroundStyle(.white.opacity(0.45))
                        Spacer()
                        Text(say("דחה", "Deny")).padding(.horizontal, 14).padding(.vertical, 5).background(.white.opacity(0.18), in: .capsule)
                        Text(say("אשר", "Approve")).padding(.horizontal, 16).padding(.vertical, 5).background(blue, in: .capsule)
                            .scaleEffect(t > approved && t < approved + 0.15 ? 0.92 : 1)
                    }
                    .font(.system(size: 13, weight: .medium)).foregroundStyle(.white).fixedSize(horizontal: false, vertical: true).lineLimit(1)
                }
                .frame(width: AppLanguage.current == .hebrew ? 250 : 272)
                .padding(.horizontal, 16).padding(.top, 11 + MessageShape.tip).padding(.bottom, 12)
                .background(MessageShape(radius: 17).fill(Color(hex: "#0B0B0C")))
                .scaleEffect(0.6 + 0.4 * k, anchor: .top).opacity(k)
                .position(x: 320, y: 86)
            }
            pointer(t < approved ? mix(CGPoint(x: 330, y: 230), send, ease(t, 2.4, 3)) : send, clicks: [approved + 0.6]).opacity(1 - ease(t, 6.4, 6.7))
            mouse(mix(CGPoint(x: 560, y: 210), yes, ease(t, 4.2, 5)), click: approved).opacity(ease(t, 3.9, 4.2) * (1 - ease(t, 5.7, 6)))
            card(say("ההודעה לדנה נשלחה", "Sent to Dana"), size: 22, at: CGPoint(x: 320, y: 88), from: 6.2)
        }
    }

    // See, think, act, check.
    private var loop: some View {
        let steps = [("eye.fill", say("רואה", "Sees"), say("צילום מסך וכפתורים", "Screenshot and buttons")), ("brain.head.profile.fill", say("מחליט", "Decides"), say("המוח בוחר צעד", "The brain picks a step")),
                     ("cursorarrow.rays", say("פועל", "Acts"), say("עכבר ומקלדת", "Mouse and keyboard")), ("checkmark.seal.fill", say("בודק", "Checks"), say("האם זה הצליח?", "Did it work?"))]
        let at = [CGPoint(x: 490, y: 105), CGPoint(x: 490, y: 295), CGPoint(x: 150, y: 295), CGPoint(x: 150, y: 105)]
        let phase = t / Kind.loop.seconds * 4
        let now = Int(phase) % 4, k = ease(phase - Double(Int(phase)), 0.45, 1)
        return ZStack(alignment: .topLeading) {
            Path { p in p.addRoundedRect(in: CGRect(x: 150, y: 105, width: 340, height: 190), cornerSize: CGSize(width: 40, height: 40)) }
                .stroke(.white.opacity(0.75), style: StrokeStyle(lineWidth: 4, dash: [2, 10]))
            VStack(spacing: 5) {
                Text(AppLanguage.mark + say("לפני שליחה,", "Before sending,")).font(.system(size: 13))
                Text(AppLanguage.mark + say("תשלום או מחיקה", "paying or deleting")).font(.system(size: 13))
                Text(AppLanguage.mark + say("מבקש אישור", "it asks")).font(.system(size: 15, weight: .bold))
            }
            .foregroundStyle(ink).position(x: 320, y: 200)
            Circle().fill(blue).frame(width: 16, height: 16).shadow(color: blue, radius: 8).position(mix(at[now], at[(now + 1) % 4], k))
            ForEach(0..<4, id: \.self) { i in
                HStack(spacing: 12) {
                    VStack(alignment: .trailing, spacing: 2) {
                        Text(steps[i].1).font(.system(size: 19, weight: .bold))
                        Text(AppLanguage.mark + steps[i].2).font(.system(size: 12)).opacity(0.7)
                    }
                    Image(systemName: steps[i].0).font(.system(size: 22)).frame(width: 30)
                }
                .foregroundStyle(i == now ? .white : ink)
                .frame(width: 200, height: 84)
                .background(i == now ? AnyShapeStyle(blue) : AnyShapeStyle(.white), in: .rect(cornerRadius: 20, style: .continuous))
                .shadow(color: ink.opacity(0.18), radius: 10, y: 4)
                .position(at[i])
            }
        }
    }

    // Kitte's icon is dragged into the list in System Settings.
    private func permit(toggles: Bool) -> some View {
        let from = CGPoint(x: 118, y: 205), to = CGPoint(x: 560, y: 245)
        let k = ease(t, 0.9, 2.2), dropped = t > 2.35
        let on = !toggles || t > 3.7
        let hand = t < 2.35 ? mix(from, to, k) : mix(to, CGPoint(x: 296, y: 245), ease(t, 2.7, 3.5))
        return ZStack(alignment: .topLeading) {
            VStack(spacing: 8) {
                Self.icon(92)
                Text("Kitte").font(.system(size: 17, weight: .semibold)).foregroundStyle(ink)
            }
            .position(x: from.x, y: from.y + 12)
            window(AppLanguage.mark + say("הגדרות המערכת", "System Settings"), CGRect(x: 232, y: 62, width: 372, height: 276)) {
                VStack(spacing: 0) {
                    ForEach(0..<4, id: \.self) { i in
                        HStack(spacing: 12) {
                            if toggles { toggle(i == 3 ? on : i != 1) } else { Image(systemName: "info.circle").font(.system(size: 17)).foregroundStyle(ink.opacity(0.35)) }
                            Spacer()
                            if i == 3 {
                                VStack(alignment: .trailing, spacing: 1) {
                                    Text("Kitte").font(.system(size: 17, weight: .semibold))
                                    if !toggles { Text(AppLanguage.mark + say("מורשה", "Allowed")).font(.system(size: 12)).opacity(0.6) }
                                }
                                Self.icon(34)
                            } else {
                                Capsule().fill(ink.opacity(0.14)).frame(width: [96, 70, 112][i], height: 10)
                                RoundedRectangle(cornerRadius: 8).fill(ink.opacity(0.14)).frame(width: 32, height: 32)
                            }
                        }
                        .foregroundStyle(ink)
                        .opacity(i < 3 || dropped ? 1 : 0)
                        .padding(.horizontal, 18).frame(height: 52)
                        .background(i == 3 && t > 1.6 ? blue.opacity(dropped ? 0.10 : 0.16) : .clear)
                        if i < 3 { Divider().padding(.horizontal, 18) }
                    }
                }
                .padding(.top, 6)
            }
            if t > 0.7, !dropped { Self.icon(60).opacity(0.85).position(x: hand.x, y: hand.y) }
            mouse(hand, click: toggles ? 3.65 : 99).opacity(1 - ease(t, 4.6, 5))
            if t > (toggles ? 3.9 : 2.7) {
                Image(systemName: "checkmark.circle.fill").font(.system(size: 44)).symbolRenderingMode(.palette).foregroundStyle(.white, Color(hex: "#28A745"))
                    .scaleEffect(0.5 + 0.5 * ease(t, toggles ? 3.9 : 2.7, toggles ? 4.2 : 3)).position(x: from.x + 44, y: from.y - 48)
            }
        }
    }

    private func toggle(_ on: Bool) -> some View {
        Capsule().fill(on ? blue : ink.opacity(0.2)).frame(width: 38, height: 22)
            .overlay(alignment: on ? .trailing : .leading) { Circle().fill(.white).padding(2) }
            .environment(\.layoutDirection, .leftToRight)
    }

    /// Kitte's icon as the Finder shows it (drawn when run outside an app).
    static func icon(_ side: CGFloat) -> some View {
        RoundedRectangle(cornerRadius: side * 0.23, style: .continuous)
            .fill(LinearGradient(colors: [Color(hex: "#DDF5FF"), Color(hex: "#6589FF")], startPoint: .topLeading, endPoint: .bottomTrailing))
            .overlay { KiteShape().fill(Color(hex: "#101C35")).frame(width: side * 0.62, height: side * 0.52) }
            .frame(width: side, height: side)
            .shadow(color: Color(hex: "#101C35").opacity(0.22), radius: side * 0.06, y: side * 0.03)
    }
}

private nonisolated struct SceneWaves: Shape {
    func path(in r: CGRect) -> Path {
        var p = Path(); p.move(to: CGPoint(x: r.maxX, y: r.midY))
        for i in 1...60 { let k = Double(i) / 60; p.addLine(to: CGPoint(x: r.maxX - r.width * k, y: r.midY + r.height / 2 * sin(k * 5 * 2 * .pi))) }
        return p
    }
}

private nonisolated struct SceneArrow: Shape {
    func path(in r: CGRect) -> Path {
        var p = Path()
        p.move(to: CGPoint(x: r.midX, y: r.maxY)); p.addLine(to: CGPoint(x: r.midX, y: r.minY)); p.addLine(to: CGPoint(x: r.minX, y: r.minY + 8))
        p.move(to: CGPoint(x: r.midX, y: r.minY)); p.addLine(to: CGPoint(x: r.maxX, y: r.minY + 8))
        return p
    }
}

private nonisolated struct SceneCloud: Shape {
    func path(in r: CGRect) -> Path {
        func at(_ x: Double, _ y: Double) -> CGPoint { CGPoint(x: r.minX + r.width * x, y: r.minY + r.height * y) }
        var p = Path(); p.move(to: at(0.18, 1)); p.addLine(to: at(0.82, 1))
        p.addCurve(to: at(0.8, 0.42), control1: at(1.05, 1), control2: at(1.05, 0.42))
        p.addCurve(to: at(0.36, 0.3), control1: at(0.78, -0.12), control2: at(0.42, -0.12))
        p.addCurve(to: at(0.18, 1), control1: at(0.02, 0.18), control2: at(-0.12, 1))
        p.closeSubpath()
        return p
    }
}

/// A scene that plays in a loop, or stands still when motion is reduced.
struct KitteScenePlayer: View {
    let kind: KitteScene.Kind
    let width: CGFloat
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var start = Date()

    var body: some View {
        let k = width / KitteScene.size.width
        TimelineView(.animation(minimumInterval: 1 / 30, paused: still)) { time in
            KitteScene(kind: kind, t: still ? kind.still : time.date.timeIntervalSince(start).truncatingRemainder(dividingBy: kind.seconds))
                .scaleEffect(k)
                .frame(width: width, height: KitteScene.size.height * k)
        }
        .clipShape(.rect(cornerRadius: 18, style: .continuous))
        .accessibilityHidden(true)
        .onChange(of: kind) { start = Date() }
    }
}
