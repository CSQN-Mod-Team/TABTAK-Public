#!/usr/bin/env python3
"""Checks a plugin folder that brings certificates or maps, and zips it for players: python pack.py [folder] [out folder]

The folder defaults to plugin/ beside this file, the zip goes to dist/. It stops when TABTAK would refuse the plugin,
when a password does not open its certificate, and when a key that must stay with you is in the folder.
Needs Python 3.8+; the certificates themselves are checked only when openssl is there.
"""
import json, os, re, subprocess, sys, zipfile
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_example_certs import openssl

HERE = os.path.dirname(os.path.abspath(__file__))
JUNK = re.compile(r"^(\..*|__pycache__|Thumbs\.db|desktop\.ini|.*~|.*\.(bak|tmp|pyc))$", re.I)
PROVIDES = {"tak_account", "client_cert", "map_sources", "map_lists", "elevation"}
MISSING = " is not in the folder (for the example, run make_example_certs.py first)"
HOST = re.compile(r"[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?")


def need(ok, why):
    if not ok:
        raise SystemExit("STOP  " + why)


def files_of(folder):
    for d, dirs, names in os.walk(folder):
        dirs[:] = sorted(x for x in dirs if not JUNK.match(x))
        for n in sorted(names):
            if not JUNK.match(n):
                yield os.path.relpath(os.path.join(d, n), folder).replace(os.sep, "/")


def inside(folder, rel, what):
    need(isinstance(rel, str) and rel and not re.match(r"^[/\\]|.*:", rel) and ".." not in re.split(r"[/\\]", rel), what + " must be a path inside the plugin folder")
    return os.path.join(folder, *re.split(r"[/\\]", rel))


def open_p12(ssl, path, password, what):
    """The p12's certificates as text. The password goes by environment, so it is not in the process list."""
    env = dict(os.environ, P12PASS=password)
    for legacy in ([], ["-legacy"]):
        r = subprocess.run([ssl, "pkcs12", "-in", path, "-passin", "env:P12PASS", "-nokeys"] + legacy, env=env,
                           stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, universal_newlines=True)
        if r.returncode == 0:
            return r.stdout
    need(False, what + ": the password in plugin.json does not open it")


def check(folder):
    need(os.path.isfile(os.path.join(folder, "plugin.json")), "there is no plugin.json in " + folder)
    with open(os.path.join(folder, "plugin.json"), encoding="utf-8-sig") as f:
        m = json.load(f)
    need(re.fullmatch(r"[a-z0-9][a-z0-9._-]{1,63}", m.get("id", "")), '"id": 2 to 64 lower-case letters, digits, . _ or -')
    need(m.get("api", 1) == 1, '"api" must be 1')
    p = m.get("provides") or {}
    need(p or m.get("run"), 'plugin.json has neither "provides" nor "run"')
    need(set(p) <= PROVIDES, "unknown provides entry: " + ", ".join(sorted(set(p) - PROVIDES)))
    need(m.get("run") or not m.get("permissions"), "permissions are for a plugin with a program")
    try:
        ssl = openssl()
    except SystemExit:
        ssl = None
        print("NOTE  openssl was not found: the certificates and their passwords are not checked")

    p12s, named = [], set()
    if "tak_account" in p:
        a = p["tak_account"]
        need(HOST.fullmatch(a.get("host", "")), "tak_account needs a host")
        need(a.get("role", "west") in ("west", "east", "guer", "civ"), "tak_account role must be west, east, guer or civ")
        for k in ("stream_port", "mission_port", "enroll_port"):
            need(isinstance(a.get(k, 1), int) and 1 <= a.get(k, 1) <= 65535, "tak_account " + k + " is not a port")
        p12s.append(("tak_account", a))
        if "ca" in a:
            named.add(a["ca"].replace("\\", "/"))
            need(os.path.isfile(inside(folder, a["ca"], "tak_account ca")), a["ca"] + MISSING)
    hosts = []
    if "client_cert" in p:
        hosts = p["client_cert"].get("hosts") or []
        need(hosts and all(HOST.fullmatch(h) for h in hosts), 'client_cert needs "hosts": names only, no https:// and no port')
        p12s.append(("client_cert", p["client_cert"]))
    for what, c in p12s:
        path = inside(folder, c.get("p12"), what + " p12")
        need(os.path.isfile(path), c["p12"] + MISSING)
        need(os.path.getsize(path) <= 256 * 1024, c["p12"] + " is over 256 KB")
        named.add(c["p12"].replace("\\", "/"))
        if ssl:
            text = open_p12(ssl, path, c.get("password", ""), c["p12"])
            r = subprocess.run([ssl, "x509", "-noout", "-checkend", "0"], input=text, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, universal_newlines=True)
            need(r.returncode == 0, c["p12"] + " holds no valid certificate, or it has expired")

    # A CA key, a server key or a spare account in the folder would go to every player.
    for f in files_of(folder):
        with open(os.path.join(folder, f), "rb") as h:
            data = h.read()
        need(b"PRIVATE KEY-----" not in data, f + " holds a private key as text: only the .p12 files named in plugin.json belong here")
        need(f in named or not re.search(r"\.(p12|pfx|jks|key|pem|crt|cer|der|csr)$", f, re.I), f + " is a key or certificate that plugin.json doesn't name: take it out")

    if "map_sources" in p:
        maps = inside(folder, p["map_sources"], "map_sources")
        need(os.path.isdir(maps), "there is no folder " + p["map_sources"])
        for f in sorted(x for x in os.listdir(maps) if not JUNK.match(x) and x.lower().endswith(".xml")):
            url = ET.parse(os.path.join(maps, f)).getroot().findtext("url") or ""
            host = re.match(r"(https?)://([^/:]+)", url)
            need(host, f + " has no http(s) url")
            if hosts and (host.group(1) != "https" or host.group(2).lower() not in [h.lower() for h in hosts]):
                print("NOTE  " + f + ": " + host.group(2) + " does not get the certificate (not https, or not in client_cert hosts)")
    if "elevation" in p:
        need(os.path.isdir(inside(folder, p["elevation"], "elevation")), "there is no folder " + p["elevation"])
    return m


def pack(folder, out):
    m = check(folder)
    os.makedirs(out, exist_ok=True)
    dest = os.path.join(out, "%s-%s.zip" % (m["id"], m.get("version", "1.0")))
    with zipfile.ZipFile(dest, "w", zipfile.ZIP_DEFLATED) as z:
        for f in files_of(folder):
            z.write(os.path.join(folder, f), "Plugins/" + m["id"] + "/" + f)
    print("OK    " + dest)
    if {"tak_account", "client_cert"} & set(m.get("provides") or {}):
        print("      It holds the keys: anyone with the zip can use them. Don't put it on a public site or in a public repository.")
    return dest


if __name__ == "__main__":
    pack(os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.path.join(HERE, "plugin"),
         os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else os.path.join(HERE, "dist"))
