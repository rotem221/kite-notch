using System.Reflection;
using System.Runtime.CompilerServices;

namespace Kitte.Tests;

/// <summary>C# gives every record a text with all its public properties, also those that
/// are worked out. One that gives its own type back never ends: the stack fills up and
/// Windows closes the program. A rectangle did that once, in the middle of a task.</summary>
public sealed class RecordTextTests
{
    [Test] public void ARectangleHasAText()
    {
        Same(new CGRect(1.5, 2, 30, 40).ToString(), "(1.5, 2, 30, 40)");
        Expect($"{new CGRect(0, 0, 1, 1)} {CGRect.Null} {new { Place = CGRect.Zero }}".Length > 0);
    }

    [Test] public void NoTextOfARecordGoesRoundWithoutEnd()
    {
        var types = typeof(CGRect).Assembly.GetTypes();
        var rounds = types.Where(Written).Where(t => Reaches(t, t, types, [])).Select(t => t.Name).Order(StringComparer.Ordinal).ToList();
        Same(rounds.Joined(", "), "");
    }

    /// <summary>Its text is the one that C# makes.</summary>
    private static bool Written(Type t) =>
        t.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is not null
        && t.GetMethod("ToString", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, [])?.IsDefined(typeof(CompilerGeneratedAttribute)) == true;

    private static bool Reaches(Type from, Type to, Type[] all, HashSet<Type> seen)
    {
        if (!seen.Add(from)) return false;
        // (Only what is worked out can go round: what is held was made before its holder. A list tells only its name, and ValueList what it holds.)
        var told = from.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(p => p.CanRead && p.GetIndexParameters().Length == 0).Select(p => p.PropertyType)
            .Concat(from.GetFields(BindingFlags.Instance | BindingFlags.Public).Select(f => f.FieldType))
            .SelectMany(t => t.IsGenericType ? t.GetGenericArguments().Append(t) : [t]).ToHashSet();
        foreach (var next in all.Where(t => Written(t) && told.Any(p => p.IsAssignableFrom(t) && p != typeof(object))))
            if (next == to || Reaches(next, to, all, seen)) return true;
        return false;
    }
}
