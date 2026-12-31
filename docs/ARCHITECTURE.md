# How TABTAK is built

TABTAK is a Windows map for Arma 3. It draws what the ArmaTAK mod and a TAK Server send, in Cursor-on-Target (CoT), the
message format TAK software uses, and sends marks and chat back.

## What it talks to

```mermaid
flowchart LR
  arma["ArmaTAK, in Arma 3<br/>(same PC)"] <-->|CoT| app[TABTAK]
  tak["TAK Server"] <-->|"CoT over TLS"| app
  maps["Map servers"] -->|imagery| app
  video["Video servers"] -->|streams| app
  plugins["Plugins"] <-->|"JSON lines"| app
  release["latest.json on GitHub"] -->|signed updates| app
```

| What | Direction | Default |
|---|---|---|
| Own position | ArmaTAK to TABTAK | UDP 4349 |
| Team, marks, drawings | ArmaTAK to TABTAK | UDP 4242 |
| Marks and chat made in TABTAK | TABTAK to ArmaTAK | port 17013 |
| TAK Server | both ways | 8089, enrollment 8446, Data Sync 8443 |

While ArmaTAK marks the own-position report (`<__armatak_track by="server"/>`), the Arma server sends the player to the
TAK Server: TABTAK reports once per connection, then not at all, and says so to ArmaTAK (`ServerTracking`).

TABTAK brings no map server, account or terrain heights. A plugin can (`provides` in `plugin.json`, see
[sdk/PROTOCOL.md](../sdk/PROTOCOL.md)). Assume that every server is on another machine than TABTAK.

## Where things are in `src/`

| Area | Files |
|---|---|
| Window, tools, pages | `MainForm` (partial, one file per feature: `…Ui`, `…Tool`), `SidePanel`, `Icons` |
| Drawing the map | `MapView` (partial: `MapScreen`, `MapDcs`, `MapPictures`, `VideoWindow`), `Layers`, `Scaler`, `ViewClip`, `World` |
| Messages in | `Network` (UDP and the track store), `Cot`, `DataPackage`, `OwnLook` |
| Messages out | `Outbound` |
| TAK Server | `TakServer`, `ServerTracking`, `TakHealth`, `MissionAccount`, `ClientCert` |
| Checklists (ExCheck on the TAK Server) | `ExCheck` (the calls and the XML), `ExCheckUi` (the pages), `ExCheckTable` (the table) |
| Maps | `MapSync`, `OnlineTiles`, `MbTiles`, `GeoRaster`, `Terrain`, `OtherTerrains` |
| Routes | `Route` (CoT and following), `RouteUi` (the tool and pages), `MapRoute` (drawing), `Roads` and `RoadsUi` (following roads) |
| Tap menu | `TapMenu` (the ring, row and list, drawing and taps), `TapMenuUi` (which actions an item has) |
| Heights | `TerrainElevation`, `CombinedElevation`, `Geoid` |
| Line of sight | `LineOfSight` (the arithmetic), `LineOfSightUi` (the tool), `LineOfSightMap` (the line and the profile) |
| Viewshed | `Viewshed` (the arithmetic), `ViewshedUi` (the tool), `ViewshedMap` (the shading) |
| HALO/HAHO planner | `Halo` (the arithmetic), `HaloUi` (the tool and guidance), `MapHalo` (drawing) |
| Jumpmaster screen (the screen on a parachute rig inside Arma) | `JumpScreen` (arithmetic and words), `JumpScreenUi` (from the plan), `MapJump` (drawing) |
| Coordinates and grids | `Geo`, `MgrsGrid`, `GarsGrid`, `Magnetic` |
| Symbols | `Symbols`, `UnitSymbol`, `UnitSymbolDraw`, `VehicleLabel`, `VehicleSigns`, `TacticalGraphics`, `TeamDots`, `Iconsets`, `ArmaIcons` |
| In-game tablet and screens | `TabletHost`, `DockWatch`, `ZoomKeys`, `GameScreen`, `ExitAsk` |
| Plugins | `Plugins/` |
| Updates, and the copy inside a mod | `UpdateCheck`, `UpdateFetch`, `UpdateSign`, `Updater`, `Bundle`, `WhatsNew` |
| Reports and usage | `AppLog`, `BugReport`, `Scrub`, `Usage` |

`Settings` holds every setting and `Program` what happens before the window opens.

## Choices that shape the code

- **One control draws everything.** The in-game tablet shows the map's own drawing but not child windows, so pages,
  buttons and text boxes are drawn by `MapView` and `SidePanel`.
- **Works offline.** Tiles are kept on disk, and the world map, symbols and geoid are inside the EXE.
- **Heights are shown above sea level.** CoT heights are above the ellipsoid; `Geoid` converts them.
- **No outside packages in the app.** It is one EXE for .NET Framework 4.8, which Windows already has. Only video needs a
  separate program, ffmpeg, beside it.
- **Two editions, one source.** `NoUpdater=true` leaves the updater out completely.
- **An update must be signed** with a key that is not on GitHub (`UpdateSign`).

## Tests

`tests/` checks the logic on .NET 8. `tests/ReleaseCheck/` opens the real window, taps the buttons and looks at what is
drawn. `tools/release-check.sh` runs both and more, and is the gate for every merge that changes code.

## Road files

The driving option of Routes reads one file per terrain, `<world>.roads.gz` (the format is at the top of
`src/Roads.cs`). No road data is in this repository or in TABTAK.exe. A file is read from a folder `Roads` beside the
EXE, or downloaded from a map list whose terrain names one and kept in `%LOCALAPPDATA%\TABTAK\roads`:

```json
{ "world": "stratis", "name": "Stratis", "sources": [],
  "roads": { "url": "roads/stratis.roads.gz", "bounds": [39.48, 24.98, 39.54, 25.04] } }
```

`bounds` is south, west, north, east. The address follows the rules of a map source: https, on the map list's own
server. A route that follows roads is sent as an ordinary route (`b-m-r`) with unnamed `b-m-p-c` links shaping the
road and `<__tabtak roads="true"/>`.
