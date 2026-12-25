#!/usr/bin/env bash
# Builds src/Resources/tabtak.ico (16-64 px) from tools/icon/tabtak.png. Needs Pillow.
# The picture is 64 px, so there are no larger sizes: enlarging it only looks blurry.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
python3 "$HERE/pack_ico.py" "$HERE/tabtak.png" "$HERE/../../src/Resources/tabtak.ico"
