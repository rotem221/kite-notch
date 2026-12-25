#!/bin/zsh
# Joins the four films of Windows into the whole one (kite-film.mp4 and its
# cover), the way tools/make_film.sh does for the Mac:
#   whole.sh <a headless Chromium> <folder with en/ask.mp4 ...> <out folder>
# The cover is the Mac film's own: it names no computer. Needs ffmpeg.
set -euo pipefail
here=${0:A:h} root=${0:A:h:h:h} browser=$1 films=${2:A} out=${3:A}
work=$(mktemp -d /tmp/kite-whole.XXXXXX)
trap 'rm -rf "${work:?}"' EXIT
rgb="scale=out_color_matrix=bt709:out_range=tv"
node "$here/render.mjs" "$browser" "$work" "$work" still around-ask,around-work,around-approve,around-draw,around-end
for l in en he; do (
  ffmpeg -v error -y -i "$root/site/media/$l/kite-film.mp4" -vf "select=eq(n\,30)" -frames:v 1 "$work/$l-cover.png"
  args=(-loop 1 -framerate 30 -t 2.8 -i "$work/$l-cover.png") parts="[0]format=gbrp,settb=1/30,setsar=1[p0];" n=1
  for c in ask work approve draw; do
    args+=(-i "$films/$l/$c.mp4" -loop 1 -framerate 30 -i "$work/$l/around-$c.png")
    parts+="[$n]scale=1296:810:flags=lanczos,format=gbrp[s$c];[$((n+1))][s$c]overlay=312:215:shortest=1:format=gbrp,format=gbrp,settb=1/30,setsar=1[p$c];"; n=$((n+2))
  done
  args+=(-loop 1 -framerate 30 -t 3.6 -i "$work/$l/around-end.png"); parts+="[$n]format=gbrp,settb=1/30,setsar=1[pe];"
  f=0.45 at=2.35 last=p0
  for pair in "ask 8" "work 12" "approve 9.5" "draw 13" "e 3.6"; do
    c=${pair% *} d=${pair#* }
    parts+="[$last][p$c]xfade=transition=fade:duration=$f:offset=${at}[x$c];"; last=x$c; at=$((at + d - f))
  done
  ffmpeg -v error -y $args -filter_complex "${parts}[$last]${rgb}[v]" -map "[v]" -r 30 -c:v libx264 -preset medium -crf 21 -pix_fmt yuv420p -colorspace bt709 -color_primaries bt709 -color_trc bt709 -movflags +faststart -an "$out/$l/win/kite-film.mp4"
) & done; wait
echo "made the whole film in both languages"
