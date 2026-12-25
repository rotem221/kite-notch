# Builds Kitte on a Windows PC: the core's tests, then the program itself for
# x64 and arm64 in out\Kitte, and then the installer, out\Kitte\Kitte-Setup.exe,
# when Inno Setup 6 is on the PC. It installs nothing.
#
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1
#
#   -Only win-x64                     one kind of PC, in half the time
#   -p:Name=value                     what the build should know; several: -p:"A=1,B=2"
#   -SkipTests                        goes on without the core's tests
#   -SignCommand 'signtool.exe sign /fd SHA256 /a $f'
#                                     signs Kitte.exe and the installer ($f is the file)
param(
    [ValidateSet('win-x64', 'win-arm64')] [string] $Only,
    [Alias('p')] [string[]] $Property = @(),
    [string] $SignCommand,
    [switch] $SkipTests
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

function Stop-Build([string] $Why) {
    Write-Host ''
    Write-Host "Stopped: $Why" -ForegroundColor Red
    exit 1
}

$properties = @($Property | ForEach-Object { $_ -split ',' } | Where-Object { $_ } | ForEach-Object { "-p:$_" })
$name = 'Kitte'
$targets = @('win-x64', 'win-arm64')
if ($Only) { $targets = @($Only) }

$missing = '.NET SDK 10.0.405 is missing. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 (under SDK, Windows, x64), open a new PowerShell window and try again.'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Stop-Build $missing }
if (-not (@(& dotnet --list-sdks) -match '^10\.')) { Stop-Build $missing }
foreach ($paper in 'LICENSE', 'docs\CREDITS.md', 'App\Assets\Fonts\OFL.txt') {
    if (-not (Test-Path $paper)) { Stop-Build "$paper is missing." }
}

$here = (Get-Location).Path
$out = Join-Path $here "out\$name"
# What the build keeps for itself.
$work = Join-Path $here "out\build\$name"

# $f and $q are Inno Setup's names for the file and for a quotation mark.
function Invoke-Sign([string] $File) {
    $line = $SignCommand.Replace('$f', "`"$File`"").Replace('$q', '"')
    & cmd.exe /d /s /c "`"$line`""
    if ($LASTEXITCODE -ne 0) { Stop-Build "$File was not signed." }
}

if ($SkipTests) { Write-Host "== The core's tests were skipped" -ForegroundColor Yellow }
else {
    Write-Host "== The core's tests"
    & dotnet run --project Tests -c Release --artifacts-path $work @properties
    if ($LASTEXITCODE -ne 0) { Stop-Build 'a test did not pass, or the core did not build. Copy what is written above. To try the program anyway, add -SkipTests.' }
}

foreach ($target in $targets) {
    Write-Host "== $name for $target"
    $folder = Join-Path $out $target
    if (Test-Path $folder) {
        try { Remove-Item $folder -Recurse -Force }
        catch { Stop-Build "$folder is in use. If Kitte was opened from there, quit it and try again." }
    }
    & dotnet publish App\Kitte.App.csproj -c Release -r $target --self-contained true --artifacts-path $work -o $folder `
        '-p:PublishReadyToRun=true' '-p:PublishSingleFile=false' '-p:DebugType=none' @properties
    if ($LASTEXITCODE -ne 0) { Stop-Build "the program for $target did not build." }
    if (-not (Test-Path "$folder\Kitte.exe")) { Stop-Build "there is no Kitte.exe in $folder." }
    $core = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes("$folder\Kitte.Core.dll"))
    # (The folder it was built in, which may hold a person's name.)
    if ($core.Contains("$PWD")) { Stop-Build 'the program holds the name of the folder it was built in.' }
    Copy-Item LICENSE "$folder\LICENSE.txt"
    Copy-Item docs\CREDITS.md "$folder\CREDITS.txt"
    Copy-Item App\Assets\Fonts\OFL.txt "$folder\Rubik-OFL.txt"
    if ($SignCommand) { foreach ($file in 'Kitte.exe', 'Kitte.dll', 'Kitte.Core.dll') { Invoke-Sign "$folder\$file" } }
}

Write-Host ''
Write-Host "The program: $out"
if ($targets -notcontains 'win-x64') {
    Write-Host 'No installer: it needs win-x64 too.'
    exit 0
}

$places = @(${env:ProgramFiles(x86)}, $env:ProgramFiles, "$env:LOCALAPPDATA\Programs") | Where-Object { $_ }
$iscc = $places | ForEach-Object { "$_\Inno Setup 6\ISCC.exe" } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    Write-Host 'No installer: Inno Setup 6 is not on this PC. It is at https://jrsoftware.org/isdl.php . Kitte.exe works without it.'
    exit 0
}

Write-Host '== The installer'
$version = @(& dotnet msbuild App\Kitte.App.csproj -getProperty:Version @properties)[-1].Trim()
$site = "$(@(& dotnet msbuild App\Kitte.App.csproj -getProperty:KitteSite @properties)[-1])".Trim()
if ($LASTEXITCODE -ne 0 -or $version -notmatch '^\d+(\.\d+){1,3}$') { Stop-Build "the version could not be read ($version)." }
$options = @("/DAppVersion=$version", "/DX64=$out\win-x64", "/DOutput=$out")
if ($targets -contains 'win-arm64') { $options += "/DArm64=$out\win-arm64" }
if ($site) {
    if ($site -notmatch '^https://') { $site = "https://$site" }
    $options += "/DSite=$site"
}
if ($SignCommand) {
    # (Through a small file: a command with quotation marks does not pass whole on a command line.)
    New-Item $work -ItemType Directory -Force | Out-Null
    $sign = Join-Path $work 'sign.cmd'
    Set-Content $sign ('@' + $SignCommand.Replace('%', '%%').Replace('$q', '"').Replace('$f', '"%~1"')) -Encoding Default
    $options += '/DSignTool=kite', "/Skite=`$q$sign`$q `$f"
}
& $iscc /Qp @options installer\Kitte.iss
if ($LASTEXITCODE -ne 0) { Stop-Build 'the installer was not made.' }
$setup = Join-Path $out 'Kitte-Setup.exe'
if (-not (Test-Path $setup)) { Stop-Build "there is no $setup." }
Write-Host ''
Write-Host "The installer: $setup"
