#!/usr/bin/env bash
# Pre-release gate for TABTAK. Run before every release; ship only when it ends with "GATE PASSED".
#   tools/release-check.sh <version> <out-dir>
# 1. Builds the EXE, the unit tests and the feature checks.
# 2. Checks the version is the same in the project, the manifest and the README.
# 3. Runs the unit tests (CoT/NMEA parsing, MGRS, rasters, track store, UDP, data packages).
# 4. Runs tests/ReleaseCheck against the real app window under Mono + Xvfb: UDP feeds, every top-bar
#    icon, every menu tile and panel button, edit top bar, contacts/details, online tiles from a
#    customMapSource XML, offline imagery, MBTiles, elevation, data packages, settings, Field Tablet
#    registration, chat, markers sent to ArmaTAK (checked with ArmaTAK's own Rust parsers), Field Tablet
#    registration, label overlap, layout at several sizes, and the tablet hosting rule (all UI drawn
#    by the one map control, captured through WM_PRINT the way a window-capturing host sees it).
# 5. Writes <out-dir>/release-check-<version>.md with every result and what the gate cannot check.
# Needs: dotnet-sdk-8.0, mono (+ libmono-system-windows-forms4.0-cil, libmono-system-io-compression4.0-cil), xvfb.
# On Windows run it from Git Bash (or tools/release-check.ps1): the .NET 8 SDK and Python are enough. The feature
# checks then run natively on .NET Framework 4.8 in a real window, with %LOCALAPPDATA% pointed at a scratch folder
# (TABTAK_LOCALAPPDATA) so the run never touches your settings, markers or Rabbit Field Tablet entries.
set -uo pipefail
VER="$1"; OUT="$(mkdir -p "$2" && cd "$2" && pwd)"; HERE="$(cd "$(dirname "$0")/.." && pwd)"
REPORT="$OUT/release-check-$VER.md"; FAILS=0
log() { echo "$*" | tee -a "$OUT/gate.log"; }
WIN=0; case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) WIN=1 ;; esac
PY=python3; [ $WIN -eq 1 ] && command -v python >/dev/null && PY=python   # python3 on Windows is often the Store stub
: > "$OUT/gate.log"

log "== Build"
for p in src tests tests/ReleaseCheck tools/sign; do
  if dotnet build "$HERE/$p" -c Release -nologo -v q >"$OUT/build-$(basename "$p").log" 2>&1; then log "PASS  build $p"; else log "FAIL  build $p"; FAILS=$((FAILS+1)); fi
done

# The updater checks install this same TABTAK, built as 9.9.9, over the running one.
if dotnet build "$HERE/src" -c Release -p:Version=9.9.9 -p:IntermediateOutputPath="$OUT/next-obj/" -o "$OUT/next" -nologo -v q >"$OUT/build-next.log" 2>&1; then log "PASS  build src as 9.9.9 (to update to)"; else log "FAIL  build src as 9.9.9"; FAILS=$((FAILS+1)); fi
export TABTAK_GATE_NEXT="$OUT/next/TABTAK.exe"; [ $WIN -eq 1 ] && TABTAK_GATE_NEXT="$(cygpath -w "$TABTAK_GATE_NEXT")"

# The "no updater" edition must build from the same source and hold nothing of the updater.
if dotnet build "$HERE/src" -c Release -p:NoUpdater=true -p:IntermediateOutputPath="$OUT/noupd-obj/" -o "$OUT/noupd" -nologo -v q >"$OUT/build-noupdater.log" 2>&1; then log "PASS  build src without the updater"; else log "FAIL  build src without the updater"; FAILS=$((FAILS+1)); fi
NU="$($PY -I "$HERE/tools/check-no-updater.py" "$OUT/noupd/TABTAK.exe" 2>&1)" || FAILS=$((FAILS+1)); log "$NU"

# The copy that ships inside a mod: two no-updater builds, updated, broken and put back by the real program.
log "== The copy inside a mod (tests/test_bundle_update.py)"
if dotnet build "$HERE/src" -c Release -p:NoUpdater=true -p:Version=9.9.9 -p:IntermediateOutputPath="$OUT/noupd-next-obj/" -o "$OUT/noupd-next" -nologo -v q >"$OUT/build-noupdater-next.log" 2>&1; then log "PASS  build src without the updater as 9.9.9"; else log "FAIL  build src without the updater as 9.9.9"; FAILS=$((FAILS+1)); fi
BT="$($PY -I "$HERE/tests/test_bundle_update.py" "$OUT/noupd/TABTAK.exe" "$OUT/noupd-next/TABTAK.exe" 2>&1)"; BRC=$?; echo "$BT" > "$OUT/bundle-update.log"
if [ "$BRC" -eq 77 ]; then log "SKIP  mod update checks: a TABTAK is already running"
else
  BPASS=$(echo "$BT" | grep -c '^PASS' || true); BFAIL=$(echo "$BT" | grep -c '^FAIL' || true); BPASS=${BPASS:-0}; BFAIL=${BFAIL:-0}
  [ "$BPASS" -gt 0 ] || BFAIL=$((BFAIL+1))
  [ "$BRC" -eq 0 ] || [ "$BFAIL" -gt 0 ] || { BFAIL=1; log "FAIL  mod update checks stopped early (exit $BRC, see bundle-update.log)"; }
  log "mod update: $BPASS passed, $BFAIL failed"; FAILS=$((FAILS+BFAIL))
fi

log "== Version $VER"
V4="$VER.0"; [[ "$VER" =~ ^[0-9]+\.[0-9]+$ ]] && V4="$VER.0.0"
grep -q "<Version>$VER.0</Version>\|<Version>$VER</Version>" "$HERE/src/ArmaTakMap.csproj" && log "PASS  csproj version" || { log "FAIL  csproj version is not $VER"; FAILS=$((FAILS+1)); }
grep -q "assemblyIdentity version=\"$V4\"" "$HERE/src/app.manifest" && log "PASS  app.manifest version" || { log "FAIL  app.manifest version is not $V4"; FAILS=$((FAILS+1)); }
head -1 "$HERE/README.md" | grep -q "v$VER" && log "PASS  README title version" || { log "FAIL  README title is not v$VER"; FAILS=$((FAILS+1)); }
grep -q "\"version\": *\"${VER//./\\.}\"" "$HERE/latest.json" && log "PASS  latest.json version (update checker)" || { log "FAIL  latest.json version is not $VER (the update checker reads it)"; FAILS=$((FAILS+1)); }

log "== Unit tests"
UT="$(cd "$HERE/tests" && dotnet run -c Release --no-build 2>&1)"; echo "$UT" > "$OUT/unit-tests.log"
UT="$(echo "$UT" | tr -d '\r')"
UPASS=$(echo "$UT" | sed -n 's/^\([0-9]*\) passed, \([0-9]*\) failed$/\1/p' | tail -1); UFAIL=$(echo "$UT" | sed -n 's/^\([0-9]*\) passed, \([0-9]*\) failed$/\2/p' | tail -1)
UPASS=${UPASS:-0}; UFAIL=${UFAIL:-1}
log "unit tests: $UPASS passed, $UFAIL failed"; FAILS=$((FAILS+UFAIL))
[ "$UPASS" -gt 0 ] || { log "FAIL  unit tests did not run"; FAILS=$((FAILS+1)); }

log "== Map tools (tools/tak/maps-datapackage.py against stand-ins)"
MT="$($PY -I "$HERE/tests/test_map_tools.py" 2>&1)"; MRC=$?; echo "$MT" > "$OUT/map-tools.log"
MPASS=$(echo "$MT" | grep -c '^PASS' || true); MFAIL=$(echo "$MT" | grep -c '^FAIL' || true); MPASS=${MPASS:-0}; MFAIL=${MFAIL:-0}
[ "$MPASS" -gt 0 ] || MFAIL=$((MFAIL+1))
[ "$MRC" -eq 0 ] || [ "$MFAIL" -gt 0 ] || { MFAIL=1; log "FAIL  map tool checks stopped early (exit $MRC, see map-tools.log)"; }
log "map tools: $MPASS passed, $MFAIL failed"; FAILS=$((FAILS+MFAIL))

rm -rf "$OUT/sdk-example"
log "== Plugin SDK (certificate example, and no real key, password or server in the SDK)"
ST="$($PY -I "$HERE/tests/test_plugin_sdk.py" "$OUT/sdk-example" 2>&1)"; SRC=$?; echo "$ST" > "$OUT/plugin-sdk.log"
SPASS=$(echo "$ST" | grep -c '^PASS' || true); SFAIL=$(echo "$ST" | grep -c '^FAIL' || true); SPASS=${SPASS:-0}; SFAIL=${SFAIL:-0}
[ "$SPASS" -gt 0 ] || SFAIL=$((SFAIL+1))
[ "$SRC" -eq 0 ] || [ "$SFAIL" -gt 0 ] || { SFAIL=1; log "FAIL  plugin SDK checks stopped early (exit $SRC, see plugin-sdk.log)"; }
log "plugin SDK: $SPASS passed, $SFAIL failed"; FAILS=$((FAILS+SFAIL))
EXAMPLE="$OUT/sdk-example"; [ $WIN -eq 1 ] && EXAMPLE="$(cygpath -w "$EXAMPLE")"
export TABTAK_GATE_EXAMPLE="$EXAMPLE"   # the feature checks turn it on in the running app

log "== Release signing (tools/sign with throwaway keys)"
GT="$($PY -I "$HERE/tests/test_sign_tool.py" "$OUT/next/TABTAK.exe" 2>&1)"; GRC=$?; echo "$GT" > "$OUT/sign-tool.log"
GPASS=$(echo "$GT" | grep -c '^PASS' || true); GFAIL=$(echo "$GT" | grep -c '^FAIL' || true); GPASS=${GPASS:-0}; GFAIL=${GFAIL:-0}
[ "$GPASS" -gt 0 ] || GFAIL=$((GFAIL+1))
[ "$GRC" -eq 0 ] || [ "$GFAIL" -gt 0 ] || { GFAIL=1; log "FAIL  release signing checks stopped early (exit $GRC, see sign-tool.log)"; }
log "release signing: $GPASS passed, $GFAIL failed"; FAILS=$((FAILS+GFAIL))

[ -f "$HERE/tests/data/plain.mbtiles" ] || $PY -I "$HERE/tests/make_mbtiles.py" >/dev/null || { log "FAIL  tests/make_mbtiles.py"; FAILS=$((FAILS+1)); }
rm -rf "$OUT/feature-check"   # never count, or send on, results of an earlier run
WORK="$(mktemp -d)"; cp "$HERE"/tests/ReleaseCheck/bin/Release/net48/*.exe "$WORK/"; : > "$WORK/settings.ini"
mkdir -p "$WORK/home"
if [ $WIN -eq 1 ]; then
  log "== Feature checks (real window, Windows .NET Framework)"
  mkdir -p "$WORK/localappdata"; export TABTAK_LOCALAPPDATA="$(cygpath -w "$WORK/localappdata")"
  (cd "$WORK" && HOME="$WORK/home" timeout 1500 ./ReleaseCheck.exe "$(cygpath -w "$OUT/feature-check")" "$(cygpath -w "$HERE")" "$VER" > "$OUT/feature-check.log" 2>&1); RC=$?
  unset TABTAK_LOCALAPPDATA
else
  log "== Feature checks (real window, Mono + Xvfb)"
  DISP=:$((90 + RANDOM % 9)); Xvfb $DISP -screen 0 1700x1000x24 >/dev/null 2>&1 & XV=$!; sleep 1
  (cd "$WORK" && HOME="$WORK/home" DISPLAY=$DISP timeout 1500 mono ReleaseCheck.exe "$OUT/feature-check" "$HERE" "$VER" > "$OUT/feature-check.log" 2>&1); RC=$?
  kill $XV 2>/dev/null
fi
rm -rf "$WORK"
FPASS=$(grep -c '^PASS' "$OUT/feature-check/results.txt" 2>/dev/null || true); FFAIL=$(grep -c '^FAIL' "$OUT/feature-check/results.txt" 2>/dev/null || true)
FPASS=${FPASS:-0}; FFAIL=${FFAIL:-0}; [ "$FPASS" -gt 0 ] || { log "FAIL  feature checks did not run"; FAILS=$((FAILS+1)); }
[ "$RC" -ne 0 ] && [ "$FFAIL" -eq 0 ] && { FFAIL=1; log "FAIL  feature checks exited with $RC (see feature-check.log)"; }
FSKIP=$(grep -c "^SKIP" "$OUT/feature-check/results.txt" 2>/dev/null || true); FSKIP=${FSKIP:-0}
log "feature checks: $FPASS passed, $FFAIL failed$([ "$FSKIP" -gt 0 ] && echo ", $FSKIP skipped (public build: private extras not in it)")"; FAILS=$((FAILS+FFAIL))

log "== ArmaTAK accepts what the map sends (ArmaTAK's own Rust parsers)"
ARMATAK_REPO="${ARMATAK_REPO:-$HERE/../armatak}"
if [ -f "$ARMATAK_REPO/src/geochat.rs" ] && command -v rustc >/dev/null && [ -d "$OUT/feature-check/sent" ]; then
  $PY -I "$HERE/tools/armatak_conformance.py" "$ARMATAK_REPO" "$OUT/feature-check/sent" "$OUT/armatak-conformance" > "$OUT/armatak-conformance.log" 2>&1; CRC=$?
  CPASS=$(grep -c '^PASS' "$OUT/armatak-conformance.log" || true); CFAIL=$(grep -c '^FAIL' "$OUT/armatak-conformance.log" || true)
  CPASS=${CPASS:-0}; CFAIL=${CFAIL:-0}; [ "$CPASS" -gt 0 ] || CFAIL=$((CFAIL+1))
  [ "$CRC" -eq 0 ] || [ "$CFAIL" -gt 0 ] || CFAIL=1
  log "ArmaTAK parser checks: $CPASS passed, $CFAIL failed"; FAILS=$((FAILS+CFAIL))
else
  log "SKIP  ArmaTAK parser checks (set ARMATAK_REPO to the ArmaTAK source and install rustc)"
fi

{
  echo "# TABTAK v$VER release check"
  echo
  echo "Run $(date -u '+%Y-%m-%d %H:%M UTC'). Result: **$([ $FAILS -eq 0 ] && echo "PASSED" || echo "FAILED ($FAILS)")**"
  echo
  echo "## Build, version and unit tests"
  echo '```'; grep -E '^(PASS|FAIL|SKIP)|unit tests|map tools|plugin SDK:|release signing:|mod update:' "$OUT/gate.log"; echo '```'
  echo
  echo "## Feature checks in the running app"
  echo "Every check below drives the real window: packets go over UDP, taps go through the map's own mouse handling, and pages are captured through WM_PRINT. Screenshots of each page are in feature-check/."
  echo '```'; cat "$OUT/feature-check/results.txt" 2>/dev/null; echo '```'
  echo
  if [ -f "$OUT/armatak-conformance.log" ]; then
    echo "## ArmaTAK accepts what the map sends"
    echo "Every chat message and marker the feature checks sent was fed to ArmaTAK's own parsers (parse_geochat and parse_tak_marker, copied unchanged from its source and compiled)."
    echo '```'; cat "$OUT/armatak-conformance.log"; echo '```'
    echo
  fi
  echo "## Not covered by this gate (check by hand in the tablet)"
  echo "- Running inside Rabbit Field Tablet itself, and inside Arma. The gate enforces the rule that fixed the blank panel (one custom-drawn control, nothing in child windows) but cannot run the tablet's host."
  [ $WIN -eq 1 ] && echo "- Mono under Linux (this run was on Windows .NET Framework 4.8). Display scaling other than this PC's." || echo "- Windows-native rendering, fonts and display scaling. The checks run on Mono under Linux."
  echo "- Live tiles from the online map server (blocked from the build machine). A local tile server stands in. The map server sync is checked against a stand-in map list."
  echo "- Windows file pickers (they are modal). The same load functions are called directly."
  echo "- The tablet pointer in game: the gate checks TABTAK draws its pointer when input arrives without the Windows cursor or with Arma in front, not that the tablet delivers input that way."
  echo "- Typing into fields while Arma keeps keyboard focus (the tablet's keyboard handling)."
  echo "- ArmaTAK's own sending: packets are generated in the ArmaTAK format by the gate."
  echo "- The Arma side after ArmaTAK parses a marker or chat (the SQF that draws the Arma marker or delivers the chat)."
  echo "- Large real MBTiles files (the test files are small but use the same layouts, 1 KiB pages and multi-level b-trees)."
  echo "- The rename move on a real Windows profile (checked with the same code in a test profile; Windows paths, and a tile cache held open by the old app, are not tried)."
  echo "- ArmaTAK's player chat relay between players in a real multiplayer game (its SQF passes hemtt check; the messages it sends were checked here in ArmaTAK's exact format)."
  echo "- That Rabbit Field Tablet launches the entry: the checks compare it byte for byte with the entry the tablet's own Add Windows app wrote on a real Windows PC (custom_ and 24 hex digits, one per EXE, other apps untouched, nothing changed at start), not the tablet itself."
  echo "- Heights against Arma in game: ft MSL is HAE minus the EGM96 geoid (1° table from the model ArmaTAK uses, within about a metre in most places), checked against that model here, not against Arma."
  echo "- Whether TABTAK's 2525 symbols match ATAK's own drawing of every type (they come from milsymbol, an independent implementation of the same standard; the frames, colours and the symbols for every type ArmaTAK sends are checked)."
  echo "- A real TAK Server: the unit tests run TABTAK's TAK Server link against a stand-in (HTTPS enrollment that signs the CSR with its own CA, and a TLS streaming port that wants a client certificate from it), not TAK Server itself, and not group (IN/OUT) behaviour. The certificate store is checked on .NET 8 under Linux, not Windows."
  echo "- ArmaTAK handing out the account for a side or Zeus slot in a real multiplayer game (its SQF passes hemtt check; the gate sends the account CoT in ArmaTAK's format)."
} > "$REPORT"
log "report: $REPORT"
if [ $FAILS -eq 0 ]; then log "GATE PASSED"; exit 0; fi
log "GATE FAILED ($FAILS)"
exit 1
