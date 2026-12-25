# Goes through the installer as a person does, with the mouse, on a PC that has no
# Kite: every page is photographed, Kite is installed, opened, and removed again.
# Once in Hebrew on a light Windows, and once in English on a dark one.
#
#   tools\look-setup.ps1 -Setup Kite-Setup.exe -Out folder
param([Parameter(Mandatory)] [string] $Setup, [Parameter(Mandatory)] [string] $Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
New-Item $Out -ItemType Directory -Force | Out-Null
$Out = (Resolve-Path $Out).Path
$Setup = (Resolve-Path $Setup).Path
$script:bad = 0
function Check([bool] $Ok, [string] $What) { if ($Ok) { Write-Host "PASS  $What" } else { Write-Host "FAIL  $What"; $script:bad++ } }

Add-Type -Namespace Kite -Name Mouse -MemberDefinition @'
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
    $ids = @(Get-Process -Name 'Kite*Setup*' -ErrorAction SilentlyContinue | ForEach-Object Id)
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
    [Kite.Mouse]::SetForegroundWindow([IntPtr] $Page.Current.NativeWindowHandle) | Out-Null
    [Kite.Mouse]::SetCursorPos(5, 5) | Out-Null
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
    [Kite.Mouse]::SetCursorPos([int] $x, [int] ($r.Y + $r.Height / 2)) | Out-Null
    Start-Sleep -Milliseconds 120
    [Kite.Mouse]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Kite.Mouse]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}
function Word([int[]] $Letters) { -join [char[]] $Letters }
# What is pressed on each page, in this order: the first that is there and can be pressed.
$next = 'Next', (Word 0x5d4, 0x5d1, 0x5d0)
$install = 'Install', (Word 0x5d4, 0x5ea, 0x5e7, 0x5e0, 0x5d4)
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
function Walk([string] $Language) {
    Remove-Item "$env:PUBLIC\Desktop\Kite.lnk", "$([Environment]::GetFolderPath('Desktop'))\Kite.lnk" -ErrorAction SilentlyContinue
    Get-Process -Name 'Kite*Setup*' -ErrorAction SilentlyContinue | Stop-Process -Force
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
            if ($last -ne 'copy') { $last = 'copy'; $step++; Save-Page $page ('{0}-{1:00}-copying' -f $Language, $step) }
            $waited++; continue
        }
        $names += '>' + $press.Current.Name
        if ($names -eq $last) { $waited++; if ($waited % 5) { continue } } else { $step++; Save-Page $page ('{0}-{1:00}' -f $Language, $step) }
        $last = $names
        if ($press -eq $end) { $ended = $true }
        $seen += $press.Current.Name
        Press $press
    }
    Check $ended "$Language`: the wizard goes to its end: $($seen -join ', ')"
    $exe = "$env:LOCALAPPDATA\Programs\Kite\Kite.exe"
    Check (Test-Path $exe) "$Language`: Kite is where the page of the folder said"
    Check (Test-Path "$([Environment]::GetFolderPath('Desktop'))\Kite.lnk") "$Language`: it is on the desktop"
    Check (Test-Path "$([Environment]::GetFolderPath('Programs'))\Kite.lnk") "$Language`: it is in the Start menu"
    $run = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name Kite -ErrorAction SilentlyContinue
    Check (-not $run) "$Language`: it does not start with Windows, because nobody asked"
    Start-Sleep 5
    $kite = @(Get-Process Kite -ErrorAction SilentlyContinue)
    Check ($kite.Count -eq 1) "$Language`: Finish opens Kite"
    $names = @($AE::RootElement.FindAll($tree::Children, $all) | Where-Object { @($kite.Id) -contains $_.Current.ProcessId } | ForEach-Object { $_.FindAll($tree::Descendants, $all) } | ForEach-Object { $_.Current.Name })
    Check ($names -contains $(if ($Language -eq 'he') { 'English' } else { Word 0x5e2, 0x5d1, 0x5e8, 0x5d9, 0x5ea })) "$Language`: and Kite opens in the language of the installer"
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($picture); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $small = New-Object System.Drawing.Bitmap $picture, 1280, 720; $small.Save("$Out\$Language-after.png")
    $kite | Stop-Process -Force
    Start-Sleep 1
}
function Remove-Kite([string] $Folder) {
    $remover = "$Folder\unins000.exe"
    if (-not (Test-Path $remover)) { return }
    Start-Process $remover '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait
    foreach ($i in 1..20) { if (-not (Test-Path "$Folder\Kite.exe")) { break }; Start-Sleep -Milliseconds 500 }
}

Set-Dark $false
Start-Process $Setup
foreach ($i in 1..40) { Start-Sleep -Milliseconds 500; if ($page = Get-Page) { break } }
Check ([bool] $page) 'it asks for the language'
if ($page) { Save-Page $page 'language' }
Get-Process -Name 'Kite*Setup*' | Stop-Process -Force
Start-Sleep 1

# The wrong language: the button changes it, and the first wizard is gone without a question.
Start-Process $Setup "/LANG=en /LOG=`"$Out\other-language.log`""
$other = Word 0x5e2, 0x5d1, 0x5e8, 0x5d9, 0x5ea
$pressed = $false; $back = $null
foreach ($i in 1..40) {
    Start-Sleep -Milliseconds 700
    if (-not ($page = Get-Page)) { continue }
    try { $parts = @(Get-Parts $page) } catch { continue }
    if (-not $pressed) {
        # (Who it is for is asked before the wizard.)
        if ($me = Find-Part $parts $forMe -Within) { Press $me; continue }
        if ($b = Find-Part $parts $other) { Save-Page $page 'other-language-1'; Press $b; $pressed = $true; Start-Sleep 2 }
    }
    elseif ($back = Find-Part $parts 'English') { Start-Sleep 1; Save-Page (Get-Page) 'other-language-2'; break }
}
if (-not $back) {
    # What is there instead.
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($picture); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $picture.Save("$Out\other-language-failed.png")
    Get-CimInstance Win32_Process -Filter "Name like 'Kite%Setup%'" | ForEach-Object { Write-Host "      $($_.CommandLine)" }
    if ($page = Get-Page) { Write-Host "      $($page.Current.ClassName): $((Get-Parts $page | ForEach-Object { $_.Current.Name }) -join ' | ')" }
}
Check ($pressed -and $back) 'the wizard changes its language'
$open = @($AE::RootElement.FindAll($tree::Children, $all) | Where-Object { $_.Current.ClassName -eq 'TWizardForm' })
Check ($open.Count -eq 1) "one wizard is open, not two ($($open.Count))"
Get-Process -Name 'Kite*Setup*' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 1
Walk 'he'
Remove-Kite "$env:LOCALAPPDATA\Programs\Kite"
Check (-not (Test-Path "$env:LOCALAPPDATA\Programs\Kite\Kite.exe")) 'it is removed'
Check (-not (Test-Path "$([Environment]::GetFolderPath('Desktop'))\Kite.lnk")) 'and also from the desktop'
Set-Dark $true
Walk 'en'
Remove-Kite "$env:LOCALAPPDATA\Programs\Kite"
Set-Dark $false

# A folder of the person's own that already holds something, opening with Windows, and an update over it.
$own = "$env:TEMP\my things"
New-Item $own -ItemType Directory -Force | Out-Null
Set-Content "$own\mine.txt" 'mine'; Set-Content "$own\mine.dll" 'mine'
$quiet = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
$p = Start-Process $Setup "$quiet /DIR=`"$own`" /TASKS=startup" -Wait -PassThru
Check ($p.ExitCode -eq 0 -and (Test-Path "$own\Kite.exe")) "a folder of one's own"
Check ((Test-Path "$own\mine.txt") -and (Test-Path "$own\mine.dll")) 'and what was there stays'
$name = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
Check ((Get-ItemProperty $name -Name Kite -ErrorAction SilentlyContinue).Kite -eq "`"$own\Kite.exe`"") 'it starts with Windows when asked'
Remove-ItemProperty $name -Name Kite -ErrorAction SilentlyContinue
$p = Start-Process $Setup "$quiet /WaitFor=999999" -PassThru
$p.Handle | Out-Null; $p.WaitForExit(90000) | Out-Null
Start-Sleep 4
$kite = @(Get-Process Kite -ErrorAction SilentlyContinue)
Check ($p.ExitCode -eq 0 -and $kite.Count -eq 1 -and $kite[0].Path -eq "$own\Kite.exe") "an update goes to the same folder, and opens Kite: $($kite.Path)"
Check (-not (Get-ItemProperty $name -Name Kite -ErrorAction SilentlyContinue)) 'an update does not turn on again what was turned off'
$kite | Stop-Process -Force; Start-Sleep 1
Remove-Kite $own
Check (-not (Test-Path "$own\Kite.exe")) 'it is removed from there'

# For everyone on the PC.
$p = Start-Process $Setup "$quiet /ALLUSERS" -Wait -PassThru
Check ($p.ExitCode -eq 0 -and (Test-Path "$env:ProgramFiles\Kite\Kite.exe")) 'for everyone, in Program Files'
Get-Process Kite -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Kite "$env:ProgramFiles\Kite"
Check (-not (Test-Path "$env:ProgramFiles\Kite\Kite.exe")) 'and it is removed'
Write-Host "$($script:bad) failed"
exit [int] ($script:bad -gt 0)
