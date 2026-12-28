<!-- kind: feature -->
<!-- files: src/SettingRow.cs, src/SettingsPages.cs, src/MainForm.cs, src/PageBack.cs, src/MessageSound.cs, src/UsageUi.cs, src/BundleUi.cs, src/UpdateCheckUi.cs, src/Usage.cs, src/Iconsets.cs, src/UnitSymbol.cs, src/MapView.cs, src/NavMeasureUi.cs, src/ImageryScaling.cs, tests/ReleaseCheck/*.cs, tools/guide/guide.html, README.md, SECURITY.md, iconpacks/README.md, iconpacks/TABTAK-IconPack-ATAK-CIV-1.0/README.txt, iconpacks/TABTAK-IconPack-ATAK-CIV-1.0/build.py, tools/iconpack/build.py -->
- **Shorter Settings.** Settings is now one short page that shows your choices, with the rest on pages by subject. Ports are under Connection to Arma, your name is on Name and symbols, and updates and help are on Help and about. Nothing you set has changed.
- **Pan buttons and the tablet pointer** are saved as soon as you change them. Before, they were lost if TABTAK didn't close normally.
<!--
For whoever makes the release. The comment is left out of the changelog.

Every setting that moved, old place → new place:
- Settings > the ports, extra ports, SA multicast, chat port, Apply ports → Settings > Connection to Arma
- Network > Change ports… → opens Settings > Connection to Arma
- Settings > Your name on chat and markers → Settings > Name and symbols (with its own Save name button)
- Settings > Player symbols → Settings > Name and symbols
- Settings > Docked tablet > Clear map when the R25 is docked → Settings, first row
- Settings > Message sound → Settings, second row
- Settings > Choose top-bar tools → Settings > Map screen
- Settings > Pan buttons → Settings > Map screen
- Settings > Range & bearing readout → Settings > Map screen
- Settings > Bearings → Settings > Map screen > Bearings
- Settings > Map imagery scaling → Settings > Map screen > Map imagery scaling
- Settings > Icon packs → Settings > Map screen > Icon packs
- Settings > Hold to point → Settings > Map screen
- Settings > Tablet pointer → Settings > Tablet and R25
- Settings > Docked tablet > Stay on me when docked → Settings > Tablet and R25
- Settings > Screens inside Arma → Settings > Tablet and R25
- Settings > Add to Field Tablet → Settings > Tablet and R25
- Settings > Auto-publish markers → Settings > TAK Server, at the end
- Settings > Share anonymous usage data, What is sent → Settings > Anonymous usage data
- Settings > User manual, Button guide, Report a bug…, Open the log folder → Settings > Help and about
- Settings > Check for updates…, Updates…, What's new, About → Settings > Help and about
Not moved: Settings > Plugins, Settings > TAK Server, and the Maps and Network tools.

To try on Windows:
- With Windows' own fonts, no row name or value is cut off, at the normal size and in a small window.
- Type a name, press Save name. Type a port, press Apply ports, then set it back.
- Change Pan buttons and Tablet pointer, end TABTAK in Task Manager, start it: both are as you left them.
- Message sound: each tap plays the next sound.
- Scroll down on Settings, open a page, press the back arrow: Settings is where you left it.

To try in the tablet and the R25:
- Tablet at full size: all ten rows fit, and typing reaches the name box and the port boxes.
- R25 docked: tap the first row off and on; the map's buttons come back and go away.
-->
