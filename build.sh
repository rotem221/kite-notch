#!/bin/zsh
# Builds Kitte and installs it to ~/Applications/Kitte.app.
# Build products live in ~/Library/Developer/Kite Public, outside the repo.
#
# Usage: ./build.sh            release build, install
#        ./build.sh --debug    debug build, install
#        ./build.sh --open     install, then quit the running copy and open the new one
#        ./build.sh --test-hooks   for checks only: accepts --task, --heard and the like
#
# For a copy to give to someone: tools/release.sh
#
# Permissions (Accessibility, Screen Recording) are tied to the code signature.
# Sign with an "Apple Development" certificate so they survive rebuilds:
#   SIGN_IDENTITY="Apple Development: you@example.com (TEAMID)" ./build.sh
set -euo pipefail
here=${0:A:h}
exe="Kitte"
display="Kitte"
scratch="$HOME/Library/Developer/Kite Public/build"
config=release
[[ " $* " == *" --debug "* ]] && config=debug

hooks=()
if [[ " $* " == *" --test-hooks "* ]]; then
  hooks=(-Xswiftc -DKITTE_TEST_HOOKS)
  scratch="$HOME/Library/Developer/Kite Public/build-hooks"
fi

identity="${SIGN_IDENTITY:-}"
if [[ -z "$identity" ]]; then
  identity=$(security find-identity -v -p codesigning 2>/dev/null | grep -m1 -o '"Apple Development: [^"]*"' | tr -d '"' || true)
fi
[[ -n "$identity" ]] || identity=-

build_log=$(mktemp)
build_ok=1
swift build -c "$config" --package-path "$here" --scratch-path "$scratch" $hooks > "$build_log" 2>&1 || build_ok=0
grep -E "error|warning:|Build complete" "$build_log" | grep -v "^\[" || true
rm -f "$build_log"
[[ "$build_ok" == 1 ]] || { echo "build failed"; exit 1; }
bin="$scratch/$config/$exe"
[[ -x "$bin" ]] || { echo "build failed"; exit 1; }
stale=$(find "$here/Sources" -name '*.swift' -newer "$bin" | head -1)
if [[ -n "$stale" ]]; then
  echo "build failed: binary is older than $stale"
  swift build -c $config --package-path "$here" --scratch-path "$scratch" 2>&1 | grep -E "error" | head -20
  exit 1
fi

app="$HOME/Applications/$display.app"
mkdir -p "$HOME/Applications"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp "$bin" "$app/Contents/MacOS/$exe"
sed -e "s/__BUILD__/$(date +%Y%m%d%H%M)/" "$here/Info.plist.in" > "$app/Contents/Info.plist"
cp -R "$here"/Resources/*.lproj "$here/Resources/Intro" "$app/Contents/Resources/"
cp "$here/LICENSE" "$app/Contents/Resources/LICENSE.txt"; cp "$here/docs/CREDITS.md" "$app/Contents/Resources/CREDITS.txt"
if [[ -d "$here/Icon/AppIcon.icon" ]]; then
  car="$here/Resources/Assets.car"
  if [[ ! -f "$car" || -n "$(find "$here/Icon/AppIcon.icon" -newer "$car" | head -1)" ]]; then
    "$here/tools/make_icon.sh" || echo "icon build skipped (actool failed)"
  fi
  [[ -f "$car" ]] && cp -X "$car" "$here/Resources/AppIcon.icns" "$app/Contents/Resources/"
fi
xattr -cr "$app"
codesign --force --options runtime --entitlements "$here/Kitte.entitlements" --sign "$identity" "$app" 2>&1 | grep -v "replacing existing signature" || true
echo "installed $app (signed: ${identity})"

if [[ " $* " == *" --open "* ]]; then
  osascript -e "quit app \"$display\"" 2>/dev/null || true
  sleep 0.5
  open "$app"
fi
