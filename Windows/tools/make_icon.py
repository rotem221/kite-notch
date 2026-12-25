#!/usr/bin/env python3
"""Draws App/Assets/Kitte.ico from the two layers of the Mac icon.

python3 Windows/tools/make_icon.py [--png folder]

Needs nothing but Python itself: the shapes are read from
Icon/AppIcon.icon/Assets/{back,front}.svg and drawn here, each size on its
own (a small icon that is only scaled down turns into a smudge).
--png also saves every size as a picture, to look at.
"""
import math
import re
import struct
import sys
import xml.etree.ElementTree as ET
import zlib
from pathlib import Path

HERE = Path(__file__).resolve().parent.parent
LAYERS = HERE.parent / "Icon" / "AppIcon.icon" / "Assets"
SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
SIDE = 1024.0           # both layers are drawn on 1024 x 1024
CORNER = 0.225          # of the side
ROWS = 16               # lines looked at in each row of pixels
SVG = "{http://www.w3.org/2000/svg}"


def rgb(text):
    return tuple(int(text[i:i + 2], 16) for i in (1, 3, 5))


def sky():
    """The stops of the gradient, which runs from corner to corner."""
    stops = ET.parse(LAYERS / "back.svg").getroot().iter(SVG + "stop")
    return [(float(s.get("offset")), rgb(s.get("stop-color"))) for s in stops]


def kite():
    """Every shape as a list of points, on the 1024 square; and their colour."""
    group = ET.parse(LAYERS / "front.svg").getroot().find(SVG + "g")
    move = re.search(r"translate\(([\d.-]+)[ ,]+([\d.-]+)\)", group.get("transform"))
    scale = float(re.search(r"scale\(([\d.]+)\)", group.get("transform")).group(1))
    dx, dy = float(move.group(1)), float(move.group(2))
    shapes, colour = [], None
    for path in group.iter(SVG + "path"):
        colour = rgb(path.get("fill"))
        shapes += [[(x * scale + dx, y * scale + dy) for x, y in s] for s in outline(path.get("d"))]
    return shapes, colour


def outline(d):
    """M, L, Q, C and Z, the only ones these files use, as straight lines."""
    parts = re.findall(r"[A-Za-z]|-?\d*\.?\d+", d)
    shapes, now, at, command = [], [], 0, None

    def take(n):
        nonlocal at
        pairs = [float(v) for v in parts[at:at + 2 * n]]
        at += 2 * n
        return list(zip(pairs[::2], pairs[1::2]))

    while at < len(parts):
        if parts[at].isalpha():
            command = parts[at]
            at += 1
        if command == "Z":
            shapes.append(now)
            now = []
        elif command in "ML":
            now += take(1)
        elif command in "QC":
            points = [now[-1]] + take(2 if command == "Q" else 3)
            now += [bezier(points, i / 24) for i in range(1, 25)]
        else:
            raise SystemExit(f"make_icon.py does not know the path command {command}")
    return shapes


def bezier(points, t):
    while len(points) > 1:
        points = [((1 - t) * a[0] + t * b[0], (1 - t) * a[1] + t * b[1]) for a, b in zip(points, points[1:])]
    return points[0]


def rounded(side, radius):
    points = []
    for cx, cy, start in [(side - radius, radius, -90), (side - radius, side - radius, 0), (radius, side - radius, 90), (radius, radius, 180)]:
        for i in range(25):
            a = math.radians(start + i * 90 / 24)
            points.append((cx + radius * math.cos(a), cy + radius * math.sin(a)))
    return points


def cover(shape, size):
    """How much of every pixel the shape covers, 0 to 1."""
    out = [[0.0] * size for _ in range(size)]
    edges = list(zip(shape, shape[1:] + shape[:1]))
    for line in range(size * ROWS):
        y = (line + 0.5) / ROWS
        crossings = sorted(a[0] + (y - a[1]) * (b[0] - a[0]) / (b[1] - a[1]) for a, b in edges if (a[1] <= y) != (b[1] <= y))
        row = out[line // ROWS]
        for left, right in zip(crossings[::2], crossings[1::2]):
            left, right = max(0.0, left), min(float(size), right)
            for x in range(int(left), min(size, math.ceil(right))):
                row[x] += max(0.0, min(right, x + 1) - max(left, x)) / ROWS
    return out


def draw(size):
    stops, (shapes, ink) = sky(), kite()
    # Seen small, the kite needs more of the square.
    grow = 1.22 if size <= 24 else 1.12 if size <= 48 else 1.0
    xs = [p[0] for s in shapes for p in s]
    ys = [p[1] for s in shapes for p in s]
    mx, my = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2
    k = size / SIDE
    # (From its own middle to the middle of the square, as it grows.)
    pull = min(1.0, (grow - 1) / 0.22)
    cx, cy = mx + (SIDE / 2 - mx) * pull, my + (SIDE / 2 - my) * pull
    shapes = [[(((x - mx) * grow + cx) * k, ((y - my) * grow + cy) * k) for x, y in s] for s in shapes]
    body = cover(rounded(size, size * CORNER), size)
    layers = [cover(s, size) for s in shapes]
    rows = []
    for y in range(size):
        row = bytearray([0])
        for x in range(size):
            t = (x + y + 1) / (2 * size)
            after = next((i for i, s in enumerate(stops) if s[0] >= t), len(stops) - 1)
            a, b = stops[max(0, after - 1)], stops[after]
            part = 0 if b[0] == a[0] else (t - a[0]) / (b[0] - a[0])
            dark = min(1.0, sum(l[y][x] for l in layers))
            for i in range(3):
                back = a[1][i] + (b[1][i] - a[1][i]) * part
                row.append(round(back + (ink[i] - back) * dark))
            row.append(round(255 * min(1.0, body[y][x])))
        rows.append(bytes(row))
    return png(size, b"".join(rows))


def png(size, rows):
    def chunk(name, data):
        return struct.pack(">I", len(data)) + name + data + struct.pack(">I", zlib.crc32(name + data))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b"")


def main():
    pictures = [(size, draw(size)) for size in SIZES]
    if "--png" in sys.argv:
        folder = Path(sys.argv[sys.argv.index("--png") + 1])
        folder.mkdir(parents=True, exist_ok=True)
        for size, data in pictures:
            (folder / f"{size}.png").write_bytes(data)
    head, at = struct.pack("<HHH", 0, 1, len(pictures)), 6 + 16 * len(pictures)
    for size, data in pictures:
        head += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), at)
        at += len(data)
    out = HERE / "App" / "Assets" / "Kitte.ico"
    out.write_bytes(head + b"".join(data for _, data in pictures))
    print(f"{out} ({out.stat().st_size} bytes, {len(pictures)} sizes)")


if __name__ == "__main__":
    main()
