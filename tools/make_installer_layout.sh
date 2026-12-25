#!/bin/zsh
# Lays out the disk image's window once, with the Finder, and keeps the result
# in Resources/installer.DS_Store for every release. Run again only when the
# picture or the places of the icons change. Opens a Finder window for a moment.
set -euo pipefail
here=${0:A:h:h}
work=$(mktemp -d /tmp/kite-installer.XXXXXX);  # a neutral path: the Finder writes it into the layout
 trap 'hdiutil detach -quiet "$work/mnt" 2>/dev/null || true; rm -rf "${work:?}"' EXIT
mkdir -p "$work/stage/.background" "$work/stage/Kitte.app/Contents"
cp "$here/Resources/installer.tiff" "$work/stage/.background/"
cp "$here/docs/GUIDE.html" "$work/stage/קרא אותי.html"
cp "$here/docs/GUIDE.en.html" "$work/stage/Read Me.html"
xcrun SetFile -a E "$work/stage/קרא אותי.html" "$work/stage/Read Me.html"  # names without .html
ln -s /Applications "$work/stage/Applications"
hdiutil create -quiet -volname Kitte -srcfolder "$work/stage" -format UDRW -size 40m "$work/a.dmg"
[[ ! -e /Volumes/Kitte ]] || { echo "a disk named Kitte is already open: eject it first"; exit 1; }
hdiutil attach -quiet -nobrowse -noautoopen "$work/a.dmg"
osascript <<'A'
tell application "Finder"
  tell disk "Kitte"
    open
    set w to container window
    set current view of w to icon view
    set toolbar visible of w to false
    set statusbar visible of w to false
    set bounds of w to {200, 160, 840, 588}
    set o to icon view options of w
    set arrangement of o to not arranged
    set icon size of o to 112
    set text size of o to 13
    set background picture of o to file ".background:installer.tiff"
    set position of item "Kitte.app" of w to {150, 165}
    set position of item "Applications" of w to {490, 165}
    set position of item "קרא אותי.html" of w to {390, 302}
    set position of item "Read Me.html" of w to {250, 302}
    update without registering applications
    delay 1.5
    close
  end tell
end tell
A
sync; sleep 1
cp /Volumes/Kitte/.DS_Store "$here/Resources/installer.DS_Store"
hdiutil detach -quiet /Volumes/Kitte
echo "saved Resources/installer.DS_Store"
