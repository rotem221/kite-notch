import AppKit
import SwiftUI
import KiteKit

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

/// Short animations of Kite at work, drawn with the app's own shapes and cards
/// on a made-up desktop: a pure function of the time, so the same scene plays in
/// the first-run screens, in the permission guide and in the README.
struct KiteScene: View {
    static let size = CGSize(width: 640, height: 400)

    enum Kind: String, CaseIterable {
        case talk, work, approve, loop, permit, permitApps
        /// A moment that tells the story without motion (Reduce Motion).
        var still: Double {
            switch self {
            case .talk: 5.6
            case .work: 5.4
            case .approve: 4.2
            case .loop: 0
            case .permit, .permitApps: 2.2
            }
        }
        var seconds: Double {
            switch self {
            case .talk: 7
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
                    Image(systemName: "mic.slash.fill").font(.system(size: 11, weight: .semibold)).foregroundStyle(.white.opacity(0.55))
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
        .frame(width: 230, height: 34)
        .background(NotchShape(bottom: 13, flare: 7).fill(.black).padding(.horizontal, -7))
        .position(x: 320, y: 17)
    }

    /// What Kite says under the notch.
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

    /// Kite's own pointer, its tip at `p`.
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
        let kite = CGPoint(x: 411, y: 18)
        let on = t > 1.1
        return ZStack(alignment: .topLeading) {
            island(listening: on, working: t > 3.6 && t < 4.5)
            if t < 3.6 { message(say("מה עושים היום?", "What can I do for you?"), ease(t, 1.2, 1.5)) } else if t < 4.6 { message(say("עובד על זה…", "On it…"), 1) }
            card(say("18 כפול 23 זה 414", "18 times 23 is 414"), size: 26, at: CGPoint(x: 320, y: 178), from: 4.6)
            said(say("קייט, כמה זה 18 כפול 23?", "Kite, what is 18 times 23?"), from: 1.7, to: 3.1, gone: 4.4)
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
            said(say("קייט, תהפוך את המיילים למשימות", "Kite, turn these emails into tasks"), from: 0.2, to: 1.5, gone: 2.2)
        }
    }

    private func column(_ title: String, @ViewBuilder _ rows: () -> some View) -> some View {
        VStack(alignment: .trailing, spacing: 8) {
            Text(title).font(.system(size: 11, weight: .semibold)).foregroundStyle(ink.opacity(0.5))
            rows()
        }
        .frame(maxWidth: .infinity)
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

    // Kite's icon is dragged into the list in System Settings.
    private func permit(toggles: Bool) -> some View {
        let from = CGPoint(x: 118, y: 205), to = CGPoint(x: 560, y: 245)
        let k = ease(t, 0.9, 2.2), dropped = t > 2.35
        let on = !toggles || t > 3.7
        let hand = t < 2.35 ? mix(from, to, k) : mix(to, CGPoint(x: 296, y: 245), ease(t, 2.7, 3.5))
        return ZStack(alignment: .topLeading) {
            VStack(spacing: 8) {
                Self.icon(92)
                Text("Kite").font(.system(size: 17, weight: .semibold)).foregroundStyle(ink)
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
                                    Text("Kite").font(.system(size: 17, weight: .semibold))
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

    /// Kite's icon as the Finder shows it (drawn when run outside an app).
    static func icon(_ side: CGFloat) -> some View {
        RoundedRectangle(cornerRadius: side * 0.23, style: .continuous)
            .fill(LinearGradient(colors: [Color(hex: "#DDF5FF"), Color(hex: "#6589FF")], startPoint: .topLeading, endPoint: .bottomTrailing))
            .overlay { KiteShape().fill(Color(hex: "#101C35")).frame(width: side * 0.62, height: side * 0.52) }
            .frame(width: side, height: side)
            .shadow(color: Color(hex: "#101C35").opacity(0.22), radius: side * 0.06, y: side * 0.03)
    }
}

/// A scene that plays in a loop, or stands still when motion is reduced.
struct KiteScenePlayer: View {
    let kind: KiteScene.Kind
    let width: CGFloat
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var start = Date()

    var body: some View {
        let k = width / KiteScene.size.width
        TimelineView(.animation(minimumInterval: 1 / 30, paused: still)) { time in
            KiteScene(kind: kind, t: still ? kind.still : time.date.timeIntervalSince(start).truncatingRemainder(dividingBy: kind.seconds))
                .scaleEffect(k)
                .frame(width: width, height: KiteScene.size.height * k)
        }
        .clipShape(.rect(cornerRadius: 18, style: .continuous))
        .accessibilityHidden(true)
        .onChange(of: kind) { start = Date() }
    }
}
