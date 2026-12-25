#!/bin/zsh
# Publishes a new version of Kitte, for the Mac and for Windows together, to the
# public GitHub repository. Every copy in use offers it to its owner within a
# few hours, each with the file of its own system.
#
# Usage: tools/new-version.sh 1.0.1 "מה חדש" "What is new" ["עוד" "More" ...]
# (what is new comes in pairs: a line in Hebrew, then the same line in English)
#
# Sets the number, runs the tests, makes the disk image and the update file,
# uploads the code and the version as a draft. A Windows at GitHub then builds
# and tries Kitte-Setup.exe, adds it, and publishes the version.
set -euo pipefail
cd "${0:A:h}/.."
repo="rotem221/kite-notch"
version="${1:?which version? for example 1.0.1}"; shift
[[ $# -gt 0 && $(($# % 2)) -eq 0 ]] || { echo "say what is new in pairs: a line in Hebrew, then the same in English"; exit 1; }
[[ "$version" =~ '^[0-9]+\.[0-9]+\.[0-9]+$' ]] || { echo "a version looks like 1.0.1"; exit 1; }
[[ "$(git branch --show-current)" == main && -z "$(git status --porcelain)" ]] || { echo "commit everything on main first"; exit 1; }

last=$(gh release list -R "$repo" --exclude-drafts --limit 1 --json tagName -q '.[0].tagName // "v0.0.0"')
[[ "v$version" != "$last" && "$(printf '%s\nv%s\n' "$last" "$version" | sort -V | tail -1)" == "v$version" ]] || { echo "$version is not newer than $last"; exit 1; }

swift test --scratch-path "$HOME/Library/Developer/Kite Public/test" --filter KitteKitTests > /tmp/kite-tests.$$ 2>&1 || { grep -E "✘|error:" /tmp/kite-tests.$$ | head; echo "tests failed: nothing sent"; exit 1; }
rm -f /tmp/kite-tests.$$

if [[ "$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' Info.plist.in)" != "$version" ]]; then
  sed -i '' -E "/CFBundleShortVersionString/s/<string>[^<]*</<string>$version</" Info.plist.in
  sed -i '' -E "s/^גרסה [0-9.]+ ·/גרסה $version ·/" README.he.md
  sed -i '' -E "s/^Version [0-9.]+ ·/Version $version ·/" README.md
  sed -i '' -E "s/<Version>[0-9.]+</<Version>$version</" Windows/Directory.Build.props
  sed -i '' -E "s/^Version [0-9.]+ ·/Version $version ·/" Windows/README.md
  sed -i '' -E "s/^גרסה [0-9.]+ ·/גרסה $version ·/" Windows/README.he.md
  git commit -qam "Kitte $version"
fi
tools/release.sh --notarize
notes=$(for he en in "$@"; do print -r -- "- $he"; done; print "\n## English\n"; for he en in "$@"; do print -r -- "- $en"; done)
git push "https://github.com/$repo.git" main:main
out="$HOME/Library/Developer/Kite Public/release"
# A draft until the files of both systems are up: nobody is offered half a version. An upload
# that hangs is cut off and tried again.
gh release create "v$version" -R "$repo" --draft --target main --title "Kitte $version" --notes "$notes" > /dev/null
# The installer has the same name in every version: the site links to it.
cp "$out/Kitte-$version.dmg" "$out/Kitte.dmg"
for file in "$out/Kitte.dmg#קובץ התקנה · Installer: Kitte $version" "$out/Kitte-$version-update.zip#לעדכון מתוך Kitte · Used by updates (no need to download)"; do
  for try in 1 2 3 4; do
    [[ $try -lt 4 ]] || { echo "the upload failed: the version is a draft on GitHub, not published"; exit 1; }
    perl -e 'alarm 90; exec @ARGV' gh release upload "v$version" -R "$repo" --clobber "$file" && break
  done
done
gh workflow run windows.yml -R "$repo" -f release="v$version"
echo "$version is ready for the Mac, and still a draft. In about half an hour, when the installer"
echo "for Windows was built and tried, it is published for both. If that fails it stays a draft:"
echo "gh run list -R $repo --workflow windows.yml --limit 1"
