namespace Kitte.Core;

/// <summary>Who asked Kitte to quit. On the Mac the system closes Kitte after the screen
/// permission; Windows has no such moment. What it does have is an installer
/// (a new version of Kitte, or of something Kitte uses) that asks programs to
/// close for a moment: Kitte then comes back by itself. When a person quits it,
/// signs out or shuts the PC down, it stays closed.</summary>
public static class QuitRequest
{
    /// <summary>In <paramref name="reason"/>: an installer needs a file Kitte holds (<c>ENDSESSION_CLOSEAPP</c>).</summary>
    public const uint CloseApp = 0x1;
    /// <summary>The user signs out (<c>ENDSESSION_LOGOFF</c>).</summary>
    public const uint SignOut = 0x80000000;

    /// <summary><paramref name="reason"/>: what came with Windows' request to end (the
    /// <c>lParam</c> of <c>WM_QUERYENDSESSION</c>; 0 for a shutdown), null when Kitte quits itself.</summary>
    public static bool ComesBack(uint? reason) => reason is { } r && (r & CloseApp) != 0 && (r & SignOut) == 0;
}
