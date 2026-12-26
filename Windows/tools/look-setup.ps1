# Goes through the installer as a person does, with the mouse, on a PC that has no
# Kitte: every page is photographed, Kitte is installed, opened, and removed again.
# Once in Hebrew on a light Windows, and once in English on a dark one.
#
#   tools\look-setup.ps1 -Setup Kitte-Setup.exe -Out folder
#
# -Old: an installer from when Kitte was called Kite. The new one goes over it.
param([Parameter(Mandatory)] [string] $Setup, [Parameter(Mandatory)] [string] $Out, [string] $Old)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
New-Item $Out -ItemType Directory -Force | Out-Null
$Out = (Resolve-Path $Out).Path
$Setup = (Resolve-Path $Setup).Path
$script:bad = 0
function Check([bool] $Ok, [string] $What) { if ($Ok) { Write-Host "PASS  $What" } else { Write-Host "FAIL  $What"; $script:bad++ } }

Add-Type -Namespace Kitte -Name Mouse -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
'@
$AE = [System.Windows.Automation.AutomationElement]
$tree = [System.Windows.Automation.TreeScope]
$kinds = [System.Windows.Automation.ControlType]
$all = [System.Windows.Automation.Condition]::TrueCondition
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null } catch { Write-Host "resolution: $($_.Exception.Message)" }

function Get-Page {
    # (The file that was opened starts another program, which has the windows.)
    $ids = @(Get-Process -Name 'Kitte*Setup*' -ErrorAction SilentlyContinue | ForEach-Object Id)
    $found = @($AE::RootElement.FindAll($tree::Children, $all) | Where-Object { $ids -contains $_.Current.ProcessId -and $_.Current.BoundingRectangle.Width -gt 150 })
    # (A question lies over the wizard.)
    $found | Sort-Object { $_.Current.BoundingRectangle.Width * $_.Current.BoundingRectangle.Height } | Select-Object -First 1
}
function Get-Parts($Page) {
    foreach ($e in $Page.FindAll($tree::Descendants, $all)) {
        $r = $e.Current.BoundingRectangle
        if ($e.Current.Name -and -not $e.Current.IsOffscreen -and $r.Width -gt 0) { $e }
    }
}
function Save-Page($Page, [string] $Name) {
    [Kitte.Mouse]::SetForegroundWindow([IntPtr] $Page.Current.NativeWindowHandle) | Out-Null
    [Kitte.Mouse]::SetCursorPos(5, 5) | Out-Null
    Start-Sleep -Milliseconds 500
    $r = $Page.Current.BoundingRectangle
    $x = [int] $r.X - 30; $y = [int] $r.Y - 30
    $picture = New-Object System.Drawing.Bitmap ([int] $r.Width + 60), ([int] $r.Height + 60)
    $g = [System.Drawing.Graphics]::FromImage($picture)
    $g.CopyFromScreen($x, $y, 0, 0, $picture.Size)
    $picture.Save("$Out\$Name.png"); $g.Dispose(); $picture.Dispose()
    $words = @(Get-Parts $Page | ForEach-Object { ($_.Current.ControlType.ProgrammaticName -replace 'ControlType.', '') + ':' + $_.Current.Name }) -join ' | '
    Add-Content "$Out\pages.txt" "[$Name] $($Page.Current.Name): $($words -replace '\s+', ' ')" -Encoding UTF8
}
function Press($Part) {
    $r = $Part.Current.BoundingRectangle
    # (The mark of a choice is at the side the words begin.)
    $x = $r.X + $r.Width / 2
    [Kitte.Mouse]::SetCursorPos([int] $x, [int] ($r.Y + $r.Height / 2)) | Out-Null
    Start-Sleep -Milliseconds 120
    [Kitte.Mouse]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Kitte.Mouse]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}
function Word([int[]] $Letters) { -join [char[]] $Letters }
# What is pressed on each page, in this order: the first that is there and can be pressed.
$next = 'Next', (Word 0x5d4, 0x5d1, 0x5d0)
$install = 'Install', (Word 0x5d4, 0x5ea, 0x5e7, 0x5e0, 0x5d4), 'Replace', (Word 0x5d4, 0x5d7, 0x5dc, 0x5e4, 0x5d4)
$finish = 'Finish', (Word 0x5e1, 0x5d9, 0x5d5, 0x5dd)
$agree = 'I have read', (Word 0x5e7, 0x5e8, 0x5d0, 0x5ea, 0x5d9)
$forMe = 'Only for me', (Word 0x5d1, 0x5e9, 0x5d1, 0x5d9, 0x5dc, 0x5d9)

# (The buttons of the wizard are its own, not all of the kind that Windows calls a button.)
function Find-Part($Parts, [string[]] $Words, [switch] $Within) {
    foreach ($e in $Parts) {
        if ($e.Current.ControlType -eq $kinds::Text -or -not $e.Current.IsEnabled) { continue }
        $name = ($e.Current.Name -replace '[&<>]', '').Trim()
        foreach ($w in $Words) { if ($name -eq $w -or ($Within -and $name.Length -lt 60 -and $name.Contains($w))) { return $e } }
    }
}
function Set-Dark([bool] $On) {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    Set-ItemProperty $key AppsUseLightTheme ([int] (-not $On)) -Type DWord
}
# -Again: over the one that is there, and open. -Kept: it had an icon on the desktop, and started with Windows.
function Walk([string] $Language, [switch] $Again, [switch] $Kept, [string] $Folder = "$env:LOCALAPPDATA\Programs\Kitte") {
    $called = if ($Kept) { "$Language-old-name" } elseif ($Again) { "$Language-again" } else { $Language }
    if (-not $Again) { Remove-Item "$env:PUBLIC\Desktop\Kitte.lnk", "$([Environment]::GetFolderPath('Desktop'))\Kitte.lnk" -ErrorAction SilentlyContinue }
    Get-Process -Name 'Kitte*Setup*' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep 1
    Start-Process $Setup "/LANG=$Language"
    $ended = $false; $step = 0; $last = ''; $waited = 0; $seen = @()
    while ($step -lt 16 -and $waited -lt 120) {
        Start-Sleep -Milliseconds 700
        $page = Get-Page
        if (-not $page) { if ($ended) { break }; $waited++; continue }
        try { $parts = @(Get-Parts $page) } catch { continue }
        $me = Find-Part $parts $forMe -Within
        $yes = Find-Part $parts $agree -Within
        $end = Find-Part $parts $finish
        $go = Find-Part $parts $next
        $do = Find-Part $parts $install
        $names = ($parts | ForEach-Object { $_.Current.Name }) -join '|'
        $press = if ($me) { $me } elseif ($end) { $end } elseif ($go) { $go } elseif ($do) { $do } elseif ($yes) { $yes }
        if (-not $press) {
            # The files are being copied.
            if ($last -ne 'copy') { $last = 'copy'; $step++; Save-Page $page ('{0}-{1:00}-copying' -f $called, $step) }
            $waited++; continue
        }
        $names += '>' + $press.Current.Name
        if ($names -eq $last) { $waited++; if ($waited % 5) { continue } } else { $step++; Save-Page $page ('{0}-{1:00}' -f $called, $step) }
        $last = $names
        if ($press -eq $end) { $ended = $true }
        $seen += $press.Current.Name
        Press $press
    }
    $script:pages = $seen
    Check $ended "$called`: the wizard goes to its end: $($seen -join ', ')"
    $exe = "$Folder\Kitte.exe"
    Check (Test-Path $exe) "$Language`: Kitte is where the page of the folder said"
    # (Taken off by the person since: it does not come back.)
    Check ((Test-Path "$([Environment]::GetFolderPath('Desktop'))\Kitte.lnk") -eq ($Kept -or -not $Again)) "$called`: the desktop, as it was chosen"
    Check (Test-Path "$([Environment]::GetFolderPath('Programs'))\Kitte.lnk") "$Language`: it is in the Start menu"
    $run = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name Kite -ErrorAction SilentlyContinue
    if (-not $Kept) { Check (-not $run) "$called`: it does not start with Windows, because nobody asked" }
    # (The first time on a new PC it opens slowly: wait for its words, and say how long it took.)
    $word = if ($Language -eq 'he') { 'English' } else { Word 0x5e2, 0x5d1, 0x5e8, 0x5d9, 0x5ea }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Sleep 5
    do {
        $kite = @(Get-Process Kitte -ErrorAction SilentlyContinue)
        $names = @($AE::RootElement.FindAll($tree::Children, $all) | Where-Object { @($kite.Id) -contains $_.Current.ProcessId } | ForEach-Object { $_.FindAll($tree::Descendants, $all) } | ForEach-Object { $_.Current.Name })
        $there = $names -contains $word
        if (-not $there) { Start-Sleep 1 }
    } until ($there -or $clock.Elapsed.TotalSeconds -gt 30)
    Check ($kite.Count -eq 1) "$Language`: Finish opens Kitte"
    Check $there "$Language`: and Kitte opens in the language of the installer ($([int] $clock.Elapsed.TotalSeconds) s)"
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($picture); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $small = New-Object System.Drawing.Bitmap $picture, 1280, 720; $small.Save("$Out\$called-after.png")
    if ($Again) { return }
    $kite | Stop-Process -Force
    Start-Sleep 1
}
function Remove-Kitte([string] $Folder) {
    $remover = "$Folder\unins000.exe"
    if (-not (Test-Path $remover)) { return }
    Start-Process $remover '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait
    foreach ($i in 1..20) { if (-not (Test-Path "$Folder\Kitte.exe")) { break }; Start-Sleep -Milliseconds 500 }
}

Set-Dark $false
Start-Process $Setup
foreach ($i in 1..40) { Start-Sleep -Milliseconds 500; if ($page = Get-Page) { break } }
Check ([bool] $page) 'it asks for the language'
if ($page) { Save-Page $page 'language' }
Get-Process -Name 'Kitte*Setup*' | Stop-Process -Force
Start-Sleep 1

Walk 'he'
# Opened again by somebody who has it, while it runs: nothing is asked twice, and what is theirs stays.
$first = $pages.Count
$mine = "$env:APPDATA\Kite\mine.txt"; New-Item (Split-Path $mine) -ItemType Directory -Force | Out-Null; Set-Content $mine 'mine'
$program = "$env:LOCALAPPDATA\Programs\Kitte\Kitte.exe"
Set-Content "$env:LOCALAPPDATA\Programs\Kitte\old.dll" 'of an older version'
Remove-Item "$([Environment]::GetFolderPath('Desktop'))\Kitte.lnk"
$before = Start-Process $program -PassThru; Start-Sleep 6
Walk 'he' -Again
$now = @(Get-Process Kitte -ErrorAction SilentlyContinue)
Check ($pages.Count -lt $first) "over another one: $($pages.Count) presses and not $first"
Check ($before.HasExited -and $now.Count -eq 1 -and $now[0].Path -eq $program) 'over another one: the open one closed, and one is open, from the same folder'
Check (-not (Test-Path "$env:LOCALAPPDATA\Programs\Kitte\old.dll")) 'over another one: files of the older version are gone'
Check (Test-Path $mine) 'over another one: what it remembers stays'
$listed = @(Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue | Where-Object { $_.GetValue('DisplayName') -like 'Kitte*' })
Check ($listed.Count -eq 1) "over another one: Windows lists it once ($($listed.Count))"
$now | Stop-Process -Force; Start-Sleep 1; Remove-Item $mine
Remove-Kitte "$env:LOCALAPPDATA\Programs\Kitte"
Check (-not (Test-Path "$env:LOCALAPPDATA\Programs\Kitte\Kitte.exe")) 'it is removed'
Check (-not (Test-Path "$([Environment]::GetFolderPath('Desktop'))\Kitte.lnk")) 'and also from the desktop'
if ($Old) {
    # From when it was called Kite: the same person, the same folder, the new name.
    $folder = "$env:LOCALAPPDATA\Programs\Kite"
    $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $desktop = [Environment]::GetFolderPath('Desktop'); $menu = [Environment]::GetFolderPath('Programs')
    $p = Start-Process (Resolve-Path $Old).Path '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=desktop,startup' -Wait -PassThru
    Check ($p.ExitCode -eq 0 -and (Test-Path "$folder\Kite.exe") -and (Test-Path "$desktop\Kite.lnk")) 'the old name: it is there'
    $before = Start-Process "$folder\Kite.exe" -PassThru; Start-Sleep 6
    Walk 'he' -Again -Kept -Folder $folder
    Check $before.HasExited 'the old name: the open one closed'
    Check (-not (Test-Path "$folder\Kite*.exe") -and -not (Test-Path "$folder\Kite*.dll")) 'the old name: its files are gone'
    Check (-not (Test-Path "$desktop\Kite.lnk") -and -not (Test-Path "$menu\Kite.lnk")) 'the old name: and its icons'
    $starts = (Get-ItemProperty $run -Name Kite -ErrorAction SilentlyContinue).Kite
    Check ($starts -eq "`"$folder\Kitte.exe`"") "the old name: it still starts with Windows, as Kitte: $starts"
    Get-Process Kitte -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
    Remove-Kitte $folder
    Check (-not (Test-Path "$folder\Kitte.exe")) 'the old name: it is removed'
}
Set-Dark $true
Walk 'en'
Remove-Kitte "$env:LOCALAPPDATA\Programs\Kitte"
Set-Dark $false

# A folder of the person's own that already holds something, opening with Windows, and an update over it.
$own = "$env:TEMP\my things"
New-Item $own -ItemType Directory -Force | Out-Null
Set-Content "$own\mine.txt" 'mine'; Set-Content "$own\mine.dll" 'mine'
$quiet = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
$p = Start-Process $Setup "$quiet /DIR=`"$own`" /TASKS=startup" -Wait -PassThru
Check ($p.ExitCode -eq 0 -and (Test-Path "$own\Kitte.exe")) "a folder of one's own"
Check ((Test-Path "$own\mine.txt") -and (Test-Path "$own\mine.dll")) 'and what was there stays'
$name = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
Check ((Get-ItemProperty $name -Name Kite -ErrorAction SilentlyContinue).Kite -eq "`"$own\Kitte.exe`"") 'it starts with Windows when asked'
Remove-ItemProperty $name -Name Kite -ErrorAction SilentlyContinue
$p = Start-Process $Setup "$quiet /WaitFor=999999" -PassThru
$p.Handle | Out-Null; $p.WaitForExit(90000) | Out-Null
Start-Sleep 4
$kite = @(Get-Process Kitte -ErrorAction SilentlyContinue)
Check ($p.ExitCode -eq 0 -and $kite.Count -eq 1 -and $kite[0].Path -eq "$own\Kitte.exe") "an update goes to the same folder, and opens Kitte: $($kite.Path)"
Check (-not (Get-ItemProperty $name -Name Kite -ErrorAction SilentlyContinue)) 'an update does not turn on again what was turned off'
$kite | Stop-Process -Force; Start-Sleep 1
Remove-Kitte $own
Check (-not (Test-Path "$own\Kitte.exe")) 'it is removed from there'

# For everyone on the PC.
$p = Start-Process $Setup "$quiet /ALLUSERS" -Wait -PassThru
Check ($p.ExitCode -eq 0 -and (Test-Path "$env:ProgramFiles\Kitte\Kitte.exe")) 'for everyone, in Program Files'
Get-Process Kitte -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Kitte "$env:ProgramFiles\Kitte"
Check (-not (Test-Path "$env:ProgramFiles\Kitte\Kitte.exe")) 'and it is removed'
Write-Host "$($script:bad) failed"
exit [int] ($script:bad -gt 0)
