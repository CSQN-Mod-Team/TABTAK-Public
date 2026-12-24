#!/usr/bin/env python3
"""Stops a real certificate, key, password or server address from going out with the plugin SDK.

  python check_no_secrets.py --source                    the SDK's files in this repository (sdk/ and tools/sdk/)
  python check_no_secrets.py <SDK zip or folder>         the built SDK
      [--not-from <folder or zip>]...                    also compare with a plugin that holds your real keys

It works from what is allowed, not from a list of secrets (that list would itself be a leak):
  - in the source no key or certificate at all, under any file name;
  - in the built SDK only the example's own three files, which must open with "example-only", belong to
    "TABTAK SDK EXAMPLE - NOT A REAL KEY" and be signed by its CA;
  - only the addresses in ALLOWED, and only the passwords in EXAMPLE_PASSWORDS in any plugin.json.
With --not-from, nothing from those files may be in the SDK: not a file, a certificate, a public key, a password, a host
or an account name. Findings say where, and never print the secret. Exit 0 = clean, 1 = something found, 2 = could not check.
"""
import argparse, base64, hashlib, io, json, os, re, shutil, subprocess, sys, tempfile, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
EXAMPLE = "examples/certs-and-maps/plugin/certs/"
EXAMPLE_FILES = {EXAMPLE + "account.p12", EXAMPLE + "maps.p12", EXAMPLE + "tak-ca.cer"}
ORG = "TABTAK SDK EXAMPLE - NOT A REAL KEY"
EXAMPLE_PASSWORDS = {"example-only", "secret"}   # "secret" is the placeholder in PROTOCOL.md
ALLOWED = re.compile(r"^(.+\.)?example\.(com|org|net)$|^(schemas\.microsoft\.com|(www\.)?python\.org|www\.w3\.org|localhost|127\.0\.0\.1|0\.0\.0\.0)$")
KEYNAME = re.compile(r"\.(p12|pfx|jks|bks|keystore|key|pem|crt|cer|der|csr|ovpn)$", re.I)
PEM = re.compile(rb"-----BEGIN [A-Z0-9 ]*(PRIVATE KEY|CERTIFICATE|PKCS)[A-Z0-9 ]*-----\s+[A-Za-z0-9+/=]{16}")
URLHOST = re.compile(r"\b(?:https?|wss?|rtsps?|srt|ftp|ssl|tls|tcp|udp)://(?:[^\s/@\"'<>]*@)?([A-Za-z0-9.-]+)", re.I)
NAME = re.compile(r"(?<![\w.@/\\-])((?:[a-z0-9-]+\.)+(?:com|net|org|ca|io|mil|gov|uk|us|eu|dev|app|xyz|gg|me|info))(?![\w(.-])")
MAIL = re.compile(r"[A-Za-z0-9._%+-]+@([A-Za-z0-9-]+\.)+[A-Za-z]{2,}")
IP = re.compile(r"(?<![\d.])((?:\d{1,3}\.){3}\d{1,3})(?![\d.])")
BLOB = re.compile(rb"MI[I-M][A-Za-z0-9+/]{120,}={0,2}")


class CantCheck(Exception):
    pass


def load(path):
    """{name: bytes} of a folder or zip, zips inside it opened too."""
    r = {}
    if os.path.isdir(path):
        for d, dirs, names in os.walk(path):
            dirs[:] = [x for x in dirs if x not in (".git", "__pycache__")]
            for n in names:
                with open(os.path.join(d, n), "rb") as f:
                    r[os.path.relpath(os.path.join(d, n), path).replace(os.sep, "/")] = f.read()
    elif zipfile.is_zipfile(path):
        with open(path, "rb") as f:
            r[""] = f.read()
    else:
        raise CantCheck(path + " is not a folder or a zip")
    return unzip(r)


def unzip(files):
    out = {}
    for name, data in files.items():
        if data[:4] == b"PK\x03\x04":
            with zipfile.ZipFile(io.BytesIO(data)) as z:
                inner = {(name + "!" if name else "") + i.filename: z.read(i) for i in z.infolist() if not i.is_dir()}
            out.update(unzip(inner))
        else:
            out[name] = data
    if set(files) == {""}:   # the SDK zip itself: drop its one top folder
        tops = {n.split("/")[0] for n in out}
        if len(tops) == 1 and all("/" in n for n in out):
            out = {n.split("/", 1)[1]: d for n, d in out.items()}
    return out


def source():
    names = subprocess.run(["git", "-C", ROOT, "ls-files", "-z", "--cached", "--others", "--exclude-standard", "sdk", "tools/sdk"],
                           stdout=subprocess.PIPE, check=True).stdout.decode().split("\0")
    r = {}
    for n in filter(None, names):
        if os.path.isfile(os.path.join(ROOT, n)):
            with open(os.path.join(ROOT, n), "rb") as f:
                r[n] = f.read()
    if not r:
        raise CantCheck("no SDK files found in " + ROOT)
    return unzip(r)


def openssl(args, data=None, password=""):
    if not shutil.which("openssl"):
        raise CantCheck("openssl was not found")
    return subprocess.run(["openssl"] + args, input=data, env=dict(os.environ, P12PASS=password), stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)


def certs(data, password=""):
    """The certificates in a p12, PEM or DER file, as DER. None when it can't be opened."""
    if PEM.search(data):
        pem = data
    # -passin: openssl may see that the data is a p12 and ask for its password on the console, which on Windows waits
    # there for ever. With a password that opens nothing it gives up, and the p12 is read below.
    elif openssl(["x509", "-inform", "der", "-noout", "-passin", "pass:not-a-password"], data).returncode == 0:
        return [data]
    else:
        for legacy in ([], ["-legacy"]):
            r = openssl(["pkcs12", "-nokeys", "-passin", "env:P12PASS"] + legacy, data, password)
            if r.returncode == 0:
                pem = r.stdout
                break
        else:
            return None
    return [base64.b64decode(b"".join(b.split())) for b in re.findall(rb"-----BEGIN CERTIFICATE-----(.*?)-----END", pem, re.S)]


def field(der, what):
    return openssl(["x509", "-inform", "der", "-noout", "-nameopt", "multiline,utf8,-esc_msb"] + what, der).stdout.decode("utf-8", "replace")


def is_key(data):
    """A certificate or key by its content, whatever it is called."""
    if PEM.search(data):
        return True
    if data[:4] in (b"\xfe\xed\xfe\xed", b"\xce\xce\xce\xce"):   # Java keystores
        return True
    if data[:1] != b"\x30" or len(data) < 100:
        return False
    if data[1:2] in (b"\x82", b"\x83", b"\x81", b"\x80"):
        n = {0x81: 1, 0x82: 2, 0x83: 3, 0x80: 0}[data[1]]
        body = data[2 + n:]
        return body[:1] == b"\x30" or body[:3] == b"\x02\x01\x03" or body[:3] == b"\x02\x01\x00"
    return False


def texts(name, data):
    """The readable text of a file: as it is, plus UTF-16 (.NET programs), plus a PDF's pages."""
    out = [data.decode("latin-1")]
    if b"\0" in data:
        out += [data[i:].decode("utf-16-le", "ignore") for i in (0, 1)]
    if data[:5] == b"%PDF-":
        if not shutil.which("pdftotext"):
            raise CantCheck("pdftotext (poppler-utils) is needed to read " + name)
        r = subprocess.run(["pdftotext", "-layout", "-", "-"], input=data, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        if r.returncode:
            raise CantCheck("can't read " + name)
        out = [r.stdout.decode("utf-8", "replace")]
    return out


def passwords(o):
    if isinstance(o, dict):
        for k, v in o.items():
            if isinstance(v, str) and "pass" in k.lower():
                yield v
            else:
                yield from passwords(v)
    elif isinstance(o, list):
        for v in o:
            yield from passwords(v)


def hosts(o):
    if isinstance(o, dict):
        for k, v in o.items():
            if k == "host" and isinstance(v, str):
                yield v
            elif k == "hosts" and isinstance(v, list):
                yield from (x for x in v if isinstance(x, str))
            else:
                yield from hosts(v)


def scan(files, built):
    bad = []
    for name, data in sorted(files.items()):
        if built and name in EXAMPLE_FILES:
            cs = certs(data, "example-only")
            if not cs:
                bad.append(name + ": does not open with the example password")
            elif not all(ORG in field(c, ["-subject"]) and ORG in field(c, ["-issuer"]) for c in cs):
                bad.append(name + ": holds a certificate that is not the example's")
            continue
        if KEYNAME.search(name):
            bad.append(name + ": a key or certificate file")
        elif is_key(data):
            bad.append(name + ": holds a key or certificate")
        for m in BLOB.finditer(data):
            blob = m.group()
            if is_key(base64.b64decode(blob[:len(blob) // 4 * 4])):
                bad.append(name + ": holds a key or certificate as base64")
                break
        if name.endswith(".json"):
            j = json.loads(data.decode("utf-8-sig"))
            if any(p not in EXAMPLE_PASSWORDS for p in passwords(j)):
                bad.append(name + ": a password that is not the example's")
            if any(not ALLOWED.match(h.lower()) for h in hosts(j)):
                bad.append(name + ": a server that is not an example.com one")
        binary = data[:2] == b"MZ" or data[:4] == b"\x89PNG"
        for t in texts(name, data):
            for rx, what in ((URLHOST, "address"), (NAME, "address"), (IP, "IP address")):
                if data[:4] == b"\x89PNG" or (binary and rx is not URLHOST):
                    continue   # version numbers and noise in programs and pictures; addresses in them are found as URLs
                for m in rx.finditer(t):
                    if not ALLOWED.match(m.group(1).lower().rstrip(".")):
                        bad.append("%s: an %s that is not on the allowed list (line %d)" % (name, what, t.count("\n", 0, m.start()) + 1))
            if data[:4] != b"\x89PNG" and any(not ALLOWED.match(m.group().split("@")[1].lower()) for m in MAIL.finditer(t)):
                bad.append(name + ": an email address")
    if built:
        for f in sorted(EXAMPLE_FILES - set(files)):
            bad.append(f + ": missing (the example's own keys should be in the SDK)")
    return bad


def compare(files, private, label):
    """Is anything from the private files in the SDK?"""
    bad = []
    pw, words, ders, blobs = set(), set(), {}, {}
    for name, data in private.items():
        if len(data) >= 64 and (KEYNAME.search(name) or is_key(data)):
            blobs[hashlib.sha256(data).digest()] = data
        if name.endswith(".json"):
            j = json.loads(data.decode("utf-8-sig"))
            pw.update(p for p in passwords(j) if p); words.update(hosts(j))
        for m in URLHOST.finditer(data.decode("latin-1")) if name.endswith((".xml", ".json")) else ():
            words.add(m.group(1))
    keys = 0
    for name, data in private.items():
        if not (KEYNAME.search(name) or is_key(data)):
            continue
        cs = None
        for p in [""] + sorted(pw):
            cs = certs(data, p)
            if cs:
                break
        if not cs:
            raise CantCheck(label + ": can't open " + name)
        keys += 1
        for c in cs:
            ders[hashlib.sha256(c).digest()] = c
            words.update(x.strip() for x in re.findall(r"commonName\s*=\s*(.+)", field(c, ["-subject", "-issuer"])))
    if not keys:
        raise CantCheck(label + ": no key or certificate found there to compare with")
    words = {w.lower() for w in words if len(w) >= 4 and not ALLOWED.match(w.lower())}
    pubs = {field(c, ["-pubkey"]) for c in ders.values()}
    for name, data in sorted(files.items()):
        if hashlib.sha256(data).digest() in blobs or any(b[len(b) // 2:len(b) // 2 + 48] in data for b in list(blobs.values()) + list(ders.values())):
            bad.append(name + ": holds bytes of a real key or certificate")
        if name in EXAMPLE_FILES:
            for c in certs(data, "example-only") or []:
                if hashlib.sha256(c).digest() in ders or field(c, ["-pubkey"]) in pubs:
                    bad.append(name + ": is a real certificate or key")
        for t in texts(name, data):
            low = t.lower()
            if any(w in low for w in words):
                bad.append(name + ": names a real server or account")
            # As a value, not as a word: a weak password can also be an ordinary word.
            if any(re.search(r"(?i)pass\w*[\"']?\s*[:=]\s*[\"']?" + re.escape(p) + r"(?![\w-])", t) for p in pw - EXAMPLE_PASSWORDS):
                bad.append(name + ": holds a real password")
    print("compared with %s: %d key files, %d certificates, %d server and account names" % (label, keys, len(ders), len(words)))
    return bad


def main():
    a = argparse.ArgumentParser(description="Checks that no real key, password or server goes out with the plugin SDK.")
    a.add_argument("sdk", nargs="?", help="the built SDK, zip or folder")
    a.add_argument("--source", action="store_true", help="check the SDK's files in this repository")
    a.add_argument("--not-from", action="append", default=[], metavar="FOLDER", help="a plugin with real keys to compare with")
    o = a.parse_args()
    if bool(o.sdk) == o.source:
        a.error("give the built SDK, or --source")
    try:
        files = source() if o.source else load(o.sdk)
        bad = scan(files, not o.source)
        for i, p in enumerate(o.not_from, 1):
            bad += compare(files, load(p), "private files %d" % i)
    except CantCheck as e:
        print("CAN'T CHECK  %s" % e)
        return 2
    for b in dict.fromkeys(bad):
        print("FAIL  " + b)
    print("%s: %d files, %s" % ("LEAK CHECK FAILED" if bad else "NO SECRETS", len(files), "source" if o.source else os.path.basename(o.sdk)))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
