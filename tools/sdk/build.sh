#!/usr/bin/env bash
# Builds the TABTAK Plugin SDK zip: tools/sdk/build.sh <guide shots dir> <out dir> [folder with a plugin that holds real keys]...
# <guide shots dir> is <release-check out>/feature-check/guide (the release check takes the plugin screenshots).
# The zip is written only when tools/sdk/check_no_secrets.py finds no real key, password or server in it. Name your own
# plugin folders after <out dir> and it is compared with those too (nothing of them is copied or printed).
# Needs openssl, pdftotext, dotnet, node + playwright, ImageMagick (convert), python3 with the markdown package, zip.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"; SHOTS="$(cd "$1" && pwd)"; OUT="$(mkdir -p "$2" && cd "$2" && pwd)"
shift 2; REAL=(); for d in "$@"; do REAL+=(--not-from "$(cd "$d" && pwd)"); done
python3 -I "$ROOT/tools/sdk/check_no_secrets.py" --source "${REAL[@]}"
VER=$(sed -n 's#.*<Version>\(.*\)</Version>.*#\1#p' "$ROOT/sdk/csharp/TABTAK.PluginSdk/TABTAK.PluginSdk.csproj")
TABTAK=$(sed -n 's#.*<Version>\(.*\)</Version>.*#\1#p' "$ROOT/src/ArmaTakMap.csproj")
NAME="TABTAK-Plugin-SDK-$VER"; STAGE="$OUT/$NAME"; rm -rf "$STAGE"; mkdir -p "$STAGE"
dotnet build "$ROOT/sdk/csharp/TABTAK.PluginSdk" -c Release -nologo -v q
dotnet build "$ROOT/sdk/examples/range-rings-cs" -c Release -nologo -v q
# Guide pictures: crops of the release check's shots.
G="$OUT/guide-shots"; mkdir -p "$G"
for n in plugin-info plugin-page certs-example; do convert "$SHOTS/$n.png" -crop 432x760+768+0 +repage "$G/$n-crop.png"; done
convert "$SHOTS/plugin-context.png" -crop 460x300+440+240 +repage "$G/plugin-context-crop.png"
python3 - "$ROOT" "$G" "$VER" "$TABTAK" "$OUT/guide.html" <<'PY'
import sys, datetime, markdown
root, shots, ver, tabtak, out = sys.argv[1:]
html = open(root + '/tools/sdk/guide.html', encoding='utf-8').read()
proto = markdown.markdown(open(root + '/sdk/PROTOCOL.md', encoding='utf-8').read(), extensions=['tables', 'fenced_code'])
html = (html.replace('{{PROTOCOL}}', proto).replace('{{SHOTS}}', 'file://' + shots).replace('{{SDKVERSION}}', ver)
        .replace('{{TABTAK}}', tabtak).replace('{{ICON}}', 'file://' + root + '/tools/icon/png/tabtak-128.png')
        .replace('{{DATE}}', datetime.date.today().strftime('%-d %B %Y')))
open(out, 'w', encoding='utf-8').write(html)
PY
node "$ROOT/tools/sdk/build-guide.js" "$OUT/guide.html" "$STAGE/TABTAK-Plugin-SDK-Guide.pdf" "$VER"
cp "$ROOT/sdk/LICENSE" "$ROOT/sdk/README.md" "$ROOT/sdk/PROTOCOL.md" "$STAGE/"
mkdir -p "$STAGE/csharp/source" "$STAGE/python" "$STAGE/examples/range-rings-py" "$STAGE/examples/range-rings-cs/source" "$STAGE/examples/range-rings-cs/plugin"
D="$ROOT/sdk/csharp/TABTAK.PluginSdk/bin/Release/netstandard2.0"
cp "$D/TABTAK.PluginSdk.dll" "$D/TABTAK.PluginSdk.xml" "$STAGE/csharp/"
cp "$ROOT/sdk/csharp/TABTAK.PluginSdk/"*.cs "$ROOT/sdk/csharp/TABTAK.PluginSdk/"*.csproj "$STAGE/csharp/source/"
cp "$ROOT/sdk/python/tabtak_plugin.py" "$STAGE/python/"
cp "$ROOT/sdk/examples/range-rings-py/"{plugin.json,main.py} "$STAGE/examples/range-rings-py/"
cp "$ROOT/sdk/python/tabtak_plugin.py" "$STAGE/examples/range-rings-py/"
cp "$ROOT/sdk/examples/range-rings-cs/"{Program.cs,RangeRings.csproj,plugin.json} "$STAGE/examples/range-rings-cs/source/"
# The built example, ready to drop into TABTAK's Plugins folder.
E=$(dirname "$(find "$ROOT/sdk/examples/range-rings-cs/bin/Release" -name RangeRings.exe | head -1)")
cp "$E/RangeRings.exe" "$E/TABTAK.PluginSdk.dll" "$E/plugin.json" "$STAGE/examples/range-rings-cs/plugin/"
# The example's project points at the SDK source two folders up; in the zip, point it at the dll.
sed -i 's#<ProjectReference Include="[^"]*" */>#<Reference Include="TABTAK.PluginSdk"><HintPath>..\\..\\..\\csharp\\TABTAK.PluginSdk.dll</HintPath></Reference>#' "$STAGE/examples/range-rings-cs/source/RangeRings.csproj"
# The certificate example, with throwaway keys made now: the source has none.
C="$STAGE/examples/certs-and-maps"; mkdir -p "$C/plugin/maps"
cp "$ROOT/sdk/examples/certs-and-maps/"{README.md,make_example_certs.py,pack.py} "$C/"
cp "$ROOT/sdk/examples/certs-and-maps/plugin/plugin.json" "$C/plugin/"; cp "$ROOT/sdk/examples/certs-and-maps/plugin/maps/"*.xml "$C/plugin/maps/"
python3 -I "$C/make_example_certs.py" "$C/plugin/certs"; chmod 644 "$C/plugin/certs/"*
rm -f "$OUT/$NAME.zip"
python3 -I "$ROOT/tools/sdk/check_no_secrets.py" "$STAGE" "${REAL[@]}"
(cd "$OUT" && zip -qr "$NAME.zip" "$NAME")
echo "built $OUT/$NAME.zip"
