#!/bin/zsh
# Draws every picture and animation of the documents again, in Hebrew
# (docs/media) and in English (docs/media/en), and puts the guide's pictures
# into docs/GUIDE.html and docs/GUIDE.en.html. Everything is drawn from the
# app's own views with invented content; nothing on the screen is captured.
#
# Needs ffmpeg, and a build with the test entrances:
#   swift build -c release --scratch-path "$HOME/Library/Developer/Kite Public/build-hooks" -Xswiftc -DKITTE_TEST_HOOKS
#
# tools/media/cat.json is a drawing a brain really made, with its real timing.
set -euo pipefail
here=${0:A:h:h}
bin="${KITTE_BIN:-$HOME/Library/Developer/Kite Public/build-hooks/release/Kitte}"
work=$(mktemp -d /tmp/kite-media.XXXXXX)
trap 'rm -rf "${work:?}"' EXIT

# In a bundle, so that the settings show the version.
mkdir -p "$work/Kitte.app/Contents/MacOS" "$work/Kitte.app/Contents/Resources"
cp "$bin" "$work/Kitte.app/Contents/MacOS/Kitte"; cp "$here/Info.plist.in" "$work/Kitte.app/Contents/Info.plist"
cp -R "$here"/Resources/*.lproj "$work/Kitte.app/Contents/Resources/"
bin="$work/Kitte.app/Contents/MacOS/Kitte"

draw() { local name=$1; shift; mkdir -p "$work/data-$name" "$work/$name"
  env -i HOME="$HOME" USER="$USER" PATH=/usr/bin:/bin TMPDIR="${TMPDIR:-/tmp}" KITTE_DATA="$work/data-$name" KITTE_VOICE_LOG="$work/$name.log" "$bin" "$@" > /dev/null 2>&1; }
gif() { ffmpeg -v error -y "${@:2}" "$1"; }  # out, then ffmpeg's inputs and filter
palette="split[a][b];[a]palettegen=max_colors=160:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle"
small="split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle"

for l in he en; do
  x=(); [[ $l == en ]] && x=(--english)
  draw reel-$l --reel "$work/reel-$l" $x &
  draw pages-$l --welcome-demo "$work/pages-$l" $x &
  draw cards-$l --cards-demo "$work/cards-$l" $x &
done
# (The settings have a side of glass: only a real window draws it.)
for l in he en; do for look in light dark; do
  x=(); [[ $l == en ]] && x+=(--english); [[ $look == dark ]] && x+=(--dark)
  draw set-$l-$look --ui-check "$work/set-$l-$look" $x &
done; done
draw cat --draw-demo "$here/tools/media/cat.json" "$work/cat" &
wait

page() { # language, page, scene, seconds: the page with its moving picture
  local w="$work/pages-$1"
  ffmpeg -v error -y -loop 1 -framerate 15 -i "$w/$2.png" -framerate 15 -i "$work/reel-$1/$3/%03d.png" -loop 1 -framerate 15 -i "$w/mask.png" \
    -filter_complex "[0]scale=500:590,format=rgb24[p];[1]scale=444:277,format=rgba[r];[2]format=gray[m];[r][m]alphamerge[k];[p][k]overlay=28:28:shortest=1,format=rgb24,fps=10" -t $4 -c:v ffv1 "$w/$2.mkv"; }
still() { ffmpeg -v error -y -loop 1 -framerate 10 -i "$work/pages-$1/$2.png" -vf "scale=500:590,format=rgb24" -t 2.5 -c:v ffv1 "$work/pages-$1/$2.mkv"; }
fit() { ffmpeg -v error -y -i "$1" -frames:v 1 -update 1 -vf "scale=$3:-1:flags=lanczos" "$2"; }

for l in he en; do
  (
    m="$here/docs/media"; [[ $l == en ]] && m="$m/en"
    r="$work/reel-$l" w="$work/pages-$l" c="$work/cards-$l"; mkdir -p "$m"
    for k in talk work approve text tell teach follow loop; do gif "$m/$k.gif" -framerate 15 -i "$r/$k/%03d.png" -vf "scale=720:-1:flags=lanczos,$palette" & done
    gif "$m/permission.gif" -framerate 15 -i "$r/permit/%03d.png" -filter_complex "scale=720:-1,fps=12,$small" &
    ffmpeg -v error -y -i "$w/picture-talk.png" -frames:v 1 -update 1 -vf "scale=444:277,format=rgba,alphaextract,format=gray" "$w/mask.png"
    page $l step-1-talk talk 7 & page $l step-2-work work 9.5 & page $l step-3-approve approve 8 & page $l step-4-more text 9.5 &
    still $l step-5-brain & still $l step-6-permissions &
    wait
    for n in step-1-talk step-2-work step-3-approve step-4-more step-5-brain step-6-permissions; do print -r -- "file '$w/$n.mkv'"; done > "$w/list.txt"
    gif "$m/onboarding.gif" -f concat -safe 0 -i "$w/list.txt" -filter_complex "$small" &
    fit "$w/step-1-talk.png" "$m/screen-talk.png" 560; fit "$w/step-5-brain.png" "$m/screen-brain.png" 560; fit "$w/step-6-permissions.png" "$m/screen-permissions.png" 560
    cp "$work/set-$l-light/settings-voice.png" "$m/screen-settings.png"; cp "$work/set-$l-dark/settings-voice.png" "$m/screen-settings-dark.png"
    cp "$w/update.png" "$m/screen-update.png"; cp "$r"/architecture{,-dark}.png "$m/"
    cp "$c/3-done-list.png" "$m/card-list.png"; cp "$c/10-table.png" "$m/card-table.png"; cp "$c/5-steps.png" "$m/card-steps.png"
    wait
  ) &
done
# The drawing at twice its real speed; the finished picture stays a moment.
gif "$here/docs/media/draw.gif" -framerate 20 -i "$work/cat/f%04d.png" -filter_complex "crop=716:860,scale=400:-1:flags=lanczos,fps=10,tpad=stop_mode=clone:stop_duration=2.5,$palette" &
wait

for l in he en; do
  file="$here/docs/GUIDE.html"; [[ $l == en ]] && file="$here/docs/GUIDE.en.html"
  [[ -f "$file" ]] || continue
  for k in talk work approve; do sips -s format jpeg -s formatOptions 80 --resampleWidth 888 "$work/pages-$l/picture-$k.png" --out "$work/$l-$k.jpg" > /dev/null; done
  python3 -I - "$file" "$work/$l-"{talk,work,approve}.jpg <<'P'
import base64, re, sys
file, *pictures = sys.argv[1:]; s = open(file, encoding="utf8").read(); left = iter(pictures)
s, n = re.subn(r'src="data:image/[^"]*"', lambda m: 'src="data:image/jpeg;base64,' + base64.b64encode(open(next(left), "rb").read()).decode() + '"', s)
assert n == 3, n; open(file, "w", encoding="utf8").write(s)
P
done
echo "made docs/media and docs/media/en"
