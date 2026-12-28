# 2525C unit symbols

TABTAK draws contacts with MIL-STD-2525C symbols rendered by [milsymbol](https://github.com/spatialillusions/milsymbol)
(MIT licence, `milsymbol-LICENSE.txt`). They are pre-rendered into `src/Resources/symbols.bin`, which is
embedded in the EXE, so TABTAK stays one file with nothing to install. ATAK's own icons are not used.

`render.js` also makes TABTAK's own signs from 2525C parts, for what 2525C has no equipment symbol for:
self-propelled mortars and rocket launchers, a vehicle with both AA guns and AA missiles, and the light (MH6),
medium (MH60) and heavy (MH47) special operations helicopters.

To regenerate (only needed to change size or the symbol set):

    npm install milsymbol@3.0.6 playwright
    node tools/symbols/render.js out 64          # every air, ground, equipment, installation, sea, subsurface
                                                 # and SOF symbol x friend, hostile, neutral, unknown
    python3 tools/symbols/pack.py out/symbols.json src/Resources/symbols.bin
