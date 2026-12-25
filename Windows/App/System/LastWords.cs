using System.IO;
using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>What .NET says when it ends Kitte (a stack that is full, an error inside .NET
/// itself). It tells which calls it was in, but only to a window with text, and Kitte has
/// none: so it goes to a small file, and at the next start the log gets the places from it.</summary>
internal static class LastWords
{
    private static string Place => Path.Combine(Path.GetDirectoryName(VoiceLog.Url)!, "last-words.txt");

    /// <summary>Those of the run before this one (names of places in the program, and nothing
    /// that an error may quote); the file is gone after it.</summary>
    public static string? Take()
    {
        try
        {
            if (new FileInfo(Place) is not { Exists: true } file) return null;
            var text = "";
            if (file.Length > 0)
            {
                using var reader = new StreamReader(Place);
                var start = new char[200_000];
                text = new string(start, 0, reader.ReadBlock(start, 0, start.Length));
            }
            file.Delete();
            return Mishaps.LastWords(text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>From now on they are kept. (.NET writes them through C's own "stderr", so that is what
    /// is led to the file. "N": the programs that Kitte starts do not get it.)</summary>
    public static void Keep()
    {
        try { if (Reopen(Place, "wN", Stream(2)) == 0) VoiceLog.Write("last words are not kept"); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { VoiceLog.Write("last words are not kept"); }
    }

    [DllImport("ucrtbase.dll", EntryPoint = "__acrt_iob_func", CallingConvention = CallingConvention.Cdecl)] private static extern nint Stream(uint which);
    [DllImport("ucrtbase.dll", EntryPoint = "_wfreopen", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] private static extern nint Reopen(string path, string how, nint stream);
}
