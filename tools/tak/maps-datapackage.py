#!/usr/bin/env python3
"""Keeps ONE data package on a TAK Server that holds every map source on the map server (v0.9.38).

ATAK and WinTAK users download it from the TAK Server (Data Packages > server) and get every Arma terrain's maps as
imagery sources. Run it after the map server changes, or leave it running (--every HOURS, e.g. on the map server
host): it rebuilds the package from the map list(s) (terrains.json), and when the contents changed it uploads the
new package, makes it public, and deletes the older copies of it, so the server always has exactly one.

    tools/tak/maps-datapackage.py --catalog https://maps.example.org/terrains.json
        --server https://tak.example.org:8443 --cert admin.pem [--ca ca.pem]
    tools/tak/maps-datapackage.py --catalog … --out maps.zip   # build only, no TAK Server

  --catalog URL   map list to use, required (repeatable)
  --name NAME     package name on the TAK Server (default "TABTAK map sources"); copies are matched by this name
  --cert PEM      client certificate + key (PEM) of a TAK Server user allowed to upload and delete files
  --ca PEM        the TAK Server's CA (PEM), if it is not in the system store
  --maps-cert PEM client certificate + key for map lists that ask for one
  --every HOURS   keep running and check again every HOURS
  --dry-run       say what would change on the TAK Server, change nothing

The package is built byte for byte the same from the same map sources (fixed dates, sorted), so an unchanged map
server never produces a new upload. Exit code: 0 = in step or updated, 1 = a step failed.
"""
import argparse, hashlib, io, json, os, re, ssl, sys, time, urllib.error, urllib.parse, urllib.request, uuid, zipfile
import xml.etree.ElementTree as ET
from xml.sax.saxutils import quoteattr

PKG_UID = "tabtak-map-sources"
CREATOR = "TABTAK-maps-datapackage"
EPOCH = (2026, 1, 1, 0, 0, 0)


def get(url, ctx):
    req = urllib.request.Request(url, headers={"User-Agent": "TABTAK-maps-datapackage"})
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


def collect(urls, ctx, problems):
    """{file name: xml text} for every map source on every map list."""
    got = {}
    for url in urls:
        try:
            srcs = sources(url, ctx)
        except Exception as e:  # noqa: BLE001
            problems.append(f"map list {url}: {e}")
            continue
        for name, u in srcs:
            if name.lower() in (k.lower() for k in got):
                continue
            try:
                xml = get(u, ctx)
            except Exception as e:  # noqa: BLE001
                problems.append(f"{u}: {e}")
                continue
            if is_map_source(xml):
                got[name] = xml
            else:
                problems.append(f"{u}: not a map source")
    return got


def build(maps, name):
    """The data package (MissionPackageManifest v2, maps/<file>.xml), the same bytes for the same maps."""
    entries = sorted(maps, key=str.lower)
    manifest = ('<MissionPackageManifest version="2"><Configuration>'
                f'<Parameter name="uid" value={quoteattr(PKG_UID)}/><Parameter name="name" value={quoteattr(name)}/>'
                '<Parameter name="onReceiveDelete" value="false"/></Configuration><Contents>'
                + "".join(f'<Content ignore="false" zipEntry={quoteattr("maps/" + e)}/>' for e in entries)
                + "</Contents></MissionPackageManifest>")
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
        def put(n, data):
            zi = zipfile.ZipInfo(n, EPOCH); zi.compress_type = zipfile.ZIP_DEFLATED; zi.external_attr = 0o644 << 16
            z.writestr(zi, data)
        put("MANIFEST/manifest.xml", manifest)
        for e in entries:
            put("maps/" + e, maps[e])
    return buf.getvalue()


class Tak:
    def __init__(self, server, ctx):
        self.base = server.rstrip("/"); self.ctx = ctx

    def call(self, method, path, body=None, ctype=None):
        req = urllib.request.Request(self.base + path, data=body, method=method, headers={"User-Agent": CREATOR})
        if ctype:
            req.add_header("Content-Type", ctype)
        with urllib.request.urlopen(req, timeout=60, context=self.ctx) as r:
            return r.status, r.read()

    def packages(self, name):
        """[(hash, uid)] of the packages on the server with this name. Official TAK Server takes keywords=,
        others keyword=: both are sent."""
        st, body = self.call("GET", "/Marti/sync/search?" + urllib.parse.urlencode({"keywords": "missionpackage", "keyword": "missionpackage", "tool": "public", "name": name}))
        res = json.loads(body.decode("utf-8") or "{}").get("results", [])
        return [(r.get("Hash"), r.get("UID")) for r in res if r.get("Name") == name and r.get("Hash")]

    def upload(self, data, filename):
        h = hashlib.sha256(data).hexdigest()
        bnd = "----tabtak" + uuid.uuid4().hex
        body = (f"--{bnd}\r\nContent-Disposition: form-data; name=\"assetfile\"; filename=\"{filename}\"\r\n"
                "Content-Type: application/x-zip-compressed\r\n\r\n").encode() + data + f"\r\n--{bnd}--\r\n".encode()
        q = urllib.parse.urlencode({"hash": h, "filename": filename, "creatorUid": CREATOR})
        self.call("POST", "/Marti/sync/missionupload?" + q, body, "multipart/form-data; boundary=" + bnd)
        # As ATAK does after "Send to server": list it for everyone.
        try:
            self.call("PUT", f"/Marti/api/sync/metadata/{h}/tool", b"public", "text/plain")
        except urllib.error.HTTPError:
            pass
        return h

    def delete(self, h):
        """Deletes a file by hash: /Marti/api/files/{hash} (TAK Server), else /Marti/sync/delete?hash= (older)."""
        errors = []
        for method, path in (("DELETE", f"/Marti/api/files/{h}"), ("DELETE", "/Marti/sync/delete?hash=" + h)):
            try:
                self.call(method, path); return None
            except urllib.error.HTTPError as e:
                errors.append(f"{path}: HTTP {e.code}")
        return "; ".join(errors)


def once(args, ctx_maps, ctx_tak):
    problems = []
    urls = args.catalog
    maps = collect(urls, ctx_maps, problems)
    for p in problems:
        print("FAIL  " + p)
    if not maps:
        print("FAIL  no map sources found: nothing built (the package on the TAK Server is left as it is)")
        return 1
    data = build(maps, args.name)
    h = hashlib.sha256(data).hexdigest()
    filename = re.sub(r"[^A-Za-z0-9_.-]+", "_", args.name) + ".zip"
    print(f"BUILT {filename}: {len(maps)} map sources from {len(urls)} map list(s), {len(data)} bytes, sha256 {h[:16]}…")
    if args.out:
        open(args.out, "wb").write(data); print("WROTE " + args.out)
    if not args.server:
        return 1 if problems else 0
    if problems:
        # A map list or source that failed would drop maps from the package: keep the one on the server.
        print("SKIP  TAK Server left as it is because some map sources could not be fetched")
        return 1
    tak = Tak(args.server, ctx_tak)
    try:
        have = tak.packages(args.name)
    except Exception as e:  # noqa: BLE001
        print(f"FAIL  TAK Server search: {e}"); return 1
    if any(x == h for x, _ in have) and len(have) == 1:
        print(f"IN STEP  the TAK Server already has this package ({h[:16]}…)"); return 0
    rc = 0
    if not any(x == h for x, _ in have):
        if args.dry_run:
            print(f"WOULD UPLOAD {filename} ({h[:16]}…)")
        else:
            try:
                tak.upload(data, filename); print(f"UPLOADED {filename} ({h[:16]}…)")
            except Exception as e:  # noqa: BLE001
                print(f"FAIL  upload: {e}"); return 1
    for old, _ in have:
        if old == h:
            continue
        if args.dry_run:
            print(f"WOULD DELETE older copy {old[:16]}…"); continue
        err = tak.delete(old)
        if err:
            print(f"FAIL  could not delete older copy {old[:16]}… ({err})"); rc = 1
        else:
            print(f"DELETED older copy {old[:16]}…")
    return rc


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--catalog", action="append", required=True)
    ap.add_argument("--server")
    ap.add_argument("--cert")
    ap.add_argument("--ca")
    ap.add_argument("--maps-cert", help="client certificate + key (PEM) for map lists that ask for one")
    ap.add_argument("--name", default="TABTAK map sources")
    ap.add_argument("--out")
    ap.add_argument("--every", type=float)
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()
    if a.server:
        u = urllib.parse.urlsplit(a.server)
        if u.scheme != "https" and u.hostname not in ("127.0.0.1", "localhost"):
            ap.error("--server must be https")
    ctx_maps = ssl.create_default_context()
    ctx_tak = ssl.create_default_context(cafile=a.ca) if a.ca else ssl.create_default_context()
    if a.cert:
        ctx_tak.load_cert_chain(a.cert)
    if a.maps_cert:
        ctx_maps.load_cert_chain(a.maps_cert)
    while True:
        rc = once(a, ctx_maps, ctx_tak)
        if not a.every:
            return rc
        time.sleep(a.every * 3600)


if __name__ == "__main__":
    sys.exit(main())
