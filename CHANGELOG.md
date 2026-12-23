# Changelog

What changed in each TABTAK version, newest first. Downloads are on the
[Releases page](https://github.com/Roborob1234/TABTAK-Public/releases). Add a section here with every version bump.

## Next version

- Drag a plugin's zip or folder onto TABTAK to install it, or to update the copy you have. TABTAK then shows the
  plugin's page, where you turn it on.
- TABTAK no longer comes with map imagery sources or a map server address. Maps come with a plugin (Settings >
  Plugins), or you add your own. The built-in world map stays.
- Updating removes the maps that came from the old built-in map server, unless a plugin brings them. Maps you added
  yourself stay.
- A plugin can name the map TABTAK opens on (`default_map`) and the terrains it covers. On other terrains that
  terrain's own map goes up.
- Maps shows the map server buttons only while a plugin, or your own `TerrainCatalog=`, names one.
- No GPS? **Set my position** at the bottom right lets you tap or type where you are. It ends when GPS arrives, when
  you cancel it or when TABTAK closes. On a TAK Server others see it marked as entered by hand.
- While the tablet is docked (small over the game) the map stays on you, whatever was dragged before; zoom still
  works. At full size it goes back to where you were looking. Settings > Docked tablet turns this off.

## 0.9.48 (2026-12-23)

- Updates are signed. TABTAK installs an update only when it is signed with a release key that is kept off GitHub, and
  warns you when a listed version isn't.

## 0.9.47 (2026-12-23)

- TAK Server: TABTAK connects again after the link drops. With a built-in or plugin account, every retry failed
  with "A call to SSPI failed" until TABTAK was restarted.
- When a secure connection fails, the TAK Server page now says why.

## 0.9.46 (2026-12-22)

- Navigate to, with an off-screen arrow.
- Measure: pinned range and bearing line, range rings and bullseye, shared with ATAK and WinTAK.
- Digital pointer, and Settings > Hold to point.
- 9-line: Send to one aircraft.
- Line weight and telestration sketches are shown.
- The user manual and the button guide open from Settings.
- Plugin SDK 1.2: an example plugin that brings certificates for a TAK Server and for map imagery.

## 0.9.45 (2026-12-22)

- Updates install from inside TABTAK (Updates page: Update now, Restart, Go back). Settings, markers, maps and
  plugins are kept. This version is the last one to put in by hand.

## 0.9.44 (2026-12-22)

- Zooming quickly no longer stutters.

## 0.9.43 (2026-12-22)

- Numbers are shown with a decimal point on every PC, whatever the Windows region setting.

## 0.9.42 (2026-12-22)

- Golan Heights in the built-in map list.

## 0.9.41 (2026-12-22)

- The video window can be docked beside the map.

## 0.9.40 (2026-12-21)

- Watch video in a window on the map.
- Review fixes: input hardening, connection and file-handling bugs, release check.

## 0.9.39 (2026-12-21)

- Plugins can bring maps, elevation and a TAK Server account.
- Plugins: a page display can show a picture, and a tile can take the place of Radios > Harris.

## 0.9.38 (2026-12-21)

- Every map from the map server is kept for offline use.

## 0.9.37 (2026-12-17)

- First public version, with the update checker.
