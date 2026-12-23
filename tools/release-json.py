#!/usr/bin/env python3
"""Writes the download address, size and SHA-256 of a release zip into latest.json, so TABTAK can install it (Update now).

  tools/release-json.py <version> <TABTAK-<version>-public.zip>   fill latest.json in
  tools/release-json.py --check                                    download what latest.json names and compare it, and
                                                                    check the signature

Run it on the exact zip that is uploaded to the release: a zip that is built again has another SHA-256 and TABTAK
refuses it. It takes out any signature: sign latest.json afterwards with TABTAK-Sign.exe (tools/sign), on the PC that has
the release key. Commit latest.json only when the release is ready to publish: TABTAK reads it from main.
"""
import base64, hashlib, json, os, re, sys, urllib.request, zipfile

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LATEST = os.path.join(HERE, "latest.json")
# The repository moved to CSQN-Mod-Team, and GitHub forwards this address. Keep it: TABTAK 0.9.50 and older refuse a
# release whose "download" names any other. 0.9.51 and newer take both.
ROOT = "https://github.com/Roborob1234/TABTAK-Public/releases/download/"
# The files src/Updater.cs installs (Target). Anything else in the zip would only reach people who install by hand.
OURS = re.compile(r"^(TABTAK\.exe(\.config)?|README\.md|THIRD-PARTY-NOTICES\.md|TABTAK-[0-9.]+-Guide\.pdf|[A-Za-z0-9_][\w.\-]*\.dll|video/([A-Za-z0-9_][\w.\-]*\w)?)$", re.A)


def signed_text(i, product="tabtak"):
    """What src/UpdateSign.cs signs."""
    return ("product=%s\nversion=%s\nsize=%d\nsha256=%s\nurl=%s\nnotes=%s\n"
            % (product, i["version"], i["size"], i["sha256"], i.get("url", ""), i.get("notes", ""))).encode("utf-8")


def verify(text, signature, modulus):
    """RSA PKCS#1 v1.5 with SHA-256, exponent 65537, written out: a second opinion on the C# code."""
    n, s = base64.b64decode(modulus), base64.b64decode(signature)
    if len(n) != 384 or len(s) != len(n): return False
    info = bytes.fromhex("3031300d060960864801650304020105000420") + hashlib.sha256(text).digest()
    want = b"\x00\x01" + b"\xff" * (len(n) - len(info) - 3) + b"\x00" + info
    n = int.from_bytes(n, "big"); s = int.from_bytes(s, "big")
    return s < n and pow(s, 65537, n).to_bytes(len(want), "big") == want


def trusted():
    src = open(os.path.join(HERE, "src", "UpdateSign.cs"), encoding="utf-8").read()
    block = re.search(r"Trusted =\s*\{(.*?)\};", src, re.S).group(1)
    return re.findall(r'"([A-Za-z0-9+/=]{512})"', block)


def main(a):
    info = json.load(open(LATEST, encoding="utf-8"))
    if a == ["--check"]:
        data = urllib.request.urlopen(info["download"], timeout=120).read()
        ok = len(data) == info["size"] and hashlib.sha256(data).hexdigest() == info["sha256"]
        print(("PASS" if ok else "FAIL") + "  " + info["download"])
        good = any(verify(signed_text(info), info.get("signature", ""), k) for k in trusted())
        print(("PASS" if good else "FAIL") + "  signature")
        return 0 if ok and good else 1
    if len(a) != 2:
        print(__doc__); return 2
    version, path = a
    name = os.path.basename(path)
    with zipfile.ZipFile(path) as z:
        names = z.namelist()
        bad = z.testzip()
    problems = ["%s is damaged" % bad] if bad else []
    problems += ["the updater does not install %s" % n for n in names if not OURS.match(n)]
    problems += ["%s is missing" % n for n in ("TABTAK.exe", "TABTAK.exe.config", "video/ffmpeg.exe", "TABTAK-%s-Guide.pdf" % version) if n not in names]
    if version not in name: problems.append("the zip's name does not have the version %s" % version)
    for p in problems: print("FAIL  " + p)
    if problems: return 1
    data = open(path, "rb").read()
    info.pop("signature", None)
    info.update(version=version, download=ROOT + "v" + version + "/" + name, size=len(data), sha256=hashlib.sha256(data).hexdigest())
    with open(LATEST, "w", encoding="utf-8", newline="\n") as f:
        json.dump(info, f, indent=2, ensure_ascii=False); f.write("\n")
    print("PASS  latest.json: %s, %d bytes, %s" % (info["download"], info["size"], info["sha256"]))
    print("NEXT  sign it: TABTAK-Sign.exe <folder with latest.json and the zip>")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
