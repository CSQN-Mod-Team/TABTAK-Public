# TABTAK (v0.15.0)

A small Windows Cursor-on-Target (CoT) map client for Arma 3. It listens for the CoT that the
**ArmaTAK** mod sends and draws it on a map, and it runs as an app inside **Rabbit Field Tablet**.

- Windows 10/11, .NET Framework 4.8 (already part of Windows). One EXE, no installer.
- Runs at normal user level, so Field Tablet can host it.
- `TABTAK-<version>-Guide.pdf` explains every button, with screenshots.
- The user manual (`docs/TABTAK-User-Manual.pdf`) explains how to do each job. It is built into TABTAK.exe: open it, and the button guide, from Settings > Help and about.
- Download the latest release from the [Releases page](https://github.com/CSQN-Mod-Team/TABTAK-Public/releases).

## Features

- Contacts, markers, drawings, routes and SPIs from ArmaTAK, ATAK and WinTAK, drawn with MIL-STD-2525C symbols
  (milsymbol, MIT) and 2525C tactical graphics. Altitudes and elevations in ft MSL.
- Maps that follow the Arma terrain ArmaTAK reports (ATAK `customMapSource` XMLs, MBTiles, tile folders,
  GeoTIFF and world-file imagery), a built-in offline world map, DTED and GeoTIFF elevation, MGRS or GARS grid
  lines and **Go to**.
- Drop markers and draw shapes (circle, rectangle, ellipse, polyline, free draw, support by fire) that appear on the Arma map
  through ArmaTAK; range and bearing, true or magnetic, in degrees or mils.
- Chat with other players through ArmaTAK's player chat relay (no cTab and nothing in Arma's chat): everyone, one player,
  or a group you make, shared with ATAK and WinTAK.
- TAK Server link with enrollment, streaming and Data Sync missions; ATAK data packages, KML/KMZ and `.cot` import
  and publishing.
- CAS 9-line builder (to everyone, or to one aircraft with its chat reply shown on the 9-line), MEDEVAC/CASEVAC 9-line, Emergency/TIC alert.
- Video feeds on map items (a pilot's TGP), played in a pane beside the map: RTSP, RTMP, HTTP/HLS and UDP.
  **Videos** lists the streams that are being sent right now.
- Radios: a Harris KDU-style panel for ACRE2 radios and an MPU-5 / Wave Relay remote (see THIRD-PARTY-NOTICES.md).
- Maps come from a plugin or your own files. A plugin's map server is kept in step by itself (Maps → Map server), and
  a tool keeps the same maps in one data package on a TAK Server for ATAK and WinTAK users.
- **Routes** (draw, share and follow them, along the Arma roads if you like) and the TAK Server's ExCheck **Checklists**.
- **Line of sight** and **Viewshed**: what can be seen over the ground, from the terrain heights.
- **HALO/HAHO** planner: release point for the wind, headings under canopy, and guidance on the way down.
- **My symbol**, team dot colours by callsign, and role symbols with a type label for vehicles (these need ArmaTAK
  1.9.0), and a chat **Message sound**.
- Layer filter, plugins for other modders (see `sdk/`; a plugin can also bring maps, elevation and a TAK Server account; drag its zip onto TABTAK to install it), ATAK-format icon packs, Report a bug, and updates from inside the app.

## Privacy

TABTAK asks once whether it may share **anonymous usage data**. Nothing is counted or sent before you say yes, it asks
only once, and Settings > **Anonymous usage data** changes your answer at any time.

- **Sent once a day:** the date, the TABTAK version, how long and how often TABTAK was open, which tools were used and how
  often, the names of the terrains, how long the map takes to draw, and how often TABTAK crashed. For the TAK Server
  connection: how long you were connected, whether the account came from the mission, a plugin or was typed in, how often
  the connection was made, failed or dropped, and the kind of error. The page **What is sent** shows today's summary
  exactly as it will go out.
- **Never sent:** names, callsigns, accounts, positions, markers, chat or anything else you type, which server you use or its
  address, log files, or a number that stands for you or your PC.
- **Who gets it:** the makers of TABTAK, on their own server, `usage.clearedhot.ca`. Your IP address reaches the server
  while it sends, as with any website, but the server does not write it down. Daily summaries are deleted after 12 months.
  There is no name or number in them, so nobody can tell which ones were yours.
- **Turning it off** stops it at once and deletes what was not sent yet. Unsent summaries are deleted after 30 days.

**Report a bug** saves a report on your PC, and you decide whether to send it. Callsigns, marker names, accounts, your
Windows name and the PC's name are taken out of what TABTAK adds to it. Look over what you typed yourself: GitHub issues
are public. Questions: open an issue in this repository.

## Updates

TABTAK reads `latest.json` from this repository (`UpdateUrl=`, default
`https://raw.githubusercontent.com/CSQN-Mod-Team/TABTAK-Public/main/latest.json`) 5 s after it starts and once a day (`UpdateCheck=`, on by default). When a newer version is
out, a banner says so and opens Settings > Help and about > **Check for updates…**, which shows the new version and its notes.
Nothing is downloaded until you press **Update now** (since 0.9.45). Then TABTAK:

1. checks that `latest.json` is signed with TABTAK's release key (since 0.9.48), downloads the release zip, only from this
   repository's GitHub releases over https, and refuses it unless its size and SHA-256 are the signed ones;
2. unpacks it to `TABTAK-update` beside `TABTAK.exe` and starts the new `TABTAK.exe` once (`--version-check`) to see that
   it runs on this PC and is the version announced;
3. moves its own old files to `TABTAK-previous` and puts the new ones in place. If any step fails, all are undone;
4. starts the new version when you press **Restart TABTAK now**, and puts the old one back if the new one crashes at start.
   In the Field Tablet, close TABTAK and open it again from the tablet instead.

It only ever replaces `TABTAK.exe`, `TABTAK.exe.config`, `README.md`, `THIRD-PARTY-NOTICES.md`, the guide, `*.dll` beside
the EXE and the files of the `video` folder. Settings, markers, `Plugins`, `Elevation`, `Iconsets`, map sources and
certificates are never written, whatever a download contains. A copy of the settings and markers is made in
`%LOCALAPPDATA%\TABTAK\before-update` first. **Go back to …** on the same page restores the version before.

The release key is kept off GitHub, so somebody who got into the GitHub account could not send out an update. If a version
is listed without a valid signature, TABTAK doesn't install it, doesn't show its notes, and says so on the Updates page.
Windows doesn't know this key: it still calls TABTAK's publisher unknown when you start a fresh download.

TABTAK must be in a folder you may write to; otherwise it says so and offers the download page.

### No-updater edition

The same TABTAK built with `NO_UPDATER=1 tools/public-build.sh <out> <ffmpeg-dir>`. It never looks for a newer version
and can't install one: there is no update check, no banner and no Updates page, and Settings > Help and about says so. Everything
above about updates does not apply to it. Its guide and manual leave the updater out. To update, close TABTAK and copy
the files of a newer no-updater zip over the old ones.
A copy that came inside a mod is updated by the mod instead: it says when a new one is ready, and puts the one before back
if the new one crashes at start.
Each release on the releases page has it as `TABTAK-<version>-no-updater.zip`, beside the ordinary `-public.zip`.

## Quick start

1. Copy `TABTAK.exe` (and `TABTAK.exe.config`, and the `video` folder for the video window) to a folder, for example
   `%LOCALAPPDATA%\TABTAK\`.
2. Run it once and click **Add to Field Tablet**. This writes two entries in
   `%LOCALAPPDATA%\Rabbit Field Tablet\Applications\`, in the same form as the tablet's own
   **Add Windows app** (`custom_` and 24 hex digits, pointing at wherever this `TABTAK.exe` is). If TABTAK
   already has an entry there, it is reused and pointed at this copy. Entries for other programs are never
   changed. (Or run `TABTAK.exe --register`.) Both are installed right away:
   - **TABTAK** is what the tablet's Blue Force Tracking key and the R25 phone's TABTAK button open.
   - **ATAK** is the app on the home screens of the tablet and the R25 phone. It opens the same TABTAK; it is not
     the Android app ATAK. To take it off, uninstall it in the tablet or on the phone.

   The tablet can also take in a TABTAK that already runs on the desktop.
3. Start a mission with ArmaTAK loaded. ArmaTAK sends to TABTAK by itself once the briefing ends
   (ArmaTAK setting *Tablet map > Connect at mission start*, on by default). Picking **Connect to
   EUD** in ArmaTAK's ACE menu moves the feed to a phone; **Disconnect from EUD** brings it back.
   With an older ArmaTAK, use **ACE self-interaction > ArmaTAK > Connect to tablet map**, or
   **Connect to EUD** with address `127.0.0.1`, GNSS port `4349` and CoT port `4242`.
4. Your marker (a blue arrow showing your course; in 0.12.0 a blue dot with a red ring) appears, then your team, their vehicles, UAVs and the map
   markers you can see.

To test without Arma: `python tools/send_test_cot.py` plays a squad, a vehicle, a helicopter,
markers and drawings near 39.85 N 25.20 E.

## What it shows

| ArmaTAK sends | The map draws |
| --- | --- |
| Own position on the GNSS port (CoT, or NMEA when EUD type is WinTAK) | Blue arrow showing your course, grey when the position is old (0.12.0: blue dot with red ring and heading) |
| Team members `a-f-G-U-C-I`, vehicles, aircraft, UAVs | 2525-style frames (friendly/hostile/neutral/unknown) with infantry, armour, APC, helicopter, fixed-wing, UAV glyphs, heading and callsign |
| Map markers `b-m-p-s-m`, `a-h-G`, `a-f-G` | Spot markers and contacts |
| Ellipses `u-d-c-e`, rectangles `u-d-r`, lines `u-d-f`, routes `b-m-r` | Shapes in the sender's colours |
| Range and bearing line `u-rb-a`, range rings `u-r-b-c-c`, bullseye `u-r-b-bullseye` | The pinned measurements ATAK and WinTAK make, with their readings; the **Measure** tool makes and sends them too |
| Telestration `u-d-f-m`, marker outlines, `strokeWeight` | Free-hand sketches, the outline a marker carries, and lines as thick as the sender set |
| Sensor points of interest `b-m-p-s-p-i` | Laser spots and digital pointers, tied to their owner; the **Digital pointer** tool sends your own |
| Deletes `t-x-d-d` | Removes the item |

Units and users disappear at their stale time (measured from when they arrive, so a clock difference between
PCs doesn't matter). Marks (markers, shapes, routes, graphics, 9-lines) never go stale: they stay until deleted.
Units and users not updated for 60 s are drawn faded; marks never are.

**Navigate to** (on any item's page, its long-press menu, or a point on the map) draws a line to it with bearing,
range and time, and an arrow at the map's edge while it is out of view. It is local: nothing is sent.

Click a symbol for details (MGRS, lat/lon, height, ground elevation, course and speed, range and
bearing from you). The status bar shows the cursor's MGRS, lat/lon, elevation and range/bearing.

## Layout and controls

The layout follows ATAK. The map fills the window, and the side panel slides over its right side.
Everything, the panel included, is drawn by the one map control: Field Tablet showed the map but
not panels built from ordinary Windows buttons.

- **Top right:** a row of tool icons. The **≡** button at the far right opens the side menu.
- **Side menu:** shows the tools that aren't on the top bar, or that a narrow window has no room for there.
  **Edit top bar…** (or Settings → Map screen → Choose top-bar tools) lets you tap tools onto or off the top bar.
  The choice is saved.
- **Tools:** Maps (online sources, imagery, elevation), Contacts, Videos, Chat, Drop marker, Shapes, Measure,
  Navigate to, Routes, Checklists, Digital pointer, 9-line, MEDEVAC, Range & bearing, MGRS grid, GARS grid, Go to, Labels, Trails,
  Layer filter, Data packages, Elevation, Show all, Network (ports and packet counts), TAK Server, Settings,
  Report a bug, Radios, Emergency, Field Tablet, Clear contacts and Pan buttons.
- **Left side:** north indicator, **locate** (follow me; tap again to stop), zoom **+ / −**, and
  an optional pan pad. The tablet overlay may not pass mouse drags through to a hosted Windows
  app while Arma has focus, so the pan pad is on by default.
- **Bottom left:** grid reference and elevation under the cursor (or the map centre), and a scale
  bar.
- **Bottom right:** your own callsign, grid reference, height and speed. "NO GPS" means ArmaTAK
  hasn't sent your position for 10 seconds. **Set my position** then lets you tap or type where you are. That
  manual position ends when GPS arrives, when you cancel it or when TABTAK closes.
- **Tap menu:** tap something on the map for buttons around it: Details, Navigate to, Message, Measure from here and
  more. Settings → Map screen → Tap opens goes straight to the details instead.

Keyboard: drag or arrow keys pan, wheel or +/- zoom, double-click zooms in, **F7** centres on you,
**Esc** closes the details. **Page Up** and **Page Down** zoom inside the tablet while you play; Settings → Map screen
changes them.

## Data packages

The **Data packages** tool (download-tray icon) imports these. It also lists the ones in the Field Tablet's My Files:
- ATAK data packages (`.zip`, with or without `MANIFEST/manifest.xml`)
- KML and KMZ overlays
- loose `.cot` files

You can also drag files onto the map.

- **CoT in the package:** markers, contacts, routes, circles, rectangles and freehand drawings
  are drawn the same way as live ArmaTAK traffic.
- **KML:** placemarks become markers, lines and filled polygons in their KML colours.
- **Map sources:** `customMapSource` XMLs inside a package are added to the Maps page.
- **Not used:** attachments such as photos are listed as skipped.

Imported items don't go stale. A copy of each package is kept in
`%LOCALAPPDATA%\TABTAK\datapackages`, so the items come back when the app restarts.
The Data packages page lists what's on the map. **Show** zooms to a package and **Remove**
takes it off. **Clear contacts** only clears live traffic.

## Basemap imagery and elevation

**MBTiles:** Maps → Open MBTiles file… (or `Imagery=C:\path\file.mbtiles` in settings.ini). PNG or
JPG tiles, plain `tiles` table or the deduplicated `map` + `images` layout; rows are TMS as the spec
says. Vector (pbf) MBTiles are refused. Read directly from the SQLite file by a built-in reader.

Everything is on the **Maps** tool page.

**Online map sources (ATAK `customMapSource` XML).** The same XML files ATAK and WinTAK use, for
example:

```xml
<customMapSource>
    <name>Salkhad Satellite</name>
    <minZoom>10</minZoom>
    <maxZoom>19</maxZoom>
    <tileType>jpg</tileType>
    <url>https://tiles.example.com/Salkhad_Sat/{$z}/{$x}/{$y}.jpg</url>
</customMapSource>
```

**Maps → Add online map source (XML)…** copies the files into
`%LOCALAPPDATA%\TABTAK\mapsources`, and they appear on the Maps page from then on.
XMLs in a `mapsources` folder next to the EXE are listed too, so map sources can ship that way. The URL can use `{$z} {$x} {$y}`, `{$q}` (Bing quadkey) and
`{$serverpart}` with `<serverParts>`. `<invertYCoordinate>true</invertYCoordinate>` handles TMS
servers. Tiles download in the background, centre of the view first. They're kept in
`%LOCALAPPDATA%\TABTAK\tilecache`, so an area you have viewed once still works offline.
Past `maxZoom` the deepest tiles are enlarged. The status bar shows the tile count and any
download errors.

**Map server.** TABTAK comes with no imagery and no map server of its own, only the built-in world map. Maps come
with a plugin (`map_sources` and `map_lists` in its `plugin.json`, see `sdk/PROTOCOL.md`), or you add your own as
above. While a plugin that names a map list (`terrains.json`) is on, TABTAK keeps every map source on it in
`%LOCALAPPDATA%\TABTAK\mapsources`: at start, every `MapSyncHours` (default 6), and again 5, 10, 20… minutes after a
check that failed, so it catches up when the PC comes back online. New terrains and layers appear by themselves,
changed map sources are updated, and ones the server dropped are removed. Turning the plugin off removes them all.
Only files the sync wrote are ever removed (they are listed in `mapsources\.mapsync`); map sources you added under
other names are never touched. Maps → Map server has the switch (`MapSync=`), the last result and **Check the map
server now**. Only the small XMLs are fetched; tiles still download as you view them. For a map server of your own
without a plugin, put its map list in `TerrainCatalog=` (several may be given, separated by `|`).

**TAK Server data package for ATAK and WinTAK.** `tools/tak/maps-datapackage.py --catalog
https://maps.example.org/terrains.json --server https://tak:8443 --cert user.pem` builds one data package (`TABTAK map
sources`) holding every map source on the map list and keeps exactly one copy of it on the TAK Server: when the map
server changed it uploads the new one, makes it public and deletes the older copies; when nothing changed it does
nothing. `--every 6` keeps it running; `--dry-run` only says what it would do; `--out maps.zip` builds the package
without a TAK Server.

**Maps → Open georeferenced image…** opens a single image:
- GeoTIFF in EPSG:4326 (degrees) or EPSG:3857 (Web Mercator metres), or
- PNG/JPG/TIF with a world file beside it (`.pgw`, `.jgw`, `.tfw`, `.wld`), or
- an image with a `<image>.bounds` text file: `north=`, `south=`, `east=`, `west=` in degrees.

Large imagery (more than about 8000 px a side) should be a tile folder instead:
**Maps → Open tile folder…** opens `{z}/{x}/{y}.png|jpg` tiles (XYZ). Older `gdal2tiles` output is TMS and is
detected by its `tilemapresource.xml`; set `ImageryTms=true|false` in settings to force it.
`gdal2tiles.py --xyz -z 10-17 imagery.tif tiles` makes a suitable folder.

**Elevation** opens a GeoTIFF (uncompressed, LZW or Deflate; 8/16/32-bit integer or 32-bit float)
or an ESRI ASCII grid (`.asc`). With no imagery it is drawn as tinted shaded relief; over imagery it
adds hill shading. Elevation under the cursor shows in the status bar.

**Combined database:** a DTED tree in `Elevation\combined\DTED\e036\n32.dt2` (plain or gzipped) covers any
position. Cells are read as they are needed. A terrain's own folder in `Elevation` still wins while you are on it. Cells may also be packed (`.dt2d.gz`, `tools/pack-elevation.py`) to take less room.

Imagery and elevation must be in the same real-world coordinates ArmaTAK uses for the terrain
(for Altis, ArmaTAK places the island at its calibrated location in the Aegean).

## Chat

The Chat tool lists All Chat Rooms and your conversations; a player's details page has
**Message …**. TABTAK sends chat to ArmaTAK's *TAK chat input port* (Settings → Connection to Arma →
*Chat and markers go to*, default 17013). ArmaTAK passes it to the other players' ArmaTAK as a hidden game event and
each sends it to that player's tablet or TAK device. All Chat Rooms reaches your side; a private
chat reaches only that player. Everyone needs ArmaTAK's **Player chat** setting on (the default) and a
connected tablet or TAK device. `Chat=false` in settings.ini hides chat.

**New group…** makes a named group of chosen people, in the format ATAK and WinTAK use for their own chat groups. The
group is kept in `chatgroups.xml` in TABTAK's data folder, without its messages. Its messages take the same route as
other chat: on a TAK Server they reach the members on that server, and without one they go through ArmaTAK, which every
member needs in a version with chat groups. The Arma server needs one too if it runs ArmaTAK.

## TAK Server

Menu > **TAK Server** connects TABTAK to a TAK Server. When the Arma server hands out TAK accounts
(ArmaTAK server setting "Hand out TAK accounts by side"), TABTAK gets the account for your side, or the
Zeus account in a Zeus slot, from ArmaTAK and connects by itself; it switches when your slot changes.
Otherwise type the server, ports (streaming 8089, enrollment 8446), username and password and press
**Connect**. TABTAK enrolls for a client certificate with them (like ATAK's "Enroll for client
certificate"), keeps it in `%LOCALAPPDATA%\TABTAK\takserver`, and streams CoT over TLS.
On the TAK Server it subscribes to every Data Sync mission the account can see (port 8443, with the same
certificate) and draws their contents; markers and shapes made on the tablet go into the side's mission
(the one named for the side, or the only one).

While connected, your position, markers, drawings and chat go to the TAK Server, which shares them with
Arma (ArmaTAK's TAK Server sync) and everyone else; what the server sends is drawn on the map. Without a
connection everything goes to ArmaTAK as before. `TakServer=false` in settings.ini turns the link off.

A warning comes up over the map when the link doesn't work: no connection for 15 seconds (or one that keeps
dropping), a server that takes the login but then sends nothing for 45 seconds, Data Sync timing out three times in a
row, or a mission where ArmaTAK hands out no account for 90 seconds while TABTAK holds its ready-made one back. It says why, and goes away by itself when the server works again. **Close** keeps it away until the next
outage.

## Markers on the Arma map

Tap **Drop marker**, then tap the map. The marker goes to ArmaTAK's *TAK chat input port* (Addon
Options > ArmaTAK, default 17013, UDP) and ArmaTAK draws it on the Arma map for you, your group or
your side (setting *TAK markers on the Arma map*, which must not be Off). Its details page renames,
recolours, retypes (spot, enemy, friendly, waypoint), moves or deletes it on both maps. Markers are
saved in `%LOCALAPPDATA%\TABTAK\mymarkers.cot`. Settings → Connection to Arma → *Markers go to* changes the port.

## Settings

Saved to `%LOCALAPPDATA%\TABTAK\settings.ini`. A `settings.ini` next to the EXE is used
instead when present (handy for shipping it inside a mod folder). See `settings.example.ini`.
Command line: `--self-port N --team-port N --imagery PATH --elevation PATH --register`.

Only one copy runs at a time (it owns the UDP ports); launching it again brings the first window
forward. If a port is taken (for example WinTAK on 4242), the status bar says so in orange. Change
the port under **Settings** → **Connection to Arma** and in ArmaTAK's dialog.

**Screens inside Arma** (`GameScreen=` in settings.ini, off unless you turn it on) shows your map on tablet screens in
the game, in a simpler layout with large text, a few buttons and its own place and zoom. TABTAK must be running, and it
needs an ArmaTAK version that shows these screens. TABTAK's own window stays as it is. A HALO/HAHO plan shows on them
too.

With an ArmaTAK that supports it, a screen worn on a parachute rig becomes a jumpmaster's screen, in big figures with
nothing to press: the run-in, countdown and **GO** or **NO GO** in the aircraft, the height in freefall, and under canopy
the heading to hold and whether your height will do. Plan the jump in the HALO/HAHO tool first; **Guide me** need not be on.

## Build

    cd src && dotnet build -c Release     # works on Windows or Linux (.NET 8 SDK)
    cd tests && dotnet run -- data        # parser, MGRS, UDP, GeoTIFF/ASC tests

### Public build

    tools/public-build.sh out/public     # builds with -p:PublicRelease=true and checks no optional extras are inside

### The video window's ffmpeg

    tools/video/build-ffmpeg.sh ffmpeg-9.1.tar.xz out/ffmpeg     # out/ffmpeg/ffmpeg.exe, about 10 MB, LGPL

The video window runs a small ffmpeg as a separate program (`video\ffmpeg.exe` beside `TABTAK.exe`). It is not in
this repository; the script builds it from ffmpeg's own source with only what is needed to receive and decode
streams. Releases carry it, its licence and the matching source. Any other `ffmpeg.exe` works too (`VideoDecoder=`).

### Release check (run before every release)

    tools/release-check.sh 0.9.46 out/       # Linux: needs mono, xvfb and the .NET 8 SDK
    powershell -ExecutionPolicy Bypass -File tools\release-check.ps1 0.9.46 out -ArmaTak C:\path\to\armatak   # Windows

On Windows the same script runs in Git Bash: the feature checks run natively on .NET Framework 4.8 in a real
window, with `TABTAK_LOCALAPPDATA` pointing the app at a scratch folder so a run never touches your settings,
markers or Rabbit Field Tablet entry. The `.ps1` uses the repo's `.dotnet` SDK when PATH has no .NET 8 SDK.

It builds everything, checks the version numbers agree, runs the unit tests, then runs
`tests/ReleaseCheck` against the real app window: it feeds CoT and NMEA over UDP, taps every
top-bar icon, menu tile and panel button, edits the top bar, opens contacts and details, loads
online tiles from a customMapSource XML (local server), imagery, a tile folder, elevation and a
data package, changes ports, registers with Field Tablet, checks labels never overlap and the map
fills the window at several sizes, and captures every page through WM_PRINT. It also enforces the
tablet rule: the window holds one control and nothing is drawn in child windows. The report
(`release-check-<version>.md`) lists every result and what the gate cannot check.

Set `ARMATAK_REPO` to the ArmaTAK source (default `../armatak`) and install `rustc`, and
the gate also compiles ArmaTAK's own `parse_geochat` and `parse_tak_marker` and runs them on every
marker and chat message the app sent, so a format ArmaTAK would ignore fails the release.

### Publishing a release

TABTAK installs what `latest.json` on `main` names, so the release and `latest.json` go out together:

1. Run the release check, build with `tools/public-build.sh`, and zip the files (`TABTAK.exe` and the rest at the top level).
2. `tools/release-json.py <version> <zip>` writes the zip's address, size and SHA-256 into `latest.json`. Don't build the
   zip again after this.
3. Put `latest.json` and the zip in one folder and sign it with `TABTAK-Sign.exe` (see `tools/sign/README.md`), on the PC
   that has the release key. Commit the signed `latest.json`.
4. Upload that zip to a draft release `v<version>`, push `main`, and publish the release straight after.
5. `tools/release-json.py --check` downloads the published zip, compares it and checks the signature.

### User guide

The release check saves the guide's screenshots in `<out>/feature-check/guide/`:

    node tools/guide/build.js out/feature-check/guide 0.9.54 TABTAK-0.9.54-Guide.pdf tools/guide/changes-0.9.54.html


## Licence and third-party code

Copyright © 2026 Roborob1234. All rights reserved. The source is published so you can read it and build it for your
own use; it is not open source, and you may not copy, modify or redistribute it without permission. The plugin SDK in
`sdk/` is MIT-licensed (see `sdk/LICENSE`), and the icon pack in `iconpacks/` is GPL-3.0 (see its `COPYING`).

See `THIRD-PARTY-NOTICES.md` for the libraries, data and code TABTAK uses and their licences.
