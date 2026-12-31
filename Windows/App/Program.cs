using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Kitte.App;

/// <summary>Where Kitte starts.</summary>
public static partial class Program
{
    private const string OneKitte = KeptNames.OneKitte;

    [STAThread]
    public static int Main(string[] args)
    {
        // Kitte itself, not a test: its own folder in %APPDATA%.
        JSONFileStore.IsApp = true;
        // Before anything else: this is the thread the app's state lives on.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        MainActor.Adopt(SynchronizationContext.Current!);
        if (args.Contains("--selftest")) return SelfTest.Run();
        // (The installer opens Kitte in its own language.)
        const string language = "--language=";
        Languages.Installed = Languages.From(args.FirstOrDefault(a => a.StartsWith(language, StringComparison.Ordinal))?[language.Length..]);
        #if KITTE_TEST_HOOKS
        if (args.Contains("--circle")) return SelfTest.Circle(args);
        if (Array.IndexOf(args, "--hear") is >= 0 and var hear && hear + 1 < args.Length) return SelfTest.Hear(args[hear + 1]);
        Permissions.DrawAllGiven = Environment.GetEnvironmentVariable("KITTE_ALL_GIVEN") == "1";
        if (args.Contains("--english")) Languages.Current = AppLanguage.English;
        #endif

        // One Kitte at a time: two would both listen, and both move the mouse.
        var again = args.Contains(LastRun.Argument);
        using var mine = new Mutex(false, OneKitte);
        using var open = new EventWaitHandle(false, EventResetMode.AutoReset, OneKitte + ".Open");
        // (After a mishap the one before may take a moment to be gone, and nobody asked for Settings.)
        if (again) { if (!Taken(mine, 15)) return 0; }
        else if (!Taken(mine, 0))
        {
            // The first one opens Settings, and may come to the front to do so.
            AllowSetForegroundWindow(AnyProgram);
            open.Set();
            // It may be the one that is just closing (an update, "quit" and at once
            // "open"): then this one takes its place.
            if (!Taken(mine, 2.5)) return 0;
            open.Reset();
        }
        try
        {
            // The brain's programs, asked for by anything below, start with the person's own key.
            BrainKey.Use(CredentialVault.Shared);
#if KITTE_TEST_HOOKS
            // A made-up brain on this very PC (Tests/fake_api.py), with a made-up key.
            if (Environment.GetEnvironmentVariable("KITTE_FAKE_API") is { } made && made.StartsWith("http://127.0.0.1:", StringComparison.Ordinal))
            {
                BrainKey.StandIn = made;
                BrainKey.Save("sk-ant-api03-made-up-for-tests-000000", ProviderKind.ClaudeCode);
            }
#endif
            LastRun.Begin(args);
            Stillness.Watch();
            LoginItem.Mend();
            // What this PC is, read from Windows itself.
            PCInfo.Reader = new PCFacts();
            FontBook.Catalog = new InstalledFonts();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var shell = new AppDelegate(app, args);
            AppDelegate.Shared = shell;
            Safety.Watch(app, shell);
            app.Startup += (_, _) => shell.DidFinishLaunching();
#if KITTE_TEST_HOOKS
            // A check sees that a full stack leaves its place behind.
            if (args.Contains("--fall")) app.Startup += (_, _) => Job.After(3, () => SelfTest.Fall(1));
#endif
            app.Exit += (_, _) => shell.WillTerminate();
            var waiting = ThreadPool.RegisterWaitForSingleObject(open, (_, _) => MainActor.Post(shell.OpenedAgain), null, Timeout.Infinite, executeOnlyOnce: false);
            try { return app.Run(); }
            finally { waiting.Unregister(null); }
        }
        finally { mine.ReleaseMutex(); }
    }

    private static bool Taken(Mutex mutex, double seconds)
    {
        try { return mutex.WaitOne(TimeSpan.FromSeconds(seconds)); }
        // The one before it did not end well: the place is free.
        catch (AbandonedMutexException) { return true; }
    }

    private const uint AnyProgram = 0xFFFFFFFF;
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AllowSetForegroundWindow(uint pid);
}

/// <summary>What goes wrong is written to the log without a word of what was said,
/// and no key stays pressed and no clipboard stays changed after a crash.</summary>
internal static class Safety
{
    private static readonly Mishaps mishaps = new();
    private static readonly Lock gate = new();

    public static void Watch(Application app, AppDelegate shell)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            // One thing that failed does not close Kitte. One that fails without end does, and it opens again.
            // (Opened again too often already: it goes on as it is, unless its windows are dead, which nobody could use or close.)
            e.Handled = Took("error", e.Exception) != Mishaps.Verdict.StartAgain || !StartAgain(shell) && !Mishaps.IsDrawingGone(e.Exception);
            if (!e.Handled) shell.Rescue();
        };
        MainActor.Failed += e => Took("error in the background", e);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log("error nobody waited for", e.Exception); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception x) Log("crash", x);
            StartAgain(shell);
            shell.Rescue();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => shell.Rescue();
    }

    private static Mishaps.Verdict Took(string what, Exception e)
    {
        Mishaps.Verdict verdict;
        var gone = Mishaps.IsDrawingGone(e);
        lock (gate) verdict = mishaps.Took(Mishaps.KindOf(e), gone, Environment.TickCount64 / 1000.0);
        if (verdict != Mishaps.Verdict.Quiet) Log(what, e);
        if (gone) LastRun.LeaveTheCard();
        return verdict;
    }

    /// <summary>Closes this Kitte and opens another. Comes back only when it did not.</summary>
    private static bool StartAgain(AppDelegate shell)
    {
        if (!LastRun.OpenAgain()) { VoiceLog.Write("not opened again: too often lately, or quitting"); return false; }
        VoiceLog.Write("closing, and opening again");
        // It ends in any case, also when something in it hangs.
        new Thread(() => { Thread.Sleep(4000); System.Diagnostics.Process.GetCurrentProcess().Kill(); }) { IsBackground = true, Name = "Kitte closing" }.Start();
        shell.Rescue();
        System.Diagnostics.Process.GetCurrentProcess().Kill();
        return true;
    }

    /// <summary>The kind of the error and where it happened. Its message is left out: it
    /// may quote a request, an answer or the name of a file.</summary>
    public static void Log(string what, Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException)
            VoiceLog.Write($"{what}: {x.GetType().Name} (0x{x.HResult:X8})\n{(x.StackTrace ?? "   no place").Lines().Take(12).Joined("\n")}");
    }

    private static string[] Lines(this string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>The app around the model: windows, menu, shortcuts, sleep, quitting.
/// (On the Mac AppDelegate; WPF's own <c>Application</c> has no delegate.)</summary>
public sealed class AppDelegate
{
    public static AppDelegate? Shared { get; set; }

    public AppModel Model { get; } = new();
    private readonly Application app;
    private readonly string[] args;
    private PanelController panel = null!;
    private BubbleController bubble = null!;
    private OverlayController overlay = null!;
    private TrayIcon tray = null!;
    private Window? settingsWindow;

    public AppDelegate(Application app, string[] args)
    {
        this.app = app;
        this.args = args;
    }

    public void DidFinishLaunching()
    {
        LockState.Start();
        // The brain's programs end with Kitte, also when it crashes.
        ChildProcesses.Started = JobObject.Keep;
        // Hints and menus are dressed, and left out of captures, from the first one on.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Forms).TypeHandle);
        panel = new PanelController(Model) { OpenSettingsAction = () => ShowSettings() };
        overlay = new OverlayController(Model.OverlayModel);
        Model.Overlay = overlay;
        // The first time, the capsule comes when the welcome has written Kitte's name.
        var greets = Model.Settings.SetupDone && Greeting.Shared.IsDue && !args.Contains(LastRun.Argument);
        if (greets) Model.PillAsKitte = true;
        bubble = new BubbleController(Model);
        Model.Bubble ??= bubble;
        // Kitte's own clicks go through the capsule, never into it.
        InputController.LetThrough = bubble.LetThrough;
        Model.ApplyLiveSettings();
        SetUpTray();
        SetUpHotKeys();
        SetUpSystem();
        // The microphone stays closed until the user turns it on.
        if (!greets) Model.Sounds.Play(InterfaceSound.Open);
        if (Model.Settings.ShowPanelOnLaunch) panel.Show();
        UpdatePrompt.Shared.ShowDone(Model);
        Updater.Shared.Watch(release => UpdatePrompt.Shared.Offer(release, Model));
        if (!Model.Settings.SetupDone) ShowWelcome((WelcomeStep)Preferences.Int(WelcomeView.SavedStep));
        // (What hearing lacks is told when the user turns listening on: not at every start to
        // somebody who chose "Not Now" and writes to Kitte.)
        else if (args.Contains(LastRun.Argument)) Job.After(1.5, () => Model.FlashLine(Say("Kitte נסגר בגלל תקלה ונפתח שוב", "Kitte closed because of a fault, and opened again"), 8));
        else if (greets) Greeting.Shared.ShowOnce(after: 0.6, bubble, Model.Sounds);
        Model.WatchPasswordFields();
        ClaudeCodeSession.OnRenew = pictures => VoiceLog.Write($"new conversation with the brain after {pictures} pictures");
        ClaudeCodeProcess.OnLaunch = warm => VoiceLog.Write(warm ? "model process: ready (started ahead)" : "model process: started now");
        Job.After(2, Model.StartPrewarming);
        // The files of speech, too: the first word does not wait for them.
        Job.After(1, () => VoiceController.Warm(Model.Settings.VoiceLocale));
        #if KITTE_TEST_HOOKS
        RunLaunchTask();
        #endif
    }

    #if KITTE_TEST_HOOKS
    /// <summary>Only in test builds (the constant KITTE_TEST_HOOKS): in the app people use,
    /// no other program can hand Kitte a task through its launch arguments.
    /// <c>--dry-run</c> shows actions without performing them for this launch only;
    /// <c>--task "&lt;text&gt;"</c> starts a task right away (for scripts and checks);
    /// <c>--listen</c> starts listening right away, as if the shortcut was pressed
    /// (<c>--hands-free</c> keeps the conversation going).</summary>
    private void RunLaunchTask()
    {
        int At(string name, int more = 0) { var i = Array.IndexOf(args, name); return i >= 0 && i + more < args.Length ? i : -1; }
        static double Seconds(string text, double otherwise) => text.Number() ?? otherwise;
        if (args.Contains("--dry-run")) Model.DryRunOverride = true;
        if (args.Contains("--no-takeover")) Model.TakeoverPauseDisabled = true;
        if (args.Contains("--settings")) Job.After(1, () => ShowSettings(At("--page", 1) is >= 0 and var p && Enum.TryParse<SettingsPage>(args[p + 1], true, out var named) ? named : null));
        if (args.Contains("--mic-offer")) Job.After(1, Model.TestMicOffer);
        if (At("--spoken", 3) is >= 0 and var s) Job.After(0.8, () => Model.TestSpoken(first: args[s + 1], full: args[s + 3], after: Seconds(args[s + 2], 2)));
        if (args.Contains("--look-demo")) Job.After(3, Model.TestLook);
        if (args.Contains("--glide-demo")) Job.After(1, Model.TestGlide);
        for (var i = 0; i + 2 < args.Length; i++)
        {
            var (what, after, text) = (args[i], args[i + 1], args[i + 2]);
            if (what == "--heard") Job.After(Seconds(after, 2), () => Model.TestHeard(text));
            // `--then 6 "<text>"` says something more while the task runs.
            if (what == "--then" && after.Number() is { } later) Job.After(0.8 + later, () =>
            {
                VoiceLog.Write("test: said more while running");
                Model.HandleUserText(text);
            });
        }
        // `--task-inbox <file>`: a request written to this file runs when Kitte
        // is free (the file is emptied), so one Kitte can take many.
        if (At("--task-inbox", 1) is >= 0 and var inbox) Job.Start(async cancel =>
        {
            var file = args[inbox + 1];
            while (await MainActor.Sleep(1, cancel))
            {
                if (Model.IsRunning) continue;
                string text;
                try
                {
                    text = (await File.ReadAllTextAsync(file, cancel)).Trim();
                    if (text.Length == 0) continue;
                    await File.WriteAllTextAsync(file, "", cancel);
                }
                catch (IOException) { continue; }
                VoiceLog.Write("test: request from the inbox");
                Model.HandleUserText(text);
            }
        });
        if (At("--task", 1) is >= 0 and var t)
        {
            // `--task-delay 4`: as if Kitte had been running (models ready).
            var delay = At("--task-delay", 1) is >= 0 and var d ? Seconds(args[d + 1], 0.8) : 0.8;
            Job.After(delay, () => Model.HandleUserText(args[t + 1]));
        }
        // Writes what UI Automation reports for the app in front (for checks).
        if (args.Contains("--dump-elements")) _ = MainActor.Start(async () =>
        {
            await MainActor.Sleep(1.5);
            _ = await new ElementReader().Snapshot(); // the first read wakes Chromium and Electron
            await MainActor.Sleep(0.7);
            var snap = await new ElementReader().Snapshot();
            var lines = (snap?.Elements ?? []).Select(e => $"{e.Role} \"{e.Label}\" {(int)e.Frame.MidX},{(int)e.Frame.MidY}{(e.Value is { } v ? " value=" + v : "")}").ToList();
            var head = $"app={snap?.App ?? "-"} window={snap?.Window ?? "-"} url={snap?.Url ?? "-"} count={lines.Count}\n";
            await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(VoiceLog.Url)!, "elements.txt"), head + lines.Joined("\n"));
        });
        if (args.Contains("--listen")) Job.After(1, () =>
        {
            Model.ToggleListening();
            if (args.Contains("--hands-free")) Model.ConversationActive = true;
        });
    }
    #endif

    // MARK: Quitting

    private bool quitting;
    private bool cleaned;

    /// <summary>The capsule leaves, with the closing sound, before Kitte quits.</summary>
    public void Quit()
    {
        if (quitting) return;
        quitting = true;
        HotKeyCenter.Shared.UnregisterAll();
        var wait = Math.Max(bubble.LeaveForGood(), Model.Sounds.PlayGoodbye());
        if (wait <= 0) { app.Shutdown(); return; }
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(wait) };
        timer.Tick += (_, _) => { timer.Stop(); app.Shutdown(); };
        timer.Start();
    }

    /// <summary>Everything is kept, and what Kitte holds is let go. Once.</summary>
    public void WillTerminate()
    {
        if (cleaned) return;
        cleaned = true;
        // Each by itself: one that fails does not stop the rest.
        void Try(Action work) { try { work(); } catch (Exception e) { Safety.Log("while quitting", e); } }
        Try(() => Model.Stop(Say("יציאה", "Quit")));
        Try(Model.ReleaseKeys);
        Try(Model.ReturnClipboard);
        Try(() => { if (settingsWindow is not null) Model.SaveSettings(); });
        Try(Model.SaveTasks);
        Try(LastRun.End);
        Try(Preferences.Save);
        Try(() => tray?.Dispose());
        Try(() => Model.EndConversation(now: true));
        Try(() => SessionFactory.DropWarm(quitting: true));
    }

    /// <summary>On the way out after a crash: no key stays pressed, and the clipboard is
    /// the user's again. From any thread, and never twice.</summary>
    public void Rescue()
    {
        if (cleaned) return;
        cleaned = true;
        try { Model.ReleaseKeys(); } catch (Exception) { }
        try
        {
            // The clipboard belongs to the main thread; when that one hangs it is left.
            if (app.Dispatcher.CheckAccess()) Model.ReturnClipboard();
            else if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.Invoke(Model.ReturnClipboard, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(1));
        }
        catch (Exception) { }
        try { if (app.Dispatcher.CheckAccess()) Model.SaveTasks(); } catch (Exception) { }
        try { Preferences.Save(); } catch (Exception) { }
    }

    // MARK: Sleep, displays, the end of the session

    private HwndSourceHook? sessionHook;

    private void SetUpSystem()
    {
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Suspend)
            {
                // At once, on Windows' own thread: the PC does not wait for Kitte.
                Model.ReleaseKeys();
                MainActor.Post(() => { Model.SaveTasks(); Preferences.Save(); });
            }
            else if (e.Mode == PowerModes.Resume) MainActor.Post(() => Job.After(2, WokeUp));
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => MainActor.Post(() => VoiceLog.Write("the displays changed"));
        // Signing out or shutting down: kept at once, with no closing animation.
        app.SessionEnding += (_, _) => { quitting = true; WillTerminate(); };
        // An installer that needs a file Kitte holds closes it for a moment:
        // Windows then opens it again.
        sessionHook = (nint window, int message, nint w, nint l, ref bool handled) =>
        {
            const int asksToEnd = 0x11;
            if (message == asksToEnd && QuitRequest.ComesBack(unchecked((uint)(long)l))) RegisterApplicationRestart("", NotAfterCrash | NotAfterHang | NotAfterReboot);
            return 0;
        };
        HiddenWindow.Listen(sessionHook);
    }

    private const uint NotAfterCrash = 1, NotAfterHang = 2, NotAfterReboot = 8;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegisterApplicationRestart(string arguments, uint flags);

    /// <summary>After sleep the microphone may be another one and the brain's connections
    /// are gone: what waits is started anew.</summary>
    private void WokeUp()
    {
        VoiceLog.Write("the PC woke up");
        Model.HearAgain();
        if (Model.IsRunning) return;
        SessionFactory.DropWarm();
        Model.StartPrewarming();
    }

    // MARK: The icon by the clock

    private void SetUpTray()
    {
        tray = new TrayIcon(Model);
        // (The menu is made anew each time it opens, so a language or a shortcut that
        // changed needs no telling.)
        Model.LanguageChanged = () => { if (settingsWindow is not null) settingsWindow.Title = Say("הגדרות Kitte", "Kitte Settings"); };
    }

    /// <summary>One line of the menu: what it says, its shortcut (as shown), and what it does.
    /// A null line parts two groups.</summary>
    public sealed record MenuLine(string Title, string Keys, Action Run, bool Checked = false);

    /// <summary>The Mac's menu bar menu, its app menu and "About", as the right click on the
    /// icon. Read anew each time it opens, so what is only there while something
    /// goes on (pause, done showing, stop watching) needs no telling.</summary>
    public IReadOnlyList<MenuLine?> MenuLines()
    {
        string Keys(ShortcutAction action) => Model.Settings.Shortcut(action).Title;
        List<MenuLine?> lines =
        [
            new(Say("כתוב ל-Kitte", "Write to Kitte"), Keys(ShortcutAction.Write), () => Model.SetBubbleExpanded(true, focus: true)),
            Model.IsListeningSession
                ? new(Say("השתק את המיקרופון", "Mute the Microphone"), Keys(ShortcutAction.Listen), Model.SwitchListening)
                : new(Say("הפעל את המיקרופון", "Turn the Microphone On"), Keys(ShortcutAction.Listen), Model.SwitchListening),
            new(Say("סימון על המסך", "Mark the Screen"), Keys(ShortcutAction.Draw), () => Model.SetDrawing(!Model.OverlayModel.Drawing), Model.OverlayModel.Drawing),
            new(Say("נקה סימונים", "Clear Marks"), "", Model.ClearMarks),
            null,
        ];
        if (Model.IsRunning) lines.Add(Model.IsPaused
            ? new(Say("המשך", "Continue"), "", Model.TogglePause)
            : new(Say("השהה", "Pause"), "", Model.TogglePause));
        if (Model.Teaching) lines.Add(new(Say("סיימתי להראות", "Done Showing"), "", () => Model.EndTeaching()));
        if (Model.Watching.Count > 0)
        {
            var names = Model.Watching.Joined(", ");
            lines.Add(new(Say($"הפסק לעקוב: {names}", $"Stop Watching: {names}"), "", () => Model.StopWatching()));
        }
        lines.AddRange(
        [
            new(Say("עצור", "Stop"), Keys(ShortcutAction.Stop), () => Model.Stop(Say("נעצר מהתפריט", "Stopped from the menu"))),
            new(Say("משימה חדשה", "New Task"), "", () => { Model.NewTask(); Model.SetBubbleExpanded(true, focus: true); }),
            null,
            new(Say("היסטוריה ופעולות", "History and Actions"), "", () => panel.Toggle()),
            new(Say("הגדרות…", "Settings…"), "", () => ShowSettings()),
            new(Say("איך זה עובד…", "How It Works…"), "", Model.OpenGuideFromMenu),
            // Hidden: the capsule stays away until Kitte is called.
            Model.PillMinimized
                ? new(Say("הצג את Kitte", "Show Kitte"), "", () => Model.PillMinimized = false)
                : new(Say("הסתר את Kitte", "Hide Kitte"), "", () => Model.PillMinimized = true),
        ]);
        if (Updater.IsAvailable) lines.Add(new(Say("חפש עדכונים", "Check for Updates"), "", CheckForUpdates));
        lines.AddRange(
        [
            new(Say("אודות Kitte", "About Kitte"), "", About.ShowPanel),
            null,
            new(Say("צא מ-Kitte", "Quit Kitte"), "", Quit),
        ]);
        return lines;
    }

    /// <summary>The About page shows what is found, and the button to install it.</summary>
    private static void CheckForUpdates()
    {
        About.ShowPanel();
        _ = MainActor.Start(() => Updater.Shared.Check());
    }

    /// <summary>Kitte was opened again while it runs: its settings open.</summary>
    public void OpenedAgain()
    {
        if (quitting) return;
        if (Model.PillMinimized) Model.PillMinimized = false;
        ShowSettings();
    }

    // MARK: Hot keys

    private readonly HashSet<ShortcutAction> toldRefused = [];

    private void SetUpHotKeys()
    {
        Model.ShortcutsChanged = RegisterHotKeys;
        RegisterHotKeys();
    }

    private void RegisterHotKeys()
    {
        var keys = HotKeyCenter.Shared;
        keys.UnregisterAll();
        if (Model.ChoosingShortcut) return;
        List<string> refused = [];
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            var key = Model.Settings.Shortcut(action);
            if (keys.Register((uint)action + 1, key, () => Run(action))) toldRefused.Remove(action);
            // Another program holds it. Told once, not on every start of the list.
            else if (toldRefused.Add(action)) refused.Add(key.Title);
        }
        if (refused.Count == 0) return;
        VoiceLog.Write($"shortcuts held by another program: {refused.Joined(", ")}");
        var names = refused.Joined(", ");
        Job.After(3, () => Model.FlashLine(Say($"{names}: תוכנה אחרת משתמשת בקיצור הזה", $"{names}: another program uses this shortcut"), 8));
    }

    private void Run(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.Listen: Model.SwitchListening(); break;
            case ShortcutAction.Write: Write(); break;
            case ShortcutAction.Draw: Model.SetDrawing(!Model.OverlayModel.Drawing); break;
            case ShortcutAction.Stop:
                var key = Model.Settings.Shortcut(ShortcutAction.Stop).Title;
                Model.Stop(Say($"נעצר ({key})", $"Stopped ({key})"));
                break;
        }
    }

    /// <summary>The line to write in: opened, or closed when it is open and has the keyboard.</summary>
    private void Write() => Model.SetBubbleExpanded(!Model.BubbleExpanded || !bubble.Panel.IsActive, focus: true);

    // MARK: Settings and the first run

    private Window? welcomeWindow;

    /// <summary>The first run is not over: its window comes to the front, where it stands.</summary>
    public void GoOnWithWelcome()
    {
        if (welcomeWindow is { } open) BringForward(open); else ShowWelcome((WelcomeStep)Preferences.Int(WelcomeView.SavedStep));
    }
    public bool IsWelcoming => welcomeWindow is not null;

    public void ShowWelcome(WelcomeStep? at = null)
    {
        welcomeWindow?.Close();
        var step = at ?? WelcomeStep.Talk;
        var root = new InLanguage(Model, () => new WelcomeView(Model, finish: () =>
        {
            Model.Change(s => s.SetupDone = true);
            Preferences.Remove(WelcomeView.SavedStep);
            welcomeWindow?.Close();
            if (!Greeting.Shared.IsDue) return;
            // It leaves, and comes back with the welcome.
            bubble.Depart(() => { });
            Greeting.Shared.ShowOnce(after: 0.6, bubble, Model.Sounds);
        }, step: step, moved: to => step = to));
        var window = Ordinary("Kitte", root);
        welcomeWindow = window;
        // Closed: its examples stop playing and nothing in it goes on.
        window.Closed += (_, _) => { if (welcomeWindow == window) welcomeWindow = null; };
        Model.RefreshPermissions();
        BringForward(window);
    }

    /// <summary>Opens the settings, on a page of theirs when one is named.</summary>
    public void ShowSettings(SettingsPage? page = null)
    {
        if (settingsWindow is null)
        {
            var window = Ordinary(Say("הגדרות Kitte", "Kitte Settings"), new InLanguage(Model, () => settingsView = new SettingsView(Model, settingsView?.Page ?? page ?? SettingsPage.General)));
            window.Closed += (_, _) => { if (settingsWindow == window) (settingsWindow, settingsView) = (null, null); };
            settingsWindow = window;
        }
        else if (page is { } asked && settingsView is not null) settingsView.Page = asked;
        Model.RefreshPermissions();
        BringForward(settingsWindow);
        // No field selected on open (the model name used to open selected).
        MainActor.Post(System.Windows.Input.Keyboard.ClearFocus);
    }
    private SettingsView? settingsView;

    /// <summary>A window with a title bar, as large as what is in it, left out of captures.</summary>
    private static Window Ordinary(string title, InLanguage root)
    {
        var window = new Window
        {
            Title = title,
            Content = root,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.CanMinimize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            FontFamily = Theme.Font,
            UseLayoutRounding = true,
        };
        CaptureShield.Hide(window);
        window.Closed += (_, _) => { window.Content = null; root.Dispose(); };
        return window;
    }

    private static void BringForward(Window window)
    {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }
}
