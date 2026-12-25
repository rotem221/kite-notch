using System.Text;

namespace Kitte.Core;

/// <summary>What Kitte tells its brain (the instructions with the memory, a request) is
/// not put on the command line, where any program on the PC could read it. It
/// goes in a file that only the user may open, deleted as soon as it was read.
/// (On Windows a file in the user's own folder is closed to other users by the
/// folder's permissions, which it inherits; elsewhere it is given mode 600.)</summary>
internal static class PrivatePrompt
{
    internal static string? Write(string text, string folder)
    {
        var place = Path.Combine(folder, "prompts");
        try
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(place);
            else Directory.CreateDirectory(place, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            // Left by a Kitte that was closed before its brain read them.
            foreach (var old in Directory.EnumerateFiles(place))
                if (File.GetLastWriteTimeUtc(old) is var made && (DateTime.UtcNow - made).TotalSeconds > 3600) Drop(old);
            var file = Path.Combine(place, Guid.NewGuid().ToString());
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(file, options)) stream.Write(Encoding.UTF8.GetBytes(text));
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The same flags, with the instructions in a file.</summary>
    internal static (IReadOnlyList<string> Arguments, string? File) Hidden(IReadOnlyList<string> arguments, string folder)
    {
        var i = arguments.ToList().IndexOf("--system-prompt");
        if (i < 0 || i + 1 >= arguments.Count || Write(arguments[i + 1], folder) is not { } file) return (arguments, null);
        var changed = arguments.ToList();
        changed[i] = "--system-prompt-file";
        changed[i + 1] = file;
        return (changed, file);
    }

    internal static void Drop(string? file)
    {
        if (file is null) return;
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next Write tries again
    }
}

/// <summary>True the first time only.</summary>
internal sealed class Once
{
    private int taken;
    public bool Take() => Interlocked.Exchange(ref taken, 1) == 0;
}
