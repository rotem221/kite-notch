#!/bin/bash
# Builds Kitte for Windows on a Mac (or Linux): the core's tests, and then the
# program itself for Windows x64 and arm64, in out/Kitte. It installs nothing.
# The installer is made on a Windows PC only: tools\build.ps1.
#
#   tools/build.sh                              the tests and both programs
#   tools/build.sh --only win-x64               one of them
#   tools/build.sh -p:KitteRepository=owner/name what the build should know
#   DOTNET=/path/to/dotnet tools/build.sh       another .NET than the one in PATH
set -euo pipefail
cd "$(dirname "$0")/.."

fail() { echo "" >&2; echo "Stopped: $1" >&2; exit 1; }

DOTNET="${DOTNET:-dotnet}"
name="Kitte"
targets=(win-x64 win-arm64)
properties=()
while [ $# -gt 0 ]; do
    case "$1" in
        --only)
            case "${2:-}" in win-x64|win-arm64) targets=("$2") ;; *) fail "--only takes win-x64 or win-arm64." ;; esac
            shift ;;
        -p:*=*)
            properties+=("$1") ;;
        *) fail "I do not know \"$1\". The start of tools/build.sh lists what it takes." ;;
    esac
    shift
done

command -v "$DOTNET" >/dev/null 2>&1 || fail ".NET SDK 10.0.405 is missing. It is at https://dotnet.microsoft.com/download/dotnet/10.0"
"$DOTNET" --list-sdks | grep -q '^10\.' || fail ".NET SDK 10.0.405 is missing (another version is here). It is at https://dotnet.microsoft.com/download/dotnet/10.0"
for paper in LICENSE docs/CREDITS.md App/Assets/Fonts/OFL.txt; do [ -f "$paper" ] || fail "$paper is missing."; done

out="$PWD/out/$name"
# What the build keeps for itself.
work="$PWD/out/build/$name"

echo "== The core's tests"
"$DOTNET" run --project Tests -c Release --artifacts-path "$work" ${properties[@]+"${properties[@]}"} || fail "a test did not pass, or the core did not build."

for target in "${targets[@]}"; do
    echo "== $name for $target"
    rm -rf "${out:?}/$target"
    "$DOTNET" publish App/Kitte.App.csproj -c Release -r "$target" --self-contained true --artifacts-path "$work" -o "$out/$target" \
        -p:PublishReadyToRun=true -p:PublishSingleFile=false -p:DebugType=none ${properties[@]+"${properties[@]}"} || fail "the program for $target did not build."
    [ -f "$out/$target/Kitte.exe" ] || fail "there is no Kitte.exe in $out/$target."
    # (The folder it was built in, which may hold a person's name.)
    if grep -qF "$PWD" "$out/$target/Kitte.Core.dll" "$out/$target/Kitte.dll"; then fail "the program holds the name of the folder it was built in."; fi
    cp LICENSE "$out/$target/LICENSE.txt"
    cp docs/CREDITS.md "$out/$target/CREDITS.txt"
    cp App/Assets/Fonts/OFL.txt "$out/$target/Rubik-OFL.txt"
done

echo ""
echo "Done: $out"
echo "Copy the folder win-x64 (most PCs) or win-arm64 to a Windows PC and open Kitte.exe in it."
