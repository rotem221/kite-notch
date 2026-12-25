using System.Reflection;
using System.Runtime.CompilerServices;

namespace Kitte.Tests.Support;

/// <summary>Marks a test: a public method without parameters, plain or async.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute(string? name = null) : Attribute { public string? Name => name; }

/// <summary>Marks a suite whose tests send real requests to the brains; they
/// run only with KITTE_LIVE=1 (or with the variable named here).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class LiveAttribute(string variable = "KITTE_LIVE") : Attribute { public string Variable => variable; }

public sealed class RequirementFailed(string what) : Exception(what);

public static class Check
{
    internal static readonly List<string> Problems = [];

    /// <summary>Swift's <c>#expect</c>: notes a problem and goes on.</summary>
    public static void Expect(bool holds, string? note = null, [CallerArgumentExpression(nameof(holds))] string what = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!holds) Problems.Add($"{Path.GetFileName(file)}:{line}  {what}{(note is null ? "" : "  — " + note)}");
    }

    /// <summary>The same for two values, showing both.</summary>
    public static void Same<T>(T got, T wanted, string? note = null, [CallerArgumentExpression(nameof(got))] string what = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var equal = got is not string && got is System.Collections.IEnumerable a && wanted is System.Collections.IEnumerable b
            ? a.Cast<object?>().SequenceEqual(b.Cast<object?>()) : EqualityComparer<T>.Default.Equals(got, wanted);
        if (!equal) Problems.Add($"{Path.GetFileName(file)}:{line}  {what}: got {Show(got)}, wanted {Show(wanted)}{(note is null ? "" : "  — " + note)}");
    }

    private static string Show(object? v) => v switch
    {
        null => "null",
        string s => "\"" + s + "\"",
        System.Collections.IEnumerable e => "[" + string.Join(", ", e.Cast<object?>().Select(Show)) + "]",
        _ => v.ToString() ?? "",
    };

    /// <summary>Swift's <c>#require</c>: the value, or the test ends here.</summary>
    public static T Require<T>(T? value, [CallerArgumentExpression(nameof(value))] string what = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : class =>
        value ?? throw new RequirementFailed($"{Path.GetFileName(file)}:{line}  {what} is null");
    public static T Require<T>(T? value, [CallerArgumentExpression(nameof(value))] string what = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct =>
        value ?? throw new RequirementFailed($"{Path.GetFileName(file)}:{line}  {what} is null");

    public static void Fail(string note, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) => Problems.Add($"{Path.GetFileName(file)}:{line}  {note}");

    /// <summary>True when the work throws this kind of error.</summary>
    public static bool Throws<TError>(Action work) where TError : Exception { try { work(); return false; } catch (TError) { return true; } }
}

/// <summary>A main thread for the tests: everything posted runs here, in order.</summary>
internal sealed class Pump : SynchronizationContext
{
    private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> queue = [];
    public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));
    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    public void RunUntil(Task task, TimeSpan limit)
    {
        _ = task.ContinueWith(_ => queue.Add((_ => { }, null)), TaskScheduler.Default);
        var end = DateTime.UtcNow + limit;
        while (!task.IsCompleted)
        {
            var left = end - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !queue.TryTake(out var next, left)) throw new TimeoutException($"took longer than {limit.TotalSeconds:0} s");
            next.Item1(next.Item2);
        }
        task.GetAwaiter().GetResult();
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        // --each: a line for every test.
        var each = args.Contains("--each");
        args = [.. args.Where(a => a != "--each")];
        var pump = new Pump();
        SynchronizationContext.SetSynchronizationContext(pump);
        MainActor.Adopt(pump);
        int passed = 0, skipped = 0;
        var failed = new List<string>();
        var began = DateTime.UtcNow;
        foreach (var type in Assembly.GetExecutingAssembly().GetTypes().Where(t => t.IsClass).OrderBy(t => t.Name, StringComparer.Ordinal))
            foreach (var test in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (test.GetCustomAttribute<TestAttribute>() is null) continue;
                var name = type.Name + "." + test.Name;
                if (args.Length > 0 && !args.Any(a => name.Contains(a, StringComparison.OrdinalIgnoreCase))) continue;
                var needs = test.GetCustomAttribute<LiveAttribute>() ?? type.GetCustomAttribute<LiveAttribute>();
                var live = needs is not null;
                if (live && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(needs!.Variable))) { skipped++; if (each) Console.WriteLine("skip " + name); continue; }
                Check.Problems.Clear();
                // Every test starts as a fresh Kitte does: in Hebrew.
                Languages.Current = AppLanguage.Hebrew;
                try
                {
                    // Each test has its own object, as in Swift Testing.
                    var target = test.IsStatic ? null : Activator.CreateInstance(type);
                    if (test.Invoke(target, null) is Task task) pump.RunUntil(task, TimeSpan.FromSeconds(live ? 600 : 60));
                    (target as IDisposable)?.Dispose();
                }
                catch (Exception e)
                {
                    var real = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
                    Check.Problems.Add(real is RequirementFailed ? real.Message : real.ToString());
                }
                if (each) Console.WriteLine((Check.Problems.Count == 0 ? "ok " : "FAIL ") + name);
                if (Check.Problems.Count == 0) passed++;
                else failed.Add(name + "\n    " + string.Join("\n    ", Check.Problems));
            }
        foreach (var f in failed) Console.WriteLine("✗ " + f);
        Console.WriteLine($"{passed} passed, {failed.Count} failed, {skipped} skipped, {(DateTime.UtcNow - began).TotalSeconds:0.0} s");
        return failed.Count == 0 ? 0 : 1;
    }
}
