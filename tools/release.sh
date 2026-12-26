#!/bin/zsh
# Makes the copy of Kitte to hand to someone: a disk image with the app and a
# short guide, in ~/Library/Developer/Kite Public/release, and beside it the file
# that copies already in use download as an update.
# To number, make and publish a version in one go: tools/new-version.sh
#
# tools/release.sh --notarize also has Apple check it, so that it opens without
# a block: the app goes to Apple's notary service through the account that is
# signed in to Xcode (a paid developer account), and comes back approved.
# Without it Kitte is signed for development, and the person allows it by hand
# in System Settings > Privacy & Security > Open Anyway.
set -euo pipefail
here=${0:A:h:h}
root="$HOME/Library/Developer/Kite Public"
out="$root/release"
version=$(/usr/libexec/PlistBuddy -c "Print CFBundleShortVersionString" "$here/Info.plist.in")

[[ -z "$(git -C "$here" status --porcelain)" ]] || { echo "commit first: a release is made from a clean tree"; exit 1; }

identity=$(security find-identity -v -p codesigning | grep -m1 -o '"Apple Development: [^"]*"' | tr -d '"' || true)
[[ -n "$identity" ]] || { echo "no signing certificate"; exit 1; }

log=$(swift build -c release --package-path "$here" --scratch-path "$root/build" 2>&1) || { print -r -- "$log" | grep error: | head; echo "build failed"; exit 1; }
bin="$root/build/release/Kitte"
# The test entrances must not be in a copy people get.
if (( $(strings -a "$bin" | grep -c KITTE_UPDATE_TEST || true) > 0 )); then echo "test hooks are in this build"; exit 1; fi

mkdir -p "$out"
stage=$(mktemp -d)
chmod 755 "$stage"  # becomes the root of the disk image
trap 'rm -rf "${stage:?}"' EXIT
app="$stage/Kitte.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp "$bin" "$app/Contents/MacOS/Kitte"
strip -S -x "$app/Contents/MacOS/Kitte" 2>/dev/null
sed -e "s/__BUILD__/$(git -C "$here" show -s --format=%cd --date=format:%Y%m%d%H%M HEAD)/" "$here/Info.plist.in" > "$app/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set KitteRelease true" "$app/Contents/Info.plist"  # a copy that updates itself
cp -X "$here/Resources/Assets.car" "$here/Resources/AppIcon.icns" "$app/Contents/Resources/"
cp -RX "$here"/Resources/*.lproj "$here/Resources/Intro" "$app/Contents/Resources/"  # what macOS asks, in both languages
cp "$here/LICENSE" "$app/Contents/Resources/LICENSE.txt"; cp "$here/docs/CREDITS.md" "$app/Contents/Resources/CREDITS.txt"  # every copy carries its license
xattr -cr "$app"
codesign --force --options runtime --entitlements "$here/Kitte.entitlements" --sign "$identity" "$app" 2>&1 | grep -v "replacing existing" || true
codesign --verify --strict "$app"

if [[ " $* " == *" --notarize "* ]]; then
  work=$(mktemp -d)
  trap 'rm -rf "${stage:?}" "${work:?}"' EXIT
  archive="$work/Kitte.xcarchive"
  mkdir -p "$archive/Products/Applications"
  ditto "$app" "$archive/Products/Applications/Kitte.app"
  team=$(codesign -dv "$app" 2>&1 | sed -n 's/^TeamIdentifier=//p')
  pb() { /usr/libexec/PlistBuddy -c "$2" "$1" > /dev/null; }
  info="$archive/Info.plist"
  pb "$info" "Add :ArchiveVersion integer 2"
  pb "$info" "Add :CreationDate date $(LC_ALL=C date)"
  pb "$info" "Add :Name string Kitte"
  pb "$info" "Add :SchemeName string Kitte"
  pb "$info" "Add :ApplicationProperties dict"
  pb "$info" "Add :ApplicationProperties:ApplicationPath string Applications/Kitte.app"
  for key in CFBundleIdentifier CFBundleShortVersionString CFBundleVersion; do
    pb "$info" "Add :ApplicationProperties:$key string $(/usr/libexec/PlistBuddy -c "Print $key" "$app/Contents/Info.plist")"
  done
  pb "$info" "Add :ApplicationProperties:SigningIdentity string Apple Development"
  pb "$info" "Add :ApplicationProperties:Team string $team"
  how="$work/how.plist"
  pb "$how" "Add :method string developer-id"
  pb "$how" "Add :teamID string $team"
  pb "$how" "Add :signingStyle string automatic"
  pb "$how" "Add :destination string upload"
  xcodebuild -exportArchive -archivePath "$archive" -exportPath "$work/sent" -exportOptionsPlist "$how" \
    -allowProvisioningUpdates > "$work/log" 2>&1 || { tail -5 "$work/log"; echo "Apple did not get it"; exit 1; }
  echo "sent to Apple, waiting for the answer"
  for try in {1..60}; do  # usually a few minutes
    xcodebuild -exportNotarizedApp -archivePath "$archive" -exportPath "$work/approved" > "$work/log" 2>&1 && break
    sleep 15
  done
  [[ -d "$work/approved/Kitte.app" ]] || { tail -5 "$work/log"; echo "no approval from Apple"; exit 1; }
  rm -rf "${app:?}"
  ditto "$work/approved/Kitte.app" "$app"
  xcrun stapler validate -q "$app"
  spctl -a "$app"
  identity="Developer ID, approved by Apple"
fi

cp "$here/docs/GUIDE.html" "$stage/קרא אותי.html"
cp "$here/docs/GUIDE.en.html" "$stage/Read Me.html"
xcrun SetFile -a E "$stage/קרא אותי.html" "$stage/Read Me.html"  # names without .html
ln -s /Applications "$stage/Applications"
ditto -c -k --keepParent "$app" "$out/Kitte-$version-update.zip"
# The window's look: a picture and the places of the icons (tools/make_installer_layout.sh).
mkdir "$stage/.background"
cp -X "$here/Resources/installer.tiff" "$stage/.background/"
cp -X "$here/Resources/installer.DS_Store" "$stage/.DS_Store"
dmg="$out/Kitte-$version.dmg"
hdiutil create -quiet -ov -volname Kitte -srcfolder "$stage" -format UDZO "$dmg"
# The image itself stays unsigned: macOS refuses to open a signed image that
# was not notarized too, and lets an unsigned one through to check the app.
echo "made $dmg (signed: ${identity%%:*})"
