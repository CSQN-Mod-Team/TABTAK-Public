# Changelog

What changed in each TABTAK version, newest first. Downloads are on the
[Releases page](https://github.com/CSQN-Mod-Team/TABTAK-Public/releases). Add a section here with every version bump.

## 0.15.0 (2027-01-01)

- **The Arma server sends your position.** In a mission, your position on the TAK Server can now come from the Arma
  server, and TABTAK stops sending its own. It starts again by itself when the Arma server stops covering you, the
  mission ends or you set your position by hand. The TAK Server page says when the Arma server is sending it. Needs
  ArmaTAK 1.10.0 on the Arma server; with an older one nothing changes.
- **Line of sight.** A new tool that tells you whether one spot can see another over the ground, with a height profile
  of the ground between them.
- **Viewshed.** A new tool that shades the ground that can be seen from your position, a contact, a marker or any spot,
  for the heights and range you choose. **Viewshed from here** is in the long-press menu too.
- **HALO/HAHO planner.** A new tool: tap where you want to land, choose HAHO or HALO and your heights, and it shows the
  release point for the wind and the headings to hold under canopy, with optional turn points. **Guide me** then follows
  you down: heading, distance and whether your height will do. The wind comes from ArmaTAK 1.10.0, or type it in.
  **Send as a route** shares the plan.

## 0.14.0 (2026-12-30)

- **Driving routes.** While drawing a route, **Follow roads (driving)** lays it along the Arma roads between the points
  you tap, and shows the distance, driving time and arrival at a speed you set with **Slower** and **Faster**. Every
  route's page, the route list and the pill while following show the time too. The roads of a terrain come from your map
  server, or from a `Roads` folder beside TABTAK.exe.
- **9-line from the overhead.** Lines 1-3 can be **From the overhead**, with no IP, heading or distance, and line 9 has
  an **Egress Overhead** choice.
- **Azimuths in mils.** Settings > Map screen > Bearings shows azimuths in NATO mils (6400) if you choose them. Degrees
  stays the default, and the 9-line stays in degrees.
- **Zoom keys.** Page Up and Page Down zoom the map in the in-game tablet, docked or full size, while you keep playing.
  Change either under Settings > Map screen.
- **TABTAK asks before it exits during a mission.** Closing its window while your position goes to the TAK Server asks
  first: **Keep running** puts it on the taskbar, **Exit** closes it.
- **Right-click cancels a measurement.** While "Measure from here" or the Measure tool is waiting for a tap, a
  right-click on the map stops it.
- Fixed: a player's icon no longer flips between their own TABTAK settings and the mission's defaults when your map
  hears of them both ways.
- Fixed: publishing a data package still adds its file to the mission when the TAK Server link drops halfway, and says
  so when it can't. Before, the file was left out without a word.

## 0.13.0 (2026-12-29)

- **Everybody should update.** Older versions can draw a passenger's trail to 0,0, and send 9-line distances in metres.
- **Dot colours by callsign.** With ArmaTAK 1.9.0, team dots take their colour from the callsign (Alpha, Bravo,
  Charlie, Delta, Juliet, TACP and the troop HQs), and people with a symbol of their own show as dots too.
- **Unit symbols.** With ArmaTAK 1.9.0, people on foot get a symbol from their callsign: TACP, SOF, SOF
  reconnaissance, SOF CSAR and troop headquarters.
- **My symbol.** Settings > Name and symbols: pick your own symbol instead of the one your callsign gives.
- **Vehicles.** With ArmaTAK 1.9.0 you merge into the vehicle you get in: it is one symbol, its commander's.
  Passengers stay on the Contacts list and can be messaged; in someone else's vehicle your TABTAK tells the TAK
  Server you are there without saying where.
- **Docked tablet.** The buttons on the map screen are 10% smaller while the tablet or R25 is docked; they are as easy to hit as before.
- **Checklists.** A new tool for the TAK Server's ExCheck checklists, shared with everyone in your groups: start one from a template, tick tasks off, add notes and end it. A checklist with columns is shown as a table, and a template can be added from a spreadsheet saved as CSV (its first row names the columns) or from a text file with one task on each line.
- A Zeus account can read checklists but not start or tick them, because what it saved would reach every side.
- A time in an NLT column is read as US Eastern time: the row turns red once it has passed.
- The checklist keeps to the right half of the screen; on a docked phone it shows the code word and time, and a tap opens the rest.
- **Message sounds.** Settings > Message sound makes TABTAK play the Windows notification sound or a phone vibrate buzz when a chat message arrives. It is off until you choose one.
- **Routes.** A new tool: draw a route with taps and it goes to your side (ATAK and WinTAK read it as a route). Follow it, or one somebody else sent, point by point, forwards or backwards. Move, name, add or remove points on your own routes.
- **Shorter Settings.** Settings is now one short page that shows your choices, with the rest on pages by subject. Ports are under Connection to Arma, your name is on Name and symbols, and updates and help are on Help and about. Nothing you set has changed.
- **Pan buttons and the tablet pointer** are saved as soon as you change them. Before, they were lost if TABTAK didn't close normally.
- **Tap menu.** A tap on something on the map now opens a ring of buttons around it instead of its details page: Details,
  Navigate to, Video, Message or 9-line, Measure from here, Centre on map, and More. Your own marks have a red Delete,
  which asks first. A line under the ring gives name, range, bearing and age.
- Where several things lie on each other, you pick from a short list first. On a small map, such as the docked R25, the
  buttons are one row along the bottom.
- A tap elsewhere closes the menu and also does its own job there: a map button, a banner or another item.
- A right-click or long press still opens the text list. **Settings > Map screen > "Tap opens"** set to "details" brings
  back the old way.
- **Vehicle symbols.** With ArmaTAK 1.9.0, helicopters and ground vehicles get the symbol of their role (attack, cargo,
  medevac, tank, armoured car, anti-aircraft and so on) with a short type label under it, such as MH47 or HMMWV.
  Self-propelled mortars and rocket launchers carry the self-propelled mark, the 2S6 shows both its AA gun and its
  missiles, and the MH-6, MH-60 and MH-47 are marked light, medium and heavy. Your own goes on to the TAK Server, so other
  TABTAK users see it. Older versions of TABTAK show the symbol of the role without the label.
- **Easier on the TAK Server.** After a server restart, or when a whole unit joins, copies of TABTAK now reconnect and load Data Sync one after another instead of all at once. A mark you place in the meantime still goes out at once and into the mission.
- **Who placed it.** Markers, shapes and measurements made in TABTAK now say "From <your callsign>" instead of "From TABTAK".
- **9-line distances.** Line 3 and the egress distance from a point on the map now go out in NM, or km for rotary-wing
  munitions, as TAK sends them. They went out in metres before, so ArmaTAK and DCS read a 5 km run-in as 5,000 NM.
- **Docked small, the top bar keeps the tools you need.** Maps, Contacts, Chat, Drop marker and Emergency stay; Labels, Trails and Network make room. New messages show on the menu button when Chat has no room.
- **Docked on the R25 the map is clear**: only the menu, zoom, scale and one line with your grid, course and speed stay on it. The tools are in the menu, which shows new messages with a red number. Settings can bring the buttons back.
- **Alerts and messages no longer cover your own position** when TABTAK is docked small, and the position box there no longer repeats your grid.
- **A tapped item stays in sight** when its panel opens. When the map is locked to you, an arrow at the edge points to it.
- **Your own marker is an arrow that shows your course**, and turns grey with the age of your position when GPS is lost.
- Deleting something for everybody, and clearing the contacts, now ask first.
- "Message a player" lists players only, not AI units.
- The back arrow goes one level up instead of always to the menu.
- Colours are shown as colours when you pick one. Callsigns on the map are larger and clearer.
- A page you open no longer jumps back to the one you left when a message or checklist update arrives at that moment.
- A video stream that has a read login now shows as streaming and plays in TABTAK. The login is not shown, logged or put in a bug report, and other video players are not given it.
- **Removed items go at once.** Markers and shapes taken out of a Data Sync mission, such as a plan taken out of the BLUFOR mission, now leave your map as they are removed. Before, it could take most of a minute.
- **SOF and CSAR symbols.** SOF and SOF HQ now show the word SOF without the infantry cross, and SOF CSAR shows just CSAR.

## 0.12.0 (2026-12-28)

- **Videos.** The new **Videos** tool lists every stream that is being sent right now, from the video feeds on the map.
  Tap one to watch it. The list updates by itself. Streams TABTAK can't check are listed apart.
- **The menu no longer repeats the top bar.** A tool on the top bar is left out of the ≡ menu. When the window is too
  narrow for the bar to show it, it is in the menu instead.
- **Map imagery scaling.** Names on a map no longer shrink while you zoom in. Settings > Map imagery scaling makes them
  larger (2x, 4x), or the picture sharper with smaller names (1/2x, 1/4x), like the setting in ATAK.
- **Zoom to imagery** now moves to an online map: to the terrain it was made for, or else to you or to the part of it
  you have already looked at. Before, it often did nothing.
- The user manual (Settings > User manual) covers everything up to this version again. The one in 0.11.0 was still
  about 0.9.50.

## 0.11.0 (2026-12-26)

All but the last are for the TABTAK that comes with a mod.

- **It says when a new one is ready.** When Steam has updated the mod while TABTAK is open, a banner says so. Tap it to
  restart. In the Field Tablet, close TABTAK and open it again.
- **What's new.** After an update, tap the banner to read what changed. It is also under Settings > About.
- **A bad update undoes itself.** If a new version crashes at start, the one you had is put back and started, with your
  settings and plugins as they were. This works for updates from 0.11.0 on.
- **The grid at the bottom left follows the map.** When the map moves under a still mouse pointer, for example because it
  follows you, the grid, the height, the range and bearing line and a shape you are drawing now go with it.

## 0.10.1 (2026-12-26, only in the unit's mod)

- **No more stutter with a combined elevation database.** Heights are read in the background, and hill shading is made
  several times faster.
- Hill shading is lit from the north-west, so that hills look like hills.
- A unit's mod can bring elevation data with it.

## 0.10.0 (2026-12-25)

- TABTAK can ship inside a mod and update itself from it, with plugins built into that copy (`tools/bundle.py`).

## 0.9.54 (2026-12-25)

- **TABTAK is an app on the R25 phone's home screen.** Settings > **Add to Field Tablet** now also installs it on the
  home screens of the R25 and the tablet, under the name **ATAK**, with no visit to the App Library. Press the button
  once more after updating.
- The app has a new icon.
- On the docked R25 the zoom buttons no longer cover the grid: they move beside the other two. With a panel open on a
  narrow screen, your own position's box no longer covers the grid at the map's centre.
- **Screens inside Arma.** Turn it on under Settings to see your map on tablet screens in the game, laid out to be read
  small. It needs an ArmaTAK version that shows them.
- **Team dots, as in ATAK.** Settings > **Player symbols** draws players as a dot of their team colour with their
  role in it, instead of a 2525C symbol.
- **Your own colour and dot symbol.** On the same page, pick your team colour and role. It goes out with your position.
  In an Arma mission this needs an ArmaTAK newer than 1.6.0.
- **Your own 2525C symbol.** **Show my own 2525C symbol** draws your position as its symbol.

## 0.9.53 (2026-12-25)

- **Support by fire.** Shapes > **Support by fire** draws the MIL-STD-2525C task with four taps: both ends of the firing
  position, then where each arrow points. It is shared like any other shape, and TABTAK draws one from somebody else
  as the symbol rather than as a filled area.
- **On a TAK Server, direct chat to TABTAK users arrives, and markers reach the Data Sync mission.** The server never
  learned which user a TABTAK connection was, so it threw both away. It learns it from your position: until TABTAK has
  one, markers go out live but not into the mission. When your id changes, on joining or leaving an Arma mission,
  TABTAK connects to the server again by itself.
- **Publish works after moving a mark.** When a mark can't go into the mission, it is sent live and TABTAK says so.
- A mark that was moved no longer jumps back to its old place when the mission is read again.
- Other TAK users on the server now count TABTAK users as players, in Layer filter too, and their positions go stale
  when they stop.
- **Range rings, pinned lines and bullseyes open with a tap on any of their lines**, not only on the small dot at the
  centre, which is easily off the screen or under your own symbol.
- **A mark you delete stays deleted on the TAK Server.** If the server was out of reach, or the removal from the Data
  Sync mission failed, TABTAK removes it at the next chance instead of showing it again.
- **Hide the tools you don't use.** Edit top bar > **Hide tools**, then tap a tool: it leaves the Tools menu and the top
  bar. Edit top bar still shows hidden tools, faded, so you can add them back.
- **The Digital pointer points straight away.** Holding the map with the tool switched on no longer waits, also when it
  was switched on from the menu.
- **Combined elevation database.** TABTAK reads one DTED database from `combined/DTED` under the elevation folder, which
  answers for any position. A terrain's own folder still wins while ArmaTAK names that terrain.
- The SRS-A3 MPU-5 page no longer shows a network number, and calls talk group 16 OVERRIDE.

## 0.9.52 (2026-12-24)

- **Anonymous usage data, only if you say yes.** The first start of this version asks once. With Yes, TABTAK sends one
  summary a day: the version, how long it was open, which tools were used, the terrain names, how well the TAK Server
  connection worked, how long the map takes to draw, and crashes. No names, callsigns, positions, chat or server
  addresses, and no number that stands for you or your PC. Settings >
  **Share anonymous usage data** changes it at any time, and **What is sent** shows today's summary.
- **Bug reports without names.** Callsigns, marker names, accounts, your Windows name, the PC's name and Steam ids are
  taken out of the log, the settings, the error and the picture before the report is saved. The same name gets the same
  stand-in, such as (name 3), all through one report. A log written by an older TABTAK is left out. What you type
  stays as it is, and your callsign is no longer filled in for you.
- **The map draws faster with many contacts.** Names and symbols are kept as finished pictures instead of being drawn anew
  each time, and trails are plain lines instead of dotted ones.
- **Radios > WaveRelay shows SRS-A3's own MPU-5**, for ops that use SRS radios instead of ACRE: TX1 and TX2 with talk
  group, ear and volume, the radios you reach with the signal in dB, and signal lines between them on the map. It only
  shows up with versions of ArmaTAK and SRS-A3 that support it. Nothing changes for the ACRE MPU-5.

## 0.9.51 (2026-12-24)

- Aircraft flown in DCS World show once, also when both the TAK Server and ArmaTAK report the same jet. If one of the
  two stops, the other takes over.
- They move smoothly between reports instead of jumping.
- Layer filter has a switch for them, **DCS pilots' aircraft**. They were counted as AI units, or as players.
- Their details say which aircraft it is, when the DCS gateway names it.
- **GARS grid**, in the menu and on the Maps page: lines and names for 30 minute cells, 15 minute quadrants and 5 minute
  keypad squares as you zoom in. It shows instead of the MGRS grid lines, in the same colour. While it is on, the
  position readout at the bottom left gives the GARS reference after the MGRS grid. It is off until you turn it on.
- In an Arma mission that hands out no TAK Server account, TABTAK goes back to the ready-made planning account after 90
  seconds and says so. Before, it stayed off the server until you set **Use it** to **always**. An account the mission
  hands out still goes first, also when it comes later. A slot that ArmaTAK says has no account stays off the server.
  This needs ArmaTAK 1.5.0 on your own PC when you play OPFOR, Independent or Civilian: with an older one, TABTAK can
  join BLUFOR's group.
- An account from the last mission is no longer kept in the next one.
- **Chat groups.** Chat > **New group…** makes a named group of the people you pick, on any side. It is the same kind of
  group ATAK and WinTAK use, so they can be in it, and groups they make show up here. The one who makes a group can
  change or delete it; the others can leave. Groups stay after a restart, and members are found again by callsign in the
  next mission. Without a TAK Server, everyone in the group and the Arma server need an ArmaTAK with chat groups.
- A private message sent through a TAK Server goes to that person only. The server used to pass it to everyone. One that
  comes in opens a conversation with its sender, so your answer goes back to them.
- Other TABTAK users on the TAK Server are listed in Contacts and can be messaged.
- **Better inside Rabbit Field Tablet.** Needs no change to the tablet.
  - The tablet can take in a TABTAK that already runs on the desktop. Before, it waited for a window that never came. An
    existing tablet entry has to be updated once: tap the notice at start, or press Settings > **Add to Field Tablet**.
  - Over the game, a click on TABTAK no longer takes the keyboard from Arma, and neither do messages (they show on the
    map) or starting TABTAK a second time.
  - A text box no longer looks active after Enter or a tap on the map, when typing goes back to Arma.
  - Only one pointer shows. TABTAK draws its own only where the Windows pointer can't be seen.
  - Docked or not is told from where the tablet docks, also when it opens small. A tablet in its own window never locks
    the map on you.
  - **Data packages** and **Maps > Advanced settings** list the files in the tablet's My Files that they can open.
  - The user manual and button guide go on the tablet's desktop, where the tablet opens them, instead of behind Arma.
- TABTAK's home on GitHub moved to CSQN-Mod-Team/TABTAK-Public. The update check, the download page and bug reports use
  the new address, also where settings.ini still has the old one. Releases at the old address are still accepted.

## 0.9.50 (2026-12-23)

- Drag a plugin's zip or folder onto TABTAK to install it, or to update the copy you have. TABTAK then shows the
  plugin's page, where you turn it on.
- TABTAK no longer comes with map imagery sources or a map server address. Maps come with a plugin (Settings >
  Plugins), or you add your own. The built-in world map stays.
- Updating removes the maps that came from the old built-in map server, unless a plugin brings them. Maps you added
  yourself stay.
- A plugin can name the map TABTAK opens on (`default_map`) and the terrains it covers. On other terrains that
  terrain's own map goes up.
- Maps shows the map server buttons only while a plugin, or your own `TerrainCatalog=`, names one.
- Anyone who set their position by hand shows as a headquarters (HQ), on their own map and on everyone else's, until
  GPS is back. Callsign and team stay the same.
- Picking another map keeps your view: the place, the zoom and following yourself stay as they were. Before, the map
  jumped to the area of the new map you had looked at earlier. **Zoom to imagery** goes to a map when you want that, and a
  new terrain in Arma still brings the map to it.
- The buttons on the map screen are 10% smaller: the top bar, the buttons on the left, the "hidden" button of the layer
  filter and **Set my position**. The area you can tap is as big as before, and a narrow window fits more tools.

## 0.9.49 (2026-12-23)

- Changing the tablet's size no longer turns the map into a white area with a red X (0.9.44 to 0.9.48). A drawing that
  fails for any other reason is written to the log and tried again.
- No GPS? **Set my position** at the bottom right lets you tap or type where you are. It ends when GPS arrives, when
  you cancel it or when TABTAK closes. On a TAK Server others see it marked as entered by hand.
- While the tablet is docked (small over the game) the map stays on you, whatever was dragged before; zoom still
  works. At full size it goes back to where you were looking. Settings > Docked tablet turns this off.
- A warning comes up over the map when the TAK Server can't be reached, keeps dropping the connection, or takes the
  login and then doesn't answer. It says why and goes away by itself when the server works again. It also comes up in
  a mission that hands out no TAK Server account, where TABTAK used to stay unconnected without a word.
- Moving the map while zoomed far in is smooth again. The borders and coastlines of the built-in world map, and long
  dashed lines such as trails and routes, were drawn far beyond the screen each time.
- Chat: Send or Enter with nothing typed does nothing. The "Chat not sent" message box no longer appears for it.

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
