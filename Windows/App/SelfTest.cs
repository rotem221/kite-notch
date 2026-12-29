using System.IO;
using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary><c>Kitte --selftest</c>: checks the parts that can be checked without a
/// model or a user. Prints PASS/FAIL/WARN per check; exit code 1 on FAIL.</summary>
public static partial class SelfTest
{
    public static int Run()
    {
        WriteToTheCaller();
        var failed = false;
        void Report(bool? ok, string name, string detail = "")
        {
            if (ok == false) failed = true;
            Console.WriteLine($"{(ok switch { true => "PASS", false => "FAIL", _ => "WARN" })}  {name}{(detail.Length == 0 ? "" : ": " + detail)}");
        }

        var displays = ScreenCapturer.CurrentDisplays();
        Report(displays.Count > 0, "displays", displays.Select(d => $"{d.Name} {(int)d.Frame.Width}x{(int)d.Frame.Height} at {(int)d.Frame.MinX},{(int)d.Frame.MinY}, drawn at {(int)Math.Round(d.UiScale * 100)}%").Joined(", "));
        foreach (var d in displays)
        {
            var (width, height) = ScreenshotSizing.Fit(d.PixelWidth, d.PixelHeight, ImageLimits.Standard);
            var geo = new ScreenshotGeometry(d, width, height);
            var center = geo.ToGlobal(new CGPoint(width / 2.0, height / 2.0));
            var ok = Math.Abs(center.X - d.Frame.MidX) < 2 && Math.Abs(center.Y - d.Frame.MidY) < 2;
            Report(ok, $"coordinate mapping {d.Name}", $"screenshot {width}x{height}, {ImageLimits.Standard.VisualTokens(width, height)} visual tokens");
        }
        // (Windows asks nobody about looking at the screen and using other programs.)
        foreach (var kind in Permissions.AllKinds)
            Report(kind.State() == PermissionState.Granted ? true : null, kind == PermissionKind.Microphone ? "microphone permission" : "speech files",
                kind.State() switch { PermissionState.Granted => "", PermissionState.Denied => "turned off in Windows Settings", _ => "not here yet" });
        Report(Worked(CredentialManager), "Windows Credential Manager");
        FontBook.Catalog = new InstalledFonts();
        Report(Worked(() => FontBook.Family("times new roman") == "Times New Roman" && FontBook.Catalog.HasHebrew("Arial") && FontBook.Family("Nothing Such") is null
            && FontBook.Catalog.Width("iiii", "Arial") < FontBook.Catalog.Width("WWWW", "Arial")), "fonts", $"{FontBook.Families.Count.Plain()} families, {FontBook.Families.Count(FontBook.Catalog.HasHebrew).Plain()} with Hebrew");
        Report(Worked(() => DrawnIn("Courier New") == "Courier New" && DrawnIn("Arial Black").Has("Arial")), "a font that was asked for is drawn");
        Report(Worked(() => KeyMapping.Parse("ctrl+shift+t").KeyCode == 'T'), "key mapping");
        var policy = new SafetyPolicy();
        Report(Worked(() => policy.Assess(ComputerAction.Parse("key", JSONValue.Parse("""{"text":"alt+f4"}""")), new RiskContext()).Level == RiskLevel.Dangerous), "safety policy");
        Report(SystemPrompt.Build(contextNotes: [], displays: displays, activeIndex: 0).Has("Windows"), "system prompt");
        Console.Out.Flush();
        return failed ? 1 : 0;
    }

#if KITTE_TEST_HOOKS
    /// <summary><c>--circle</c>: a window that gets another scale at each of its two sizes, as between
    /// two displays (this PC has only one, so the check says what Windows would). With
    /// <c>--unheld</c> only the guard is left, and with <c>--bare</c> nothing: then the program must
    /// end as it did on a person's PC, with 0xC00000FD, or this check proves nothing.</summary>
    public static int Circle(string[] args)
    {
        WriteToTheCaller();
        SteadyWindow.Holds = !args.Contains("--unheld") && !args.Contains("--bare");
        SteadyWindow.Guards = !args.Contains("--bare");
        var failed = false;
        void Report(bool ok, string what) { failed |= !ok; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }
        _ = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        MainActor.Adopt(new System.Windows.Threading.DispatcherSynchronizationContext());
        // What Kitte does a moment later runs too.
        static void Wait()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(0.4) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        const int moved = 0x0047, scaled = 0x02E0;
        var told = 0;
        nint AsWindows(nint window, int message, nint w, nint l, ref bool handled)
        {
            if (message != moved) return 0;
            var here = new Box();
            GetWindowRect(window, ref here);
            // At the larger size most of it is on the display of 100%, and at the smaller one on that of 150%.
            var large = here.Right - here.Left >= 500;
            var dpi = large ? 96 : 144;
            if (dpi == said) return 0;
            said = dpi;
            told++;
            var wide = large ? 400 : 600;
            var wanted = new Box { Left = here.Left, Top = here.Top, Right = here.Left + wide, Bottom = here.Top + wide };
            SendMessage(window, scaled, dpi | dpi << 16, ref wanted);
            return 0;
        }
        var window = new KitteWindow { Content = new System.Windows.Controls.Border() };
        new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        window.PlaceAt(new CGRect(100, 100, 400, 400));
        window.Show();
        System.Windows.Interop.HwndSource.FromHwnd(window.Handle)!.AddHook(AsWindows);
        said = 144;
        foreach (var size in new[] { 600.0, 400, 600 })
        {
            told = 0;
            window.PlaceAt(new CGRect(120, 120, size, size));
            Wait();
            var place = window.Place;
            Console.WriteLine($"      told {told} times, {place.Width} x {place.Height}");
            if (SteadyWindow.Holds) Report(told <= 4 && place == new CGRect(120, 120, size, size), $"between two displays: it comes to rest at the size it was given ({size})");
        }
        // Nobody of Kitte moves it now: a person, or Windows itself.
        told = 0;
        SetWindowPos(window.Handle, 0, 120, 120, 400, 400, 0x14);
        Wait();
        Console.WriteLine($"      told {told} times");
        if (SteadyWindow.Holds) Report(told <= 8, "and also when something else moves it");
        Report(true, "it is still open");
        Console.Out.Flush();
        return failed ? 1 : 0;
    }
    private static int said;
    /// <summary><c>--fall</c>: calls itself until the stack is full.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static int Fall(int deep) => Fall(deep + 1) + deep;
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint window, int message, nint w, ref Box l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint window, ref Box box);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    /// <summary><c>--hear &lt;folder&gt;</c>: downloads the files of speech and says what it
    /// understands in every recording there (16 kHz, 16 bit, one channel).</summary>
    public static int Hear(string folder)
    {
        WriteToTheCaller();
        var code = 1;
        var frame = new System.Windows.Threading.DispatcherFrame();
        async Task All()
        {
            try
            {
                foreach (var models in new[] { SpeechModels.English, SpeechModels.Hebrew })
                {
                    var start = DateTime.UtcNow;
                    double Took() { var s = (DateTime.UtcNow - start).TotalSeconds; start = DateTime.UtcNow; return s; }
                    if (!models.IsReady) models.Download();
                    while (models.State is SpeechState.Downloading or SpeechState.Checking && (DateTime.UtcNow - start).TotalSeconds < 150) await Task.Delay(100);
                    Console.WriteLine($"{(models.IsReady ? "PASS" : "FAIL")}  {models.Language.Code()} files: {models.State} in {Took().Plain("0.0")} s");
                    if (await SpeechEngine.Shared.Prepare(models) is { } problem) { Console.WriteLine("FAIL  " + problem); return; }
                    Console.WriteLine($"PASS  {models.Language.Code()} opened in {Took().Plain("0.0")} s");
                    foreach (var file in Directory.GetFiles(folder, "*.wav"))
                    {
                        var bytes = File.ReadAllBytes(file);
                        var from = bytes.AsSpan().IndexOf("data"u8) + 8;
                        var samples = MemoryMarshal.Cast<byte, short>(bytes.AsSpan(from, (bytes.Length - from) & ~1)).ToArray();
                        var last = "";
                        var ended = new TaskCompletionSource();
                        Took();
                        SpeechEngine.Shared.Begin(u => { last = u.Text; if (u.Final) ended.TrySetResult(); });
                        for (var i = 0; i < samples.Length + SpeechRate; i += SpeechRate / 10)
                        {
                            var piece = new float[SpeechRate / 10];
                            for (var j = 0; j < piece.Length && i + j < samples.Length; j++) piece[j] = samples[i + j] / 32768f;
                            var loud = piece.Max(Math.Abs) > 0.02;
                            SpeechEngine.Shared.Feed(new SoundPiece(piece, loud, loud, DateTime.UtcNow));
                        }
                        SpeechEngine.Shared.End();
                        await Task.WhenAny(ended.Task, Task.Delay(20_000));
                        Console.WriteLine($"HEARD {models.Language.Code()} {Path.GetFileName(file)} {(samples.Length / (double)SpeechRate).Plain("0.0")} s of sound in {Took().Plain("0.0")} s: {last}");
                    }
                }
                code = 0;
            }
            catch (Exception e) { Console.WriteLine("FAIL  " + e); }
            finally { frame.Continue = false; }
        }
        _ = All();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        Console.Out.Flush();
        return code;
    }
    private const int SpeechRate = Microphone.Rate;
#endif

    /// <summary>As long as a sign-in with ChatGPT is: written, read back, and removed.</summary>
    private static bool CredentialManager()
    {
        const string name = "self-test";
        var vault = CredentialVault.Shared;
        var text = new string('k', 5000);
        var kept = LongSecret.Write(vault.Write, vault.Read, text, name) && LongSecret.Read(vault.Read, name) == text;
        foreach (var each in new[] { name }.Concat(Enumerable.Range(0, 4).SelectMany(i => new[] { $"{name}.a{i.Plain()}", $"{name}.b{i.Plain()}" }))) kept &= vault.Write(null, each);
        return kept && vault.Read(name) is null;
    }

    private static bool Worked(Func<bool> check)
    {
        try { return check(); } catch (Exception) { return false; }
    }

    /// <summary>A program with windows has no console of its own: the lines go to the one
    /// it was started from, unless they were sent to a file or another program.</summary>
    /// <summary>The font file that letters really come from, when a card or a drawing asks for this font.</summary>
    private static string DrawnIn(string family)
    {
        // (The place of Kitte's own font is an address that only WPF knows.)
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        var words = PenStrokes.Words("Kitte", 20, System.Windows.FontWeights.Normal, System.Windows.Media.Brushes.Black, family);
        var plain = new System.Windows.Media.Typeface(family);
        return Math.Abs(words.Width - new System.Windows.Media.FormattedText("Kitte", System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, plain, 20, System.Windows.Media.Brushes.Black, 1).Width) < 0.01 ? family : "";
    }

    private static void WriteToTheCaller()
    {
        if (GetFileType(GetStdHandle(Output)) == 0) AttachConsole(TheCaller);
        // (Opened anew: .NET may have found no console before.)
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
    }

    private const int Output = -11;
    private const uint TheCaller = 0xFFFFFFFF;
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AttachConsole(uint pid);
    [LibraryImport("kernel32.dll")] private static partial nint GetStdHandle(int which);
    [LibraryImport("kernel32.dll")] private static partial uint GetFileType(nint file);
}
