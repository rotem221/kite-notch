import Foundation

/// What Kitte can do, as it is shown to someone new: in the first-run screens
/// and in the guide that runs on the screen.
public enum Ability: String, CaseIterable, Sendable {
    case talk, text, work, tell, teach, follow, approve

    public var title: String {
        switch self {
        case .talk: say("שואלים ומקבלים תשובה", "Ask and get an answer")
        case .text: say("מסמנים טקסט ואומרים מה לעשות", "Select text and say what to do")
        case .work: say("נותנים לו עבודה שלמה", "Give it a whole job")
        case .tell: say("הוא אומר כשמשהו קורה", "It tells you when something happens")
        case .teach: say("מראים לו פעם אחת", "Show it once")
        case .follow: say("הוא עובד תוך כדי שמדברים", "It works while you talk")
        case .approve: say("ההחלטה נשארת אצלך", "The decision stays yours")
        }
    }

    public var line: String {
        switch self {
        case .talk: say("לוחצים על העפיפון ומדברים, או כותבים:", "Click the kite and talk, or write:") + " \u{2066}\(AppSettings().shortcut(.write).title)\u{2069}"
        case .text: say("הטקסט החדש נכנס במקום הישן. אפשר גם לתקן, לסכם או לתרגם.", "The new text replaces the old one. It can also fix, sum up or translate.")
        case .work: say("הוא רואה את המסך, לוחץ ומקליד עם סמן משלו.", "It sees the screen, and clicks and types with its own cursor.")
        case .tell: say("ממשיכים לעבוד, והוא שם לב במקומך.", "Go on working while it keeps an eye on things.")
        case .teach: say("עושים את זה מולו ואומרים ״סיימתי״. בפעם הבאה הוא עושה לבד.", "Do it while it watches and say “I’m done”. Next time it does it by itself.")
        case .follow: say("מסבירים לאחרים, והוא מבצע על המסך. בסוף: ״קייט, סיימתי״.", "Explain to others while it does it on the screen. At the end: “Kitte, I’m done”.")
        case .approve: say("לפני שליחה, תשלום או מחיקה הוא שואל. לעצירה מיידית: Esc פעמיים.", "Before sending, paying or deleting, it asks. To stop it at once: Esc twice.")
        }
    }

    /// Something to say, word for word.
    public var example: String {
        switch self {
        case .talk: say("כמה זה 18 כפול 23?", "What is 18 times 23?")
        case .text: say("תקצר", "Make it shorter")
        case .work: say("תהפוך את המיילים למשימות", "Turn these emails into tasks")
        case .tell: say("תגיד לי כשההורדה נגמרת", "Tell me when the download is done")
        case .teach: say("תראה איך אני מכין דוח", "Watch how I make a report")
        case .follow: say("תצייר את מה שאני מסביר", "Draw while I explain")
        case .approve: say("תכתוב לדנה שאני מאחר", "Write to Dana that I’m late")
        }
    }
}
