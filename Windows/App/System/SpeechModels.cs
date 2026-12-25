using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Kitte.App;

/// <summary>Where the speech files of one language stand.</summary>
public abstract record SpeechState
{
    /// <summary>Not on this PC.</summary>
    public sealed record Missing : SpeechState { public static readonly Missing It = new(); }
    /// <summary>0…1.</summary>
    public sealed record Downloading(double Part) : SpeechState;
    public sealed record Checking : SpeechState { public static readonly Checking It = new(); }
    public sealed record Ready : SpeechState { public static readonly Ready It = new(); }
    public sealed record Failed(string Reason) : SpeechState;
}

/// <summary>The files the recogniser needs, about 73 MB for a language. They are
/// not inside Kitte: fetched once from Hugging Face, when the interface asks for
/// it, always the same version, and used only when their fingerprints are right.
/// (macOS brings its own.)</summary>
public sealed class SpeechModels : Observable
{
    /// <summary>One file: its name there, its name here, and what it must be.</summary>
    public sealed record Piece(string Source, string Name, long Size, string Sha256);

    public static readonly SpeechModels Hebrew = new(AppLanguage.Hebrew,
        "https://huggingface.co/ivrit-ai/zipformer2-66m-streaming-he/resolve/ee769a2a13b887f91572eec349458bfb0fe79e7a/", 1.28,
        new("sherpa-onnx/encoder.int8.onnx", "encoder.int8.onnx", 70_478_964, "6c6febcb74a09435315a1d872a6539f6e7fc2c333533f14c74edc0e85c49ffcd"),
        new("sherpa-onnx/decoder.int8.onnx", "decoder.int8.onnx", 1_049_105, "feb03e7c8aa761593a9284a6fa1e91259be3702de75f630062256c1a59c5a906"),
        new("sherpa-onnx/joiner.int8.onnx", "joiner.int8.onnx", 771_805, "1d2c6d8e6dabc5eb52de52e95718e9bdfbffbfe7ead3808fb5ffd74e83bd9cae"),
        new("sherpa-onnx/tokens.txt", "tokens.txt", 17_086, "e4ebb5e72a6aeef47437a55fa2308ebbedb7c51c557de7a89bf965c23ea9af4a"));

    public static readonly SpeechModels English = new(AppLanguage.English,
        "https://huggingface.co/csukuangfj/sherpa-onnx-streaming-zipformer-en-2023-06-26/resolve/672fbf1b30579d6585301139bb363f42a0ad4a24/", 0.32,
        new("encoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx", "encoder.int8.onnx", 71_083_163, "563fde436d16cf7607cf408cd6b30909819d03162652ef389c2450ced3f45ac1"),
        new("decoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx", "decoder.int8.onnx", 1_307_236, "98da299f471e38bb4e1a8df579b8cc9122d6039576a77e357b3c60f17dd83b02"),
        new("joiner-epoch-99-avg-1-chunk-16-left-128.int8.onnx", "joiner.int8.onnx", 259_335, "d944208d660d67c8d72cd2acaeac971fa5ceb8c80e76c1968148846fedd6e297"),
        new("tokens.txt", "tokens.txt", 5_048, "49e3c2646595fd907228b3c6787069658f67b17377c60aeb8619c4551b2316fb"));

    public static SpeechModels For(AppLanguage language) => language == AppLanguage.Hebrew ? Hebrew : English;
    /// <summary>For "he-IL", "en-US", "en-GB"; nothing for a language that has no files.</summary>
    public static SpeechModels? For(string localeID) =>
        localeID.Starts("he") || localeID.Starts("iw") ? Hebrew : localeID.Starts("en") ? English : null;

    /// <summary>The language Kitte listens in, so that <c>Permissions.Speech</c>
    /// speaks of the right files. Set by <c>VoiceController.Warm</c> and whenever
    /// listening begins; until then, the language of the app.</summary>
    public static SpeechModels Current { get => current ?? For(Languages.Current); set => current = value; }
    private static SpeechModels? current;

    /// <summary>%LOCALAPPDATA%\Kite\Speech: large files that can be fetched again
    /// do not belong in the part of the profile that moves between PCs.</summary>
    internal static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), KeptNames.Folder, "Speech");

    public AppLanguage Language { get; }
    /// <summary>How much sound the recogniser works on at a time, in seconds.</summary>
    public double Step { get; }
    public IReadOnlyList<Piece> Pieces { get; }
    public string Folder => Path.Combine(Root, Language.Code());
    public long Size => Pieces.Sum(p => p.Size);
    /// <summary>For the interface: "72 MB".</summary>
    public string SizeText { get { var size = (Size / 1_000_000.0).Plain("0"); return Say($"{size} מ״ב", $"{size} MB"); } }

    /// <summary>Where the files come from. (Changed only by checks.)</summary>
    internal string Source { get; set; }
    /// <summary>The version these files belong to: a new one in the code is fetched anew.</summary>
    private string Seal => Pieces.Select(p => p.Sha256).Joined("\n");
    private string SealFile => Path.Combine(Folder, "checked.txt");

    private SpeechModels(AppLanguage language, string source, double step, params Piece[] pieces) =>
        (Language, Source, Step, Pieces) = (language, source, step, pieces);

    public SpeechState State { get => state ??= Found(); private set { if (Set(ref state, value)) Changed(nameof(IsReady)); } }
    private SpeechState? state;
    public bool IsReady => State is SpeechState.Ready;
    private CancellationTokenSource? working;

    /// <summary>The files were checked when they came; at every start their
    /// presence and size are enough (reading 72 MB again would delay the first word).</summary>
    private SpeechState Found()
    {
        try
        {
            var whole = File.Exists(SealFile) && string.Equals(File.ReadAllText(SealFile), Seal, StringComparison.Ordinal)
                && Pieces.All(p => new FileInfo(Path.Combine(Folder, p.Name)) is { Exists: true } f && f.Length == p.Size);
            return whole ? SpeechState.Ready.It : SpeechState.Missing.It;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return SpeechState.Missing.It; }
    }

    /// <summary>Looks at the disk again (the user may have deleted the folder).</summary>
    public void Refresh() { if (working is null && removal is null && State is not SpeechState.Failed) State = Found(); }

    /// <summary>The recogniser could not open them: they are read again, and what
    /// is damaged can then be fetched again.</summary>
    public void Distrust()
    {
        if (working is not null || removal is not null) return;
        var stop = working = new();
        State = SpeechState.Checking.It;
        _ = MainActor.Start(async () =>
        {
            var good = await Task.Run(() =>
            {
                try { one.Wait(stop.Token); } catch (OperationCanceledException) { return false; }
                try { File.Delete(SealFile); return Pieces.All(p => Checked(Path.Combine(Folder, p.Name), p, stop.Token)) && Sealed(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { return false; }
                finally { one.Release(); }
            });
            if (!ReferenceEquals(working, stop)) return;
            working = null;
            VoiceLog.Write($"speech files ({Language.Code()}) checked again: {(good ? "whole" : "damaged")}");
            State = good ? SpeechState.Ready.It : SpeechState.Missing.It;
        });
    }

    /// <summary>Fetches what is missing. Called only by the interface: the user
    /// presses a button that says what comes and how large it is. A download that
    /// was cut goes on from where it stopped.</summary>
    public void Download()
    {
        if (working is not null || IsReady) return;
        var stop = working = new();
        State = new SpeechState.Downloading(0);
        _ = MainActor.Start(async () =>
        {
            SpeechState result;
            try
            {
                // (Pressed while they are still being removed: first that ends.)
                if (removal is { } leaving) await leaving;
                await Task.Run(() => Fetch(stop.Token));
                result = SpeechState.Ready.It;
            }
            catch (OperationCanceledException) { result = SpeechState.Missing.It; }
            catch (Exception e)
            {
                VoiceLog.Write($"speech files ({Language.Code()}) did not come: {e.GetType().Name} {(e as HttpRequestException)?.StatusCode}");
                result = new SpeechState.Failed(Reason(e));
            }
            // (Cancelled and started again meanwhile: the new one speaks.)
            if (!ReferenceEquals(working, stop)) return;
            working = null;
            State = result;
            if (result is not SpeechState.Ready) return;
            VoiceLog.Write($"speech files ({Language.Code()}) are ready");
            if (ReferenceEquals(Current, this)) _ = SpeechEngine.Shared.Prepare(this);
        });
    }

    /// <summary>Stops; what has come is kept for the next time.</summary>
    public void Cancel()
    {
        if (working is not { } w) return;
        working = null;
        w.Cancel();
        State = SpeechState.Missing.It;
    }

    /// <summary>The files are about to go: whoever listens with them stops now.</summary>
    internal event Action? Leaving;
    private Task<string?>? removal;

    /// <summary>Takes the files off this PC, also while Kitte listens with them: listening
    /// ends, the recogniser lets go of them, and then they are deleted. Gives the
    /// reason when Windows did not let them go (then they are all still here and
    /// can be used), nothing when they are gone. Until they are fetched again
    /// nothing can be heard in this language.</summary>
    public Task<string?> Remove()
    {
        Cancel();
        if (removal is { } already) return already;
        var work = removal = MainActor.Start(Removed);
        // From here on nobody begins to use them.
        State = SpeechState.Missing.It;
        Leaving?.Invoke();
        return work;
    }

    private async Task<string?> Removed()
    {
        try
        {
            await SpeechEngine.Shared.Release(this);
            var gone = await Task.Run(Taken);
            VoiceLog.Write($"speech files ({Language.Code()}) {(gone ? "removed" : "were not removed")}");
            return gone ? null : Say("תוכנה אחרת מחזיקה את הקבצים כרגע. אפשר לנסות שוב בעוד רגע.", "Another program is holding the files right now. Try again in a moment.");
        }
        finally
        {
            removal = null;
            // (Asked for again meanwhile: the download speaks.)
            if (working is null) State = Found();
        }
    }

    /// <summary>First the whole folder gets another name, which Windows allows only when
    /// nobody holds a file in it: so either all of them go or none.</summary>
    private bool Taken()
    {
        // A download that was just cancelled finishes writing first.
        one.Wait();
        try
        {
            var old = Folder + ".removed";
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
                    if (!Directory.Exists(Folder)) return true;
                    Directory.Move(Folder, old);
                    break;
                }
                // (An antivirus looks into a file for a moment.)
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (attempt == 8) return false;
                    Thread.Sleep(250);
                }
            }
            // What does not go now goes the next time files are fetched or removed.
            Sweep();
            return true;
        }
        finally { one.Release(); }
    }

    private void Sweep()
    {
        try { if (Directory.Exists(Folder + ".removed")) Directory.Delete(Folder + ".removed", recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Reason(Exception e) => e switch
    {
        DamagedException => Say("הקבצים שהגיעו לא זהים לקבצים שפורסמו, אז הם לא נשמרו. אפשר לנסות שוב.", "The files that arrived are not the ones that were published, so they were not kept. You can try again."),
        // (The two errors of a full disk.)
        IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) } => Say("אין מספיק מקום פנוי בדיסק.", "There is not enough free space on the disk."),
        HttpRequestException { StatusCode: { } code } => Say($"השרת של הקבצים לא ענה כרגע ({(int)code}). אפשר לנסות שוב מאוחר יותר.", $"The server of the files did not answer ({(int)code}). Try again later."),
        UnauthorizedAccessException => Say("Windows לא נתן לשמור את הקבצים.", "Windows did not let Kitte save the files."),
        _ => Say("ההורדה לא הושלמה. צריך אינטרנט, ואפשר לנסות שוב.", "The download did not finish. It needs the internet; you can try again."),
    };

    // MARK: The work, off the main thread

    private sealed class DamagedException : Exception;
    private static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "Kitte" } } };
    /// <summary>Two copies of the work never write into the same files (cancelled and started again).</summary>
    private readonly SemaphoreSlim one = new(1, 1);

    private async Task Fetch(CancellationToken cancel)
    {
        await one.WaitAsync(cancel);
        try
        {
            Sweep();
            Directory.CreateDirectory(Folder);
            long before = 0;
            foreach (var piece in Pieces)
            {
                var path = Path.Combine(Folder, piece.Name);
                if (!Checked(path, piece, cancel)) await Bring(piece, path, before, cancel);
                before += piece.Size;
            }
            Sealed();
        }
        finally { one.Release(); }
    }

    private bool Sealed()
    {
        File.WriteAllText(SealFile + ".new", Seal);
        File.Move(SealFile + ".new", SealFile, overwrite: true);
        return true;
    }

    /// <summary>One file, whole and right before it gets its name.</summary>
    private async Task Bring(Piece piece, string path, long before, CancellationToken cancel)
    {
        var part = path + ".part";
        int cuts = 0, damaged = 0;
        while (true)
        {
            try { await Pour(piece, part, before, cancel); }
            // The line was cut: a few times it goes on by itself.
            catch (Exception e) when (cuts < 4 && e is HttpRequestException { StatusCode: null or >= HttpStatusCode.InternalServerError } or HttpIOException or TimeoutException)
            {
                cuts++;
                await Task.Delay(TimeSpan.FromSeconds(cuts * 2), cancel);
                continue;
            }
            Tell(SpeechState.Checking.It, cancel);
            if (Checked(part, piece, cancel)) break;
            // Not what was published: thrown away, and once more from the beginning.
            File.Delete(part);
            if (++damaged == 2) throw new DamagedException();
        }
        cancel.ThrowIfCancellationRequested();
        File.Move(part, path, overwrite: true);
    }

    private void Tell(SpeechState now, CancellationToken cancel) => MainActor.Post(() => { if (!cancel.IsCancellationRequested) State = now; });

    private async Task Pour(Piece piece, string part, long before, CancellationToken cancel)
    {
        await using var file = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        if (file.Length > piece.Size) file.SetLength(0);
        var have = file.Length;
        if (have == piece.Size) return;
        using var ask = new HttpRequestMessage(HttpMethod.Get, Source + piece.Source);
        if (have > 0) ask.Headers.Range = new RangeHeaderValue(have, null);
        // Nothing for 30 seconds: as good as cut.
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        patience.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var answer = await Web.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, patience.Token);
            answer.EnsureSuccessStatusCode();
            // A server that begins again from the start says so.
            if (answer.StatusCode != HttpStatusCode.PartialContent || answer.Content.Headers.ContentRange?.From != have) { file.SetLength(0); have = 0; }
            file.Seek(have, SeekOrigin.Begin);
            await using var body = await answer.Content.ReadAsStreamAsync(patience.Token);
            var buffer = new byte[1 << 16];
            var told = -1;
            while (true)
            {
                patience.CancelAfter(TimeSpan.FromSeconds(30));
                var n = await body.ReadAsync(buffer, patience.Token);
                if (n == 0) break;
                have += n;
                await file.WriteAsync(buffer.AsMemory(0, n), patience.Token);
                // (More than was published is wrong anyway.)
                if (have > piece.Size) break;
                var now = (int)((before + have) * 100 / Size);
                if (now == told) continue;
                told = now;
                Tell(new SpeechState.Downloading(now / 100.0), cancel);
            }
            await file.FlushAsync(patience.Token);
            file.Flush(flushToDisk: true);
            if (have < piece.Size) throw new HttpRequestException("cut");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new TimeoutException(); }
    }

    /// <summary>The file is there and is exactly the one that was published.</summary>
    private static bool Checked(string path, Piece piece, CancellationToken cancel)
    {
        if (new FileInfo(path) is not { Exists: true } f || f.Length != piece.Size) return false;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        for (int n; (n = file.Read(buffer)) > 0;) { cancel.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, n); }
        return string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), piece.Sha256, StringComparison.Ordinal);
    }
}
