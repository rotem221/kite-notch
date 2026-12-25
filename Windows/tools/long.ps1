# Uses Kitte for some minutes the way a person does, to find what only happens after a while.
# Made for a PC that nobody works on (GitHub's): it uses the mouse and the keyboard.
#
#   -Hooks    a Kitte.exe built with -p:KitteTestHooks=true
#   -Part     work: one task after another; hands: the capsule, its line, windows that come and go
#   -Minutes  how long
param([string] $Hooks, [string] $Part = 'work', [double] $Minutes = 5, [string] $Out = 'out\long')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -Namespace Kitte -Name Hand -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
'@
$none = [UIntPtr]::Zero
New-Item $Out -ItemType Directory -Force | Out-Null
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null } catch { }
$env:KITTE_IN_PICTURES = '1'; $env:KITTE_ALL_GIVEN = '1'
$env:KITTE_DATA = "$env:TEMP\kite-long-$Part"
New-Item $env:KITTE_DATA -ItemType Directory -Force | Out-Null

# A page as deep and as full as the ones people read.
$deep = '<div>' * 400 + 'the end' + '</div>' * 400
$rows = (1..400 | ForEach-Object { "<li><a href='#$_'>Line $_</a> <button>Open $_</button> <input value='$_'></li>" }) -join ''
$bar = "<div role='toolbar'>" + ('<span>' * 200) + '<button>Deep</button>' + ('</span>' * 200) + '</div>'
[IO.File]::WriteAllText("$env:TEMP\long.html", "<!doctype html><title>Long</title><h1>A long page</h1>$bar<ul>$rows</ul>$deep")

function Calls([string] $Json) { '```json' + "`n{""calls"": [$Json]}`n" + '```' }
$until = (Get-Date).AddMinutes($Minutes)
$home1 = @('taskbar', 'floating', 'top', 'whenNeeded')
$settings = '{"setupDone":true,"language":"he","kiteHome":"' + $(if ($Part -eq 'work') { 'floating' } else { 'taskbar' }) + '"}'
[IO.File]::WriteAllText("$env:KITTE_DATA\settings.json", $settings)
$words = @('--no-takeover')
$inbox = "$env:TEMP\inbox.txt"
if ($Part -eq 'work') {
    $page = "file:///$($env:TEMP -replace '\\', '/')/long.html"
    $svg = "<svg viewBox='0 0 100 100'>" + ((1..40 | ForEach-Object { "<path d='M$_ 10 C 20 $_ 40 60 90 $_' stroke='blue' fill='none'/>" }) -join '') + '</svg>'
    $round = @(
        (Calls '{"tool": "open_app", "name": "Notepad"}, {"tool": "type", "text": "Hello, \u05e9\u05dc\u05d5\u05dd"}, {"tool": "screenshot"}'),
        (Calls '{"tool": "annotate", "shapes": [{"kind": "circle", "region": [100, 100, 300, 260]}, {"kind": "arrow", "from": [500, 500], "to": [300, 260], "text": "here"}, {"kind": "path", "points": [[10,10],[200,300],[400,120],[600,500]]}]}, {"tool": "show_card", "id": "a", "text": "# Title\n- one **bold** ~~gone~~\n- two `code`\n\n| a | b |\n|---|---|\n| 1 | 2 |", "near": [100, 100, 300, 260], "ring": true}, {"tool": "screenshot"}'),
        (Calls ('{"tool": "open_url", "url": "' + $page + '"}, {"tool": "wait", "duration": 2}, {"tool": "screenshot"}')),
        (Calls '{"tool": "scroll", "coordinate": [600, 500], "scroll_direction": "down", "scroll_amount": 5}, {"tool": "left_click", "coordinate": [500, 400]}, {"tool": "screenshot"}'),
        (Calls ('{"tool": "draw", "id": "d", "svg": "' + $svg + '"}, {"tool": "wait", "duration": 2}, {"tool": "move_card", "id": "a", "place": "top_right"}, {"tool": "screenshot"}')),
        (Calls '{"tool": "update_plan", "steps": [{"title": "one", "status": "done"}, {"title": "two", "status": "in_progress"}]}, {"tool": "left_click_drag", "start_coordinate": [300, 300], "coordinate": [700, 600]}, {"tool": "clear_cards"}, {"tool": "screenshot"}'))
    $script = "$env:TEMP\long.json"
    # (The made-up brain counts its own answers in one conversation: many rounds in a row.)
    [IO.File]::WriteAllText($script, (ConvertTo-Json @(1..60 | ForEach-Object { $round })))
    $python = (Get-Command python).Source
    $server = Start-Process $python -ArgumentList @("$PSScriptRoot\..\Tests\fake_api.py", $script) -PassThru -WindowStyle Hidden
    Start-Sleep 2
    $env:KITTE_FAKE_API = 'http://127.0.0.1:8798'
    [IO.File]::WriteAllText($inbox, '')
    $words += @('--task-delay', '2', '--task', '"write hello"', '--task-inbox', "`"$inbox`"")
}
$p = Start-Process $Hooks -ArgumentList $words -PassThru
$p.Handle | Out-Null
$random = New-Object Random 7
$area = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$turn = 0
while ((Get-Date) -lt $until -and -not $p.HasExited) {
    $turn++
    if ($Part -eq 'work') {
        # Whatever it asks: yes is not pressed here. The next request comes when it is free.
        if ((Get-Item $inbox).Length -eq 0) { try { [IO.File]::WriteAllText($inbox, 'write hello again') } catch { } }
        Start-Sleep 2
        continue
    }
    # The pointer goes over the capsule and away, in all directions.
    foreach ($i in 1..25) { [Kitte.Hand]::SetCursorPos([int]($area.Width * (0.3 + 0.7 * $random.NextDouble())), $area.Bottom - $random.Next(2, 130)) | Out-Null; Start-Sleep -Milliseconds 30 }
    if ($turn % 2) {
        foreach ($k in 0x11, 0x12, 0x4B) { [Kitte.Hand]::keybd_event($k, 1, 0, $none) }
        foreach ($k in 0x4B, 0x12, 0x11) { [Kitte.Hand]::keybd_event($k, 1, 2, $none) }
        Start-Sleep -Milliseconds 700
        [System.Windows.Forms.SendKeys]::SendWait('hello how are you, a longer line that goes on')
        [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    }
    if ($turn % 5 -eq 0) { $n = Start-Process notepad -PassThru; Start-Sleep -Milliseconds 800; Stop-Process -Id $n.Id -Force -ErrorAction SilentlyContinue }
    if ($turn % 7 -eq 0) { try { Set-DisplayResolution -Width $(if ($turn % 2) { 1600 } else { 1920 }) -Height $(if ($turn % 2) { 900 } else { 1080 }) -Force | Out-Null } catch { }; $area = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds }
}
$ran = [int] ((Get-Date) - $p.StartTime).TotalSeconds
if ($server) { try { (New-Object Net.WebClient).DownloadString('http://127.0.0.1:8798/log') -split "`n" | Select-Object -Last 3 } catch { }; Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue }
$bad = $p.HasExited
if ($bad) { Write-Host "FAIL  ${Part}: it ended by itself after $ran s, code $($p.ExitCode)" }
else {
    $p.Refresh()
    Write-Host "PASS  ${Part}: still open after $ran s, $turn turns, $([int]($p.WorkingSet64 / 1MB)) MB, $($p.HandleCount) handles, $($p.Threads.Count) threads"
    Stop-Process -Id $p.Id -Force
}
$last = "$env:KITTE_DATA\last-words.txt"
if ((Test-Path $last) -and (Get-Item $last).Length) {
    # (The calls that went round, and at the end who began it.)
    Get-Content $last -TotalCount 40 | ForEach-Object { Write-Host "      $_" }
    Write-Host '      ...'
    Get-Content $last -Tail 40 | ForEach-Object { Write-Host "      $_" }
}
$log = "$env:KITTE_DATA\voice.log"
if (Test-Path $log) {
    $lines = @(Get-Content $log)
    Write-Host "      log: $($lines.Count) lines, tasks: $(@($lines -match 'request from the inbox').Count)"
    $lines | Select-Object -Last 25 | ForEach-Object { Write-Host "      $_" }
    @($lines -match 'Exception \(0x|called itself') | Select-Object -First 10 | ForEach-Object { Write-Host "FAIL  $_"; $bad = $true }
}
exit [int] $bad
