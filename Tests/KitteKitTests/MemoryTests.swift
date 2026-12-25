import Foundation
import Testing
@testable import KitteKit

@Suite struct LongTermMemoryTests {
    @Test func remembersAndRefreshesWithoutDuplicates() {
        var m = MemoryState()
        #expect(Memory.remember(&m, kind: .preference, text: "המשתמש מעדיף את כרום לגלישה"))
        #expect(Memory.remember(&m, kind: .preference, text: "המשתמש מעדיף את כרום לגלישה באינטרנט"))
        #expect(m.items.count == 1)
        #expect(m.items[0].uses == 1)
    }

    @Test func neverKeepsSecrets() {
        var m = MemoryState()
        #expect(!Memory.remember(&m, kind: .fact, text: "הסיסמה של המייל היא 1234"))
        #expect(!Memory.remember(&m, kind: .fact, text: "card 4580 1234 5678 9012"))
        #expect(m.items.isEmpty)
    }

    @Test func profileGoesToTheModelButLessonsGoByRequest() {
        var m = MemoryState()
        Memory.remember(&m, kind: .fact, text: "שם המשתמש דנה")
        Memory.remember(&m, kind: .lesson, text: "בווטסאפ לחפש איש קשר בתיבת החיפוש למעלה")
        #expect(Memory.profile(m)?.contains("דנה") == true)
        #expect(Memory.profile(m)?.contains("ווטסאפ") == false)
        #expect(Memory.briefing(for: "תשלח הודעה בווטסאפ לדני", in: m)?.contains("ווטסאפ") == true)
    }

    @Test func aRepeatedRequestGetsTheFastestPath() {
        var m = MemoryState()
        Memory.recordRun(&m, request: "תפתח את המחשבון ותחשב 9 כפול 6", steps: ["פותח את המחשבון", "מקליד 9*6", "מקליד 9*6", "מראה את התוצאה"], seconds: 14, success: true)
        Memory.recordRun(&m, request: "תפתח מחשבון ותחשב 7 כפול 8", steps: ["פותח את המחשבון", "מקליד 7*8"], seconds: 9, success: true)
        #expect(m.routines.count == 1)
        #expect(m.routines[0].runs == 2)
        #expect(m.routines[0].seconds == 9)
        let r = Memory.routine(for: "פתח את המחשבון ותחשב 3 כפול 4", in: m)
        #expect(r?.steps == ["פותח את המחשבון", "מקליד 7*8"])
        #expect(Memory.briefing(for: "פתח את המחשבון ותחשב 3 כפול 4", in: m)?.contains("2 time(s)") == true)
    }

    @Test func failuresDoNotTeachAPath() {
        var m = MemoryState()
        Memory.recordRun(&m, request: "תשלח מייל לדני", steps: ["פותח את Mail"], seconds: 20, success: false)
        #expect(m.routines.isEmpty)
    }

    @Test func forgetRemovesIt() {
        var m = MemoryState()
        Memory.remember(&m, kind: .fact, text: "אחותו של המשתמש נקראת נועה")
        #expect(Memory.forget(&m, matching: "נועה") == 1)
        #expect(m.items.isEmpty)
    }
}

@Suite struct ShortTermMemoryTests {
    @Test func aStoppedTaskIsRememberedWithItsStep() {
        var s = ShortTermMemory()
        let t0 = Date()
        s.begin("תסדר את הקבצים בשולחן העבודה", at: t0)
        s.end(.stopped, lastStep: "יוצר תיקייה לתמונות", reply: nil, at: t0.addingTimeInterval(30))
        let recap = s.recap(now: t0.addingTimeInterval(120)) ?? ""
        #expect(recap.contains("stopped by the user while: יוצר תיקייה לתמונות"))
        #expect(recap.contains("1 min ago"))
    }

    @Test func oldTalkFadesOut() {
        var s = ShortTermMemory()
        let t0 = Date()
        s.begin("מה השעה", at: t0)
        s.end(.done, lastStep: nil, reply: "10:30", at: t0)
        #expect(s.recap(now: t0.addingTimeInterval(31 * 60)) == nil)
    }
}

@Suite struct AddressLearningTests {
    @Test func staysUnsureUntilItHasAnswers() {
        var l = AddressLearning()
        l.learn("תפתח את המחשבון", profile: SpeechProfile(level: -20), addressed: true)
        #expect(l.settle("תפתח את המחשבון", profile: SpeechProfile(level: -20)) == nil)
    }

    @Test func learnsTheUsersCommandVoiceAndWords() {
        var l = AddressLearning()
        for t in ["תפתח לי את הספוטיפיי", "תשים שיר שקט", "תפתח את המחשבון", "תסגור את החלון"] {
            l.learn(t, profile: SpeechProfile(level: -18, pitch: 0.6), addressed: true)
        }
        for t in ["אמא אמרה שהיא תבוא מחר", "כן אני בדרך", "תגיד לו שאני מאחר קצת", "מה אתה אוכל היום"] {
            l.learn(t, profile: SpeechProfile(level: -34, pitch: 0.3), addressed: false)
        }
        #expect(l.settle("תפתח את הספוטיפיי", profile: SpeechProfile(level: -19, pitch: 0.6)) == true)
        #expect(l.settle("אני בדרך הביתה", profile: SpeechProfile(level: -35, pitch: 0.3)) == false)
    }
}

@Suite struct FinderSafetyTests {
    let finder = RiskContext(frontmostBundleID: "com.apple.finder", frontmostAppName: "Finder")

    @Test func plainClicksOnTheDesktopAndDockRunFreely() {
        let p = SafetyPolicy()
        let click = ComputerAction.click(button: .left, count: 1, at: CGPoint(x: 600, y: 880), modifiers: [])
        #expect(!p.needsConfirmation(click, assessment: p.assess(click, context: finder)))
    }

    @Test func aPathWithEnterIsNavigation() {
        let p = SafetyPolicy(sensitiveApps: SafetyPolicy.defaultSensitiveApps + ["com.apple.finder"], everydayWithoutAsking: false)
        for text in ["/Users/me/Documents/יעד\n", "קייט-2\n", "/tmp/x\r\n", "שם"] {
            let type = ComputerAction.type(text)
            #expect(!p.needsConfirmation(type, assessment: p.assess(type, context: finder)), "\(text)")
        }
        let twoLines = ComputerAction.type("a\nb")
        #expect(p.needsConfirmation(twoLines, assessment: p.assess(twoLines, context: finder)))
    }

    @Test func movingFilesStillAsks() {
        let p = SafetyPolicy(sensitiveApps: SafetyPolicy.defaultSensitiveApps + ["com.apple.finder"], everydayWithoutAsking: false)
        let drag = ComputerAction.drag(from: CGPoint(x: 100, y: 100), to: CGPoint(x: 500, y: 500), modifiers: [])
        #expect(p.needsConfirmation(drag, assessment: p.assess(drag, context: finder)))
    }
}

@Suite struct InterruptedTaskTests {
    @Test func aTaskCutByClosingKitteIsRemembered() {
        var s = ShortTermMemory()
        let t0 = Date()
        s.begin("תסדר את התמונות בתיקיות לפי שנה", at: t0)
        s.markInterrupted()
        #expect(s.recap(now: t0.addingTimeInterval(60))?.contains("תסדר את התמונות") == true)
    }
}

@Suite struct RoutineMatchingTests {
    @Test func numbersAreDetailsNotADifferentRoutine() {
        var m = MemoryState()
        Memory.recordRun(&m, request: "תחשב במחשבון 48 כפול 19", steps: ["מקליד את החישוב"], seconds: 9, success: true)
        Memory.recordRun(&m, request: "תחשב במחשבון 56 כפול 17", steps: ["מקליד את החישוב"], seconds: 7, success: true)
        #expect(m.routines.count == 1)
        #expect(m.routines[0].runs == 2)
    }
}

@Suite struct ChatSendSafetyTests {
    let whatsapp = RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp")

    @Test func returnInAChatAsksBeforeSending() {
        let p = SafetyPolicy()
        let enter = ComputerAction.key(KeyCombo(modifiers: [], keyCode: 36, keyName: "return"), raw: "Return", repeat: 1)
        #expect(p.needsConfirmation(enter, assessment: p.assess(enter, context: whatsapp)))
        let typedAndSent = ComputerAction.type("אני מאחר בעשר דקות\n")
        #expect(p.needsConfirmation(typedAndSent, assessment: p.assess(typedAndSent, context: whatsapp)))
    }

    @Test func writingTheMessageDoesNot() {
        let p = SafetyPolicy()
        let typed = ComputerAction.type("אני מאחר בעשר דקות")
        #expect(!p.needsConfirmation(typed, assessment: p.assess(typed, context: whatsapp)))
    }
}

@Suite struct DesktopTasksTests {
    @Test func goingToTheDesktopInFinderIsNotSendingMail() {
        let p = SafetyPolicy()
        let finder = RiskContext(frontmostBundleID: "com.apple.finder", frontmostAppName: "Finder")
        let k = ComputerAction.key(KeyCombo(modifiers: [.shift, .command], keyCode: 2, keyName: "d"), raw: "shift+cmd+d", repeat: 1)
        #expect(!p.needsConfirmation(k, assessment: p.assess(k, context: finder)))
    }
}

@Suite struct MacInfoTests {
    @Test func answersDiskAndSystemQuestionsWithoutTheScreen() {
        let s = MacInfo.summary()
        #expect(s.contains("macOS"))
        #expect(s.contains("free of"))
        #expect(KitteTools.all.contains { $0.name == KitteTools.macInfo })
    }
}

@Suite("CommitButtons") struct CommitButtonTests {
    let chrome = { (label: String?) in RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Chrome", targetLabel: label) }
    let click = ComputerAction.click(button: .left, count: 1, at: CGPoint(x: 10, y: 10), modifiers: [])

    @Test func payAndSendButtonsAsk() {
        let p = SafetyPolicy()
        for label in ["Pay now", "Book now", "Place order", "שלם", "לתשלום", "הזמן עכשיו", "שלח", "Send", "Delete", "Don’t Save", "מחק", "אל תשמור", "Complete booking"] {
            #expect(p.assess(click, context: chrome(label)).level == .sensitive, "\(label)")
        }
    }

    @Test func ordinaryButtonsDoNot() {
        let p = SafetyPolicy()
        for label in ["Search", "חיפוש", "הכי זולות", "Flights", "Payment methods help article about how to pay with cards at our store", "Booking.com", "הזמנות שלי", "Sender name", nil] {
            #expect(p.assess(click, context: chrome(label)).level == .none, "\(label ?? "nil")")
        }
    }

    @Test func keysIgnoreTheLabel() {
        let p = SafetyPolicy()
        let tab = ComputerAction.key(try! KeyMapping.parse("tab"), raw: "tab", repeat: 1)
        #expect(p.assess(tab, context: chrome("Pay now")).level == .none)
    }
}

@Suite("QuitApp") struct QuitAppTests {
    @Test func everydayAppsCloseFreelyBrowsersAndTerminalsAsk() {
        let p = SafetyPolicy()
        #expect(!p.quitNeedsConfirmation(RiskContext(frontmostBundleID: "com.apple.Notes", frontmostAppName: "Notes")))
        #expect(!p.quitNeedsConfirmation(RiskContext(frontmostBundleID: "com.apple.finder", frontmostAppName: "Finder")))
        #expect(p.quitNeedsConfirmation(RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Chrome")))
        #expect(p.quitNeedsConfirmation(RiskContext(frontmostBundleID: "com.apple.Terminal", frontmostAppName: "Terminal")))
        #expect(p.quitNeedsConfirmation(RiskContext(frontmostBundleID: "com.apple.mail", frontmostAppName: "Mail")))
    }

    @Test func theToolIsOffered() {
        #expect(KitteTools.all.contains { $0.name == KitteTools.quitApp })
    }
}

@Suite("ContextualRequests") struct ContextualRequestTests {
    @Test func followUpsAreNotLearnedAsRoutines() {
        #expect(Memory.isContextual("תמשיך מאיפה שעצרת"))
        #expect(Memory.isContextual("עכשיו תחלק את זה ב-4"))
        #expect(Memory.isContextual("תזמין לי את הטיסה הזאת"))
        #expect(Memory.isContextual("do it again"))
        #expect(!Memory.isContextual("תחשב במחשבון 56 כפול 17"))
        #expect(!Memory.isContextual("תפתח את הפתקים"))
        #expect(!Memory.isContextual("תמצא לי מלון באתונה ל-15 עד 17 בינואר"))
        var m = MemoryState()
        Memory.recordRun(&m, request: "תמשיך מאיפה שעצרת", steps: ["מקליד"], seconds: 10, success: true)
        #expect(m.routines.isEmpty)
    }
}

@Suite("SystemGuards") struct SystemGuardTests {
    let click = ComputerAction.click(button: .left, count: 1, at: CGPoint(x: 10, y: 10), modifiers: [])

    @Test func passwordAndPermissionDialogsAreBlockedInEveryMode() {
        for mode in ConfirmationMode.allCases {
            let p = SafetyPolicy(mode: mode, sensitiveApps: [], blockedApps: [])
            for id in ["com.apple.SecurityAgent", "com.apple.UserNotificationCenter", "com.apple.CoreServicesUIAgent"] {
                let r = p.assess(click, context: RiskContext(frontmostBundleID: id, frontmostAppName: "x", targetLabel: "OK"))
                #expect(r.blocked, "\(id) \(mode)")
            }
        }
    }

    @Test func agentAppsAlwaysAsk() {
        let p = SafetyPolicy(sensitiveApps: [])
        let r = p.assess(click, context: RiskContext(frontmostBundleID: "com.anthropic.claudefordesktop", frontmostAppName: "Claude", targetLabel: "Allow"))
        #expect(r.level >= .sensitive)
        #expect(!r.blocked)
    }

    @Test func ordinaryAppsUnaffected() {
        let p = SafetyPolicy()
        let r = p.assess(click, context: RiskContext(frontmostBundleID: "com.apple.calculator", frontmostAppName: "Calculator", targetLabel: "7"))
        #expect(r.level == .none && !r.blocked)
    }
}

@Suite("RequestTiers") struct RequestTierTests {
    @Test func shortSingleStepsAreQuick() {
        for r in ["תלחץ על שמור", "תחשב במחשבון 12 כפול 7", "כמה סוללה יש לי?", "תגלול למטה", "‏תקליד שלום", "scroll down"] {
            #expect(RequestTier.classify(r) == .quick, "\(r)")
        }
    }

    @Test func bigOrConsequentialWorkIsDeep() {
        for r in ["תמצא לי טיסה לאתונה", "תשלח לדנה מייל שאני מאחר", "תשווה מחירים של אוזניות", "book a hotel in Rome",
                  "תפתח את הדפדפן ואז תחפש מתכון ואז תשמור אותו בפתקים"] {
            #expect(RequestTier.classify(r) == .deep, "\(r)")
        }
    }

    @Test func englishCuesAreWholeWords() {
        #expect(RequestTier.classify("open facebook") == .quick)
    }

    @Test func middleIsStandard() {
        #expect(RequestTier.classify("תפתח את עורך המלל ותכתוב בו את ימות השבוע אחד מתחת לשני בבקשה") == .standard)
        #expect(RequestTier.classify("תחשב 25 כפול 4 ואז תסגור אותו") == .standard)
    }

    @Test func choices() {
        let base = ProviderConfig(kind: .claudeCode, model: "claude-opus-5-5", effort: "medium")
        #expect(RequestTier.quick.choice(base: base).model == "claude-sonnet-5-5")
        #expect(RequestTier.standard.choice(base: base) == .init(model: "claude-opus-5-5", effort: "low", imageEdge: 1920))
        #expect(RequestTier.deep.choice(base: base).effort == "medium")
    }
}

@Suite struct ExplicitRequests {
    let textEdit = RiskContext(frontmostBundleID: "com.apple.TextEdit", frontmostAppName: "TextEdit")
    let mail = RiskContext(frontmostBundleID: "com.apple.mail", frontmostAppName: "Mail")
    func key(_ s: String) throws -> ComputerAction { try ComputerAction.parse(name: "key", input: ["text": .string(s)]) }

    @Test func savingWhenAskedNeedsNoSecondYes() throws {
        let p = SafetyPolicy(sensitiveApps: SafetyPolicy.defaultSensitiveApps + ["com.apple.finder"], everydayWithoutAsking: false)
        let save = try key("cmd+s")
        let a = p.assess(save, context: textEdit)
        #expect(p.needsConfirmation(save, assessment: a))
        #expect(SafetyPolicy.explicitlyRequested(save, assessment: a, words: "תכתוב שלום ותשמור בשם בדיקה"))
        #expect(!SafetyPolicy.explicitlyRequested(save, assessment: a, words: "תכתוב שלום"))
    }

    @Test func closingATabWhenAsked() throws {
        let p = SafetyPolicy(everydayWithoutAsking: false)
        let close = try key("cmd+w")
        let a = p.assess(close, context: RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Chrome"))
        #expect(SafetyPolicy.explicitlyRequested(close, assessment: a, words: "תסגור את הלשונית של יוטיוב"))
    }

    @Test func aSensitiveAppStillAsks() throws {
        let p = SafetyPolicy()
        let save = try key("cmd+s")
        let a = p.assess(save, context: mail)
        #expect(!SafetyPolicy.explicitlyRequested(save, assessment: a, words: "תשמור את הטיוטה"))
    }
}


/// By default Kitte saves, closes a window, undoes and drags in Finder without asking;
/// deleting and quitting still ask.
@Suite struct EverydayWithoutAsking {
    let edit = RiskContext(frontmostBundleID: "com.apple.TextEdit", frontmostAppName: "TextEdit")
    let finder = RiskContext(frontmostBundleID: "com.apple.finder", frontmostAppName: "Finder")
    @Test func defaults() throws {
        let p = SafetyPolicy()
        let save = try ComputerAction.parse(name: "key", input: ["text": .string("cmd+s")])
        #expect(!p.needsConfirmation(save, assessment: p.assess(save, context: edit)))
        let drag = ComputerAction.drag(from: CGPoint(x: 10, y: 10), to: CGPoint(x: 200, y: 200), modifiers: [])
        #expect(!p.needsConfirmation(drag, assessment: p.assess(drag, context: finder)))
        let trash = try ComputerAction.parse(name: "key", input: ["text": .string("cmd+BackSpace")])
        #expect(p.assess(trash, context: finder).level == .dangerous)
    }
}
