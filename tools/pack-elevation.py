#!/usr/bin/env python3
"""Packs an elevation folder so that it is much smaller, with every height unchanged. Needs numpy.

  tools/pack-elevation.py <elevation-dir> <out-dir> [terrain ...]

Every .dt2 or .dt2.gz cell below <elevation-dir> (or only below the terrain folders named) is written to the same
place below <out-dir> as .dt2d.gz: the DTED header, then every post's difference from the one before it in its
record, low bytes first and then high bytes, gzipped. TABTAK reads these like DTED. The index.json files are copied,
their cell names changed to match. Cells already there and newer than their source are left alone.
"""
import gzip, json, os, shutil, sys

import numpy as np

HEAD = 80 + 648 + 2700


def pack(data):
    if data[:3] != b"UHL":
        raise ValueError("not a DTED file")
    n_lon, n_lat = int(data[47:51]), int(data[51:55])
    records = np.frombuffer(data, np.uint8, count=n_lon * (n_lat * 2 + 12), offset=HEAD).reshape(n_lon, n_lat * 2 + 12)
    raw = records[:, 8:8 + n_lat * 2].reshape(n_lon, n_lat, 2).view(">u2")[..., 0].astype(np.int32)
    heights = np.where(raw & 0x8000, -(raw & 0x7FFF), raw).astype(np.int16)
    steps = heights.copy()
    steps[:, 1:] -= heights[:, :-1]
    pairs = steps.astype("<i2").view(np.uint8).reshape(-1, 2)
    return data[:HEAD] + pairs[:, 0].tobytes() + pairs[:, 1].tobytes()


def packed_name(name):
    low = name.lower()
    for ext in (".dt2.gz", ".dt2"):
        if low.endswith(ext):
            return name[:-len(ext)] + ".dt2d.gz"
    return None


def main(src, out, *only):
    cells = 0
    for root, dirs, names in os.walk(src):
        rel = os.path.relpath(root, src)
        if rel == "." and only:
            dirs[:] = [d for d in dirs if d in only]
        dirs.sort()
        for name in sorted(names):
            source = os.path.join(root, name)
            packed = packed_name(name)
            if name == "index.json" and (rel == "." or not only or rel.split(os.sep)[0] in only):
                with open(source, encoding="utf-8-sig") as f:
                    index = json.load(f)
                if isinstance(index.get("terrains"), dict):
                    if only:
                        index["terrains"] = {w: t for w, t in index["terrains"].items() if w in only}
                    for terrain in index["terrains"].values():
                        terrain["cells"] = [packed_name(c) or c for c in terrain.get("cells", [])]
                os.makedirs(os.path.join(out, rel), exist_ok=True)
                with open(os.path.join(out, rel, name), "w", encoding="utf-8", newline="\n") as f:
                    json.dump(index, f, indent=1)
            elif packed:
                target = os.path.join(out, rel, packed)
                if os.path.exists(target) and os.path.getmtime(target) >= os.path.getmtime(source):
                    continue
                with (gzip.open if name.lower().endswith(".gz") else open)(source, "rb") as f:
                    data = f.read()
                os.makedirs(os.path.dirname(target), exist_ok=True)
                with gzip.GzipFile(target + ".tmp", "wb", compresslevel=6, mtime=0) as f:
                    f.write(pack(data))
                os.replace(target + ".tmp", target)
                cells += 1
                if cells % 50 == 0:
                    print(cells, "cells", flush=True)
    print("PACKED", cells, "cells into", out)


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    main(*sys.argv[1:])
