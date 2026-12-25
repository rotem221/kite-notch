using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Kitte.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ConfirmationMode>))]
public enum ConfirmationMode
{
    /// <summary>Every input action waits for the user's approval.</summary>
    [JsonStringEnumMemberName("everyAction")] EveryAction,
    /// <summary>Risky actions, sensitive apps and model-requested checks wait for approval.</summary>
    [JsonStringEnumMemberName("riskyOnly")] RiskyOnly,
    /// <summary>Only dangerous actions and model-requested checks wait for approval.</summary>
    [JsonStringEnumMemberName("autonomous")] Autonomous,
    /// <summary>Nothing waits for approval. Blocked apps stay blocked. Only the
    /// user turns this on, in Settings, after a warning.</summary>
    [JsonStringEnumMemberName("open")] Open,
}

public enum RiskLevel { None = 0, Sensitive = 1, Dangerous = 2 }

public sealed record RiskAssessment
{
    public RiskLevel Level { get; set; }
    public ValueList<string> Reasons { get; set; }
    public bool Blocked { get; set; }

    public RiskAssessment(RiskLevel level = RiskLevel.None, ValueList<string>? reasons = null, bool blocked = false)
    {
        Level = level;
        Reasons = reasons ?? [];
        Blocked = blocked;
    }

    internal void Raise(RiskLevel l, string reason)
    {
        if (l > Level) Level = l;
        Reasons = Reasons.Adding(reason);
    }
}

/// <summary>What the app knows about where input will land.</summary>
public sealed record RiskContext
{
    /// <summary>The program's file name in lower case, or "desktop" / "taskbar".</summary>
    public string? FrontmostAppId { get; set; }
    public string? FrontmostAppName { get; set; }
    /// <summary>The name of the button or link under a click (from UI Automation), if known.</summary>
    public string? TargetLabel { get; set; }
    /// <summary>The text goes in with one Ctrl+V: its line breaks are not Enter.</summary>
    public bool Pasting { get; set; }
    /// <summary>The user already let Kitte work in this sensitive app, for this task.</summary>
    public bool Admitted { get; set; }
    /// <summary>The user just approved this very thing when the model asked.</summary>
    public bool Agreed { get; set; }
    /// <summary>A question that only the user answers ("Allow", "Approve") was on the
    /// screen when the model last looked.</summary>
    public bool QuestionShown { get; set; }
    /// <summary>Settings shows a page of permissions or protection.</summary>
    public bool SecurityPane { get; set; }
    /// <summary>The click lands on a switch there.</summary>
    public bool OnSwitch { get; set; }
    /// <summary>The title and the class of the window input lands in, if known. Only on
    /// Windows: the Run box and Credential Manager belong to File Explorer's
    /// program, and nothing else tells them from a file window.</summary>
    public string? WindowTitle { get; set; }
    public string? WindowClass { get; set; }

    public RiskContext(string? frontmostAppId = null, string? frontmostAppName = null, string? targetLabel = null)
    {
        FrontmostAppId = frontmostAppId;
        FrontmostAppName = frontmostAppName;
        TargetLabel = targetLabel;
    }
}

[JsonConverter(typeof(SafetyPolicyJson))]
public sealed partial record SafetyPolicy
{
    public ConfirmationMode Mode { get; set; }
    /// <summary>Apps Kitte asks about before it starts to work in them, once in a task
    /// (in <c>RiskyOnly</c> mode). After that only what matters asks: sending,
    /// deleting, paying, permissions, running a command.</summary>
    public ValueList<string> SensitiveApps { get; set; }
    /// <summary>Apps the agent must never act in.</summary>
    public ValueList<string> BlockedApps { get; set; }
    /// <summary>Everyday edits (save, close a tab, undo, cut) go ahead without
    /// asking. The user can turn this off in Settings.</summary>
    public bool EverydayWithoutAsking { get; set; }

    public SafetyPolicy(ConfirmationMode mode = ConfirmationMode.RiskyOnly, ValueList<string>? sensitiveApps = null, ValueList<string>? blockedApps = null, bool everydayWithoutAsking = true)
    {
        Mode = mode;
        SensitiveApps = sensitiveApps ?? DefaultSensitiveApps;
        BlockedApps = blockedApps ?? DefaultBlockedApps;
        EverydayWithoutAsking = everydayWithoutAsking;
    }

    /// <summary>Shortcuts of everyday editing: asked about only when the user
    /// wants that. (Ctrl+Shift+W is not one of them: in a browser it closes the
    /// window with all its tabs.)</summary>
    internal static readonly IReadOnlySet<string> EverydayShortcuts = new HashSet<string>(StringComparer.Ordinal)
        { "ctrl+s", "ctrl+shift+s", "ctrl+w", "ctrl+f4", "ctrl+z", "ctrl+x" };

    public static readonly ValueList<string> DefaultSensitiveApps =
    [
        // Settings, and the tools that change the computer itself.
        "systemsettings.exe", "securityhealthui.exe", "sechealthui.exe", "control.exe", "regedit.exe", "mmc.exe", "taskmgr.exe", "msconfig.exe",
        // Terminals and script editors.
        "windowsterminal.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "powershell_ise.exe", "conhost.exe", "openconsole.exe",
        "windowsterminalpreview.exe", "wsl.exe", "bash.exe", "wezterm-gui.exe", "alacritty.exe", "mintty.exe", "warp.exe", "putty.exe",
        // Mail, and the phone's messages.
        "outlook.exe", "olk.exe", "hxoutlook.exe", "phoneexperiencehost.exe",
    ];

    public static readonly ValueList<string> DefaultBlockedApps =
    [
        "1password.exe", "bitwarden.exe", "lastpass.exe", "keepass.exe", "keepassxc.exe", "dashlane.exe", "nordpass.exe",
    ];

    /// <summary>Chat apps where Enter sends the message.</summary>
    internal static readonly IReadOnlySet<string> ChatApps = new HashSet<string>(StringComparer.Ordinal)
    {
        "whatsapp.exe", "whatsapp.root.exe", "telegram.exe", "slack.exe", "discord.exe", "signal.exe",
        "ms-teams.exe", "teams.exe", "messenger.exe", "phoneexperiencehost.exe",
    };

    internal static readonly IReadOnlySet<string> TerminalApps = new HashSet<string>(StringComparer.Ordinal)
    {
        "windowsterminal.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "powershell_ise.exe", "conhost.exe", "openconsole.exe",
        "windowsterminalpreview.exe", "wsl.exe", "bash.exe", "wezterm-gui.exe", "alacritty.exe", "mintty.exe", "warp.exe", "putty.exe",
        "kitty.exe", "conemu.exe", "conemu64.exe", "hyper.exe", "tabby.exe", "mobaxterm.exe", "securecrt.exe",
    };

    /// <summary>The system's own password, Windows Hello, administrator ("do you
    /// want to allow this app…") and SmartScreen windows, and the lock screen.
    /// Only the user answers them, whatever the settings say. (The app picker,
    /// pickerhost.exe, is an ordinary window.)</summary>
    public static readonly IReadOnlySet<string> SystemGuardApps = new HashSet<string>(StringComparer.Ordinal)
    {
        "consent.exe", "credentialuibroker.exe", "logonui.exe", "lockapp.exe", "securityhealthhost.exe", "smartscreen.exe",
        CredentialManager,
    };

    /// <summary>Windows Credential Manager, where saved passwords and Kitte's own API key
    /// are (what Keychain Access is on a Mac). It is a page inside File Explorer's
    /// program, so it has a name of its own here, given by the window's title.</summary>
    public const string CredentialManager = "credentialmanager";

    [GeneratedRegex(@"^\s*(windows )?(credential manager|credentials manager|manage (windows|web) credentials|windows credentials|web credentials|מנהל (ה)?אישורים|(נהל|ניהול) אישורי .*|אישורי windows|אישורי אינטרנט)\s*(…|\.\.\.)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialsByName();
    [GeneratedRegex(@"microsoft\.credentialmanager|\bkeymgr\.(dll|cpl)|\bcmdkey(\.exe)?\s*(/|$)|\bvaultcmd\b|\bcredwiz\b|\b(get|find|new|remove)-storedcredential\b|\bcred(read|enumerate)[aw]?\b|\bpasswordvault\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialsByCommand();
    [GeneratedRegex(@"\bsk-(ant|proj|svcacct|admin|or|live)-?[A-Za-z0-9_\-]{8,}|\bsk-[A-Za-z0-9]{20,}", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKey();

    /// <summary>These words open or read Windows Credential Manager: its name alone (a
    /// search, a button, an app to open), or a command that gets there.</summary>
    public static bool ReachesCredentials(string text) => CredentialsByName().IsMatch(text) || CredentialsByCommand().IsMatch(text);

    /// <summary>A brain's API key is in this text.</summary>
    public static bool HoldsKey(string text) => ApiKey().IsMatch(text);

    /// <summary>The text as it may be shown, said or sent on: an API key in it is left out.</summary>
    public static string WithoutKeys(string text) => ApiKey().Replace(text, "[API key left out]");

    private static bool IsGuard(RiskContext ctx) =>
        ctx.FrontmostAppId is { } id && SystemGuardApps.Contains(id) || ctx.FrontmostAppName is { } name && CredentialsByName().IsMatch(name)
        // (Not a page of that name in a browser.)
        || ctx.FrontmostAppId is "explorer.exe" or "control.exe" && ctx.WindowTitle is { } title && CredentialsByName().IsMatch(title);

    /// <summary>AI agent apps: their windows can hold permission prompts for other
    /// agents: those, and every message sent there, always ask.</summary>
    public static readonly IReadOnlySet<string> AgentApps = new HashSet<string>(StringComparer.Ordinal) { "claude.exe", "chatgpt.exe", "codex.exe", "cursor.exe", "copilot.exe" };

    /// <summary>The Run box (Win+R): a line that runs a command, so it counts as a terminal.
    /// It belongs to File Explorer's program, so it has a name of its own here.</summary>
    public const string RunBox = "runbox";

    /// <summary>Where input lands, as the rules name it: the app's id, or <c>RunBox</c>.</summary>
    internal static string? Place(RiskContext ctx) =>
        ctx is { FrontmostAppId: "explorer.exe", WindowClass: null or "#32770", WindowTitle: { } title } && title.Trim() is "Run" or "הפעלה" ? RunBox : ctx.FrontmostAppId;
    internal static bool IsTerminal(RiskContext ctx) => Place(ctx) is { } id && (id == RunBox || TerminalApps.Contains(id));

    /// <summary>File windows, the desktop and the taskbar: together what Finder is on a Mac.</summary>
    internal static readonly IReadOnlySet<string> FileApps = new HashSet<string>(StringComparer.Ordinal) { "explorer.exe", "desktop", "taskbar" };

    public bool IsSensitive(RiskContext ctx) =>
        Place(ctx) is { } id && (id == RunBox || SensitiveApps.Contains(id) || AgentApps.Contains(id));

    public bool IsBlocked(RiskContext ctx) =>
        IsGuard(ctx) || ctx.FrontmostAppId is { } id && BlockedApps.Contains(id);

    /// <summary>Classifies one action. Pure and deterministic, so it is unit-tested.</summary>
    public RiskAssessment Assess(ComputerAction action, RiskContext context)
    {
        var r = new RiskAssessment();
        if (!action.IsInput) return r;
        var id = context.FrontmostAppId;
        var appName = context.FrontmostAppName ?? id ?? Say("האפליקציה", "the app");

        if (IsGuard(context))
        {
            r.Blocked = true;
            r.Raise(RiskLevel.Dangerous, Say("חלון סיסמה או הרשאה של המערכת – רק אתה עונה עליו", "A system password or permission window: only you answer it"));
            return r;
        }
        if (IsBlocked(context))
        {
            r.Blocked = true;
            r.Raise(RiskLevel.Dangerous, Say($"{appName} חסומה לפעולות של העוזר", $"{appName} is blocked for Kitte"));
            return r;
        }
        if (IsSensitive(context) && !IsHarmlessInFinder(action, context))
        {
            if (!context.Admitted) r.Raise(RiskLevel.Sensitive, EntryReason(context));
            if (!context.Agreed && GuardedStep(action, context) is { } guarded) r.Raise(RiskLevel.Sensitive, guarded);
        }

        switch (action)
        {
            case ComputerAction.Click:
                if (context.TargetLabel is { } opens && ReachesCredentials(opens)) Refuse(r, CredentialsReason);
                if (context.TargetLabel is { } label && CommitReason(label) is { } commits) r.Raise(RiskLevel.Sensitive, commits);
                break;
            case ComputerAction.Key { Combo: var combo }:
                AssessKeys(combo, context, appName, r);
                break;
            case ComputerAction.HoldKey { Combo: var combo }:
                AssessKeys(combo, context, appName, r);
                break;
            case ComputerAction.Type { Value: var text }:
                if (ReachesCredentials(text)) Refuse(r, CredentialsReason);
                if (HoldsKey(text)) Refuse(r, Say("הטקסט מכיל מפתח API, ואותו רק אתה מקליד", "The text holds an API key: only you type it"));
                foreach (var (pattern, reason) in DangerousTextPatterns)
                    if (pattern.IsMatch(text)) r.Raise(RiskLevel.Dangerous, reason);
                if (CardNumber().IsMatch(text))
                    r.Raise(RiskLevel.Dangerous, Say("הטקסט נראה כמו מספר כרטיס אשראי", "The text looks like a credit card number"));
                // Every line break is typed as Enter.
                var hasReturn = HasNewline(text);
                if (hasReturn && IsTerminal(context))
                    r.Raise(RiskLevel.Dangerous, Say("הקלדה עם Enter במסוף מריצה פקודה", "Typing with Enter in a terminal runs a command"));
                if (hasReturn && !context.Pasting && !context.Agreed && id is not null && ChatApps.Contains(id))
                    r.Raise(RiskLevel.Sensitive, Say($"הקלדה עם Enter ב־{appName} שולחת את ההודעה", $"Typing with Enter in {appName} sends the message"));
                break;
        }
        return r;
    }

    /// <summary>Why the way to the saved passwords is closed.</summary>
    public static string CredentialsReason => Say("מנהל האישורים שומר סיסמאות ומפתחות, ורק אתה נכנס אליו", "Credential Manager keeps passwords and keys: only you go there");

    private static void Refuse(RiskAssessment r, string reason)
    {
        r.Blocked = true;
        r.Raise(RiskLevel.Dangerous, reason);
    }

    private void AssessKeys(KeyCombo combo, RiskContext context, string appName, RiskAssessment r)
    {
        var id = context.FrontmostAppId;
        var sig = Signature(combo);
        if (DangerousShortcuts.TryGetValue(sig, out var dangerous)) r.Raise(RiskLevel.Dangerous, dangerous);
        // Alone, Delete deletes a letter; in a file window it deletes the file.
        else if (id is ("explorer.exe" or "desktop") && sig is ("delete" or "ctrl+d"))
            r.Raise(RiskLevel.Dangerous, Say("Delete מעביר את הקבצים המסומנים לסל המיחזור", "Delete moves the selected files to the Recycle Bin"));
        else if (SensitiveShortcuts.TryGetValue(sig, out var sensitive) && !(EverydayWithoutAsking && EverydayShortcuts.Contains(sig))
            && !(context.Agreed && sig == "ctrl+return"))
            r.Raise(RiskLevel.Sensitive, sensitive);
        var isReturn = combo.CanonicalName == "return";
        if (combo.Modifiers == default && isReturn && IsTerminal(context))
            r.Raise(RiskLevel.Dangerous, Say("Enter במסוף מריץ פקודה", "Enter in a terminal runs a command"));
        if (isReturn && (combo.Modifiers & Modifiers.Shift) == 0 && !context.Agreed && id is not null && ChatApps.Contains(id))
            r.Raise(RiskLevel.Sensitive, Say($"Enter ב־{appName} שולח את ההודעה", $"Enter in {appName} sends the message"));
    }

    // Sensitive apps

    internal static string EntryReason(RiskContext ctx)
    {
        var name = NameOf(ctx);
        return Say($"{name} מוגדרת כאפליקציה רגישה", $"{name} is set as a sensitive app");
    }
    /// <summary>The app's name for people. (The Run box: not "File Explorer".)</summary>
    internal static string NameOf(RiskContext ctx) =>
        Place(ctx) == RunBox ? Say("חלון ההפעלה", "the Run box") : ctx.FrontmostAppName ?? ctx.FrontmostAppId ?? Say("האפליקציה", "the app");

    /// <summary>Mail: these keys send there, or delete the message.</summary>
    internal static readonly IReadOnlySet<string> MailApps = new HashSet<string>(StringComparer.Ordinal) { "outlook.exe", "olk.exe", "hxoutlook.exe" };

    /// <summary>Sensitive apps where Enter is a line, a search or a name, and sends
    /// nothing. (Terminals and chat apps have their own rule.)</summary>
    internal static readonly IReadOnlySet<string> PlainReturn = new HashSet<string>(StringComparer.Ordinal)
        { "outlook.exe", "olk.exe", "hxoutlook.exe", "systemsettings.exe", "powershell_ise.exe", "explorer.exe", "desktop", "taskbar" };

    /// <summary>What still asks in a sensitive app the user let Kitte work in.</summary>
    internal static string? GuardedStep(ComputerAction action, RiskContext context)
    {
        if (Place(context) is not { } id) return null;
        var name = NameOf(context);
        bool agent = AgentApps.Contains(id), terminal = IsTerminal(context);
        var returnSends = !PlainReturn.Contains(id) && !terminal && !ChatApps.Contains(id);
        string Answers() => Say($"ב־{name} מחכה שאלה, והתשובה עליה שלך", $"{name} is waiting for an answer that is yours to give");
        switch (action)
        {
            case ComputerAction.Click { Button: var button }:
                if (context.SecurityPane && context.OnSwitch) return SecurityReason;
                // (A right click pastes at once in the old console, and in Windows Terminal when set so.)
                if (terminal && button != MouseButton.Left) return PasteReason(name);
                if (context.TargetLabel is not { } label) return agent && context.QuestionShown ? Answers() : null;
                if (terminal && IsPaste(label)) return PasteReason(name);
                return CommitReason(label) is null ? GuardedLabel(label) : null;
            case ComputerAction.Key { Combo: var combo }: return GuardedKeys(combo);
            case ComputerAction.HoldKey { Combo: var combo }: return GuardedKeys(combo);
            case ComputerAction.Type { Value: var text }:
                if (terminal && AnswersInTerminal(text)) return TerminalAnswer;
                if (HasNewline(text) && !context.Pasting && returnSends)
                    return Say($"הקלדה עם Enter ב־{name} עלולה לשלוח או לאשר", $"Typing with Enter in {name} may send or confirm");
                return agent && context.QuestionShown && text.CharCount() <= 3 ? Answers() : null;
            default: return null;
        }

        string? GuardedKeys(KeyCombo combo)
        {
            var (sig, key) = (Signature(combo), combo.CanonicalName);
            var plain = combo.Modifiers == Modifiers.None;
            if (key == "return" && (combo.Modifiers & Modifiers.Shift) == 0 && returnSends && sig != "ctrl+return")
                return agent ? Say($"Enter ב־{name} שולח או מאשר", $"Enter in {name} sends or approves")
                    : Say($"Enter ב־{name} עלול לשלוח או לאשר", $"Enter in {name} may send or confirm");
            if (MailApps.Contains(id))
            {
                if (sig == "alt+s") return Say("Alt+S שולח את המייל", "Alt+S sends the email");
                if (DeletesMail(sig)) return Say($"מחיקה ב־{name} עלולה למחוק את ההודעה", $"Delete in {name} may delete the message");
            }
            if (id == "powershell_ise.exe" && RunsScript(sig)) return Say("F5 ו־F8 מריצים את הסקריפט", "F5 and F8 run the script");
            // A deleted key or device there does not come back.
            if (id is "regedit.exe" or "mmc.exe" && sig == "delete") return Say($"Delete ב־{name} מוחק דברים של Windows", $"Delete in {name} deletes parts of Windows");
            if (context.SecurityPane && key is "space" or " ") return SecurityReason;
            if (terminal)
            {
                if (sig is "ctrl+v" or "ctrl+shift+v" or "shift+insert" or "shift+ins") return PasteReason(name);
                if (key == "return" && !plain || sig is "ctrl+j" or "ctrl+m" or "ctrl+o")
                    return Say("הקיצור הזה מריץ פקודה במסוף", "This shortcut runs a command in a terminal");
                // (Also a digit of the number pad.)
                if (plain && (combo.KeyCode is >= 0x60 and <= 0x69 || key is not null && AnswersInTerminal(key))) return TerminalAnswer;
            }
            // "1", "y", Space, Tab: a question can be answered by any of them.
            return agent && context.QuestionShown && key != "escape" ? Answers() : null;
        }
    }

    private static bool DeletesMail(string sig) => sig is "delete" or "backspace" or "ctrl+d";
    private static bool RunsScript(string sig) => sig is "f5" or "f8";

    internal static string SecurityReason => Say("משנה הרשאה או הגנה של Windows", "Changes a permission or a protection of Windows");
    internal static string TerminalAnswer => Say("עלול לענות על שאלה שמחכה במסוף", "May answer a question waiting in the terminal");
    internal static string PasteReason(string name) => Say($"הדבקה ב־{name} עלולה להריץ פקודה", $"Pasting in {name} may run a command");

    [GeneratedRegex(@"^(paste|הדבק)", RegexOptions.CultureInvariant)] private static partial Regex Pastes();
    internal static bool IsPaste(string label) => Pastes().IsMatch(label.Trim().Lower());

    [GeneratedRegex(@"^([0-9]|y|yes|a)\z", RegexOptions.CultureInvariant)] private static partial Regex OneAnswer();
    /// <summary>A key that programs in a terminal (another agent, an installer) take as an answer, with no Enter.</summary>
    internal static bool AnswersInTerminal(string s) => OneAnswer().IsMatch(s.Trim(' ', '\t', '\u00A0').Lower());

    [GeneratedRegex(@"פרטיות|אבטחה|הרשא|הגנה|חשבו(ן|נות)|כניסה|סיסמ|זיהוי|טביעת אצבע|מצלמה|מיקרופון|מיקום|אנשי קשר|לוח שנה|קבצים|תמונות|צילומי מסך|הקלט|אבחון|היסטוריי?ת פעילות|עדכונ|עדכון|שחזור|התאוששות|הפעלת windows|איתור המכשיר|מפתחים|שולחן עבודה מרוחק|מרחוק|שיתוף|משתמשים|משפחה|חומת|הצפנ|גיבוי|פרוקסי|אוטומטית|privacy|security|permission|protection|account|sign-?in|password|passkey|windows hello|fingerprint|facial|camera|microphone|location|contacts|calendar|file system|downloads folder|documents|pictures|screenshot|screen capture|recording|diagnostic|feedback|activity history|windows update|update (history|options)|advanced options|recovery|activation|find my device|developer|remote|sharing|users|family|work or school|firewall|defender|antivirus|encryption|bitlocker|backup|vpn|proxy|background apps|automatic|\bapp access\b", RegexOptions.CultureInvariant)]
    private static partial Regex SecurityPages();
    /// <summary>Pages of Settings where a switch gives a permission or lowers a protection.
    /// (No name known, or only the name of Settings itself, which every page has as
    /// its window's title here: counted as one. Accessibility is not one of them:
    /// on a Mac it lets apps control the computer, on Windows it is larger text.)</summary>
    internal static bool IsSecurityPane(string? title) =>
        title?.Trim().Lower() is not { Length: > 0 } t || t is "settings" or "הגדרות" || SecurityPages().IsMatch(t);

    /// <summary>The name of the page Settings shows: its window's title when that says more
    /// than "Settings", else its headings, with the way to the page on the same line.</summary>
    internal static string? SettingsPage(UISnapshot snapshot)
    {
        if (snapshot.Window?.Trim() is { Length: > 0 } title && title.Lower() is not ("settings" or "הגדרות")) return title;
        var headings = snapshot.Elements.Where(e => e.Role == "heading").ToList();
        if (headings.Count == 0) return null;
        var top = headings.MinBy(e => e.Frame.MinY)!;
        // (Not the rows: those are the list of all pages, beside it.)
        var way = snapshot.Elements.Where(e => e.Role is "link" or "button" or "text" && e.Center.Y >= top.Frame.MinY && e.Center.Y <= top.Frame.MaxY);
        return way.Concat(headings).Select(e => e.Label).Joined(" › ");
    }

    /// <summary>Windows Security shows nothing but protection.</summary>
    internal static bool IsWindowsSecurity(string? id) => id is "securityhealthui.exe" or "sechealthui.exe";

    [GeneratedRegex(@"^(accept|bypass|allow) (all )?(edits|permissions)", RegexOptions.CultureInvariant)] private static partial Regex Lasting();
    [GeneratedRegex(@"^(no|deny|don.?t allow|reject|decline|refuse|cancel|skip|not now|דחה|דחייה|לא|אל תאפשר|ביטול|בטל|סרב)(\s|\z|,|\.)", RegexOptions.CultureInvariant)] private static partial Regex Refuses();
    /// <summary>A question waits for the user: a button that permits, next to one that
    /// refuses. (A lone "Accept edits" is a setting, not a question.)</summary>
    internal static bool QuestionWaits(IReadOnlyList<string> labels)
    {
        static string Clean(string s) => s.Trim().Lower();
        return labels.Any(l => IsPermission(l) && !Lasting().IsMatch(Clean(l)))
            && labels.Any(l => l.CharCount() <= 60 && Refuses().IsMatch(Clean(l)));
    }

    /// <summary>Buttons that give a permission, run something, change protection or show a password.</summary>
    internal static string? GuardedLabel(string label)
    {
        var shown = label.Trim();
        var l = shown.Lower();
        if (l.Length == 0 || l.CharCount() > 60) return null;
        // A long name that begins with "Run" or "Install" is a title (of a chat, a page), not a button.
        var isShort = l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 3;
        var patterns = GuardedPatterns;
        for (var i = 0; i < patterns.Length; i++)
            if ((isShort || i is 0 or 3) && patterns[i].Label.IsMatch(l)) return Say($"הלחיצה על \"{shown}\" {patterns[i].What}", $"Clicking “{shown}” {patterns[i].What}");
        return null;
    }

    [GeneratedRegex(@"^(yes|allow|always allow|approve|accept|authori[sz]e|grant|agree|bypass|trust)(\b|\z)|^(כן|אפשר|תמיד אפשר|אשר|אישור|מאשר|קבל|הסכמה|אני מסכים|תן הרשאה)(\s|\z|,|\.|!)", RegexOptions.CultureInvariant)] private static partial Regex Permits();
    [GeneratedRegex(@"allow|approv|permission|accept|agree|authori|grant|trust|אשר|אישור|הרשא|אפשר|קבל|הסכ", RegexOptions.CultureInvariant)] private static partial Regex SpeaksOfPermitting();
    [GeneratedRegex(@"^(run|execute|install|uninstall)(\b|\z)|^(הרץ|הרצה|הפעל סקריפט|התקן|התקנה|הסר התקנה)(\s|\z|,|\.|!)", RegexOptions.CultureInvariant)] private static partial Regex Runs();
    [GeneratedRegex(@"\brun|execut|install|הרץ|הרצ|להריץ|התקן|התקנ|להתקין", RegexOptions.CultureInvariant)] private static partial Regex SpeaksOfRunning();
    [GeneratedRegex(@"^(turn off|disable|deactivate|erase|reset|sign out|log ?out)(\b|\z)|^(כבה|כיבוי|השבת|השבתה|אפס|איפוס|התנתק|התנתקות|יציאה מהחשבון)(\s|\z|,|\.|!|…)", RegexOptions.CultureInvariant)] private static partial Regex TurnsOff();
    [GeneratedRegex(@"turn|disabl|deactiv|eras|reset|sign|log ?out|כבה|כיבוי|לכבות|השבת|להשבית|אפס|איפוס|התנתק|לנתק", RegexOptions.CultureInvariant)] private static partial Regex SpeaksOfTurningOff();
    [GeneratedRegex(@"(copy|show|reveal) (the )?password|(העתק|העתקת|הצג|הצגת) (את ה)?סיסמה", RegexOptions.CultureInvariant)] private static partial Regex Reveals();
    [GeneratedRegex(@"password|סיסמ", RegexOptions.CultureInvariant)] private static partial Regex SpeaksOfPasswords();

    /// <summary><c>Asked</c>: the words of an approval that speaks of the same thing.</summary>
    internal static (Regex Label, string What, Regex Asked)[] GuardedPatterns =>
    [
        (Permits(), Say("נותנת הרשאה או אישור", "gives a permission or an approval"), SpeaksOfPermitting()),
        (Runs(), Say("מריצה או מתקינה", "runs or installs something"), SpeaksOfRunning()),
        (TurnsOff(), Say("מכבה, מאפסת או מנתקת", "turns off, resets or signs out"), SpeaksOfTurningOff()),
        (Reveals(), Say("חושפת סיסמה", "reveals a password"), SpeaksOfPasswords()),
    ];

    internal static bool IsPermission(string label) => label.CharCount() <= 60 && Permits().IsMatch(label.Trim().Lower());

    /// <summary>Why a button asks in this place, or null.</summary>
    internal string? LabelReason(string label, RiskContext context)
    {
        if (CommitReason(label) is { } commits) return commits;
        if (!IsSensitive(context)) return null;
        if (IsTerminal(context) && IsPaste(label)) return PasteReason(NameOf(context));
        return GuardedLabel(label);
    }

    /// <summary>The word for what a key does, when a key does what a button would: an
    /// approval that spoke of sending also covers the Enter that sends.</summary>
    internal static string? KeyWord(ComputerAction action, RiskContext context)
    {
        if (Place(context) is not { } id) return null;
        if (id == "powershell_ise.exe" && action is ComputerAction.Key { Repeat: <= 1, Combo: var runs } && RunsScript(Signature(runs))) return "run";
        if (IsTerminal(context)) return null;
        if (context.SecurityPane && context.OnSwitch && action is ComputerAction.Click) return "switch";
        // An unanswered question may be what the key would answer.
        if (AgentApps.Contains(id) && context.QuestionShown) return null;
        var sends = ChatApps.Contains(id) || AgentApps.Contains(id) ? "send" : null;
        switch (action)
        {
            case ComputerAction.Key { Combo: var combo, Repeat: var times }:
                if (times > 1) return null;
                var sig = Signature(combo);
                if (sig == "ctrl+return" || sig == "alt+s" && MailApps.Contains(id)) return "send";
                if (sig == "return") return sends;
                return MailApps.Contains(id) && DeletesMail(sig) ? "delete" : null;
            // One line and one Enter, at its end: one message.
            case ComputerAction.Type { Value: var text }: return EndsWithOneNewline(text) ? sends : null;
            default: return null;
        }
    }

    private static bool EndsWithOneNewline(string text)
    {
        var body = text.Ends("\r\n") ? text[..^2] : text.Length > 0 && IsNewline(text[^1]) ? text[..^1] : null;
        return body is not null && !HasNewline(body);
    }

    internal static bool IsNewline(char c) => c is '\n' or '\r' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029';
    internal static bool HasNewline(string text) { foreach (var c in text) if (IsNewline(c)) return true; return false; }

    internal static readonly IReadOnlySet<string> Browsers = new HashSet<string>(StringComparer.Ordinal)
        { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe", "arc.exe" };

    /// <summary>Closing through quit_app: apps ask to save unsaved work
    /// themselves, so only browsers (open tabs and half-filled forms), terminals
    /// (running commands) and the user's sensitive apps ask first. For the File
    /// Explorer it only closes windows.</summary>
    public bool QuitNeedsConfirmation(RiskContext ctx)
    {
        if (Mode == ConfirmationMode.Open) return false;
        if (ctx.FrontmostAppId is not { } id) return true;
        if (Mode == ConfirmationMode.EveryAction) return true;
        if (id == "explorer.exe") return false;
        if (Mode == ConfirmationMode.Autonomous) return TerminalApps.Contains(id);
        // (Already let in: it asks about unsaved work itself.)
        if (ctx.Admitted && !Browsers.Contains(id) && !TerminalApps.Contains(id)) return false;
        return Browsers.Contains(id) || TerminalApps.Contains(id) || SensitiveApps.Contains(id);
    }

    public string QuitReason(RiskContext ctx)
    {
        var id = ctx.FrontmostAppId ?? "";
        if (Browsers.Contains(id)) return Say("סגירת הדפדפן סוגרת את כל הלשוניות", "Closing the browser closes all its tabs");
        if (TerminalApps.Contains(id)) return Say("סגירת המסוף עוצרת פקודות שרצות", "Closing the terminal stops running commands");
        return Say($"{ctx.FrontmostAppName ?? "האפליקציה"} מוגדרת כאפליקציה רגישה", $"{ctx.FrontmostAppName ?? "The app"} is set as a sensitive app");
    }

    // Menu items that end the session. On a Mac only those that end with "…"
    // count for signing out; the Start menu's have none.
    [GeneratedRegex(@"^((shut down|restart|power off|update and (shut down|restart))( now)?(…|\.\.\.)?|sign out|log off|log out .*(…|\.\.\.)|(כיבוי|כבה את המחשב|הפעל(ה)? מחדש|(עדכן|עדכון) ו(כיבוי|כבה|הפעל(ה)? מחדש))(…|\.\.\.)?|יציאה מ(המערכת|החשבון|ה-?windows)|(התנתק|יציאה מ|נתק את).*(…|\.\.\.))$", RegexOptions.CultureInvariant)]
    private static partial Regex EndsTheSession();

    /// <summary>A button or link whose name commits something the user cannot
    /// take back: paying, ordering, sending, deleting, discarding. Short names
    /// only, so a paragraph or a page title that mentions "pay" does not count.</summary>
    public static string? CommitReason(string label)
    {
        var shown = label.Trim();
        var l = shown.Lower();
        if (l.Length == 0 || l.CharCount() > 40) return null;
        if (EndsTheSession().IsMatch(l))
            return Say($"הלחיצה על \"{shown}\" סוגרת את כל מה שפתוח", $"Clicking “{shown}” closes everything that is open");
        foreach (var (pattern, what) in CommitPatterns)
            if (pattern.IsMatch(l)) return Say($"הלחיצה על \"{shown}\" {what}", $"Clicking “{shown}” {what}");
        return null;
    }

    [GeneratedRegex(@"(^|\s)(pay|buy|purchase|checkout|check out|place (your )?order|complete (the )?(order|purchase|booking)|book now|reserve|confirm (and pay|booking|order|purchase|payment)|subscribe|donate)(\s|$|!|\.)", RegexOptions.CultureInvariant)]
    private static partial Regex PaysEnglish();
    [GeneratedRegex(@"(^|\s|ל|ו)(שלם|לתשלום|מעבר לתשלום|בצע תשלום|קנה|קנה עכשיו|רכישה|רכוש|הזמן|הזמן עכשיו|להזמנה|אישור הזמנה|אישור תשלום|הירשם למנוי|תרום)(\s|$|!|\.)", RegexOptions.CultureInvariant)]
    private static partial Regex PaysHebrew();
    [GeneratedRegex(@"(^|\s)(send|reply all|post|publish|tweet|share now|submit)(\s|$|!|\.)", RegexOptions.CultureInvariant)]
    private static partial Regex SendsEnglish();
    [GeneratedRegex(@"(^|\s|ו)(שלח|שליחה|לשלוח|פרסם|לפרסם|שתף עכשיו|הגש|הגשה)(\s|$|!|\.)", RegexOptions.CultureInvariant)]
    private static partial Regex SendsHebrew();
    [GeneratedRegex(@"(^|\s)(delete|remove|erase|discard|don.?t save|empty (the )?(trash|(recycle )?bin)|move to (the )?(trash|(recycle )?bin)|uninstall|unsubscribe|cancel (my )?(subscription|order|booking)|transfer)(\s|$|!|\.)", RegexOptions.CultureInvariant)]
    private static partial Regex DeletesEnglish();
    [GeneratedRegex(@"(^|\s|ו)(מחק|מחיקה|למחוק|הסר|הסרה|הסרת התקנה|אל תשמור|רוקן|ריקון( ה?סל( המי?חזור)?)?|העבר(ה)? (לפח|לסל)|בטל מנוי|ביטול מנוי|ביטול הזמנה|העבר כסף)(\s|$|!|\.)", RegexOptions.CultureInvariant)]
    private static partial Regex DeletesHebrew();

    // Three kinds, each in English and then in Hebrew (`Approval` counts on it).
    internal static (Regex Pattern, string What)[] CommitPatterns =>
    [
        (PaysEnglish(), Say("משלמת או מזמינה", "pays or orders")),
        (PaysHebrew(), Say("משלמת או מזמינה", "pays or orders")),
        (SendsEnglish(), Say("שולחת או מפרסמת", "sends or publishes")),
        (SendsHebrew(), Say("שולחת או מפרסמת", "sends or publishes")),
        (DeletesEnglish(), Say("מוחקת או משנה משהו שלא חוזר", "deletes or changes something for good")),
        (DeletesHebrew(), Say("מוחקת או משנה משהו שלא חוזר", "deletes or changes something for good")),
    ];

    [GeneratedRegex(@"pay|buy|purchas|order|check ?out|book|reserv|subscri|donat|תשל|לשל|שלם|לקנ|קני|קנ[הו]|תקנ|רכיש|לרכוש|הזמ|להזמ|תזמ|מנוי|תרומה|לתרום|₪|\$|€", RegexOptions.CultureInvariant)]
    private static partial Regex SpeaksOfPaying();
    [GeneratedRegex(@"send|sent|post|publish|tweet|shar|submit|repl|forward|e-?mail|messag|שלח|שליח|לשלוח|פרס|הגש|להגיש|שתף|לשתף|תגוב|להגיב|מייל|הודע", RegexOptions.CultureInvariant)]
    private static partial Regex SpeaksOfSending();
    [GeneratedRegex(@"delet|remov|eras|discard|trash|\bbin\b|empty|uninstall|unsubscri|cancel|transfer|without saving|don.?t save|מחק|מחיק|למחוק|הסר|להסיר|פח|לסל|סל המי?חזור|רוקן|לרוקן|ריקון|בטל|ביטול|לבטל|העבר|להעביר|בלי לשמור|אל תשמור", RegexOptions.CultureInvariant)]
    private static partial Regex SpeaksOfDeleting();

    /// <summary>Does an approval ("Send the email to Dana") cover this button? A
    /// button that pays, sends or deletes needs an approval that speaks of that.</summary>
    internal static bool Approval(string summary, string covers)
    {
        if (covers == "switch") return Approval(summary, "allow") || Approval(summary, "turn off");
        string l = covers.Lower(), s = summary.Lower();
        var i = Array.FindIndex(CommitPatterns, p => p.Pattern.IsMatch(l));
        if (i < 0) return GuardedPatterns.FirstOrDefault(p => p.Label.IsMatch(l)).Asked?.IsMatch(s) ?? true;
        var words = (i / 2) switch { 0 => SpeaksOfPaying(), 1 => SpeaksOfSending(), _ => SpeaksOfDeleting() };
        return words.IsMatch(s);
    }

    /// <summary>A file window is in front, or nothing but the desktop and the
    /// taskbar: a plain click, scroll or typed name there is everyday navigation.
    /// Moving files (drags, Ctrl+X and then Ctrl+V) still asks; deleting is caught
    /// as dangerous by its shortcut. (The name is the Mac's: there all three are Finder.)</summary>
    internal static bool IsHarmlessInFinder(ComputerAction action, RiskContext context)
    {
        if (Place(context) is not { } id || !FileApps.Contains(id)) return false;
        switch (action)
        {
            case ComputerAction.Click { Modifiers: var mods }: return mods == default;
            case ComputerAction.Scroll or ComputerAction.MouseMove: return true;
            // A name or a path, with at most one Enter at the end (the address
            // bar, a new folder's name): everyday navigation.
            case ComputerAction.Type { Value: var text }:
                return !HasNewline(text) || EndsWithOneNewline(text);
            // Navigation and new folders (Ctrl+L, Ctrl+Shift+N, Alt+Up). Whether
            // Ctrl+V moves or copies depends on what was cut before, so it asks.
            case ComputerAction.Key { Combo: var combo }: return Signature(combo) is not ("ctrl+x" or "ctrl+v" or "delete" or "ctrl+d");
            default: return false;
        }
    }

    /// <summary>Whether the app must ask the user before running the action.</summary>
    public bool NeedsConfirmation(ComputerAction action, RiskAssessment assessment) => action.IsInput && Mode switch
    {
        ConfirmationMode.EveryAction => true,
        ConfirmationMode.RiskyOnly => assessment.Level >= RiskLevel.Sensitive,
        ConfirmationMode.Autonomous => assessment.Level >= RiskLevel.Dangerous,
        _ => false,
    };

    /// <summary>"ctrl+alt+shift+win+key", in this order.</summary>
    internal static string Signature(KeyCombo c)
    {
        List<string> parts = [];
        if ((c.Modifiers & Modifiers.Control) != 0) parts.Add("ctrl");
        if ((c.Modifiers & Modifiers.Alt) != 0) parts.Add("alt");
        if ((c.Modifiers & Modifiers.Shift) != 0) parts.Add("shift");
        if ((c.Modifiers & Modifiers.Win) != 0) parts.Add("win");
        parts.Add(c.CanonicalName ?? "");
        return parts.Joined("+");
    }

    internal static Dictionary<string, string> DangerousShortcuts => new(StringComparer.Ordinal)
    {
        ["alt+f4"] = Say("Alt+F4 סוגר את האפליקציה (עבודה לא שמורה עלולה ללכת לאיבוד)", "Alt+F4 closes the app (unsaved work may be lost)"),
        ["ctrl+q"] = Say("Ctrl+Q סוגר את האפליקציה בהרבה תוכנות", "Ctrl+Q closes the app in many programs"),
        ["ctrl+shift+q"] = Say("יציאה מהאפליקציה", "Quits the app"),
        ["shift+delete"] = Say("Shift+Delete מוחק לתמיד, בלי סל המיחזור", "Shift+Delete deletes for good, not to the Recycle Bin"),
        ["win+l"] = Say("נעילת המסך", "Locks the screen"),
        ["win+x"] = Say("תפריט הכיבוי וכלי הניהול של Windows", "The Windows menu of shutting down and administration tools"),
        ["ctrl+alt+delete"] = Say("מסך האבטחה של Windows (נעילה, התנתקות, כיבוי)", "The Windows security screen (lock, sign out, shut down)"),
    };

    private static readonly string[] Refused = ["אל תשמ", "לא לשמור", "בלי לשמור", "אל תסג", "לא לסגור", "בלי לסגור", "n't save", "n’t save", "not save", "without saving", "n't close", "n’t close", "not close", "without closing"];

    /// <summary>Saving or closing that the user asked for in so many words
    /// ("תשמור", "תסגור את הלשונית") needs no second yes. Only when that shortcut
    /// is the one reason to ask: a sensitive app, a dangerous step or anything
    /// else still asks.</summary>
    public static bool ExplicitlyRequested(ComputerAction action, RiskAssessment assessment, string words)
    {
        if (assessment.Level != RiskLevel.Sensitive || assessment.Blocked || assessment.Reasons.Count != 1 || action is not ComputerAction.Key { Combo: var combo }) return false;
        var sig = Signature(combo);
        if (!SensitiveShortcuts.TryGetValue(sig, out var reason) || assessment.Reasons[0] != reason) return false;
        var w = words.Lower();
        // "Do not save" is not a request to save.
        if (Refused.Any(w.Has)) return false;
        bool Says(params string[] stems) => stems.Any(w.Has);
        return sig switch
        {
            "ctrl+s" or "ctrl+shift+s" => Says("תשמור", "תשמרי", "שמור", "לשמור", "שמירה", "save"),
            "ctrl+w" or "ctrl+f4" => Says("תסגור", "תסגרי", "סגור", "לסגור", "סגירה", "close"),
            _ => false,
        };
    }

    internal static Dictionary<string, string> SensitiveShortcuts => new(StringComparer.Ordinal)
    {
        ["ctrl+w"] = Say("Ctrl+W סוגר חלון או לשונית", "Ctrl+W closes a window or tab"),
        ["ctrl+f4"] = Say("Ctrl+F4 סוגר מסמך או לשונית", "Ctrl+F4 closes a document or tab"),
        ["ctrl+shift+w"] = Say("סגירת חלון עם כל הלשוניות שבו", "Closes a window with all its tabs"),
        ["ctrl+s"] = Say("שמירת קובץ", "Saves a file"),
        ["ctrl+shift+s"] = Say("שמירה בשם", "Save as"),
        ["ctrl+p"] = Say("הדפסה", "Prints"),
        ["ctrl+return"] = Say("שליחה (בהרבה אפליקציות)", "Sends (in many apps)"),
        ["ctrl+x"] = Say("גזירה (מוחקת את הבחירה)", "Cuts (removes the selection)"),
        ["ctrl+z"] = Say("ביטול פעולה", "Undoes an action"),
        ["ctrl+shift+escape"] = Say("פתיחת מנהל המשימות", "Opens the Task Manager"),
        ["win+r"] = Say("פתיחת חלון ההפעלה (מריץ פקודות)", "Opens the Run box (it runs commands)"),
        ["ctrl+shift+delete"] = Say("מחיקת היסטוריית הגלישה (בדפדפנים)", "Clears browsing data (in browsers)"),
    };

    [GeneratedRegex(@"\b(?:\d[ -]?){13,19}\b", RegexOptions.CultureInvariant)]
    private static partial Regex CardNumber();

    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"\bsudo\b", AnyCase)] private static partial Regex Sudo();
    [GeneratedRegex(@"\brunas\b", AnyCase)] private static partial Regex RunAs();
    [GeneratedRegex(@"\brm\s+-[a-z]*[rf]", AnyCase)] private static partial Regex Rm();
    // `del /s /q`, `rd /q /s`, `del /f/s`; and PowerShell's `Remove-Item x -Recurse` under all its names.
    [GeneratedRegex(@"\b(del|erase|rd|rmdir)\b[^\n]*/s\b|\b(remove-item|ri|del|erase|rd|rmdir)\b[^\n|;]*\s-r(ec\w*)?\b|\brm\b[^\n|;]*\s-rec", AnyCase)] private static partial Regex DeletesFolders();
    [GeneratedRegex(@"\bmkfs\b|\bdiskutil\s+(erase|zero|partition)|\bformat(\.com)?\s+[a-z]:|\bdiskpart\b|\b(format-volume|clear-disk|initialize-disk|remove-partition)\b|\bcipher\s+/w", AnyCase)] private static partial Regex Disk();
    [GeneratedRegex(@"(curl|wget)[^|\n]*\|\s*(sudo\s+)?(ba|z)?sh", AnyCase)] private static partial Regex WebScript();
    [GeneratedRegex(@"\b(iex|invoke-expression)\b[^\n]*\b(iwr|irm|invoke-webrequest|invoke-restmethod|curl|wget|downloadstring)\b|\b(iwr|irm|invoke-webrequest|invoke-restmethod|curl|wget|downloadstring)\b[^\n]*\|\s*(iex|invoke-expression)\b", AnyCase)] private static partial Regex WebScriptPowerShell();
    [GeneratedRegex(@"\b(powershell|pwsh)(\.exe)?\b[^\n]*\s-e(c|nc\w*)?\s", AnyCase)] private static partial Regex HiddenCommand();
    [GeneratedRegex(@"\bset-executionpolicy\b|\s-(ep|ex\w*)\s+(bypass|unrestricted)\b", AnyCase)] private static partial Regex ExecutionPolicy();
    [GeneratedRegex(@"\breg(\.exe)?\s+(delete|import)\b|\bremove-itemproperty\b", AnyCase)] private static partial Regex Registry();
    [GeneratedRegex(@"\bbcdedit\b", AnyCase)] private static partial Regex Boot();
    [GeneratedRegex(@"\bvssadmin(\.exe)?\s+delete\b|\bwbadmin(\.exe)?\s+delete\b|\bwmic\s+shadowcopy\s+delete\b", AnyCase)] private static partial Regex Backups();
    [GeneratedRegex(@"\bchmod\s+-R\b|\bchown\s+-R\b|\bicacls\b[^\n]*/t\b|\btakeown\b[^\n]*/r\b", AnyCase)] private static partial Regex Rights();
    [GeneratedRegex(@"\bgit\s+push\s+.*--force|\bgit\s+push\s+-f\b", AnyCase)] private static partial Regex ForcePush();
    [GeneratedRegex(@"\bdrop\s+(table|database)\b", AnyCase)] private static partial Regex Drop();
    [GeneratedRegex(@"\b(brew|npm|pip3?|gem|winget|choco|scoop)\s+(install|uninstall)\b", AnyCase)] private static partial Regex Installs();
    [GeneratedRegex(@"\bkillall\b|\bshutdown\b|\breboot\b|\btaskkill\b|\b(stop-process|stop-computer|restart-computer)\b", AnyCase)] private static partial Regex Stops();

    internal static (Regex Pattern, string Reason)[] DangerousTextPatterns =>
    [
        (Sudo(), Say("פקודה עם הרשאות מנהל (sudo)", "A command with administrator rights (sudo)")),
        (RunAs(), Say("פקודה עם הרשאות של משתמש אחר או של מנהל (runas)", "A command with another user's or administrator rights (runas)")),
        (Rm(), Say("מחיקת קבצים במסוף (rm)", "Deletes files in a terminal (rm)")),
        (DeletesFolders(), Say("מחיקת תיקייה עם כל מה שבתוכה", "Deletes a folder with everything in it")),
        (Disk(), Say("מחיקת דיסק", "Erases a disk")),
        (WebScript(), Say("הרצת סקריפט מהרשת", "Runs a script from the web")),
        (WebScriptPowerShell(), Say("הרצת סקריפט מהרשת", "Runs a script from the web")),
        (HiddenCommand(), Say("פקודה מקודדת שאי אפשר לקרוא", "An encoded command that cannot be read")),
        (ExecutionPolicy(), Say("שינוי ההגנה על הרצת סקריפטים", "Changes the protection against running scripts")),
        (Registry(), Say("שינוי או מחיקה ברישום של Windows", "Changes or deletes in the Windows registry")),
        (Boot(), Say("שינוי ההפעלה של המחשב (bcdedit)", "Changes how the computer starts (bcdedit)")),
        (Backups(), Say("מחיקת הגיבויים של Windows", "Deletes the backups of Windows")),
        (Rights(), Say("שינוי הרשאות רקורסיבי", "Changes permissions of a whole folder")),
        (ForcePush(), Say("דחיפה בכוח ל-git", "Force-pushes to git")),
        (Drop(), Say("מחיקת טבלה או מסד נתונים", "Deletes a table or a database")),
        (Installs(), Say("התקנה או הסרה של תוכנה", "Installs or removes software")),
        (Stops(), Say("עצירת תהליכים או כיבוי", "Stops processes or shuts down")),
    ];
}

/// <summary>The policy in the settings file. A missing field takes its default;
/// an unknown level must not take the user's own lists down with it.</summary>
public sealed class SafetyPolicyJson : JsonConverter<SafetyPolicy>
{
    public override SafetyPolicy Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var o = doc.RootElement;
        if (o.ValueKind != JsonValueKind.Object) throw new JsonException("not a policy");
        JsonElement? Field(string name) => o.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
        ValueList<string>? List(string name)
        {
            if (Field(name) is not { } v) return null;
            if (v.ValueKind != JsonValueKind.Array) throw new JsonException(name);
            return v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : throw new JsonException(name)).ToValueList();
        }
        var mode = Field("mode") is { ValueKind: JsonValueKind.String } m ? RawValues.From<ConfirmationMode>(m.GetString()) : null;
        var everyday = Field("everydayWithoutAsking") switch
        {
            null => true,
            { ValueKind: JsonValueKind.True } => true,
            { ValueKind: JsonValueKind.False } => false,
            _ => throw new JsonException("everydayWithoutAsking"),
        };
        return new SafetyPolicy(mode ?? ConfirmationMode.RiskyOnly, List("sensitiveApps"), List("blockedApps"), everyday);
    }

    public override void Write(Utf8JsonWriter writer, SafetyPolicy value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("mode", value.Mode.RawValue());
        writer.WriteStartArray("sensitiveApps");
        foreach (var a in value.SensitiveApps) writer.WriteStringValue(a);
        writer.WriteEndArray();
        writer.WriteStartArray("blockedApps");
        foreach (var a in value.BlockedApps) writer.WriteStringValue(a);
        writer.WriteEndArray();
        writer.WriteBoolean("everydayWithoutAsking", value.EverydayWithoutAsking);
        writer.WriteEndObject();
    }
}
