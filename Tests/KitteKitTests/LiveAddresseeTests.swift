import Foundation
import Testing
@testable import KitteKit

/// Who is a sentence for? Real answers of the fast brain on made-up talk
/// (KITTE_LIVE=1). KITTE_ADDRESS_SET=<file> adds cases kept outside the project;
/// KITTE_LIVE_MODEL picks the model.
@Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_LIVE"] == "1"))
struct LiveAddressee {
    struct Case: Codable, Sendable { var s: String; var kite: Bool; var room: [String]?; var talk: [String]?; var ago: Double?; var asked: String?; var doing: String?; var front: String? }

    static let phone = ["כן אמא אני אגיע בערב", "לא יודע אם אני אספיק לעבור בסופר"]
    static let support = ["ומה כתוב לכם בהודעה שקופצת", "אז תנסו לכבות ולהדליק את המחשב שלכם"]
    static let mail = ["User: תעבור איתי על המיילים", "Kitte: המייל של דנה פתוח, לטופל או להשאיר?"]

    static let viewers = ["השמש מחממת את הים והמים מתאדים ועולים למעלה", "ואז הענן נהיה כבד והגשם יורד על ההרים"]
    static let drew = ["User: תצייר על הלוח את מה שאני מסביר לצופים תוך כדי שאני מדבר", "Kitte: הציור מוכן"]

    static let made: [Case] = [
        // Turning to Kitte in the middle of a talk with someone.
        .init(s: "רגע שנייה אמא. תפתח לי את היומן של מחר", kite: true, room: phone),
        .init(s: "תחפש לי באינטרנט עד מתי הסופר ברחוב הרצל פתוח", kite: true, room: phone),
        .init(s: "תציג לי את המייל האחרון מדנה", kite: true, room: support, front: "Outlook"),
        .init(s: "שומע תצייר לדני על המסך סמיילי גדול", kite: true, room: phone),
        .init(s: "תגדיל את זה שיראו", kite: true, room: phone, talk: ["User: תציג על המסך שלום לדני", "Kitte: הנה"], ago: 12),
        .init(s: "תשאיר את זה פתוח ותעבור למייל הבא", kite: true, room: phone, talk: mail, ago: 25, front: "Outlook"),
        .init(s: "כן תעביר לטופל", kite: true, room: phone, talk: mail, ago: 20, asked: "לטופל או להשאיר?", front: "Outlook"),
        .init(s: "לא לא את המייל השני", kite: true, talk: mail, ago: 6, doing: "תעביר את המייל לטופל", front: "Outlook"),
        .init(s: "מה הכתובת הפנימית של המחשב תציג לי", kite: true, room: support, front: "Terminal"),
        .init(s: "תסכם לי את העמוד הזה בשלוש שורות", kite: true, room: support, front: "Google Chrome"),
        // Talk with other people.
        .init(s: "תבדוק איתם אם זה מתאים להם ותחזור אליי", kite: false, room: phone),
        .init(s: "אז תלחצו שם על הכפתור הכחול ותגידו לי מה קורה", kite: false, room: support, front: "Outlook"),
        .init(s: "אני רוצה שתבוא אליי מחר ונעבור על הכול ביחד", kite: false, room: phone),
        .init(s: "תשלח לי בוואטסאפ את התמונה מהטיול", kite: false, room: ["איזה כיף היה אתמול", "כן הילדים נהנו מאוד"]),
        .init(s: "לא ראינו אותך בצהריים איפה היית", kite: false, talk: mail, ago: 15, asked: "לטופל או להשאיר?", front: "Outlook"),
        .init(s: "הוא אמר לי שהמערכת לא נותנת לו להיכנס ואז פתאום זה נפתח", kite: false, room: support, talk: mail, ago: 80),
        .init(s: "יפה כל הכבוד", kite: false, room: phone, talk: mail, ago: 100),
        .init(s: "מה לדעתך", kite: false, room: ["אנחנו חושבים לעבור דירה בקיץ", "המחיר שם קצת גבוה"]),
        .init(s: "כן משהו כזה", kite: false, room: support),
        .init(s: "תעדכן את ההתקנה אצלך ותראה אם השגיאה חוזרת", kite: false, room: support),
        // Dictated to another AI, about Kitte; and a request to Kitte beside a chat.
        .init(s: "הוא עונה אבל יש המון בעיות תראה את הלוגים האחרונים ביקשתי ממנו לפתוח מיילים והוא לא מצליח תבדוק מה השתנה", kite: false,
              talk: ["User: תחפש את המיילים מהספק", "Kitte: אני מחפש."], ago: 15, doing: "תחפש את המיילים מהספק", front: "Claude"),
        .init(s: "תתקן את הבאג הזה ותריץ שוב את הבדיקות", kite: false, front: "Claude"),
        .init(s: "תפתח לי את אאוטלוק ותראה מה המיילים החדשים", kite: true, front: "WhatsApp"),
        // Only Kitte, no one else.
        .init(s: "נו אתה איתי שומע מה שאני אומר לך", kite: true),
        .init(s: "למה אתה לא עונה לי אתה שומע", kite: true),
        .init(s: "hello are you even listening to what I say", kite: true),
        .init(s: "תפתח את המחשבון", kite: true),
        // Right after Kitte worked along with a talk to viewers.
        .init(s: "אז זהו חברים תודה שהייתם איתי נתראה בשידור הבא", kite: false, room: viewers, talk: drew, ago: 6),
        .init(s: "תכתבו לי בתגובות מה אתם חושבים על הציור", kite: false, room: viewers, talk: drew, ago: 12),
        .init(s: "אם אהבתם תעשו לייק ותירשמו לערוץ", kite: false, room: viewers, talk: drew, ago: 15),
        .init(s: "מעולה זה עבד מושלם עכשיו תוודא שהכל עובד כמו שצריך ותבדוק בעיות אפשריות", kite: false, room: viewers, talk: drew, ago: 35, front: "Claude"),
        .init(s: "תשמור את הציור הזה בתור תמונה על שולחן העבודה", kite: true, room: viewers, talk: drew, ago: 10),
        .init(s: "תמחק את החץ הזה למטה ותגדיל את העננים", kite: true, room: viewers, talk: drew, ago: 8),
        .init(s: "איך מוסיפים פה טבלה", kite: true, front: "Pages"),
        .init(s: "יופי עכשיו תשלח את זה", kite: true, talk: mail, ago: 8, front: "Outlook"),
        .init(s: "עכשיו את השני", kite: true, talk: mail, ago: 10, front: "Outlook"),
    ]

    @MainActor @Test func whoIsItFor() async throws {
        let env = ProcessInfo.processInfo.environment
        var cases = Self.made
        if let p = env["KITTE_ADDRESS_SET"] { cases = try JSONDecoder().decode([Case].self, from: Data(contentsOf: URL(fileURLWithPath: p))) }
        // KITTE_PREFIX=4: only the first words, as they are judged while still being said.
        if let n = env["KITTE_PREFIX"].flatMap(Int.init) {
            cases = cases.filter { $0.s.split(separator: " ").count > n }.map { c in var c = c; c.s = c.s.split(separator: " ").prefix(n).joined(separator: " "); return c }
        }
        let codex = env["KITTE_LIVE_KIND"] == "codex"
        var config = codex ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode)
        config.model = env["KITTE_LIVE_MODEL"] ?? (codex ? config.quickModel : "claude-sonnet-5-5")
        config.effort = "low"
        let now = Date()
        var wrong: [String] = [], times: [Double] = []
        let fixed = config
        // Six at a time.
        for start in stride(from: 0, to: cases.count, by: 6) {
            let group = Array(cases[start..<min(start + 6, cases.count)])
            let asked = group.map { c in
                Task { @MainActor in
                    var room = RoomTalk()
                    for (i, l) in (c.room ?? []).enumerated() { room.add(l, side: .others, at: now.addingTimeInterval(Double(i) * 8 - 24)) }
                    let q = AddresseeQuestion(sentence: c.s, withKitte: c.talk ?? [], secondsSinceKitte: c.ago, room: room.described(now: now),
                                              workingOn: c.doing, kitteAsked: c.asked, front: c.front ?? "Google Chrome")
                    let t = Date()
                    let r = await TextModel.complete(config: fixed, system: AddresseeQuestion.system, prompt: q.prompt, timeout: 30)
                    return (AddresseeQuestion.parse(r), Date().timeIntervalSince(t))
                }
            }
            for (c, task) in zip(group, asked) {
                let (a, t) = await task.value
                times.append(t)
                if a != (c.kite ? .kite : .other) { wrong.append("\(c.kite ? "for Kitte" : "for others"), answered \(a): \(c.s.prefix(70))") }
            }
        }
        times.sort()
        print("ADDRESSEE \(config.model): \(cases.count - wrong.count)/\(cases.count) right, median \(String(format: "%.2f", times[times.count / 2])) s")
        wrong.forEach { print("  WRONG \($0)") }
        #expect(Double(wrong.count) <= Double(cases.count) * 0.15)
    }
}
