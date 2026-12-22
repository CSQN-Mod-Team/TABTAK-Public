#!/usr/bin/env python3
"""Snapshot of the map server's map sources for a TABTAK build (v0.9.38).

    tools/sync-maps.py [--check] [--catalog URL] [--cert client.pem]

Fetches the map list (terrains.json, default the public map server) and every map source XML it lists into
catalogmaps/ (git-ignored), with catalogmaps/sources.txt naming each file and its map list. The build embeds them,
so a new TABTAK lists every terrain's maps on first start, even offline. TABTAK then keeps them current itself
(Maps > Map server).

Extra map lists in catalogs.txt (one URL per line; optional private extras, never in a public build) go into
mapsources/ instead, which a public build leaves out. --cert gives a PEM client certificate+key for map lists that
ask for one.

--check compares what is in catalogmaps/ and mapsources/ with the map server and writes nothing.
Exit code: 0 = done / in step, 1 = out of step (--check) or a map source failed, 2 = the public map list could not be
read (offline: the snapshot already in the tree is kept).
"""
import argparse, json, os, re, ssl, sys, urllib.parse, urllib.request
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT = "https://tiles.clearedhot.ca/armatak/terrains.json"


def default_catalog():
    try:
        src = open(os.path.join(HERE, "src", "Settings.cs"), encoding="utf-8").read()
        m = re.search(r'public string TerrainCatalog = "([^"]+)"', src)
        return m.group(1) if m else DEFAULT
    except OSError:
        return DEFAULT


def get(url, ctx):
    req = urllib.request.Request(url, headers={"User-Agent": "TABTAK-build (sync-maps)"})
    with urllib.request.urlopen(req, timeout=20, context=ctx) as r:
        data = r.read((1 << 20) + 1)
        if len(data) > 1 << 20:
            raise ValueError("over 1 MB")
        return data.decode("utf-8")


def world_of(name):
    n = name[:-4] if name.lower().endswith(".xml") else name
    u = n.rfind("_")
    return n[:u].lower() if u > 0 else ""


def sources(catalog_url, ctx):
    """[(file name, xml url)] for every map source on the map list, by TABTAK's rules (same host, https)."""
    cat = json.loads(get(catalog_url, ctx))
    base = urllib.parse.urlsplit(catalog_url)
    out, seen = [], set()
    for t in cat.get("terrains", []):
        world = (t.get("world") or "").lower()
        if not world:
            continue
        for s in t.get("sources", []) or []:
            x = s.get("xml")
            if not x:
                continue
            u = urllib.parse.urljoin(catalog_url, x)
            p = urllib.parse.urlsplit(u)
            loop = base.hostname in ("127.0.0.1", "localhost", "::1")
            if not (p.scheme == "https" or (p.scheme == "http" and loop)) or p.hostname != base.hostname:
                continue
            name = os.path.basename(urllib.parse.unquote(p.path))
            if not name.lower().endswith(".xml") or name.startswith(".") or re.search(r'[\\/:*?"<>|]', name):
                continue
            if world_of(name) != world:
                name = world + "_" + name
            if name.lower() in seen:
                continue
            seen.add(name.lower())
            out.append((name, u))
    return out


def is_map_source(text):
    try:
        root = ET.fromstring(text)
    except ET.ParseError:
        return False
    return root.tag == "customMapSource" and root.find("url") is not None


def sync(catalog_url, dest, ctx, check, problems):
    """Returns (in step, files)."""
    want = sources(catalog_url, ctx)
    os.makedirs(dest, exist_ok=True) if not check else None
    in_step, files = True, []
    for name, u in want:
        try:
            xml = get(u, ctx)
        except Exception as e:  # noqa: BLE001
            problems.append(f"{u}: {e}")
            continue
        if not is_map_source(xml):
            problems.append(f"{u}: not a map source")
            continue
        files.append(name)
        path = os.path.join(dest, name)
        have = open(path, encoding="utf-8").read() if os.path.exists(path) else None
        if have != xml:
            in_step = False
            print(("OUT   " if check else "WRITE ") + ("new " if have is None else "changed ") + name)
            if not check:
                open(path, "w", encoding="utf-8", newline="").write(xml)
    return in_step, files


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--catalog", default=None)
    ap.add_argument("--cert", default=None)
    ap.add_argument("--root", default=HERE, help=argparse.SUPPRESS)  # tests: another tree
    a = ap.parse_args()
    root = a.root
    ctx = ssl.create_default_context()
    if a.cert:
        ctx.load_cert_chain(a.cert)
    problems = []
    public = a.catalog or default_catalog()
    snap = os.path.join(root, "catalogmaps")
    try:
        ok, files = sync(public, snap, ctx, a.check, problems)
    except Exception as e:  # noqa: BLE001
        print(f"SKIP  map list {public} could not be read ({e}); the snapshot in catalogmaps/ is kept")
        return 2
    if not files and not problems:
        print(f"FAIL  map list {public} has no map sources; the snapshot in catalogmaps/ is kept")
        return 1
    listed = set(f.lower() for f in files)
    # A map that could not be downloaded this time keeps its last good copy: only a complete answer removes maps.
    stale = [] if problems else [f for f in (os.listdir(snap) if os.path.isdir(snap) else []) if f.lower().endswith(".xml") and f.lower() not in listed]
    for f in stale:
        ok = False
        print(("OUT   gone " if a.check else "REMOVE ") + f)
        if not a.check:
            os.remove(os.path.join(snap, f))
    lines = "".join(f"{f}\t{public}\n" for f in sorted(files, key=str.lower))
    sp = os.path.join(snap, "sources.txt")
    if (open(sp, encoding="utf-8").read() if os.path.exists(sp) else None) != lines:
        ok = False
        if not a.check:
            open(sp, "w", encoding="utf-8", newline="").write(lines)
    n_public = len(files)

    extra_file = os.path.join(root, "catalogs.txt")
    extras = []
    if os.path.exists(extra_file):
        extras = [l.strip() for l in open(extra_file, encoding="utf-8") if l.strip() and not l.strip().startswith("#")]
    n_extra = 0
    for url in extras:
        try:
            e_ok, e_files = sync(url, os.path.join(root, "mapsources"), ctx, a.check, problems)
            ok = ok and e_ok
            n_extra += len(e_files)
        except Exception as e:  # noqa: BLE001
            problems.append(f"extra map list {url}: {e}")
    for p in problems:
        print("FAIL  " + p)
    state = ("IN STEP" if ok else "OUT OF STEP") if a.check else "SYNCED"
    print(f"{state}  {n_public} map sources from {public}" + (f", {n_extra} from {len(extras)} extra map list(s)" if extras else ""))
    return 1 if problems or (a.check and not ok) else 0


if __name__ == "__main__":
    sys.exit(main())
