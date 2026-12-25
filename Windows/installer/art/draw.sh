#!/bin/zsh
# Draws the pictures of the installer (side-*.png and mark-*.png) from side.svg
# and mark.svg, on a Mac with Google Chrome. Needed only when a drawing changes.
set -euo pipefail
cd "${0:A:h}"
chrome="${CHROME:-/Applications/Google Chrome.app/Contents/MacOS/Google Chrome}"
work=$(mktemp -d); trap 'rm -rf "${work:?}"' EXIT
draw() { # svg, width, height, picture
  print -r -- "<!doctype html><style>*{margin:0}svg{display:block;width:$2px;height:$3px}</style>$(<$1)" > "$work/$4.html"
  "$chrome" --headless=new --disable-gpu --hide-scrollbars --user-data-dir="$work/$4" --default-background-color=00000000 \
    --window-size=$2,$3 --screenshot="$PWD/$4" "file://$work/$4.html" 2>/dev/null; }
# The sizes that Windows needs at 100%, 150% and 250%.
draw side.svg 202 386 side-100.png
draw side.svg 336 643 side-150.png
draw side.svg 534 1022 side-250.png
draw mark.svg 58 58 mark-100.png
draw mark.svg 97 97 mark-150.png
draw mark.svg 159 159 mark-250.png
