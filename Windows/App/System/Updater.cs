using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Kitte.App;

/// <summary>Where looking for a new version, or installing it, stands. (The Mac's <c>Updater.Phase</c>.)</summary>
public abstract record UpdatePhase
{
    public sealed record Idle : UpdatePhase { public static readonly Idle It = new(); }
    public sealed record Checking : UpdatePhase { public static readonly Checking It = new(); }
    public sealed record Current : UpdatePhase { public static readonly Current It = new(); }
    public sealed record Installing : UpdatePhase { public static readonly Installing It = new(); }
    public sealed record Available(AppRelease Release) : UpdatePhase;
    /// <summary>0…1.</summary>
    public sealed record Downloading(double Part) : UpdatePhase;
    public sealed record Failed(string Reason) : UpdatePhase;
}

/// <summary>Finds and installs new versions of Kitte from its public GitHub releases,
/// without an account. A download is installed only when its checksum matches,
/// and, when the running copy is signed, only when it is signed by the same signer.</summary>
public sealed partial class Updater : Observable
{
    public static readonly Updater Shared = new();
    /// <summary>"owner/name", from the build (<c>KitteRepository</c>). Empty in a copy built
    /// from the code: it is updated from the code, and nothing is looked for.</summary>
    public static readonly string Repo = Metadata("KitteRepository");
    public static bool IsAvailable => Repo.Length > 0;
    /// <summary>A copy that the installer put in its place. Any other one is not touched.</summary>
    public static readonly bool IsRelease = IsAvailable && Installed;
    private static string Page => $"https://github.com/{Repo}/releases/latest";

    private UpdatePhase phase = UpdatePhase.Idle.It;
    public UpdatePhase Phase { get => phase; private set { if (Set(ref phase, value)) Changed(nameof(Available)); } }

    /// <summary>"1.0.0", without what the build adds after a plus.</summary>
    public string Version { get; } = (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0").Parts("+")[0];

    public AppRelease? Available => (Phase as UpdatePhase.Available)?.Release;

    private static string Metadata(string key) =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value?.Trim() ?? "";

    private static bool Installed
    {
        get
        {
            var path = Environment.ProcessPath ?? "";
            // (In a folder that the person chose: its uninstaller is beside it.)
            if (File.Exists(Path.Combine(Path.GetDirectoryName(path) ?? "", "unins000.exe"))) return true;
            string[] places =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            ];
            return places.Any(p => p.Length > 0 && path.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase));
        }
    }

    // MARK: Looking

    /// <summary>Not in the middle of looking or installing.</summary>
    private bool CanLookAgain => Phase is not (UpdatePhase.Checking or UpdatePhase.Installing or UpdatePhase.Downloading);
    private bool IsInstalling => Phase is UpdatePhase.Downloading or UpdatePhase.Installing;

    /// <summary>Quietly, at launch and every hour. <paramref name="found"/> is told only when
    /// there is a new version. Only in a released copy.</summary>
    public void Watch(Action<AppRelease> found)
    {
        if (!IsRelease) return;
        _ = MainActor.Start(async () =>
        {
            await MainActor.Sleep(15);
            _ = Task.Run(RemoveOldInstallers);
            while (true)
            {
                if (CanLookAgain)
                {
                    await Check(quietly: true);
                    if (Available is { } r) found(r);
                }
                await MainActor.Sleep(3600);
            }
        });
    }

    public async Task Check(bool quietly = false)
    {
        if (!IsAvailable || IsInstalling) return;
        // A look that fails says nothing by itself, and an update that was found stays found.
        void Result(UpdatePhase said) => Phase = !quietly ? said : Phase is UpdatePhase.Available ? Phase : UpdatePhase.Idle.It;
        if (!quietly) Phase = UpdatePhase.Checking.It;
        try
        {
            using var request = Request(new Uri($"https://api.github.com/repos/{Repo}/releases/latest"), "application/vnd.github+json");
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var answer = await Web.SendAsync(request, patience.Token);
            var data = await answer.Content.ReadAsByteArrayAsync(patience.Token);
            // (The person may have pressed Update while this was asked.)
            if (IsInstalling) return;
            switch (answer.StatusCode)
            {
                case HttpStatusCode.OK:
                    if (AppRelease.From(data) is not { } r || AppVersion.From(Version) is not { } mine)
                        Result(new UpdatePhase.Failed(Say("הגרסה האחרונה ב-GitHub לא מוכנה לעדכון.", "The latest version on GitHub is not ready to install.")));
                    else Phase = r.Version > mine ? new UpdatePhase.Available(r) : UpdatePhase.Current.It;
                    break;
                case HttpStatusCode.NotFound:
                    Result(new UpdatePhase.Failed(Say("עוד לא פורסמה גרסה.", "No version has been published yet.")));
                    break;
                default:
                    Result(new UpdatePhase.Failed(Say($"GitHub לא ענה כרגע ({(int)answer.StatusCode}). אפשר לנסות שוב מאוחר יותר.", $"GitHub did not answer ({(int)answer.StatusCode}). Try again later.")));
                    break;
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            if (IsInstalling) return;
            Result(new UpdatePhase.Failed(Say("אין חיבור ל-GitHub. צריך אינטרנט.", "No connection to GitHub. Kitte needs the internet for this.")));
        }
    }

    /// <summary>GitHub sends the file from another server; .NET follows it there only over HTTPS.</summary>
    private static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan };

    private static HttpRequestMessage Request(Uri url, string accept)
    {
        var r = new HttpRequestMessage(HttpMethod.Get, url);
        r.Headers.Accept.ParseAdd(accept);
        r.Headers.UserAgent.ParseAdd("Kitte");
        r.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return r;
    }

    // MARK: Installing

    public enum Problem { Busy, Download, Checksum, Unpack, Signature, Replace }

    public static string ErrorDescription(Problem problem) => problem switch
    {
        Problem.Busy => Say("Kitte באמצע משימה. אפשר לעדכן כשהיא תיגמר.", "Kitte is in the middle of a task. Update when it is done."),
        Problem.Download => Say("ההורדה לא הושלמה. אפשר לנסות שוב.", "The download did not finish. You can try again."),
        Problem.Checksum => Say("הקובץ שהגיע לא זהה לקובץ שפורסם, אז הוא לא הותקן.", "The file that arrived is not the one that was published, so it was not installed."),
        Problem.Unpack => Say("לא הצלחתי לפתוח את קובץ העדכון.", "Could not open the update file."),
        Problem.Signature => Say("העדכון לא חתום כמו העותק הזה, אז הוא לא הותקן.", "The update is not signed like this copy, so it was not installed."),
        _ => Say("Windows לא הפעיל את ההתקנה.", "Windows did not start the installation."),
    };

    private sealed class ProblemException(Problem problem) : Exception(problem.ToString()) { public Problem Problem => problem; }

    /// <summary>Downloads, checks, and starts the installer without its windows. The running
    /// copy stays as it was if anything fails. Windows does not let a program that
    /// runs be replaced, so <paramref name="reopen"/> only has to close Kitte: the installer waits for
    /// that (<c>/WaitFor</c>), replaces it and opens the new copy.</summary>
    public async Task Install(AppRelease release, Func<bool> busy, Action reopen)
    {
        if (!IsAvailable) return;
        if (!IsRelease)
        {
            try { Process.Start(new ProcessStartInfo(Page) { UseShellExecute = true })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception) { }
            return;
        }
        if (IsInstalling) return;
        string? folder = null;
        var started = false;
        try
        {
            if (busy()) throw new ProblemException(Problem.Busy);
            // Every stage stays long enough to be read, however fast the internet is.
            var clock = Stopwatch.StartNew();
            Phase = new UpdatePhase.Downloading(0);
            folder = Path.Combine(Path.GetTempPath(), Leftover + Guid.NewGuid().ToString("N"));
            var file = Path.Combine(folder, AppRelease.Installer);
            await Task.Run(() => Download(release, file));
            Phase = new UpdatePhase.Downloading(1);
            await MainActor.Sleep(Math.Max(2 - clock.Elapsed.TotalSeconds, 0.4));
            clock.Restart();
            Phase = UpdatePhase.Installing.It;
            // Held from the check until it runs: nobody can put another file in its place.
            await using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            await Task.Run(() => Examine(held, file, release));
            await MainActor.Sleep(1.8 - clock.Elapsed.TotalSeconds);
            // A task that began during the download is finished first.
            while (busy()) await MainActor.Sleep(1);
            try
            {
                // (Through the shell: Windows can then ask for an administrator, if Kitte was installed for everyone.)
                using var installer = Process.Start(new ProcessStartInfo(file)
                {
                    UseShellExecute = true,
                    Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /WaitFor={Environment.ProcessId}",
                });
            }
            catch (System.ComponentModel.Win32Exception) { throw new ProblemException(Problem.Replace); }
            started = true;
            VoiceLog.Write($"updating to {release.Version}");
            UpdatePrompt.Remember(release);
            reopen();
        }
        catch (Exception e) when (e is ProblemException or HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            var problem = (e as ProblemException)?.Problem ?? Problem.Download;
            VoiceLog.Write($"update stopped: {problem} {e.GetType().Name}");
            Phase = new UpdatePhase.Failed(ErrorDescription(problem));
        }
        finally { if (!started && folder is not null) _ = Task.Run(() => Remove(folder)); }
    }

    private async Task Download(AppRelease release, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // Nothing for 20 seconds: as good as cut.
        using var request = Request(release.File, "application/octet-stream");
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var answer = await Web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, patience.Token);
        if (answer.StatusCode != HttpStatusCode.OK) throw new ProblemException(Problem.Download);
        await using var body = await answer.Content.ReadAsStreamAsync(patience.Token);
        await using var to = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[1 << 16];
        long have = 0;
        var told = 0;
        while (true)
        {
            patience.CancelAfter(TimeSpan.FromSeconds(20));
            var n = await body.ReadAsync(buffer, patience.Token);
            if (n == 0) break;
            have += n;
            if (have > release.Size) throw new ProblemException(Problem.Checksum);
            await to.WriteAsync(buffer.AsMemory(0, n), patience.Token);
            var now = (int)(have * 100 / Math.Max(1, release.Size));
            if (now <= told) continue;
            told = now;
            MainActor.Post(() => { if (Phase is UpdatePhase.Downloading d && now / 100.0 > d.Part) Phase = new UpdatePhase.Downloading(now / 100.0); });
        }
        if (have != release.Size) throw new ProblemException(Problem.Download);
    }

    private static void Examine(FileStream held, string file, AppRelease release)
    {
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(held)), release.Sha256, StringComparison.Ordinal)) throw new ProblemException(Problem.Checksum);
        // An installer that says another version than the one that was published.
        if (AppVersion.From((FileVersionInfo.GetVersionInfo(file).ProductVersion ?? "").Trim().Parts("+")[0]) is { } found && found != release.Version) throw new ProblemException(Problem.Unpack);
        if (Signer(Environment.ProcessPath ?? "") is { } mine) { if (!IsOurs(file, mine)) throw new ProblemException(Problem.Signature); }
        // A copy without a signature has nobody to compare with.
        else VoiceLog.Write("this copy is not signed: the update was checked by its fingerprint alone");
    }

    /// <summary>Who signed the file, by the name in the certificate (nothing when nobody did).
    /// The name and not the certificate itself: that one is replaced every year or sooner.</summary>
    private static string? Signer(string file)
    {
#pragma warning disable SYSLIB0057 // The way that replaces it does not read the signature of a program.
        try { using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(file)); return c.SubjectName.Name; }
#pragma warning restore SYSLIB0057
        catch (CryptographicException) { return null; }
    }

    /// <summary>Signed by the same signer, and Windows itself finds the signature good and
    /// the file unchanged since.</summary>
    internal static bool IsOurs(string file, string signer) => string.Equals(Signer(file), signer, StringComparison.Ordinal) && IsTrusted(file);

    private static unsafe bool IsTrusted(string file)
    {
        fixed (char* path = file)
        {
            var info = new TrustFile { Size = (uint)sizeof(TrustFile), Path = (nint)path };
            var data = new TrustData { Size = (uint)sizeof(TrustData), Ui = 2 /* none */, Choice = 1 /* a file */, File = (nint)(&info), Action = 1 /* check */ };
            var way = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var result = WinVerifyTrust(-1, in way, ref data);
            data.Action = 2; // give back what the check held
            _ = WinVerifyTrust(-1, in way, ref data);
            return result == 0;
        }
    }

    // MARK: Leftovers

    private const string Leftover = "Kitte-update-";

    /// <summary>An installer cannot remove itself while it runs: the next copy does.</summary>
    private static void RemoveOldInstallers()
    {
        try { foreach (var folder in Directory.EnumerateDirectories(Path.GetTempPath(), Leftover + "*")) Remove(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    private static void Remove(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile { public uint Size; public nint Path, Handle, KnownSubject; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint Policy, Sip;
        public uint Ui, Revocation, Choice;
        public nint File;
        public uint Action;
        public nint State, Url;
        public uint Flags, Context;
        public nint Settings;
    }
    [LibraryImport("wintrust.dll")] private static partial int WinVerifyTrust(nint window, in Guid action, ref TrustData data);
}
