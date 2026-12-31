using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Kitte.App;

/// <summary>What the user has selected, in any program: through UI Automation, and in the
/// few fields that do not tell it there, with one Ctrl+C after which the
/// clipboard is the user's again.</summary>
internal static class SelectedText
{
    /// <summary>What is selected in the element that has the keyboard (or, in a web page, in
    /// the page). Never from a password field. <c>Known</c> is false when the
    /// field cannot say. Off the main thread.</summary>
    public static (bool Known, TextSelection? Found) Read()
    {
        if (Uia.Focused() is not { } focused) return (true, null);
        if (focused.Cached.IsPassword || WindowLookup.FocusedIsSecure()) return (true, null);
        var type = focused.Cached.ControlType;
        var field = type == ControlType.Edit || type == ControlType.ComboBox || type == ControlType.Document && focused.Cached.FrameworkId is not ("Chrome" or "Gecko");
        var e = focused;
        // In a web page the text is marked in the page, not in the button that has the keyboard.
        for (var up = 0; up < 12 && e is not null; up++)
        {
            if (e.TryGetCurrentPattern(TextPattern.Pattern, out var p) && p is TextPattern t && t.SupportedTextSelection != SupportedTextSelection.None)
            {
                var ranges = t.GetSelection();
                // (Some four characters of UTF-16 for one the user sees, at most.)
                var text = ranges.Select(r => r.GetText(TextSelection.Longest * 4)).Where(s => s.Length > 0).Joined("\n");
                // Only dots: a password marked in a page.
                if (text.Length > 0 && text.Any(c => c is not ('•' or '●'))) return (true, TextSelection.From(text, Editable(e, field && up == 0, ranges[0])));
                if (field) return (true, null);
            }
            else if (field) break;
            e = TreeWalker.ControlViewWalker.GetParent(e, Uia.Request(TreeScope.Element));
        }
        // An editor of its own making (the class name is all it says).
        var own = focused.Cached.ClassName;
        return (!(field || own.Has("Scintilla") || own.Has("Edit") || own.Has("Memo")), null);
    }

    private static bool Editable(AutomationElement e, bool field, TextPatternRange range)
    {
        // What the text itself says goes first: a page can hold a part one can write in.
        if (range.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is bool readOnly) return !readOnly;
        if (!field || !e.Cached.IsEnabled) return false;
        return !e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) || p is not ValuePattern v || !v.Current.IsReadOnly;
    }

    /// <summary>What the focused one-line text field holds. Off the main thread.</summary>
    public static string? ReadField()
    {
        if (Uia.Focused() is not { } e || e.Cached.IsPassword) return null;
        var type = e.Cached.ControlType;
        if (type != ControlType.Edit && type != ControlType.ComboBox) return null;
        // A large field holds much more than what was typed, and may show it otherwise.
        if (Uia.Frame(e) is { Height: > 0 } f && f.Height > 60 * Native.UiScaleOf(Native.MonitorFromPoint(new() { X = (int)f.MidX, Y = (int)f.MidY }, 2))) return null;
        return Uia.Value(e);
    }

    /// <summary>In these Ctrl+C is not "copy": it stops what runs, or goes to another computer.</summary>
    private static readonly HashSet<string> NotThere = new(StringComparer.Ordinal)
    {
        "windowsterminal.exe", "windowsterminalpreview.exe", "conhost.exe", "openconsole.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wsl.exe", "bash.exe", "mintty.exe", "putty.exe", "kitty.exe",
        "alacritty.exe", "wezterm-gui.exe", "conemu64.exe", "conemu.exe", "hyper.exe", "tabby.exe", "mobaxterm.exe", "securecrt.exe", "mstsc.exe", "msrdc.exe", "vmconnect.exe", "vmware.exe", "virtualboxvm.exe",
    };

    /// <summary>The second way. Main thread.</summary>
    public static async Task<TextSelection?> ThroughClipboard(RunningApp app)
    {
        if (app.AppId is not { } id || NotThere.Contains(id) || Native.IsAboveKitte(app.ProcessIdentifier) || await WindowLookup.FocusedIsSecureNow()) return null;
        if (await UserClipboard.Keep() is not { } was) return null;
        // (That may have taken a moment: another window may have the keyboard by now.)
        if (FrontApp.Current?.ProcessIdentifier != app.ProcessIdentifier) return null;
        // With a key of the user's held it would be another shortcut.
        if (InputController.UserHolds(Modifiers.Shift | Modifiers.Control | Modifiers.Alt | Modifiers.Win)) return null;
        var before = UserClipboard.ChangeCount;
        // (Refused while a question of Windows' own has the screen.)
        try { InputController.PressCopy(); } catch (InputError) { return null; }
        for (var i = 0; i < 20 && UserClipboard.ChangeCount == before; i++) await MainActor.Sleep(0.02);
        if (UserClipboard.ChangeCount == before) return null; // nothing is selected
        await MainActor.Sleep(0.03);
        var text = await UserClipboard.Text();
        // Another program may be reading what was copied, and hold it: tried until it lets go.
        var copied = UserClipboard.ChangeCount;
        for (var i = 0; i < 10 && UserClipboard.ChangeCount == copied && !await UserClipboard.GiveBack(was); i++) await MainActor.Sleep(0.1);
        return TextSelection.From(text, editable: true);
    }
}

/// <summary>The clipboard, kept whole for the user while Kitte borrows it. Main thread.
/// (WPF's own <c>Clipboard</c> gives copies that live only as long as the
/// program that made them, and turns some formats into others.)</summary>
internal static class UserClipboard
{
    /// <summary>Everything that was on it, by format. Empty: nothing was.</summary>
    public sealed class Kept
    {
        internal readonly List<(uint Format, byte[]? Bytes, nint Picture)> Items = [];
        ~Kept() { foreach (var i in Items) if (i.Picture != 0) DeleteEnhMetaFile(i.Picture); }
    }

    private const uint UnicodeText = 13, EnhancedPicture = 14, Dib = 8;
    private const long Largest = 64L << 20;

    /// <summary>Goes up with every change, whoever made it.</summary>
    public static uint ChangeCount => GetClipboardSequenceNumber();

    /// <summary>Asking for it would hold Kitte up: the program that has the data hangs, or it
    /// is on another computer (a remote desktop brings it only when asked).</summary>
    private static bool IsFarAway
    {
        get
        {
            var owner = GetClipboardOwner();
            return owner != 0 && (Native.IsHungAppWindow(owner) || Native.PathOf(Native.PidOf(owner)) is { } path && System.IO.Path.GetFileName(path).Lower() is "rdpclip.exe" or "mstsc.exe" or "msrdc.exe");
        }
    }

    /// <summary>Null when it cannot be kept whole (too large, or it did not answer in time):
    /// then it is left alone.</summary>
    /// <param name="patient">There is no other way than the clipboard: more may be copied, and take longer.</param>
    public static async Task<Kept?> Keep(bool patient = false)
    {
        // Not on the main thread: the program that has the data makes it only now (a large part of a
        // table), and Windows waits for it without end.
        var kept = Task.Run(() => KeepNow(patient));
        return await Task.WhenAny(kept, Task.Delay(patient ? 3500 : 900)) == kept ? await kept : null;
    }

    private static unsafe Kept? KeepNow(bool patient)
    {
        if (IsFarAway) return null;
        if (!OpenClipboard(0)) return null; // (only to read: no window of its own is needed)
        try
        {
            var kept = new Kept();
            var until = Environment.TickCount64 + (patient ? 3000 : 600);
            long size = 0;
            for (var format = EnumClipboardFormats(0); format != 0; format = EnumClipboardFormats(format))
            {
                if (!CanKeep(format)) continue;
                if (Environment.TickCount64 > until) return null;
                var data = GetClipboardData(format);
                if (data == 0) continue;
                if (format == EnhancedPicture)
                {
                    if (CopyEnhMetaFileW(data, 0) is var picture and not 0) kept.Items.Add((format, null, picture));
                    continue;
                }
                var length = (long)GlobalSize(data);
                if (length == 0) continue;
                if ((size += length) > (patient ? Largest * 8 : Largest)) return null;
                var from = GlobalLock(data);
                if (from == null) continue;
                try { kept.Items.Add((format, new ReadOnlySpan<byte>(from, (int)length).ToArray(), 0)); }
                finally { GlobalUnlock(data); }
            }
            return kept;
        }
        finally { CloseClipboard(); }
    }

    /// <summary>What is plain memory. The others are drawing objects, which Windows makes
    /// again from the ones that are kept, or belong to the program that copied.</summary>
    private static bool CanKeep(uint format)
    {
        if (format is 2 /* bitmap */ or 3 /* old picture */ or 9 /* palette */ or (>= 0x80 and <= 0x8E) or (>= 0x200 and <= 0x3FF)) return false;
        if (format < 0xC000) return true;
        return Named(format) is not ("DataObject" or "Ole Private Data" or "OwnerLink" or "ObjectLink" or "Link Source" or "Embed Source" or "Native");
    }

    private static unsafe string Named(uint format)
    {
        var text = stackalloc char[128];
        return new string(text, 0, Math.Max(0, GetClipboardFormatNameW(format, text, 128)));
    }

    /// <summary>Kitte's text for one paste, marked so that Windows' clipboard history, the
    /// cloud and clipboard managers do not keep it. False when another program
    /// holds the clipboard.</summary>
    public static async Task<bool> Lend(string text) => await Replace(() =>
    {
        // Windows' own line ends, as when a person copies.
        Put(UnicodeText, MemoryMarshal.AsBytes((text.With("\r\n", "\n").With("\n", "\r\n") + "\0").AsSpan()));
        Mark();
    });

    public static Task<bool> GiveBack(Kept was) => Replace(() => Fill(was));

    /// <summary>The same at once, also for when Kitte quits.</summary>
    public static void GiveBackNow(Kept was)
    {
        for (var i = 0; i < 10; i++)
        {
            if (!Open()) { Thread.Sleep(10); continue; }
            try { if (EmptyClipboard()) Fill(was); }
            finally { CloseClipboard(); }
            return;
        }
    }

    private static void Fill(Kept was)
    {
        foreach (var (format, bytes, picture) in was.Items)
        {
            if (bytes is not null) Put(format, bytes);
            else if (CopyEnhMetaFileW(picture, 0) is var copy and not 0 && SetClipboardData(format, copy) == 0) DeleteEnhMetaFile(copy);
        }
        // It is in the history already, from when the user copied it.
        if (was.Items.Count > 0) Mark();
    }

    /// <summary>A picture the user asked to copy: it stays, whatever happens to Kitte.</summary>
    /// <param name="dib">A picture as programs of all ages take it: a header and its lines.</param>
    public static Task<bool> SetPicture(byte[] png, byte[] dib) => Replace(() =>
    {
        Put(RegisterClipboardFormatW("PNG"), png);
        Put(Dib, dib);
    });

    public static async Task<string?> Text()
    {
        for (var i = 0; i < 10; i++)
        {
            if (Open())
                try { return ReadText(); }
                finally { CloseClipboard(); }
            await MainActor.Sleep(0.01);
        }
        return null;
    }

    private static unsafe string? ReadText()
    {
        var data = GetClipboardData(UnicodeText);
        if (data == 0) return null;
        var from = (char*)GlobalLock(data);
        if (from == null) return null;
        try
        {
            var text = new ReadOnlySpan<char>(from, (int)((long)GlobalSize(data) / 2));
            var end = text.IndexOf('\0');
            return (end >= 0 ? text[..end] : text).ToString();
        }
        finally { GlobalUnlock(data); }
    }

    private static async Task<bool> Replace(Action fill)
    {
        // Another program (a clipboard manager, usually) may hold it for a moment.
        for (var i = 0; i < 15; i++)
        {
            if (Open())
            {
                try
                {
                    if (!EmptyClipboard()) return false;
                    fill();
                    return true;
                }
                finally { CloseClipboard(); }
            }
            await MainActor.Sleep(0.01);
        }
        return false;
    }

    private static bool Open() => OpenClipboard(HiddenWindow.Handle);

    private static void Mark()
    {
        Put(RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), [0]);
        Put(RegisterClipboardFormatW("CanIncludeInClipboardHistory"), [0, 0, 0, 0]);
        Put(RegisterClipboardFormatW("CanUploadToCloudClipboard"), [0, 0, 0, 0]);
        Put(RegisterClipboardFormatW("Clipboard Viewer Ignore"), [0]);
    }

    private static unsafe void Put(uint format, ReadOnlySpan<byte> bytes)
    {
        if (format == 0) return;
        var memory = GlobalAlloc(0x0002 /* GMEM_MOVEABLE */, (nuint)Math.Max(1, bytes.Length));
        if (memory == 0) return;
        var to = GlobalLock(memory);
        if (to == null) { GlobalFree(memory); return; }
        bytes.CopyTo(new Span<byte>(to, bytes.Length));
        GlobalUnlock(memory);
        // From here on it belongs to Windows, unless it was refused.
        if (SetClipboardData(format, memory) == 0) GlobalFree(memory);
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint EnumClipboardFormats(uint after);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern unsafe int GetClipboardFormatNameW(uint format, char* name, int size);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern unsafe void* GlobalLock(nint memory);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nuint GlobalSize(nint memory);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CopyEnhMetaFileW(nint picture, nint file);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteEnhMetaFile(nint picture);
}
