"""Checks tools/tak/maps-datapackage.py against a stand-in map server and a stand-in TAK Server (Marti sync API)."""
import hashlib, http.server, io, json, os, subprocess, sys, threading, urllib.parse, zipfile

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOL = os.path.join(HERE, "tools", "tak", "maps-datapackage.py")
XML = '<?xml version="1.0"?><customMapSource><name>{}</name><minZoom>0</minZoom><maxZoom>16</maxZoom><tileType>png</tileType><url>https://t.example/{}/{{$z}}/{{$x}}/{{$y}}.png</url></customMapSource>'
state = {"catalog": {"terrains": [
    {"world": "altis", "name": "Altis", "sources": [{"name": "Altis Satellite", "xml": "altis_Sat.xml"}, {"name": "Altis Topo", "xml": "altis_Topo.xml"}]},
    {"world": "tanoa", "name": "Tanoa", "sources": [{"name": "Tanoa Topo", "xml": "Topo.xml"}, {"name": "Off", "xml": "https://evil.example/x_Topo.xml"}]}]},
    "files": {"/altis_Sat.xml": XML.format("Altis Satellite", "as"), "/altis_Topo.xml": XML.format("Altis Topo", "at"), "/Topo.xml": XML.format("Tanoa Topo", "tt")},
    "tak": {}, "log": [], "nodelete": False}


class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def reply(self, code, body=b"", ctype="application/json"):
        self.send_response(code); self.send_header("Content-Type", ctype); self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)

    def do_GET(self):
        u = urllib.parse.urlsplit(self.path); q = urllib.parse.parse_qs(u.query)
        if u.path == "/terrains.json": return self.reply(200, json.dumps(state["catalog"]).encode())
        if u.path in state["files"]: return self.reply(200, state["files"][u.path].encode(), "text/xml")
        if u.path == "/Marti/sync/search":
            state["log"].append(("search", q.get("keywords"), q.get("keyword")))
            res = [{"UID": v["uid"], "Name": v["name"], "Hash": h, "Keywords": ["missionpackage"]} for h, v in state["tak"].items()]
            return self.reply(200, json.dumps({"resultCount": len(res), "results": res}).encode())
        self.reply(404)

    def do_POST(self):
        u = urllib.parse.urlsplit(self.path); q = urllib.parse.parse_qs(u.query)
        body = self.rfile.read(int(self.headers["Content-Length"]))
        if u.path == "/Marti/sync/missionupload":
            data = body.split(b"\r\n\r\n", 1)[1].rsplit(b"\r\n--", 1)[0]
            h = q["hash"][0]
            assert hashlib.sha256(data).hexdigest() == h, "hash does not match the upload"
            z = zipfile.ZipFile(io.BytesIO(data)); m = z.read("MANIFEST/manifest.xml").decode()
            state["tak"][h] = {"name": q["filename"][0][:-4].replace("_", " "), "uid": h, "zip": data, "public": False}
            state["log"].append(("upload", h))
            return self.reply(200, b"https://x/Marti/api/sync/metadata/%s/tool" % h.encode(), "text/plain")
        self.reply(404)

    def do_PUT(self):
        n = int(self.headers.get("Content-Length") or 0); body = self.rfile.read(n)
        parts = self.path.split("/")
        if self.path.startswith("/Marti/api/sync/metadata/") and parts[-1] == "tool":
            state["tak"][parts[-2]]["public"] = body == b"public"; state["log"].append(("public", parts[-2])); return self.reply(200)
        self.reply(404)

    def do_DELETE(self):
        if self.path.startswith("/Marti/api/files/") and not state["nodelete"]:
            h = self.path.rsplit("/", 1)[1]
            if h in state["tak"]: del state["tak"][h]; state["log"].append(("delete", h)); return self.reply(200)
        self.reply(404)


srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H); port = srv.server_address[1]
threading.Thread(target=srv.serve_forever, daemon=True).start()
base = f"http://127.0.0.1:{port}"
passed = failed = 0


def check(what, ok):
    global passed, failed
    print(("PASS  " if ok else "FAIL  ") + what); passed += ok; failed += (not ok)


def run(*extra):
    r = subprocess.run([sys.executable, "-I", TOOL, "--catalog", base + "/terrains.json", "--server", base, *extra], capture_output=True, text=True, timeout=60)
    return r.returncode, r.stdout + r.stderr


rc, out = run()
pk = list(state["tak"].values())
check("first run uploads one package and makes it public", rc == 0 and len(pk) == 1 and pk[0]["public"] and pk[0]["name"] == "TABTAK map sources")
z = zipfile.ZipFile(io.BytesIO(pk[0]["zip"]))
names = sorted(z.namelist())
check("it holds every map source, under the terrain's name, and the manifest lists them", names == ["MANIFEST/manifest.xml", "maps/altis_Sat.xml", "maps/altis_Topo.xml", "maps/tanoa_Topo.xml"]
      and all(f'zipEntry="{n}"' in z.read("MANIFEST/manifest.xml").decode() for n in names[1:]))
check("map sources on another server are left out", not any("x_Topo" in n for n in names))
check("the search asks with keywords= and keyword=", any(e[0] == "search" and e[1] and e[2] for e in state["log"]))
first = list(state["tak"])[0]
rc, out = run()
check("an unchanged map server changes nothing on the TAK Server", rc == 0 and "IN STEP" in out and list(state["tak"]) == [first] and sum(1 for e in state["log"] if e[0] == "upload") == 1)
state["catalog"]["terrains"].append({"world": "malden", "name": "Malden", "sources": [{"name": "Malden Topo", "xml": "malden_Topo.xml"}]})
state["files"]["/malden_Topo.xml"] = XML.format("Malden Topo", "mt")
rc, out = run("--dry-run")
check("--dry-run says what it would do and changes nothing", rc == 0 and "WOULD UPLOAD" in out and "WOULD DELETE" in out and list(state["tak"]) == [first])
rc, out = run()
check("a new map on the map server: new package up, the old copy deleted, one left", rc == 0 and len(state["tak"]) == 1 and first not in state["tak"]
      and "maps/malden_Topo.xml" in zipfile.ZipFile(io.BytesIO(list(state["tak"].values())[0]["zip"])).namelist())
second = list(state["tak"])[0]
del state["files"]["/malden_Topo.xml"]
rc, out = run()
check("a map source that can't be fetched leaves the TAK Server as it is", rc == 1 and list(state["tak"]) == [second] and "SKIP" in out)
state["files"]["/malden_Topo.xml"] = XML.format("Malden Topo v2", "mt")
state["nodelete"] = True
rc, out = run()
check("an old copy the server won't delete is reported as a failure", rc == 1 and "could not delete" in out and len(state["tak"]) == 2)
state["nodelete"] = False
rc, out = run()
check("and the next run deletes it", rc == 0 and len(state["tak"]) == 1)
p = os.path.join(os.environ.get("TMPDIR", "/tmp"), "maps-pkg-test.zip")
r = subprocess.run([sys.executable, "-I", TOOL, "--catalog", base + "/terrains.json", "--out", p], capture_output=True, text=True, timeout=60)
r2 = subprocess.run([sys.executable, "-I", TOOL, "--catalog", base + "/terrains.json", "--out", p + "2"], capture_output=True, text=True, timeout=60)
check("--out builds the package without a TAK Server, the same bytes every time", r.returncode == 0 and open(p, "rb").read() == open(p + "2", "rb").read())
# tools/sync-maps.py: the release snapshot.
import tempfile
root = tempfile.mkdtemp()
SM = os.path.join(HERE, "tools", "sync-maps.py")
def sm(*a):
    r = subprocess.run([sys.executable, "-I", SM, "--root", root, "--catalog", base + "/terrains.json", *a], capture_output=True, text=True, timeout=60)
    return r.returncode, r.stdout
rc, out = sm("--check")
check("sync-maps --check on an empty tree: out of step, nothing written", rc == 1 and "OUT OF STEP" in out and not os.path.exists(os.path.join(root, "catalogmaps")))
rc, out = sm()
snap = os.path.join(root, "catalogmaps")
check("sync-maps writes every map source and sources.txt into catalogmaps/", rc == 0 and sorted(f for f in os.listdir(snap)) == ["altis_Sat.xml", "altis_Topo.xml", "malden_Topo.xml", "sources.txt", "tanoa_Topo.xml"]
      and open(os.path.join(snap, "sources.txt")).read().count("\t") == 4)
rc, out = sm("--check")
check("then --check is in step", rc == 0 and "IN STEP" in out)
state["catalog"]["terrains"] = [t for t in state["catalog"]["terrains"] if t["world"] != "malden"]
rc, out = sm()
check("a map the server dropped leaves the snapshot", rc == 0 and not os.path.exists(os.path.join(snap, "malden_Topo.xml")) and "REMOVE malden_Topo.xml" in out)
open(os.path.join(root, "catalogs.txt"), "w").write(base + "/terrains.json\n")
rc, out = sm()
check("extra map lists (catalogs.txt) go into mapsources/, which a public build leaves out", rc == 0 and os.path.exists(os.path.join(root, "mapsources", "altis_Sat.xml")))
r = subprocess.run([sys.executable, "-I", SM, "--root", root, "--catalog", "http://127.0.0.1:1/terrains.json"], capture_output=True, text=True, timeout=60)
check("offline: exit 2 and the snapshot is kept", r.returncode == 2 and os.path.exists(os.path.join(snap, "altis_Sat.xml")))
srv.shutdown()
print(f"{passed} passed, {failed} failed")
sys.exit(1 if failed else 0)
