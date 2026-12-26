# Opens Kitte on this PC, walks through its windows and takes pictures of them.
# Made for a PC that nobody works on (GitHub's): it uses the mouse and the keyboard.
#
#   -Program  the Kitte.exe that people get
#   -Hooks    a Kitte.exe built with -p:KitteTestHooks=true
#   -Out      where the pictures and the logs go
#   -Print    only writes what is in -Out as text, for a log
#   -Setup    the installer: it is installed, opened and removed
param([string] $Program, [string] $Hooks, [string] $Out, [string] $Setup, [switch] $Print)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
New-Item $Out -ItemType Directory -Force | Out-Null
$Out = (Resolve-Path $Out).Path
if ($Print) {
    $zip = "$env:TEMP\look.zip"
    Compress-Archive "$Out\*" $zip -Force
    $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes($zip))
    Write-Output 'LOOK-BEGIN'
    for ($i = 0; $i -lt $text.Length; $i += 20000) { Write-Output $text.Substring($i, [Math]::Min(20000, $text.Length - $i)) }
    Write-Output 'LOOK-END'
    exit 0
}
$script:bad = 0
$jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
$quality = New-Object System.Drawing.Imaging.EncoderParameters 1
$quality.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), ([long] 70)
function Say-Good([string] $What) { Write-Host "PASS  $What" }
function Say-Bad([string] $What) { Write-Host "FAIL  $What"; $script:bad++ }
function Check([bool] $Ok, [string] $What) { if ($Ok) { Say-Good $What } else { Say-Bad $What } }

function Save-Picture([string] $Name) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    try { $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $bitmap.Save("$Out\$Name.jpg", $jpeg, $quality) }
    catch { Say-Bad "picture ${Name}: $($_.Exception.Message)" }
    finally { $g.Dispose(); $bitmap.Dispose() }
}

$desktop = [System.Windows.Automation.AutomationElement]::RootElement
$tree = [System.Windows.Automation.TreeScope]
Add-Type -Namespace Kitte -Name Front -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
'@
function Get-Front {
    $id = [uint32] 0
    [Kitte.Front]::GetWindowThreadProcessId([Kitte.Front]::GetForegroundWindow(), [ref] $id) | Out-Null
    if ($id) { (Get-Process -Id $id).ProcessName } else { 'nothing' }
}
function Same($Property, $Value) { New-Object System.Windows.Automation.PropertyCondition $Property, $Value }
$AE = [System.Windows.Automation.AutomationElement]
function Get-Windows($Process) { @($desktop.FindAll($tree::Children, (Same $AE::ProcessIdProperty $Process.Id))) }
function Get-Buttons($Process) {
    # (A quiet link is pressed like a button.)
    foreach ($w in Get-Windows $Process) {
        foreach ($type in [System.Windows.Automation.ControlType]::Button, [System.Windows.Automation.ControlType]::RadioButton, [System.Windows.Automation.ControlType]::Hyperlink) { $w.FindAll($tree::Descendants, (Same $AE::ControlTypeProperty $type)) }
    }
}
function Show-Windows($Process, [string] $When) {
    foreach ($w in Get-Windows $Process) {
        $r = $w.Current.BoundingRectangle
        $names = @($w.FindAll($tree::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | '
        Add-Content "$Out\windows.txt" "[$When] $($w.Current.Name) $([int]$r.X),$([int]$r.Y) $([int]$r.Width)x$([int]$r.Height): $names" -Encoding UTF8
    }
}
function Push-Button($Process, [string[]] $Names) {
    foreach ($b in Get-Buttons $Process) {
        if ($Names -contains $b.Current.Name -and $b.Current.IsEnabled) {
            $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return $b.Current.Name
        }
    }
}
function Read-Log([string] $Folder, [string] $Name) {
    $log = "$Folder\voice.log"
    # (Nothing to tell: no log.)
    if (-not (Test-Path $log)) { Write-Host "      ${Name}: no log"; return }
    Copy-Item $log "$Out\$Name.log"
    $faults = @(Select-String -Path $log -Pattern 'Exception \(0x')
    Check ($faults.Count -eq 0) "${Name}: no faults in the log$(if ($faults.Count) { ': ' + $faults[0].Line })"
}
function Close-Kitte($Process, [string] $Name) {
    if ($Process.HasExited) { Say-Bad "$Name ended by itself, code $($Process.ExitCode)"; return }
    Say-Good "$Name is still running"
    Stop-Process -Id $Process.Id -Force
    $Process.WaitForExit(5000) | Out-Null
}

try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null } catch { Write-Host "resolution: $($_.Exception.Message)" }
Start-Sleep 2
$screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
Write-Host "$((Get-CimInstance Win32_OperatingSystem).Caption), screen $($screen.Width)x$($screen.Height), session $((Get-Process -Id $PID).SessionId)"
Save-Picture '00-before'

if (-not $Program -or -not $Hooks) { Say-Bad 'there is no program to open'; exit 1 }

Add-Type -Namespace Kitte -Name Hand -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, System.Text.StringBuilder l);
'@
$none = [UIntPtr]::Zero

# 1. What can be checked without a window.
$lines = & cmd.exe /c "`"$Program`" --selftest 2>&1"
$code = $LASTEXITCODE
$lines | ForEach-Object { Write-Host "      $_" }
Check ($code -eq 0) "self-test (code $code)"

# 2. The program people get, for the first time on this PC.
$home1 = "$env:APPDATA\Kite"
$kite = Start-Process $Program -PassThru
Start-Sleep 8
Save-Picture '10-first-run'
Show-Windows $kite 'first run'
Check (@(Get-Windows $kite).Count -gt 0) 'the first run shows a window'
foreach ($page in 1..6) {
    if ($kite.HasExited) { break }
    $pushed = Push-Button $kite @('Continue', 'Later', 'Not Now')
    Write-Host "      page ${page}: pressed '$pushed'"
    if (-not $pushed) { break }
    Start-Sleep 2
    Save-Picture "1$page-first-run"
    Show-Windows $kite "first run $page"
}
Close-Kitte $kite 'the first run'
Read-Log $home1 'first-run'

# 3. Its other faces, from the build for checks.

# A window between two displays of different scale. Without anything against it, it goes round
# until Windows itself stops it (31 times); held, it comes to rest at once.
foreach ($way in @('bare', 'unheld', 'held')) {
    $lines = & cmd.exe /c "`"$Hooks`" --circle --$way 2>&1"
    $code = $LASTEXITCODE
    $lines | Select-Object -First 12 | ForEach-Object { Write-Host "      ${way}: $_" }
    Check ($code -eq 0) "between two displays, ${way}: it stays open (code $code)"
    if ($way -eq 'bare') { Check ([bool] ($lines -match 'told [2-9]\d times')) 'between two displays, with nothing against it, it goes round' }
}

# A stack that is full ends any program. The next start says where it was.
$env:KITTE_DATA = "$env:TEMP\kite-fall"
New-Item $env:KITTE_DATA -ItemType Directory -Force | Out-Null
[IO.File]::WriteAllText("$env:KITTE_DATA\settings.json", '{"setupDone":true,"language":"en"}')
$p = Start-Process $Hooks -ArgumentList '--fall' -PassThru
$p.Handle | Out-Null
$ended = $p.WaitForExit(60000)
Check ($ended -and $p.ExitCode -eq -1073741571) "a full stack ends it (code $($p.ExitCode))"
$p = Start-Process $Hooks -ArgumentList '--plain' -PassThru
Start-Sleep 5
Stop-Process -Id $p.Id -Force
$told = Get-Content "$env:KITTE_DATA\voice.log" -Raw
Check ($told -match 'Stack overflow' -and $told -match 'SelfTest\.Fall') 'and the next start says where'
Copy-Item "$env:KITTE_DATA\voice.log" "$Out\fall.log"

$env:KITTE_IN_PICTURES = '1'
$env:KITTE_ALL_GIVEN = '1'
function Start-Scene([string] $Name, [string] $Settings, [string[]] $Arguments, [double] $Wait) {
    $folder = "$env:TEMP\kite-$Name"
    New-Item $folder -ItemType Directory -Force | Out-Null
    [IO.File]::WriteAllText("$folder\settings.json", $Settings)
    $env:KITTE_DATA = $folder
    # (Nothing at all is not allowed there; Kitte does not know this word.)
    if (-not $Arguments) { $Arguments = @('--plain') }
    $p = Start-Process $Hooks -ArgumentList $Arguments -PassThru
    Start-Sleep -Milliseconds ($Wait * 1000)
    Save-Picture $Name
    Show-Windows $p $Name
    $p
}
function End-Scene($Process, [string] $Name) { Close-Kitte $Process $Name; Read-Log "$env:TEMP\kite-$Name" $Name }

function Set-Dark([int] $Light) { Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme $Light -Type DWord }
# Every icon, as this Windows draws it.
$glyphs = [regex]::Matches([IO.File]::ReadAllText("$PSScriptRoot\..\App\UI\Theme.cs"), '"([\w.]+)"[^\r\n]*=> "\\u([0-9A-F]{4})"')
$sheet = New-Object System.Drawing.Bitmap 1200, 900
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::White)
$family = @([System.Drawing.FontFamily]::Families.Name) -match '^Segoe (Fluent Icons|MDL2 Assets)$' | Select-Object -First 1
$large = New-Object System.Drawing.Font $family, 28
$small = New-Object System.Drawing.Font 'Segoe UI', 9
$i = 0
foreach ($m in $glyphs) {
    $x = 20 + 195 * ($i % 6); $y = 10 + 92 * [Math]::Floor($i / 6); $i++
    $g.DrawString([string] [char] [Convert]::ToInt32($m.Groups[2].Value, 16), $large, [System.Drawing.Brushes]::Black, $x, $y)
    $g.DrawString($m.Groups[1].Value, $small, [System.Drawing.Brushes]::Gray, $x, $y + 56)
}
$sheet.Save("$Out\19-icons.jpg", $jpeg, $quality)
Check ($i -gt 35) "the icons are drawn ($i, $family)"

# The first run in Hebrew.
$next = @((-join [char[]] (0x5d4, 0x5de, 0x5e9, 0x5da)), (-join [char[]] (0x5d0, 0x5d7, 0x5e8, 0x20, 0x5db, 0x5da)))
$env:KITTE_ALL_GIVEN = '0'
$p = Start-Scene '18-first-run-hebrew' '{"setupDone":false,"language":"he"}' @() 6
foreach ($i in 1..6) { if (-not (Push-Button $p $next)) { break }; Start-Sleep 2; Save-Picture "18-first-run-hebrew-$i" }
End-Scene $p '18-first-run-hebrew'
$env:KITTE_ALL_GIVEN = '1'

# A wrong choice at the start: back, and the other language, in the middle of the first run.
$hebrew = -join [char[]] (0x5e2, 0x5d1, 0x5e8, 0x5d9, 0x5ea)
$p = Start-Scene '16-first-run-way-back' '{"setupDone":false,"language":"en"}' @() 6
Check (-not (Push-Button $p @('Back'))) 'the first page has no way back'
Push-Button $p @('Continue') | Out-Null; Start-Sleep 1
Push-Button $p @('Continue') | Out-Null; Start-Sleep 1
$there = Push-Button $p @($hebrew); Start-Sleep 2
Save-Picture '16-first-run-other-language'; Show-Windows $p '16 in Hebrew'
$words = @(Get-Buttons $p | ForEach-Object { $_.Current.Name })
Check ($there -and $words -contains 'English' -and $words -contains $next[0]) 'the third page changes to Hebrew'
$step = (Get-Content "$env:TEMP\kite-16-first-run-way-back\preferences.json" -Raw | ConvertFrom-Json).SetupStep
Check ($step -eq 2) "and it is still the third page ($step)"
$back = -join [char[]] (0x5d4, 0x5e7, 0x5d5, 0x5d3, 0x5dd)
foreach ($i in 1, 2) { Push-Button $p @($back) | Out-Null; Start-Sleep 1 }
$step = (Get-Content "$env:TEMP\kite-16-first-run-way-back\preferences.json" -Raw | ConvertFrom-Json).SetupStep
Check ($step -eq 0) "twice back is the first page ($step)"
Push-Button $p @('English') | Out-Null; Start-Sleep 1
Save-Picture '16-first-run-back-at-the-start'
End-Scene $p '16-first-run-way-back'

# Where Kitte stays: chosen on the last page, and it goes there at once.
foreach ($language in 'he', 'en') {
    $name = "17-first-run-place-$language"
    New-Item "$env:TEMP\kite-$name" -ItemType Directory -Force | Out-Null
    [IO.File]::WriteAllText("$env:TEMP\kite-$name\preferences.json", '{"SetupStep":6}')
    $p = Start-Scene $name "{`"setupDone`":false,`"language`":`"$language`"}" @() 7
    if ($language -eq 'en') {
        foreach ($place in 'Floating', 'At the top', 'Only when needed', 'In the taskbar') {
            $there = Push-Button $p @($place)
            Start-Sleep 2; Save-Picture "$name-$($place -replace ' ', '-')"
            $kept = Get-Content "$env:TEMP\kite-$name\settings.json" -Raw
            Write-Host "      ${place}: $([regex]::Match($kept, 'kiteHome[^,}]*').Value)"
            Check ([bool] $there) "the place can be chosen: $place"
        }
    }
    End-Scene $p $name
}
foreach ($scene in @(
    @{ Name = '33-home-taskbar'; Settings = '{"setupDone":true,"language":"en","kiteHome":"taskbar"}' },
    @{ Name = '34-home-floating'; Settings = '{"setupDone":true,"language":"en","kiteHome":"floating"}' },
    @{ Name = '35-home-top'; Settings = '{"setupDone":true,"language":"he","kiteHome":"top"}' },
    @{ Name = '36-home-when-needed'; Settings = '{"setupDone":true,"language":"he","kiteHome":"whenNeeded"}' })) {
    $p = Start-Scene $scene.Name $scene.Settings @() 6
    # The shortcut opens the line to write in, at that place.
    foreach ($k in 0x11, 0x12, 0x4B) { [Kitte.Hand]::keybd_event($k, 1, 0, $none) }
    foreach ($k in 0x4B, 0x12, 0x11) { [Kitte.Hand]::keybd_event($k, 1, 2, $none) }
    Start-Sleep 2; Save-Picture "$($scene.Name)-line"; Show-Windows $p "$($scene.Name) line"
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep 2; Save-Picture "$($scene.Name)-again"
    End-Scene $p $scene.Name
    # What it has to say.
    $p = Start-Scene "$($scene.Name)-says" $scene.Settings @('--task', '"hello"') 5
    End-Scene $p "$($scene.Name)-says"
}

# The welcome: the kite writes the name, the capsule opens, the kite flies there, and then the words.
# (These PCs come with Windows' animations off, and then there are only the words: the last scene.)
Add-Type -Namespace KitteLook -Name Moves -MemberDefinition '
[DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint what, uint a, IntPtr value, uint how);
[DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint what, uint a, out int value, uint how);
public static bool Now { get { int on; SystemParametersInfo(0x1042, 0, out on, 0); return on != 0; } }
public static void Set(bool on) { SystemParametersInfo(0x1043, 0, on ? new IntPtr(1) : IntPtr.Zero, 2); }'
$moved = [KitteLook.Moves]::Now
Write-Host "      Windows' animations were $(if ($moved) { 'on' } else { 'off' })"
foreach ($scene in @(
    @{ Name = '29-welcome-taskbar'; Settings = '{"setupDone":true,"language":"he","kiteHome":"taskbar"}' },
    @{ Name = '29-welcome-top'; Settings = '{"setupDone":true,"language":"en","kiteHome":"top"}' },
    @{ Name = '29-welcome-floating'; Settings = '{"setupDone":true,"language":"he","kiteHome":"floating"}' },
    @{ Name = '29-welcome-still'; Still = $true; Settings = '{"setupDone":true,"language":"he","kiteHome":"taskbar"}' })) {
    [KitteLook.Moves]::Set(-not $scene.Still)
    Check ([KitteLook.Moves]::Now -ne [bool]$scene.Still) "$($scene.Name): Windows' animations are as the scene needs them"
    $p = Start-Scene $scene.Name $scene.Settings @() 1
    foreach ($i in 10..32) { Save-Picture "$($scene.Name)-$i"; Start-Sleep -Milliseconds 120 }
    Start-Sleep 1; Save-Picture "$($scene.Name)-words"; Show-Windows $p "$($scene.Name) words"
    Check (@(Get-Windows $p).Count -ge 2) "$($scene.Name): the card and the capsule are there"
    Start-Sleep 9; Save-Picture "$($scene.Name)-after"
    Check (@(Get-Windows $p).Count -eq 1) "$($scene.Name): the card left by itself, and the capsule stayed"
    End-Scene $p $scene.Name
}
[KitteLook.Moves]::Set($moved)

# Listening, by its shortcut (Ctrl+Alt+L).
function Press-Listen {
    foreach ($k in 0x11, 0x12, 0x4C) { [Kitte.Hand]::keybd_event($k, 1, 0, $none) }
    foreach ($k in 0x4C, 0x12, 0x11) { [Kitte.Hand]::keybd_event($k, 1, 2, $none) }
    Start-Sleep 2
}
function Find-Text($Process, [string] $Words) { [bool] (Get-Windows $Process | Where-Object { $_.Current.Name -match $Words -or @($_.FindAll($tree::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -match $Words }).Count }) }
$env:KITTE_ALL_GIVEN = '0'
# In the first run it says what comes first, and tells of no trouble with hearing.
$p = Start-Scene '37-first-run-listen' '{"setupDone":false,"language":"en"}' @() 6
Press-Listen; Save-Picture '37-first-run-listen-pressed'; Show-Windows $p '37 pressed'
Check (-not (Find-Text $p 'hear you|hard for me to hear')) 'the first run: no word about not hearing'
Check ((Get-Content "$env:TEMP\kite-37-first-run-listen\voice.log" -Raw) -match 'listening waits for the first run') 'the first run: listening waits for it'
End-Scene $p '37-first-run-listen'
# Without the files of speech it starts quietly, and tells of it when listening is turned on.
$p = Start-Scene '38-no-speech' '{"setupDone":true,"language":"en"}' @() 8
Check (-not (Find-Text $p 'hear you|So that Kitte can hear')) 'a start without speech: nothing is said and no window opens'
End-Scene $p '38-no-speech'
$env:KITTE_ALL_GIVEN = '1'
# Told not to look, then turned on: it looks again by itself.
$p = Start-Scene '39-look-again' '{"setupDone":true,"language":"en"}' @('--heard', '2', '"stop looking"') 6
Press-Listen; Save-Picture '39-look-again-on'; Show-Windows $p '39 turned on'
$told = Get-Content "$env:TEMP\kite-39-look-again\voice.log" -Raw
Check ($told -match '(?s)not looking at the screen.*looking again') 'told not to look, then turned on: it looks again'
End-Scene $p '39-look-again'

foreach ($scene in @(
    @{ Name = '20-settings'; Settings = '{"setupDone":true}'; Arguments = @('--settings'); Wait = 6 },
    @{ Name = '21-settings-english'; Settings = '{"setupDone":true,"language":"en"}'; Arguments = @('--settings'); Wait = 6 },
    @{ Name = '22-settings-dark'; Dark = 1; Settings = '{"setupDone":true}'; Arguments = @('--settings'); Wait = 6 },
    @{ Name = '20-settings-voice'; Settings = '{"setupDone":true}'; Arguments = @('--settings', '--page', 'voice'); Wait = 5 },
    @{ Name = '20-settings-brain'; Settings = '{"setupDone":true}'; Arguments = @('--settings', '--page', 'brain'); Wait = 5 },
    @{ Name = '20-settings-approvals'; Settings = '{"setupDone":true}'; Arguments = @('--settings', '--page', 'approvals'); Wait = 6 },
    @{ Name = '20-settings-memory'; Settings = '{"setupDone":true}'; Arguments = @('--settings', '--page', 'memory'); Wait = 5 },
    @{ Name = '20-settings-about'; Settings = '{"setupDone":true}'; Arguments = @('--settings', '--page', 'about'); Wait = 5 },
    @{ Name = '21-settings-about-english'; Settings = '{"setupDone":true,"language":"en"}'; Arguments = @('--settings', '--page', 'about'); Wait = 5 },
    @{ Name = '22-settings-voice-dark'; Dark = 1; Settings = '{"setupDone":true}'; Arguments = @('--settings', '--page', 'voice'); Wait = 5 },
    @{ Name = '28-microphone-low'; Mic = '47'; Settings = '{"setupDone":true}'; Arguments = @('--mic-offer'); Wait = 5 },
    @{ Name = '28-microphone-low-english'; Mic = '47'; Settings = '{"setupDone":true,"language":"en"}'; Arguments = @('--mic-offer'); Wait = 5 },
    @{ Name = '30-task-no-key'; Settings = '{"setupDone":true}'; Arguments = @('--task', '"hello"'); Wait = 5 },
    @{ Name = '31-task-top'; Settings = '{"setupDone":true,"capsuleSpot":[0.5,0]}'; Arguments = @('--task', '"hello"'); Wait = 5 },
    @{ Name = '32-task-top-left'; Settings = '{"setupDone":true,"capsuleSpot":[0,0]}'; Arguments = @('--task', '"hello"'); Wait = 5 },
    @{ Name = '40-card'; Settings = '{"setupDone":true}'; Arguments = @('--glide-demo'); Wait = 3 })) {
    if ($scene.Dark) { Set-Dark 0 }
    # (These PCs have no microphone: one is drawn.)
    $env:KITTE_MIC_SHOWN = $(if ($scene.Mic) { $scene.Mic } else { '80' })
    $p = Start-Scene $scene.Name $scene.Settings $scene.Arguments $scene.Wait
    End-Scene $p $scene.Name
    if ($scene.Dark) { Set-Dark 1 }
}
# One click to each subject, and the chosen one is marked. A "yes" raises the microphone.
$p = Start-Scene '20-settings-walk' '{"setupDone":true,"language":"en"}' @('--settings') 5
foreach ($page in 'Voice', 'Brain', 'Approvals', 'Memory', 'About', 'General') {
    $there = Push-Button $p @($page); Start-Sleep 1
    $marked = @(Get-Buttons $p | Where-Object { $_.Current.Name -eq $page } | ForEach-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected })
    Check ($there -and $marked -contains $true) "settings: $page opens with one click"
}
End-Scene $p '20-settings-walk'
$env:KITTE_MIC_SHOWN = '47'
$p = Start-Scene '28-microphone-yes' '{"setupDone":true,"language":"en"}' @('--mic-offer') 5
$there = Push-Button $p @('Raise to 80%'); Start-Sleep 1; Save-Picture '28-microphone-raised'
Check ([bool] $there -and (Get-Content "$env:TEMP\kite-28-microphone-yes\voice.log" -Raw) -match 'microphone level set to 80%') 'the microphone is raised by a yes'
End-Scene $p '28-microphone-yes'
$env:KITTE_MIC_SHOWN = ''

# Codex on a ChatGPT plan: drawn only, with nobody's account. (Something that is called
# codex.exe is enough for Kitte to believe that Codex is installed; it answers nothing.)
$stand = "$env:TEMP\kite-stand-in"
New-Item $stand -ItemType Directory -Force | Out-Null
Copy-Item "$env:SystemRoot\System32\where.exe" "$stand\codex.exe"
$path = $env:PATH
$env:PATH = "$stand;$path"
$codex = '"provider":{"kind":"codex"}'
foreach ($scene in @(
    @{ Name = '23-settings-plan-none'; Settings = "{`"setupDone`":true,$codex}"; Shown = '' },
    @{ Name = '24-settings-plan-on'; Settings = "{`"setupDone`":true,$codex}"; Shown = 'on' },
    @{ Name = '25-settings-plan-ended'; Settings = "{`"setupDone`":true,`"language`":`"en`",$codex}"; Shown = 'ended' },
    @{ Name = '26-settings-plan-english'; Settings = "{`"setupDone`":true,`"language`":`"en`",$codex}"; Shown = '' })) {
    $env:KITTE_PLAN_SHOWN = $scene.Shown
    $p = Start-Scene $scene.Name $scene.Settings @('--settings', '--page', 'brain') 7
    End-Scene $p $scene.Name
}
$env:KITTE_PLAN_SHOWN = ''
foreach ($language in 'he', 'en') {
    $name = "27-first-run-plan-$language"
    New-Item "$env:TEMP\kite-$name" -ItemType Directory -Force | Out-Null
    [IO.File]::WriteAllText("$env:TEMP\kite-$name\preferences.json", '{"SetupStep":4}')
    $p = Start-Scene $name "{`"setupDone`":false,`"language`":`"$language`",$codex}" @() 7
    $key = @('Or with an API key', ((-join [char[]] (0x5d0, 0x5d5, 0x20, 0x5e2, 0x5dd, 0x20, 0x5de, 0x5e4, 0x5ea, 0x5d7)) + ' API'))
    $there = Push-Button $p $key
    Check ([bool] $there) "the first run offers the plan, and a key ($language)"
    Start-Sleep 2; Save-Picture "$name-key"
    End-Scene $p $name
}
$env:PATH = $path

# 4. Reading and looking at another program.
$notepad = Start-Process notepad.exe -PassThru
Start-Sleep 3
Write-Host "      in front: $(Get-Front)"
$p = Start-Scene '50-notepad' '{"setupDone":true}' @('--dump-elements', '--look-demo') 14
$found = "$env:TEMP\kite-50-notepad\elements.txt"
if (Test-Path $found) { Copy-Item $found "$Out\elements.txt"; Write-Host "      $(Get-Content $found -TotalCount 1)" }
Check ((Test-Path $found) -and ((Get-Content $found -TotalCount 1) -notmatch 'count=0')) 'the controls of Notepad are read'
End-Scene $p '50-notepad'
Select-String -Path "$Out\50-notepad.log" -Pattern 'look ' -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "      $($_.Line)" }
Get-Process notepad -ErrorAction SilentlyContinue | Stop-Process -Force

# 5. Whole tasks with a made-up brain on this PC, through the real Claude Code.
$python = (Get-Command python -ErrorAction SilentlyContinue).Source
$claude = (Get-Command claude -ErrorAction SilentlyContinue).Source
function Start-Task([string] $Name, [object[]] $Replies, [string] $Settings = '{"setupDone":true,"language":"en"}') {
    $script = "$env:TEMP\$Name.json"
    [IO.File]::WriteAllText($script, (ConvertTo-Json @($Replies)))
    $script:server = Start-Process $python -ArgumentList @("$PSScriptRoot\..\Tests\fake_api.py", $script) -PassThru -WindowStyle Hidden
    Start-Sleep 2
    $env:KITTE_FAKE_API = 'http://127.0.0.1:8798'
    Start-Scene $Name $Settings @('--no-takeover', '--task-delay', '3', '--task', '"write hello"') 2
}
function End-Task($Process, [string] $Name) {
    try { [IO.File]::WriteAllText("$Out\$Name-brain.txt", (New-Object Net.WebClient).DownloadString('http://127.0.0.1:8798/log')) } catch { Say-Bad "${Name}: the made-up brain is gone" }
    End-Scene $Process $Name
    Stop-Process -Id $script:server.Id -Force -ErrorAction SilentlyContinue
    Remove-Item Env:KITTE_FAKE_API
}
function Wait-For([double] $Seconds, [scriptblock] $What) {
    $until = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $until) { $r = & $What; if ($r) { return $r }; Start-Sleep -Milliseconds 300 }
}
function Calls([string] $Json) { '```json' + "`n{""calls"": [$Json]}`n" + '```' }

# The shortcut opens the line to write in.
$p = Start-Scene '45-write' '{"setupDone":true}' @() 5
foreach ($k in 0x11, 0x12, 0x4B) { [Kitte.Hand]::keybd_event($k, 1, 0, $none) }
foreach ($k in 0x4B, 0x12, 0x11) { [Kitte.Hand]::keybd_event($k, 1, 2, $none) }
Start-Sleep 2
Save-Picture '45-write-line'; Show-Windows $p '45 after the shortcut'
$focus = $AE::FocusedElement
Check ($focus.Current.ProcessId -eq $p.Id) "the shortcut opens the line, and it has the keyboard (now: $($focus.Current.ClassName))"
[System.Windows.Forms.SendKeys]::SendWait('hello')
Start-Sleep 1; Save-Picture '45-write-words'
[System.Windows.Forms.SendKeys]::SendWait('{ESC}')
Start-Sleep 1; Save-Picture '45-write-closed'
End-Scene $p '45-write'

if (-not $python -or -not $claude) { Write-Host 'No Python or no Claude Code: the whole tasks were skipped' }
else {
    # Opens Notepad and writes in it.
    $p = Start-Task '60-task' @((Calls '{"tool": "open_app", "name": "Notepad"}, {"tool": "type", "text": "Hello from Kitte, \u05e9\u05dc\u05d5\u05dd"}, {"tool": "screenshot"}'), 'It is written.')
    foreach ($i in 1..5) { Start-Sleep 2; Save-Picture "60-task-$i" }
    $wanted = "Hello from Kitte, $([char]0x5e9)$([char]0x5dc)$([char]0x5d5)$([char]0x5dd)"
    # (The brain may be out of reach for some seconds: Kitte waits for it, and so does this.)
    $written = Wait-For 30 {
        foreach ($n in Get-Process notepad -ErrorAction SilentlyContinue) {
            $page = [Kitte.Hand]::FindWindowEx($n.MainWindowHandle, [IntPtr]::Zero, 'Edit', [NullString]::Value)
            $text = New-Object Text.StringBuilder 300
            [Kitte.Hand]::SendMessage($page, 0x0D, [IntPtr] 300, $text) | Out-Null
            if ("$text".Contains($wanted)) { "$text" }
        }
    }
    Write-Host "      in front: $(Get-Front). Notepad holds: $written"
    Check ("$written".Contains($wanted)) 'a whole task: Notepad was opened and the words are in it'
    Save-Picture '60-task-end'
    End-Task $p '60-task'
    Get-Process notepad -ErrorAction SilentlyContinue | Stop-Process -Force

    # A command in the terminal is asked about. Said no: nothing ran. Said yes: it ran.
    $proof = "$env:TEMP\kite-proof.txt"
    foreach ($answer in 'Deny', 'Approve') {
        $name = if ($answer -eq 'Deny') { '61-no' } else { '62-yes' }
        Remove-Item $proof -ErrorAction SilentlyContinue
        $before = @(Get-Process | ForEach-Object { $_.Id })
        $p = Start-Task $name @((Calls '{"tool": "open_app", "name": "Command Prompt"}, {"tool": "type", "text": "echo kite > %TEMP%\\kite-proof.txt\n"}, {"tool": "screenshot"}'), 'It is over.') $(if ($answer -eq 'Deny') { '{"setupDone":true,"language":"en","kiteHome":"floating"}' } else { '{"setupDone":true,"language":"en"}' })
        $asked = Wait-For 25 { Get-Buttons $p | Where-Object { $_.Current.Name -eq $answer } | Select-Object -First 1 }
        Start-Sleep 1; Save-Picture "$name-asks"; Show-Windows $p "$name asks"
        Check ([bool] $asked) "${name}: it asks first"
        Check (-not (Test-Path $proof)) "${name}: nothing ran before the answer"
        if ($answer -eq 'Deny' -and $asked) {
            # The capsule is taken to another place by its middle.
            $area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
            $x = [int]($area.X + $area.Width / 2); $y = $area.Bottom - 30
            [Kitte.Hand]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 400
            [Kitte.Hand]::mouse_event(2, 0, 0, 0, $none)
            foreach ($i in 1..20) { [Kitte.Hand]::SetCursorPos($x + 25 * $i, $y - 20 * $i) | Out-Null; Start-Sleep -Milliseconds 25 }
            Save-Picture "$name-dragging"
            [Kitte.Hand]::mouse_event(4, 0, 0, 0, $none); Start-Sleep 1
            Save-Picture "$name-dragged"
        }
        # (One question for the program, and one for the command.)
        foreach ($i in 1..3) {
            $pushed = Wait-For 6 { Push-Button $p @($answer) }
            if (-not $pushed) { break }
            Write-Host "      ${name}: pressed '$pushed'"; Start-Sleep 1; Save-Picture "$name-answer-$i"
        }
        $ran = [bool] (Wait-For 5 { Test-Path $proof })
        Check ($ran -eq ($answer -eq 'Approve')) "${name}: the command $(if ($ran) { 'ran' } else { 'did not run' })"
        Save-Picture "$name-end"
        if ($answer -eq 'Deny') { Start-Sleep 2; $kept = Get-Content "$env:TEMP\kite-$name\settings.json" -Raw; Copy-Item "$env:TEMP\kite-$name\settings.json" "$Out\$name-settings.json"; Check ($kept -match 'capsuleSpot"\s*:\s*\[\s*0\.[1-9]' -and $kept -notmatch 'capsuleSpot"\s*:\s*\[\s*0\.5,\s*1') 'the new place of the capsule was kept' }
        End-Task $p $name
        # (Only what this check opened: the PC's own work may run in such a window.)
        Get-Process cmd, WindowsTerminal -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Id } | Stop-Process -Force -ErrorAction SilentlyContinue
    }

    # The brain is out of reach: long words stand whole above the taskbar.
    $env:KITTE_FAKE_API = 'http://127.0.0.1:8799'
    $p = Start-Scene '64-offline' '{"setupDone":true,"language":"en"}' @('--no-takeover', '--task-delay', '3', '--task', '"write hello"') 9
    foreach ($i in 1..3) { Save-Picture "64-offline-$i"; Start-Sleep 2 }
    Show-Windows $p '64 out of reach'
    End-Scene $p '64-offline'
    Remove-Item Env:KITTE_FAKE_API

    # Esc twice stops it at once.
    $p = Start-Task '63-stop' @((Calls '{"tool": "wait", "duration": 30}, {"tool": "type", "text": "too late"}'), 'It is over.') '{"setupDone":true,"language":"he","kiteHome":"top"}'
    Start-Sleep 9
    Save-Picture '63-stop-before'
    foreach ($i in 1..2) { [Kitte.Hand]::keybd_event(0x1B, 1, 0, $none); [Kitte.Hand]::keybd_event(0x1B, 1, 2, $none); Start-Sleep -Milliseconds 120 }
    Start-Sleep 1
    Save-Picture '63-stop-after'; Show-Windows $p '63 after Esc twice'
    End-Task $p '63-stop'
}

# 6. Speech: the files come from where people get them, and a computer voice speaks.
Add-Type -AssemblyName System.Speech
$voices = "$env:TEMP\kite-voices"
New-Item $voices -ItemType Directory -Force | Out-Null
$speaker = New-Object System.Speech.Synthesis.SpeechSynthesizer
$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo 16000, Sixteen, Mono
$speaker.SetOutputToWaveFile("$voices\english.wav", $format)
$speaker.Speak('Open the calculator and write hello world')
$speaker.Dispose()
$env:KITTE_DATA = "$env:TEMP\kite-70-speech"
New-Item $env:KITTE_DATA -ItemType Directory -Force | Out-Null
$heard = & cmd.exe /c "`"$Hooks`" --hear `"$voices`" 2>&1"
$heard | ForEach-Object { Write-Host "      $_" }
Check (-not ($heard -match '^FAIL') -and @($heard -match '^PASS').Count -eq 4) 'the files of speech come down and open, in both languages'
Check ([bool] ($heard -match '^HEARD en .*calculator')) 'English is understood'

# 7. The installer.
if ($Setup) {
    Remove-Item Env:KITTE_DATA
    $place = "$env:LOCALAPPDATA\Programs"
    $quiet = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    # (Its own end only: it may leave Kitte open.)
    function Wait-End([string] $File) {
        $e = Start-Process $File -ArgumentList $quiet -PassThru
        $e.Handle | Out-Null
        if (-not $e.WaitForExit(90000)) { Say-Bad "$File did not end"; $e.Kill() }
        $e
    }
    $done = Wait-End $Setup
    $exe = Get-ChildItem "$place\Kitte*\Kitte.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    Check ($done.ExitCode -eq 0 -and [bool] $exe) "it installs (code $($done.ExitCode)): $($exe.FullName)"
    if ($exe) {
        Get-Process Kitte -ErrorAction SilentlyContinue | Stop-Process -Force
        $links = @(Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter 'Kitte*.lnk')
        Check ($links.Count -gt 0) 'it is in the Start menu'
        $p = Start-Process $exe.FullName -PassThru
        Start-Sleep 5
        Check (-not $p.HasExited) 'the installed program runs'
        # (Over itself, while it runs.)
        $again = Wait-End $Setup
        Check ($again.ExitCode -eq 0) "it installs over the one that runs (code $($again.ExitCode))"
        Get-Process Kitte -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep 1
        $remover = Get-ChildItem "$($exe.DirectoryName)\unins*.exe" | Select-Object -First 1
        Wait-End $remover.FullName | Out-Null
        Wait-For 10 { -not (Test-Path $exe.FullName) } | Out-Null
        Check (-not (Test-Path $exe.FullName)) 'it is removed'
        Check (Test-Path "$env:APPDATA\Kite") 'what Kitte remembers stays after a quiet removal'
    }
}

Write-Host "$($script:bad) failed"
exit [int]($script:bad -gt 0)
