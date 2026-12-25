#!/usr/bin/env bash
# Public build of TABTAK. Builds TABTAK.exe with -p:PublicRelease=true and checks that none of the optional private
# extras is inside it, even when they are present in the tree:
#   - the client certificate (tabtak-client.p12)
#   - the built-in TAK account (tabtak-tak.p12/.txt/.cer)  a key in a public EXE opens the TAK Server to everyone
#   - the built-in map sources (mapsources/*.xml) and extra map lists (catalogs.txt)
#   - a map list address or a copy of a map server's map sources: maps come only with a plugin
#   - the built-in DTED (salkhad-n32.dt2.gz)
# Ship the public EXE only when this ends with "PUBLIC BUILD OK".
#   tools/public-build.sh <out-dir> [ffmpeg-dir]
# NO_UPDATER=1 builds the "no updater" edition: no update check and no in-app update.
# BUNDLED_PLUGINS=<file of fingerprints> is set by tools/bundle.py for a build that carries plugins with it.
# [ffmpeg-dir] is the output of tools/video/build-ffmpeg.sh: it becomes the video folder that ships beside TABTAK.exe.
set -euo pipefail
HERE="$(cd "$(dirname "$0")/.." && pwd)"; OUT="$(mkdir -p "${1:-$HERE/public-build}" && cd "${1:-$HERE/public-build}" && pwd)"
NOUPD=false; [ "${NO_UPDATER:-}" = 1 ] && NOUPD=true
dotnet build "$HERE/src" -c Release -p:PublicRelease=true -p:NoUpdater=$NOUPD -p:BundledPlugins="${BUNDLED_PLUGINS:-}" -o "$OUT/obj-bin" -nologo -v q >"$OUT/build.log" 2>&1 || { echo "FAIL  build (see $OUT/build.log)"; exit 1; }
EXE="$OUT/obj-bin/TABTAK.exe"
# Resource names and embedded XML text are UTF-8 in the EXE; the restricted files are also looked for byte for byte.
python3 -I - "$EXE" "$HERE" <<'PY' || FAILS=1
import glob, os, re, sys
exe = open(sys.argv[1], "rb").read(); here = sys.argv[2]; bad = 0
for s in ["tabtak-client.p12", "tabtak-tak.p12", "tabtak-tak.txt", "tabtak-tak-ca.cer", "salkhad-n32.dt2.gz",
          "ArmaTakMap.mapsources.", "ArmaTakMap.catalogs.txt", "ArmaTakMap.catalogmaps.", ":8448/"]:
    hit = s.encode() in exe; bad += hit
    print(("FAIL  public EXE contains '%s'" if hit else "PASS  no '%s'") % s)
# Text in the code is UTF-16: look for a map list address that way too.
lists = [m for w in (b"", b"\x00") for m in re.findall(b"".join(re.escape(bytes([c])) + re.escape(w) for c in b"https://")
         + b"(?:[!-~]" + re.escape(w) + b"){1,200}?" + b"".join(re.escape(bytes([c])) + re.escape(w) for c in b"/terrains.json"), exe)]
bad += bool(lists); print("FAIL  public EXE names a map list: %r" % lists[:3] if lists else "PASS  no map list address")
files = [os.path.join(here, "src/Resources", f) for f in
         ("tabtak-client.p12", "tabtak-tak.p12", "tabtak-tak-ca.cer", "salkhad-n32.dt2.gz")] + glob.glob(os.path.join(here, "mapsources/*.xml"))
for f in [f for f in files if os.path.exists(f)]:
    data = open(f, "rb").read(); probe = data[len(data)//2: len(data)//2 + 64]
    hit = len(probe) == 64 and probe in exe; bad += hit
    print(("FAIL  public EXE holds the bytes of %s" if hit else "PASS  no bytes of %s") % os.path.relpath(f, here))
sys.exit(1 if bad else 0)
PY
FAILS=${FAILS:-0}
if [ $NOUPD = true ]; then python3 -I "$HERE/tools/check-no-updater.py" "$EXE" || FAILS=$((FAILS+1)); fi
[ $FAILS -eq 0 ] || { echo "PUBLIC BUILD FAILED ($FAILS)"; exit 1; }
cp "$EXE" "$OUT/TABTAK.exe"; cp "$EXE.config" "$OUT/"; rm -rf "$OUT/obj-bin"
if [ -f "${2:-}/ffmpeg.exe" ]; then
  mkdir -p "$OUT/video"; cp "$2/ffmpeg.exe" "$2/ffmpeg-LICENSE.txt" "$OUT/video/"; echo "PASS  video folder (ffmpeg.exe and its licence)"
else echo "NOTE  no ffmpeg-dir given: add the video folder (ffmpeg.exe, ffmpeg-LICENSE.txt) before you ship"; fi
echo "PUBLIC BUILD OK: $OUT/TABTAK.exe ($(sha256sum "$OUT/TABTAK.exe" | cut -c1-16)...)"
