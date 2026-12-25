#!/bin/zsh
# Draws the film and the pictures of the web page (site/media) in both
# languages, from the app's own shapes and cards. Nothing is taken from the
# screen. Needs ffmpeg, Python with numpy and Pillow, and a build with the
# test entrances (see tools/make_media.sh).
set -euo pipefail
here=${0:A:h:h}
bin="${KITTE_BIN:-$HOME/Library/Developer/Kite Public/build-hooks/release/Kitte}"
work=$(mktemp -d /tmp/kite-film.XXXXXX)
trap 'rm -rf "${work:?}"' EXIT
mkdir -p "$here"/site/media/{en,he}

python3 "$here/tools/media/dunes.py" "$work"
for l in en he; do for c in ask work approve draw boards; do
  x=(); [[ $l == en ]] && x=(--english)
  mkdir -p "$work/$l" "$work/data-$l-$c"
  KITTE_DATA="$work/data-$l-$c" KITTE_VOICE_LOG="$work/$l-$c.log" "$bin" --film "$work/day.jpg" "$here/tools/media/cat.json" "$work/$l" --only $c $x > /dev/null 2>&1 &
done; for c in follow text tell teach; do
  x=(); [[ $l == en ]] && x=(--english)
  mkdir -p "$work/data-$l-$c"
  KITTE_DATA="$work/data-$l-$c" KITTE_VOICE_LOG="$work/$l-$c.log" "$bin" --reel "$work/$l" --only $c --smooth $x > /dev/null 2>&1 &
done; done; wait

webp() { python3 -c 'import sys; from PIL import Image; Image.open(sys.argv[1]).save(sys.argv[2], quality=92, method=6)' "$1" "$2"; }
colour=(-pix_fmt yuv420p -colorspace bt709 -color_primaries bt709 -color_trc bt709 -movflags +faststart -an)
rgb="scale=out_color_matrix=bt709:out_range=tv"
for l in en he; do (
  w="$work/$l" m="$here/site/media/$l"
  typeset -A still=(ask 200 work 200 approve 185 draw 388)
  for c in ask work approve draw; do
    ffmpeg -v error -y -framerate 30 -i "$w/$c/%04d.jpg" -vf "$rgb" -c:v libx264 -preset medium -crf 22 $colour "$m/$c.mp4" &
    ffmpeg -v error -y -i "$w/$c/$(printf %04d $still[$c]).jpg" -vf scale=1344:-1 -q:v 4 "$m/$c.jpg"
  done
  # The four sentences further down the page.
  still=(follow 324 text 100 tell 225 teach 108)
  for c in follow text tell teach; do
    ffmpeg -v error -y -framerate 30 -i "$w/$c/%03d.png" -vf "$rgb" -c:v libx264 -preset medium -crf 20 $colour "$m/$c.mp4" &
    ffmpeg -v error -y -i "$w/$c/$(printf %03d $still[$c]).png" -q:v 3 "$m/$c.jpg"
  done; wait
  # The whole film: the cover, the four chapters inside a laptop, the end.
  n=0 args=() parts=""
  args+=(-loop 1 -framerate 30 -t 2.8 -i "$w/cover.png"); parts+="[0]format=gbrp,settb=1/30,setsar=1[p0];"; n=1
  for c in ask work approve draw; do
    args+=(-framerate 30 -i "$w/$c/%04d.jpg" -loop 1 -framerate 30 -i "$w/board-$c.png")
    parts+="color=black:1920x1080:r=30[k$c];[$n]scale=1378:862[s$c];[k$c][s$c]overlay=271:235:shortest=1[u$c];[u$c][$((n+1))]overlay=0:0:shortest=1,format=gbrp,settb=1/30,setsar=1[p$c];"; n=$((n+2))
  done
  args+=(-loop 1 -framerate 30 -t 3.6 -i "$w/end.png"); parts+="[$n]format=gbrp,settb=1/30,setsar=1[pe];"
  f=0.45; at=$((2.8 - f)); last=p0
  for pair in "ask 8" "work 12" "approve 9.5" "draw 13" "e 3.6"; do
    c=${pair% *} d=${pair#* }
    parts+="[$last][p$c]xfade=transition=fade:duration=$f:offset=${at}[x$c];"; last=x$c; at=$((at + d - f))
  done
  ffmpeg -v error -y $args -filter_complex "${parts}[$last]${rgb}[v]" -map "[v]" -r 30 -c:v libx264 -preset medium -crf 20 $colour "$m/kite-film.mp4"
  ffmpeg -v error -y -i "$w/cover.png" -q:v 3 "$m/film.jpg"; ffmpeg -v error -y -i "$w/share.png" -q:v 3 "$m/share.jpg"
  for c in done-list steps table; do webp "$w/card-$c.png" "$m/card-$c.webp"; done
) & done
webp "$work/en/laptop.png" "$here/site/media/laptop.webp"
cp "$work"/{day,night}.jpg "$here/site/media/"
wait
echo "made site/media"
