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
        Report(Worked(() => KeyMapping.Parse("ctrl+shift+t").KeyCode == 'T'), "key mapping");
        var policy = new SafetyPolicy();
        Report(Worked(() => policy.Assess(ComputerAction.Parse("key", JSONValue.Parse("""{"text":"alt+f4"}""")), new RiskContext()).Level == RiskLevel.Dangerous), "safety policy");
        Report(SystemPrompt.Build(contextNotes: [], displays: displays, activeIndex: 0).Has("Windows"), "system prompt");
        Console.Out.Flush();
        return failed ? 1 : 0;
    }

#if KITTE_TEST_HOOKS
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
