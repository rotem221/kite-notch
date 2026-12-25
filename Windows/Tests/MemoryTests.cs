using System.Text.Json;

namespace Kitte.Tests;

public sealed class MemoryTests
{
    // Long-term memory

    [Test] public void RemembersAndRefreshesWithoutDuplicates()
    {
        var m = new MemoryState();
        Expect(Memory.Remember(m, MemoryItemKind.Preference, "המשתמש מעדיף את כרום לגלישה"));
        Expect(Memory.Remember(m, MemoryItemKind.Preference, "המשתמש מעדיף את כרום לגלישה באינטרנט"));
        Same(m.Items.Count, 1);
        Same(m.Items[0].Uses, 1);
    }

    [Test] public void NeverKeepsSecrets()
    {
        var m = new MemoryState();
        Expect(!Memory.Remember(m, MemoryItemKind.Fact, "הסיסמה של המייל היא 1234"));
        Expect(!Memory.Remember(m, MemoryItemKind.Fact, "card 4580 1234 5678 9012"));
        Same(m.Items.Count, 0);
    }

    [Test] public void ProfileGoesToTheModelButLessonsGoByRequest()
    {
        var m = new MemoryState();
        Memory.Remember(m, MemoryItemKind.Fact, "שם המשתמש דנה");
        Memory.Remember(m, MemoryItemKind.Lesson, "בווטסאפ לחפש איש קשר בתיבת החיפוש למעלה");
        Expect(Memory.Profile(m)?.Has("דנה") == true);
        Expect(Memory.Profile(m)?.Has("ווטסאפ") == false);
        Expect(Memory.Briefing("תשלח הודעה בווטסאפ לדני", m)?.Has("ווטסאפ") == true);
    }

    [Test] public void ARepeatedRequestGetsTheFastestPath()
    {
        var m = new MemoryState();
        Memory.RecordRun(m, "תפתח את המחשבון ותחשב 9 כפול 6", ["פותח את המחשבון", "מקליד 9*6", "מקליד 9*6", "מראה את התוצאה"], 14, success: true);
        Memory.RecordRun(m, "תפתח מחשבון ותחשב 7 כפול 8", ["פותח את המחשבון", "מקליד 7*8"], 9, success: true);
        Same(m.Routines.Count, 1);
        Same(m.Routines[0].Runs, 2);
        Same(m.Routines[0].Seconds, 9);
        Same(Require(Memory.Routine("פתח את המחשבון ותחשב 3 כפול 4", m)).Steps, ["פותח את המחשבון", "מקליד 7*8"]);
        Expect(Memory.Briefing("פתח את המחשבון ותחשב 3 כפול 4", m)?.Has("2 time(s)") == true);
    }

    [Test] public void FailuresDoNotTeachAPath()
    {
        var m = new MemoryState();
        Memory.RecordRun(m, "תשלח מייל לדני", ["פותח את אאוטלוק"], 20, success: false);
        Same(m.Routines.Count, 0);
    }

    [Test] public void ForgetRemovesIt()
    {
        var m = new MemoryState();
        Memory.Remember(m, MemoryItemKind.Fact, "אחותו של המשתמש נקראת נועה");
        Same(Memory.Forget(m, ""), 0); // (In C# an empty text is in every text.)
        Same(Memory.Forget(m, "נועה"), 1);
        Same(m.Items.Count, 0);
    }

    /// <summary>What is kept comes back from the file as it was, and a file with parts missing is read too.</summary>
    [Test] public void MemoryFilesGoThereAndBack()
    {
        var m = new MemoryState();
        Memory.Remember(m, MemoryItemKind.Lesson, "לחפש בתיבה למעלה");
        Same(Memory.Teach(m, "להוציא דוח", ["דוח שבועי"], ["לפתוח", "לשמור"]), null);
        var json = JsonSerializer.Serialize(m);
        Expect(json.Has("\"kind\":\"lesson\"") && json.Has("\"taught\":true") && json.Has("\"steps\":["), json);
        var back = Require(JsonSerializer.Deserialize<MemoryState>(json));
        Same(back.Items, m.Items);
        Same(back.Routines, m.Routines);
        var short1 = new ShortTermMemory();
        short1.Begin("מה השעה");
        short1.End(ShortTermOutcome.Done, null, "10:30");
        Same(Require(JsonSerializer.Deserialize<ShortTermMemory>(JsonSerializer.Serialize(short1))).Entries, short1.Entries);
        var learned = new AddressLearning();
        for (var i = 0; i < 3; i++) { learned.Learn("תפתח מחשבון", new(-18, 0.6), true); learned.Learn("אני בדרך", new(-34, 0.3), false); }
        var again = Require(JsonSerializer.Deserialize<AddressLearning>(JsonSerializer.Serialize(learned)));
        Same(again.LogOdds("תפתח מחשבון", new(-19, 0.5)), learned.LogOdds("תפתח מחשבון", new(-19, 0.5)));
        Same(again.Examples, 6);
        Same(Require(JsonSerializer.Deserialize<MemoryState>("{\"items\":[{\"kind\":\"fact\",\"text\":\"x\"}]}")).Items[0].Text, "x");
    }

    // Short-term memory

    [Test] public void AStoppedTaskIsRememberedWithItsStep()
    {
        var s = new ShortTermMemory();
        var t0 = DateTime.UtcNow;
        s.Begin("תסדר את הקבצים בשולחן העבודה", t0);
        s.End(ShortTermOutcome.Stopped, lastStep: "יוצר תיקייה לתמונות", reply: null, at: t0.AddSeconds(30));
        var recap = s.Recap(t0.AddSeconds(120)) ?? "";
        Expect(recap.Has("stopped by the user while: יוצר תיקייה לתמונות"));
        Expect(recap.Has("1 min ago"));
    }

    [Test] public void OldTalkFadesOut()
    {
        var s = new ShortTermMemory();
        var t0 = DateTime.UtcNow;
        s.Begin("מה השעה", t0);
        s.End(ShortTermOutcome.Done, lastStep: null, reply: "10:30", at: t0);
        Same(s.Recap(t0.AddMinutes(31)), null);
    }

    [Test] public void ATaskCutByClosingKitteIsRemembered()
    {
        var s = new ShortTermMemory();
        var t0 = DateTime.UtcNow;
        s.Begin("תסדר את התמונות בתיקיות לפי שנה", t0);
        s.MarkInterrupted();
        Expect(s.Recap(t0.AddSeconds(60))?.Has("תסדר את התמונות") == true);
    }

    // Who is spoken to

    [Test] public void StaysUnsureUntilItHasAnswers()
    {
        var l = new AddressLearning();
        l.Learn("תפתח את המחשבון", new SpeechProfile(Level: -20), addressed: true);
        Same(l.Settle("תפתח את המחשבון", new SpeechProfile(Level: -20)), null);
    }

    [Test] public void LearnsTheUsersCommandVoiceAndWords()
    {
        var l = new AddressLearning();
        foreach (var t in new[] { "תפתח לי את הספוטיפיי", "תשים שיר שקט", "תפתח את המחשבון", "תסגור את החלון" }) l.Learn(t, new SpeechProfile(-18, 0.6), addressed: true);
        foreach (var t in new[] { "אמא אמרה שהיא תבוא מחר", "כן אני בדרך", "תגיד לו שאני מאחר קצת", "מה אתה אוכל היום" }) l.Learn(t, new SpeechProfile(-34, 0.3), addressed: false);
        Same(l.Settle("תפתח את הספוטיפיי", new SpeechProfile(-19, 0.6)), true);
        Same(l.Settle("אני בדרך הביתה", new SpeechProfile(-35, 0.3)), false);
    }

    // File Explorer, the desktop and the taskbar (on the Mac: Finder)

    private static readonly RiskContext Files = new("explorer.exe", "File Explorer"), Desktop = new("desktop", "Desktop"), Taskbar = new("taskbar", "Taskbar");
    private static readonly ComputerAction ClickAnywhere = new ComputerAction.Click(MouseButton.Left, 1, new(10, 10), Modifiers.None);
    private static ComputerAction Key(string s) => ComputerAction.Parse("key", JSONValue.Object(("text", s)));
    private static SafetyPolicy Strict => new(sensitiveApps: SafetyPolicy.DefaultSensitiveApps.Adding("explorer.exe"), everydayWithoutAsking: false);

    [Test] public void PlainClicksOnTheDesktopAndTaskbarRunFreely()
    {
        var p = new SafetyPolicy();
        foreach (var place in new[] { Files, Desktop, Taskbar }) Expect(!p.NeedsConfirmation(ClickAnywhere, p.Assess(ClickAnywhere, place)), place.FrontmostAppId);
    }

    [Test] public void APathWithEnterIsNavigation()
    {
        var p = Strict;
        foreach (var text in new[] { "C:\\Users\\me\\Documents\\יעד\n", "קייט-2\n", "C:\\Temp\\x\r\n", "שם" })
        {
            var type = new ComputerAction.Type(text);
            Expect(!p.NeedsConfirmation(type, p.Assess(type, Files)), text);
        }
        var twoLines = new ComputerAction.Type("a\nb");
        Expect(p.NeedsConfirmation(twoLines, p.Assess(twoLines, Files)));
    }

    [Test] public void MovingFilesStillAsks()
    {
        var p = Strict;
        var drag = new ComputerAction.Drag(new(100, 100), new(500, 500), Modifiers.None);
        Expect(p.NeedsConfirmation(drag, p.Assess(drag, Files)));
    }

    /// <summary>(On the Mac the shortcut is Shift+Cmd+D; showing the desktop here is Win+D.)</summary>
    [Test] public void GoingToTheDesktopInFinderIsNotSendingMail()
    {
        var p = new SafetyPolicy();
        Expect(!p.NeedsConfirmation(Key("win+d"), p.Assess(Key("win+d"), Files)));
    }

    // Routines

    [Test] public void NumbersAreDetailsNotADifferentRoutine()
    {
        var m = new MemoryState();
        Memory.RecordRun(m, "תחשב במחשבון 48 כפול 19", ["מקליד את החישוב"], 9, success: true);
        Memory.RecordRun(m, "תחשב במחשבון 56 כפול 17", ["מקליד את החישוב"], 7, success: true);
        Same(m.Routines.Count, 1);
        Same(m.Routines[0].Runs, 2);
    }

    [Test] public void FollowUpsAreNotLearnedAsRoutines()
    {
        foreach (var t in new[] { "תמשיך מאיפה שעצרת", "עכשיו תחלק את זה ב-4", "תזמין לי את הטיסה הזאת", "do it again" }) Expect(Memory.IsContextual(t), t);
        foreach (var t in new[] { "תחשב במחשבון 56 כפול 17", "תפתח את הפתקים", "תמצא לי מלון באתונה ל-15 עד 17 בינואר" }) Expect(!Memory.IsContextual(t), t);
        var m = new MemoryState();
        Memory.RecordRun(m, "תמשיך מאיפה שעצרת", ["מקליד"], 10, success: true);
        Same(m.Routines.Count, 0);
    }

    // Sending in a chat

    private static readonly RiskContext Whatsapp = new("whatsapp.exe", "WhatsApp");

    [Test] public void ReturnInAChatAsksBeforeSending()
    {
        var p = new SafetyPolicy();
        Expect(p.NeedsConfirmation(Key("Return"), p.Assess(Key("Return"), Whatsapp)));
        var typedAndSent = new ComputerAction.Type("אני מאחר בעשר דקות\n");
        Expect(p.NeedsConfirmation(typedAndSent, p.Assess(typedAndSent, Whatsapp)));
    }

    [Test] public void WritingTheMessageDoesNot()
    {
        var p = new SafetyPolicy();
        var typed = new ComputerAction.Type("אני מאחר בעשר דקות");
        Expect(!p.NeedsConfirmation(typed, p.Assess(typed, Whatsapp)));
    }

    // Facts about this PC

    private sealed class Facts : IPCFacts
    {
        public string System => "Windows 11 Pro 24H2 (build 26100.2314)";
        public string? Model => null;
        public double Memory => 16.0 * 1024 * 1024 * 1024;
        public int Processors => 8;
        public PCDisk? Disk => new("C:", 100e9, 500e9);
        public PCBattery? Battery => new(80, false, false, 90);
        public double Uptime => 3600;
        public bool BatterySaver => false;
    }

    [Test] public void AnswersDiskAndSystemQuestionsWithoutTheScreen()
    {
        var before = PCInfo.Reader;
        PCInfo.Reader = new Facts();
        var s = PCInfo.Summary();
        PCInfo.Reader = before;
        Expect(s.Has("Windows"));
        Expect(s.Has("free of"));
        Expect(KitteTools.All.Any(t => t.Name == KitteTools.PCInfo));
    }

    // Buttons that commit

    private static RiskContext Chrome(string? label) => new("chrome.exe", "Chrome", label);

    [Test] public void PayAndSendButtonsAsk()
    {
        var p = new SafetyPolicy();
        foreach (var label in new[] { "Pay now", "Book now", "Place order", "שלם", "לתשלום", "הזמן עכשיו", "שלח", "Send", "Delete", "Don’t Save", "מחק", "אל תשמור", "Complete booking" })
            Same(p.Assess(ClickAnywhere, Chrome(label)).Level, RiskLevel.Sensitive, label);
    }

    [Test] public void OrdinaryButtonsDoNot()
    {
        var p = new SafetyPolicy();
        foreach (var label in new[] { "Search", "חיפוש", "הכי זולות", "Flights", "Payment methods help article about how to pay with cards at our store", "Booking.com", "הזמנות שלי", "Sender name", null })
            Same(p.Assess(ClickAnywhere, Chrome(label)).Level, RiskLevel.None, label ?? "null");
    }

    [Test] public void KeysIgnoreTheLabel() => Same(new SafetyPolicy().Assess(Key("tab"), Chrome("Pay now")).Level, RiskLevel.None);

    // Closing programs

    [Test] public void EverydayAppsCloseFreelyBrowsersAndTerminalsAsk()
    {
        var p = new SafetyPolicy();
        Expect(!p.QuitNeedsConfirmation(new("notepad.exe", "Notepad")));
        Expect(!p.QuitNeedsConfirmation(Files));
        Expect(p.QuitNeedsConfirmation(new("chrome.exe", "Chrome")));
        Expect(p.QuitNeedsConfirmation(new("windowsterminal.exe", "Terminal")));
        Expect(p.QuitNeedsConfirmation(new("outlook.exe", "Outlook")));
    }

    [Test] public void TheToolIsOffered() => Expect(KitteTools.All.Any(t => t.Name == KitteTools.QuitApp));

    // The system's own windows

    [Test] public void PasswordAndPermissionDialogsAreBlockedInEveryMode()
    {
        foreach (var mode in Enum.GetValues<ConfirmationMode>())
        {
            var p = new SafetyPolicy(mode, sensitiveApps: [], blockedApps: []);
            foreach (var id in new[] { "consent.exe", "credentialuibroker.exe", "smartscreen.exe", "logonui.exe" })
                Expect(p.Assess(ClickAnywhere, new(id, "x", "OK")).Blocked, $"{id} {mode}");
        }
    }

    [Test] public void AgentAppsAlwaysAsk()
    {
        var r = new SafetyPolicy(sensitiveApps: []).Assess(ClickAnywhere, new("claude.exe", "Claude", "Allow"));
        Expect(r.Level >= RiskLevel.Sensitive);
        Expect(!r.Blocked);
    }

    [Test] public void OrdinaryAppsUnaffected()
    {
        var r = new SafetyPolicy().Assess(ClickAnywhere, new("calculatorapp.exe", "Calculator", "7"));
        Expect(r.Level == RiskLevel.None && !r.Blocked);
    }

    // How much brain a request needs

    [Test] public void ShortSingleStepsAreQuick()
    {
        foreach (var r in new[] { "תלחץ על שמור", "תחשב במחשבון 12 כפול 7", "כמה סוללה יש לי?", "תגלול למטה", "\u200Fתקליד שלום", "scroll down" }) Same(RequestTier.Classify(r), RequestTier.Quick, r);
    }

    [Test] public void BigOrConsequentialWorkIsDeep()
    {
        foreach (var r in new[] { "תמצא לי טיסה לאתונה", "תשלח לדנה מייל שאני מאחר", "תשווה מחירים של אוזניות", "book a hotel in Rome", "תפתח את הדפדפן ואז תחפש מתכון ואז תשמור אותו בפתקים" })
            Same(RequestTier.Classify(r), RequestTier.Deep, r);
    }

    [Test] public void EnglishCuesAreWholeWords() => Same(RequestTier.Classify("open facebook"), RequestTier.Quick);

    [Test] public void MiddleIsStandard()
    {
        Same(RequestTier.Classify("תפתח את עורך המלל ותכתוב בו את ימות השבוע אחד מתחת לשני בבקשה"), RequestTier.Standard);
        Same(RequestTier.Classify("תחשב 25 כפול 4 ואז תסגור אותו"), RequestTier.Standard);
    }

    [Test] public void Choices()
    {
        var config = new ProviderConfig(ProviderKind.ClaudeCode, "claude-opus-5-5", "medium");
        Same(RequestTier.Quick.Choice(config).Model, "claude-sonnet-5-5");
        Same(RequestTier.Standard.Choice(config), new RequestTierChoice("claude-opus-5-5", "low", 1920));
        Same(RequestTier.Deep.Choice(config).Effort, "medium");
    }

    // What the user asked for in so many words

    private static readonly RiskContext Notepad = new("notepad.exe", "Notepad"), Mail = new("outlook.exe", "Outlook");

    [Test] public void SavingWhenAskedNeedsNoSecondYes()
    {
        var p = Strict;
        var a = p.Assess(Key("ctrl+s"), Notepad);
        Expect(p.NeedsConfirmation(Key("ctrl+s"), a));
        Expect(SafetyPolicy.ExplicitlyRequested(Key("ctrl+s"), a, "תכתוב שלום ותשמור בשם בדיקה"));
        Expect(!SafetyPolicy.ExplicitlyRequested(Key("ctrl+s"), a, "תכתוב שלום"));
    }

    [Test] public void ClosingATabWhenAsked()
    {
        var a = new SafetyPolicy(everydayWithoutAsking: false).Assess(Key("ctrl+w"), Chrome(null));
        Expect(SafetyPolicy.ExplicitlyRequested(Key("ctrl+w"), a, "תסגור את הלשונית של יוטיוב"));
    }

    [Test] public void ASensitiveAppStillAsks()
    {
        var a = new SafetyPolicy().Assess(Key("ctrl+s"), Mail);
        Expect(!SafetyPolicy.ExplicitlyRequested(Key("ctrl+s"), a, "תשמור את הטיוטה"));
    }

    /// <summary>By default Kitte saves, closes a window, undoes and drags in the File Explorer without
    /// asking; deleting and quitting still ask.</summary>
    [Test] public void Defaults()
    {
        var p = new SafetyPolicy();
        Expect(!p.NeedsConfirmation(Key("ctrl+s"), p.Assess(Key("ctrl+s"), Notepad)));
        var drag = new ComputerAction.Drag(new(10, 10), new(200, 200), Modifiers.None);
        Expect(!p.NeedsConfirmation(drag, p.Assess(drag, Files)));
        Same(p.Assess(Key("Delete"), Files).Level, RiskLevel.Dangerous);
    }
}
