#!/usr/bin/env python3
"""Makes small web fonts from full ones: python3 tools/site/fonts.py <in.ttf> <out.woff> ...

Keeps the Hebrew and Latin letters the page uses, empties the other shapes,
and packs the file as WOFF.
"""
import struct, sys, zlib

KEEP = {*range(0x20, 0x7F), *range(0x5D0, 0x5EB), 0xA0, 0xB7, 0x5BE, 0x5F3, 0x5F4, 0x2013, 0x2014, 0x2018, 0x2019, 0x201C, 0x201D, 0x2026, 0x203A, 0x2039, 0x20AA}
DROP = {"GSUB", "DSIG", "fpgm", "prep", "cvt ", "cvar", "gasp", "meta", "FFTM"}

def tables(d):
    n = struct.unpack(">H", d[4:6])[0]
    for i in range(n):
        tag, _, o, l = struct.unpack(">4sLLL", d[12 + 16 * i:28 + 16 * i])
        yield tag.decode(), d[o:o + l]

def glyph_ids(cmap):
    found = {0}
    for i in range(struct.unpack(">H", cmap[2:4])[0]):
        off = struct.unpack(">L", cmap[8 + 8 * i:12 + 8 * i])[0]
        if struct.unpack(">H", cmap[off:off + 2])[0] != 4: continue
        seg = struct.unpack(">H", cmap[off + 6:off + 8])[0] // 2
        at = lambda k: off + 14 + 2 * seg * k + (2 if k else 0)
        ends, starts, deltas, ranges = (struct.unpack(f">{seg}H", cmap[at(k):at(k) + 2 * seg]) for k in range(4))
        for c in KEEP:
            for s in range(seg):
                if starts[s] <= c <= ends[s]:
                    if ranges[s] == 0: g = (c + deltas[s]) & 0xFFFF
                    else:
                        p = at(3) + 2 * s + ranges[s] + 2 * (c - starts[s])
                        g = struct.unpack(">H", cmap[p:p + 2])[0]
                        g = (g + deltas[s]) & 0xFFFF if g else 0
                    found.add(g); break
    return found

def small(src, out):
    d = open(src, "rb").read()
    t = {k: v for k, v in tables(d) if k not in DROP}
    n, long = struct.unpack(">H", t["maxp"][4:6])[0], struct.unpack(">h", t["head"][50:52])[0]
    loca = struct.unpack(f">{n + 1}{'L' if long else 'H'}", t["loca"][:(n + 1) * (4 if long else 2)])
    loca = loca if long else [2 * x for x in loca]
    shape = lambda g: t["glyf"][loca[g]:loca[g + 1]]
    keep, todo = set(), list(glyph_ids(t["cmap"]))
    while todo:
        g = todo.pop()
        if g in keep: continue
        keep.add(g); s = shape(g)
        if s and struct.unpack(">h", s[:2])[0] < 0:      # made of other shapes
            p = 10
            while True:
                flags, part = struct.unpack(">HH", s[p:p + 4]); todo.append(part)
                p += 4 + (4 if flags & 1 else 2) + (2 if flags & 8 else 4 if flags & 0x40 else 8 if flags & 0x80 else 0)
                if not flags & 0x20: break
    glyf, places = b"", [0]
    for g in range(n):
        s = shape(g) if g in keep else b""
        glyf += s + b"\0" * (-len(s) % 4); places.append(len(glyf))
    if "gvar" in t:                                      # how each shape changes with weight
        v = t["gvar"]; wide = struct.unpack(">H", v[14:16])[0] & 1; start = struct.unpack(">L", v[16:20])[0]
        spots = struct.unpack(f">{n + 1}{'L' if wide else 'H'}", v[20:20 + (n + 1) * (4 if wide else 2)])
        spots = spots if wide else [2 * x for x in spots]
        shared, axes = struct.unpack(">HL", v[6:12]), struct.unpack(">H", v[4:6])[0]
        common = v[shared[1]:shared[1] + shared[0] * axes * 2]
        data, marks = b"", [0]
        for g in range(n):
            s = v[start + spots[g]:start + spots[g + 1]] if g in keep else b""
            data += s + b"\0" * (-len(s) % 4); marks.append(len(data))
        first = 20 + 4 * (n + 1)
        t["gvar"] = v[:8] + struct.pack(">LHHL", first, n, 1, first + len(common)) + struct.pack(f">{n + 1}L", *marks) + common + data
    t["glyf"], t["loca"] = glyf, struct.pack(f">{n + 1}L", *places)
    t["head"] = t["head"][:50] + struct.pack(">h", 1) + t["head"][52:]
    t["post"] = struct.pack(">L", 0x00030000) + t["post"][4:32]
    body, index, at, total = b"", b"", 44 + 20 * len(t), 12 + 16 * len(t)
    for k in sorted(t):
        v = t[k]; pad = v + b"\0" * (-len(v) % 4); z = zlib.compress(v, 9); z = z if len(z) < len(v) else v
        index += struct.pack(">4sLLLL", k.encode(), at + len(body), len(z), len(v), sum(struct.unpack(f">{len(pad) // 4}L", pad)) & 0xFFFFFFFF)
        body += z + b"\0" * (-len(z) % 4); total += len(pad)
    head = struct.pack(">4s4sLHHLHHLLLLL", b"wOFF", d[:4], at + len(body), len(t), 0, total, 1, 0, 0, 0, 0, 0, 0)
    open(out, "wb").write(head + index + body)
    print(out, len(d), "->", at + len(body))

for a, b in zip(sys.argv[1::2], sys.argv[2::2]): small(a, b)
