namespace Kitte.Tests;

/// <summary>A sensitive app asks once in a task; after that only what matters asks.</summary>
public sealed class OneApprovalTests
{
    private static readonly RiskContext claude = new("claude.exe", "Claude"), mail = new("outlook.exe", "Outlook"), chat = new("whatsapp.exe", "WhatsApp"), terminal = new("windowsterminal.exe", "Terminal");
    private static readonly RiskContext run = new("explorer.exe", "File Explorer") { WindowTitle = "Run", WindowClass = "#32770" };
    private static readonly CGPoint button = new(300, 100); // screenshot (100, 50)
    private static readonly SafetyPolicy withBank = new(sensitiveApps: SafetyPolicy.DefaultSensitiveApps.Adding("bank.exe"));

    private static (AgentLoop Loop, FakeInput Input, ApprovalDelegate Delegate) Make(IReadOnlyList<ModelTurn> turns, RiskContext context, SafetyPolicy? policy = null, IElementProvider? elements = null)
    {
        var i = new FakeInput();
        var d = new ApprovalDelegate { Context = context };
        return (new AgentLoop(new FakeSession(turns), new FakeScreen(), i, d, policy ?? new SafetyPolicy(), Quick) { Elements = elements }, i, d);
    }

    private static ToolCall ScrollTo(string direction) => Call("scroll", Obj(("coordinate", [100, 50]), ("scroll_direction", direction), ("scroll_amount", 3)));
    private static ToolCall[] Work => [ScrollTo("down"), At("left_click", 100, 60), Typing("שלום"), ScrollTo("up")];
    private static ToolCall Ask(string s) => Tool("request_confirmation", Obj(("action_summary", s)));
    private static string Titles(ApprovalDelegate d) => d.Confirmations.Select(c => c.Title).Joined(" | ");

    [Test] public async Task WorkingInASensitiveAppAsksOnce()
    {
        foreach (var context in withBank.SensitiveApps.Concat(SafetyPolicy.AgentApps).Select(id => new RiskContext(id, "App")).Append(run))
        {
            var (loop, input, d) = Make([ToolTurn(Work[0]), ToolTurn(Work[1], Work[2]), ToolTurn(Work[3]), EndTurn("ok")], context, withBank);
            await loop.Run("x");
            Same(d.Confirmations.Count, 1, $"{context.FrontmostAppId}: {Titles(d)}");
            Expect(input.Ops.Count >= 4, context.FrontmostAppId);
        }
    }

    [Test] public async Task ThenOnceMoreBeforeSending()
    {
        var (loop, _, d) = Make([ToolTurn(Work[0]), ToolTurn(Work[1], Work[2]), ToolTurn(Key("Return")), EndTurn("ok")], claude);
        await loop.Run("x");
        Same(d.Confirmations.Count, 2, Titles(d));
        Same(d.Confirmations.FirstOrDefault()?.Title, Say("לעבוד ב־Claude?", "Work in Claude?"));
    }

    [Test] public async Task TheBrainsQuestionCoversTheReturn()
    {
        foreach (var (id, asks) in new[] { ("claude.exe", 2), ("whatsapp.exe", 1), ("phoneexperiencehost.exe", 2) })
        {
            var (loop, _, d) = Make([ToolTurn(Work[1], Work[2]), ToolTurn(Ask("לשלוח את ההודעה לדנה")), ToolTurn(Key("Return")), EndTurn("ok")], new RiskContext(id, "Chat"));
            await loop.Run("x");
            Same(d.Confirmations.Count(c => c.Source == ConfirmationRequestSource.Model), 1);
            Same(d.Confirmations.Count, asks, $"{id}: {Titles(d)}");
        }
    }

    [Test] public async Task OneYesSendsOneMessage()
    {
        var (loop, _, d) = Make([ToolTurn(Ask("Send the message to Dana")), ToolTurn(Key("Return")), ToolTurn(Work[2], Key("Return")), EndTurn("ok")], chat);
        await loop.Run("x");
        Same(d.Confirmations.Count, 2);
    }

    [Test] public async Task AYesToSomethingElseDoesNotSend()
    {
        var (loop, _, d) = Make([ToolTurn(Ask("Delete the old draft")), ToolTurn(Key("Return")), EndTurn("ok")], chat);
        await loop.Run("x");
        Same(d.Confirmations.Count, 2);
    }

    [Test] public async Task AnotherSensitiveAppAsksForItself()
    {
        var (loop, _, d) = Make([ToolTurn(Work[1]), ToolTurn(Tool("open_app", Obj(("name", "Outlook")))), ToolTurn(Work[1]), ToolTurn(Work[2]), EndTurn("ok")], claude);
        d.Opens = mail;
        await loop.Run("x");
        Same(d.Confirmations.Count, 2);
    }

    [Test] public async Task TheNextTaskAsksAgain()
    {
        var (loop, _, d) = Make([ToolTurn(Work[1]), EndTurn("ok"), ToolTurn(Work[2]), EndTurn("ok")], claude);
        await loop.Run("x");
        await loop.Run("y");
        Same(d.Confirmations.Count, 2);
    }

    [Test] public async Task ANoIsNotAYesForLater()
    {
        var (loop, input, d) = Make([ToolTurn(Work[1]), ToolTurn(Work[2]), EndTurn("ok")], claude);
        d.Decisions = [new ConfirmationDecision.Deny(null), new ConfirmationDecision.Deny(null)];
        await loop.Run("x");
        Expect(d.Confirmations.Count == 2 && input.Ops.Count == 0);
    }

    [Test] public async Task APermissionOfAnotherAgentAlwaysAsks()
    {
        foreach (var label in new[] { "Allow once", "Always allow", "Yes, and don't ask again", "Approve", "אפשר פעם אחת", "Send", "Delete", "Bypass permissions" })
        {
            var (loop, _, d) = Make([ToolTurn(Work[2]), ToolTurn(At("left_click", 100, 50)), EndTurn("ok")], claude);
            d.Labels = new() { [button] = label };
            await loop.Run("x");
            Same(d.Confirmations.Count, 2, label);
        }
    }

    // One action, in a place Kitte was already let into

    private static RiskContext AdmittedIn(string id) => new(id, "A") { Admitted = true };
    private static bool Asks(ComputerAction a, RiskContext c) => withBank.NeedsConfirmation(a, withBank.Assess(a, c));
    private static ComputerAction Press(string s) => ComputerAction.Parse("key", Obj(("text", s)));
    private static ComputerAction Type(string s) => new ComputerAction.Type(s);
    private static readonly ComputerAction.Click click = new(MouseButton.Left, 1, CGPoint.Zero, Modifiers.None);

    [Test] public void AWaitingQuestionIsTheUsersToAnswer()
    {
        foreach (var id in SafetyPolicy.AgentApps)
        {
            var c = AdmittedIn(id);
            Expect(!Asks(click, c) && !Asks(Press("1"), c) && !Asks(Type("שלום לך"), c), id);
            c = c with { QuestionShown = true };
            Expect(Asks(click, c) && Asks(Press("1"), c) && Asks(Type("y"), c), id);
            Expect(!Asks(Type("שלום לך"), c));
            Expect(!Asks(click, c with { TargetLabel = "New chat" }));
            Same(SafetyPolicy.KeyWord(Press("Return"), c), null);
        }
    }

    /// <summary>The question is read from the controls of the last look.</summary>
    [Test] public async Task AQuestionSeenInTheLookHoldsTheKeys()
    {
        static UIElement Button(string label, double x) => new("button", label, new CGRect(x, 10, 60, 20));
        foreach (var (labels, count) in new[] { (new[] { "Allow once", "Deny" }, 2), (["New chat", "Search"], 1) })
        {
            var (loop, _, d) = Make([ToolTurn(Work[2]), ToolTurn(Key("1")), EndTurn("ok")], claude, elements: new ListedControls([[.. labels.Select((l, i) => Button(l, 200 + i * 100))]]));
            await loop.Run("x");
            Same(d.Confirmations.Count, count, Titles(d));
        }
    }

    [Test] public void WhatStillAsksOnceLetIn()
    {
        foreach (var (k, id) in new[]
        {
            ("alt+s", "outlook.exe"), ("BackSpace", "outlook.exe"), ("Delete", "olk.exe"), ("ctrl+d", "hxoutlook.exe"), ("ctrl+Return", "outlook.exe"),
            ("F5", "powershell_ise.exe"), ("F8", "powershell_ise.exe"), ("Return", "bank.exe"), ("Return", "cmd.exe"), ("Return", "phoneexperiencehost.exe"),
            ("alt+F4", "outlook.exe"), ("Delete", "regedit.exe"), ("Return", "cursor.exe"),
        }) Expect(Asks(Press(k), AdmittedIn(id)), $"{k} {id}");
        foreach (var (k, id) in new[]
        {
            ("Return", "outlook.exe"), ("Return", "systemsettings.exe"), ("ctrl+n", "outlook.exe"), ("Tab", "bank.exe"), ("ctrl+s", "outlook.exe"),
            ("Down", "chatgpt.exe"), ("shift+Return", "chatgpt.exe"), ("Delete", "bank.exe"),
        }) Expect(!Asks(Press(k), AdmittedIn(id)), $"{k} {id}");
    }

    [Test] public async Task EveryCommandStillAsksOnceEach()
    {
        foreach (var context in new[] { terminal, new RiskContext("powershell.exe", "PowerShell"), new RiskContext("cmd.exe", "Command Prompt"), run })
        {
            var (loop, _, d) = Make([ToolTurn(Typing("ls"), Key("Return")), ToolTurn(Typing("pwd"), Key("Return")), EndTurn("ok")], context);
            await loop.Run("x");
            Same(d.Confirmations.Count, 2, Titles(d));
            Expect(d.Confirmations.All(c => c.Title.Has("ls") || c.Title.Has("pwd")));
        }
    }

    [Test] public async Task MenusAskOnceToo()
    {
        var menu = Tool("choose_menu", Obj(("path", ["View", "Sidebar"])));
        var (loop, _, d) = Make([ToolTurn(menu), ToolTurn(Work[0]), ToolTurn(menu), EndTurn("ok")], mail);
        await loop.Run("x");
        Expect(d.Confirmations.Count == 1 && d.Menus.Count == 2, Titles(d));
    }

    [Test] public async Task AlwaysAskStillAsksAlways()
    {
        var (loop, _, d) = Make([ToolTurn(Work[0]), ToolTurn(Work[1]), ToolTurn(Work[2]), EndTurn("ok")], claude, new SafetyPolicy(ConfirmationMode.EveryAction));
        await loop.Run("x");
        Same(d.Confirmations.Count, 3);
    }

    [Test] public void WhatAnApprovalCoversInSensitiveApps()
    {
        foreach (var (summary, label, covers) in new[] { ("Allow Claude to edit the file", "Allow once", true), ("Send the message", "Allow once", false), ("להריץ את הסקריפט", "Run", true), ("Send the message", "Run", false) })
            Expect(SafetyPolicy.Approval(summary, label) == covers, $"{summary} / {label}");
    }

    // What the first version of this rule let through, or asked for nothing

    [Test] public void PastingAndAnsweringInATerminalStillAsk()
    {
        foreach (var t in SafetyPolicy.TerminalApps.Select(AdmittedIn).Append(run with { Admitted = true }))
        {
            Expect(Asks(Press("Return"), t), t.FrontmostAppId);
            // (A few rare ones are not on the list of sensitive apps, as on the Mac: there only commands ask.)
            if (!withBank.IsSensitive(t)) continue;
            foreach (var k in new[] { "ctrl+v", "ctrl+shift+v", "shift+Insert", "ctrl+j", "ctrl+m", "shift+Return", "ctrl+Return", "alt+Return", "Return", "1", "KP_1", "y" })
                Expect(Asks(Press(k), t), $"{k} {t.FrontmostAppId}");
            Expect(Asks(Type("1"), t) && Asks(Type("yes"), t));
            Expect(Asks(click with { Button = MouseButton.Middle }, t) && Asks(click with { Button = MouseButton.Right }, t));
            Expect(Asks(click, t with { TargetLabel = "Paste" }) && Asks(click, t with { TargetLabel = "הדבק" }));
            foreach (var k in new[] { "Up", "ctrl+c", "Escape", "Tab" }) Expect(!Asks(Press(k), t), $"{k} {t.FrontmostAppId}");
            Expect(!Asks(click, t) && !Asks(Type("git status"), t), t.FrontmostAppId);
        }
    }

    /// <summary>The Run box is a window of File Explorer's program, told by its title and class.</summary>
    [Test] public void TheRunBoxIsATerminal()
    {
        Expect(SafetyPolicy.IsTerminal(run) && SafetyPolicy.IsTerminal(run with { WindowTitle = "הפעלה" }));
        Expect(!SafetyPolicy.IsTerminal(run with { WindowClass = "CabinetWClass" })); // a folder of that name
        Expect(!SafetyPolicy.IsTerminal(run with { WindowTitle = "Open" }) && !SafetyPolicy.IsTerminal(new RiskContext("explorer.exe", "Run")));
        Same(new SafetyPolicy(ConfirmationMode.Autonomous).Assess(Type("notepad\n"), run).Level, RiskLevel.Dangerous);
        Expect(new SafetyPolicy(ConfirmationMode.Open).IsBlocked(run with { WindowTitle = "Credential Manager", WindowClass = "CabinetWClass" }));
    }

    /// <summary>(On the Mac: <c>aPermissionSwitchOfTheMacAsks</c>.)</summary>
    [Test] public void APermissionSwitchOfWindowsAsks()
    {
        foreach (var page in new[] { "Privacy & security", "Accounts", "Sign-in options", "Windows Update", "App permissions", "Camera", "Microphone", "Settings", "", null, "פרטיות ואבטחה", "חשבונות", "אפשרויות כניסה", "Windows Update › אפשרויות מתקדמות", "מצלמה", "הגדרות" })
            Expect(SafetyPolicy.IsSecurityPane(page), page);
        foreach (var page in new[] { "Appearance", "Display", "Personalization › Background", "Sound", "Bluetooth & devices", "Colors", "Taskbar", "תצוגה", "התאמה אישית", "קול", "צבעים", "שורת המשימות" })
            Expect(!SafetyPolicy.IsSecurityPane(page), page);
        var c = AdmittedIn("systemsettings.exe") with { OnSwitch = true };
        Expect(!Asks(click, c)); // an ordinary page
        c = c with { SecurityPane = true };
        Expect(Asks(click, c) && Asks(Press("space"), c));
        Expect(!Asks(click, c with { OnSwitch = false }));
        Expect(SafetyPolicy.Approval("Turn on the camera for Notepad", "switch") && !SafetyPolicy.Approval("Open the page", "switch"));
    }

    /// <summary>Every page of Settings has the same window title: its headings tell.</summary>
    [Test] public async Task ASwitchIsJudgedByThePageThatShows()
    {
        static UIElement At(string role, string label, double x, double y) => new(role, label, new CGRect(x - 30, y - 10, 60, 20));
        foreach (var (id, heading, count) in new[] { ("systemsettings.exe", "Camera", 2), ("systemsettings.exe", "Display", 1), ("systemsettings.exe", null, 2), ("sechealthui.exe", "Display", 2) })
        {
            List<UIElement> page = [At("row", "Privacy & security", 130, 100), At("switch", "Let apps", 300, 100)];
            if (heading is { } h) page.Add(At("heading", h, 300, 40));
            var (loop, _, d) = Make([ToolTurn(Work[0]), ToolTurn(Fakes.At("left_click", 100, 50)), EndTurn("ok")], new RiskContext(id, "Settings"), elements: new OnePage(page));
            await loop.Run("x");
            Same(d.Confirmations.Count, count, $"{id} {heading}: {Titles(d)}");
        }
        Same(SafetyPolicy.SettingsPage(new UISnapshot("Settings", "Settings", elements: [At("link", "Privacy & security", 100, 40), At("heading", "Colors", 200, 40), At("row", "Accounts", 20, 40)])), "Privacy & security › Colors");
    }

    private sealed class OnePage(IReadOnlyList<UIElement> elements) : IElementProvider
    {
        public Task<UISnapshot?> Snapshot() => Task.FromResult<UISnapshot?>(new UISnapshot("Settings", "Settings", elements: elements));
    }

    /// <summary>Here password programs are blocked altogether, so copying there is not
    /// asked about: it is refused. (On the Mac, Passwords is a sensitive app.)</summary>
    [Test] public void CopyingInPasswordsAsks()
    {
        foreach (var id in SafetyPolicy.DefaultBlockedApps) Expect(withBank.Assess(Press("ctrl+c"), AdmittedIn(id)).Blocked, id);
        Expect(!Asks(Press("ctrl+c"), AdmittedIn("outlook.exe")));
    }

    [Test] public void ALastingButtonIsNoQuestion()
    {
        Expect(!SafetyPolicy.QuestionWaits(["Accept edits", "New chat", "Cancel"]));
        Expect(!SafetyPolicy.QuestionWaits(["Bypass permissions", "Skip"]));
        Expect(!SafetyPolicy.QuestionWaits(["Allow once", "New chat"]));
        Expect(SafetyPolicy.QuestionWaits(["Allow once", "Always allow", "Deny"]));
        Expect(SafetyPolicy.QuestionWaits(["Yes", "No, tell it what to do"]));
        Expect(SafetyPolicy.QuestionWaits(["אפשר", "ביטול"]));
    }

    [Test] public void AChatNamedLikeAButtonIsJustAChat()
    {
        var c = AdmittedIn("claude.exe");
        Expect(!Asks(click, c with { TargetLabel = "Install the new kitchen lamp" }));
        Expect(Asks(click, c with { TargetLabel = "Run" }));
        Expect(Asks(click, c with { TargetLabel = "Allow for this conversation only" }));
    }

    [Test] public async Task ANewMessageThroughTheButtonAsksAgain()
    {
        var send = At("left_click", 100, 50);
        var (loop, _, d) = Make([ToolTurn(Ask("Send the message to Dana")), ToolTurn(send), ToolTurn(Work[2]), ToolTurn(send), EndTurn("ok")], chat);
        d.Labels = new() { [button] = "Send" };
        await loop.Run("x");
        Same(d.Confirmations.Count, 2, Titles(d));
    }
}
