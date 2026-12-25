namespace Kitte.Core.Support;

/// <summary>The one thread the agent loop, the app's state and the windows
/// live on (the dispatcher thread in the app, a small pump in the tests).
/// Code written for Swift's main actor runs here and needs no locks; an
/// <c>await</c> comes back here by itself, so main-actor code never uses
/// <c>ConfigureAwait(false)</c>.</summary>
public static class MainActor
{
    private static SynchronizationContext? context;

    /// <summary>Called once, on the main thread, when the program starts.</summary>
    public static void Adopt(SynchronizationContext main) => context = main;

    private static SynchronizationContext Context =>
        context ?? SynchronizationContext.Current ?? throw new InvalidOperationException("MainActor.Adopt was not called");

    /// <summary>Runs <paramref name="work"/> on the main thread, later (what a
    /// Swift <c>Task { … }</c> does: never inside the current call).</summary>
    public static Task Start(Func<Task> work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.Post(async _ =>
        {
            try { await work(); done.SetResult(); }
            catch (OperationCanceledException) { done.TrySetCanceled(); }
            catch (Exception e) { Failed?.Invoke(e); done.TrySetException(e); _ = done.Task.Exception; }
        }, null);
        return done.Task;
    }

    public static Task<T> Start<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.Post(async _ =>
        {
            try { done.SetResult(await work()); }
            catch (OperationCanceledException) { done.TrySetCanceled(); }
            catch (Exception e) { Failed?.Invoke(e); done.TrySetException(e); _ = done.Task.Exception; }
        }, null);
        return done.Task;
    }

    /// <summary>Runs a plain piece of work on the main thread, later. From any thread.</summary>
    public static void Post(Action work) => Context.Post(_ =>
    {
        try { work(); }
        // (Nobody listens in a test: there it is seen at once.)
        catch (Exception e) when (Failed is not null) { Failed(e); }
    }, null);

    /// <summary>A piece of work started here failed and nobody waits for it.</summary>
    public static event Action<Exception>? Failed;

    /// <summary>Something failed on a thread of its own, where an error would end the whole
    /// program: it is told, and the thread goes on or ends.</summary>
    public static void Report(Exception e) => Failed?.Invoke(e);

    /// <summary>Waits without an error when it is cancelled (Swift's
    /// <c>try? await Task.sleep</c>). True when the whole time passed.</summary>
    public static async Task<bool> Sleep(double seconds, CancellationToken cancel = default)
    {
        if (seconds <= 0) { await Task.Yield(); return !cancel.IsCancellationRequested; }
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), cancel); return true; }
        catch (OperationCanceledException) { return false; }
    }
}

/// <summary>A main-actor job that can be cancelled: a Swift <c>Task</c> kept in a variable.</summary>
public sealed class Job
{
    private readonly CancellationTokenSource source = new();
    public Task Done { get; }
    public bool IsCancelled => source.IsCancellationRequested;

    private Job(Func<CancellationToken, Task> work) => Done = MainActor.Start(() => work(source.Token));

    public static Job Start(Func<CancellationToken, Task> work) => new(work);
    /// <summary>Runs <paramref name="work"/> after <paramref name="seconds"/>, unless cancelled first.</summary>
    public static Job After(double seconds, Action work) => new(async cancel =>
    {
        if (await MainActor.Sleep(seconds, cancel) && !cancel.IsCancellationRequested) work();
    });
    public void Cancel() => source.Cancel();
}
