#!/usr/bin/env python3
"""Writes the download address, size and SHA-256 of a release zip into latest.json, so TABTAK can install it (Update now).

  tools/release-json.py <version> <TABTAK-<version>-public.zip>   fill latest.json in
  tools/release-json.py --check                                    download what latest.json names and compare it

Run it on the exact zip that is uploaded to the release: a zip that is built again has another SHA-256 and TABTAK
refuses it. Commit latest.json only when the release is ready to publish: TABTAK reads it from main.
"""
import hashlib, json, os, re, sys, urllib.request, zipfile

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LATEST = os.path.join(HERE, "latest.json")
ROOT = "https://github.com/Roborob1234/TABTAK-Public/releases/download/"
# The files src/Updater.cs installs (Target). Anything else in the zip would only reach people who install by hand.
OURS = re.compile(r"^(TABTAK\.exe(\.config)?|README\.md|THIRD-PARTY-NOTICES\.md|TABTAK-[0-9.]+-Guide\.pdf|[A-Za-z0-9_][\w.\-]*\.dll|video/([A-Za-z0-9_][\w.\-]*\w)?)$", re.A)


def main(a):
    info = json.load(open(LATEST, encoding="utf-8"))
    if a == ["--check"]:
        data = urllib.request.urlopen(info["download"], timeout=120).read()
        ok = len(data) == info["size"] and hashlib.sha256(data).hexdigest() == info["sha256"]
        print(("PASS" if ok else "FAIL") + "  " + info["download"])
        return 0 if ok else 1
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
    info.update(version=version, download=ROOT + "v" + version + "/" + name, size=len(data), sha256=hashlib.sha256(data).hexdigest())
    with open(LATEST, "w", encoding="utf-8", newline="\n") as f:
        json.dump(info, f, indent=2, ensure_ascii=False); f.write("\n")
    print("PASS  latest.json: %s, %d bytes, %s" % (info["download"], info["size"], info["sha256"]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
