# TABTAK plugin protocol, API 1

This is the full contract between TABTAK (0.9.28 and later) and a plugin. The C# library and the Python module in this SDK implement it; you only need this page to write a plugin in another language.

## The plugin folder

A plugin is one folder under `Plugins\` beside `TABTAK.exe` (or under the folder set by `PluginFolder=` in `settings.ini`). From 0.9.50 players can drag a plugin's zip or folder onto TABTAK instead of unzipping it there: one plugin per zip, with `plugin.json` at the top, in a folder, or in `Plugins\<folder>`. It replaces an installed plugin with the same `id`, so keep the `id` and raise `version` for an update. Keep nothing the plugin writes in its own folder; use the data folder. The folder holds a `plugin.json`:

```json
{
  "id": "range-rings",
  "name": "Range rings",
  "version": "1.0.0",
  "author": "Your name",
  "description": "Draws range rings around you or any point.",
  "run": "RangeRings.exe",
  "args": "",
  "api": 1,
  "permissions": ["position", "cot.send"]
}
```

* `id`: 2 to 64 characters, lower-case letters, digits, `.`, `_` and `-`, starting with a letter or digit. It must be unique.
* `run`: a file inside the folder (no `..`, no absolute path): `.exe`, `.cmd`, `.bat`, `.py` or `.pyw`. Python files run with `py -3` on Windows (`python3` elsewhere), or with `PluginPython=` from `settings.ini`.
* `run` may be left out when the plugin has `provides` (TABTAK 0.9.39 and later): then nothing is started, and `permissions` must be left out too.
* `api`: must be 1.
* `permissions`: any of the ones below. A plugin with an unknown permission can't be used.
* `args` (optional): a command-line string passed to the program.

| Permission | Lets the plugin |
|---|---|
| `position` | receive `self` (your callsign, uid and position) and get `self_uid` in `welcome` |
| `contacts` | subscribe to everything on the map (`contact`, `contact.removed`) |
| `chat.read` | receive incoming chat |
| `chat.send` | send chat as you |
| `cot.send` | put markers on the map and send them to ArmaTAK / the TAK Server |
| `map` | move the map (`map.goto`) and ask you to tap a spot (`map.pick`) |
| `arma` | receive what ArmaTAK sends it (`arma`) and send ArmaTAK orders (`arma.send`). Older TABTAKs refuse a plugin that asks for it |

Adding tiles, pages, layers, right-click entries, details buttons, banners and log lines needs no permission.

## What a plugin can provide

Since TABTAK 0.9.39 a plugin can bring files that TABTAK uses itself while the plugin is on. Add `provides` to `plugin.json`, with any of these:

```json
"provides": {
  "tak_account": {
    "p12": "certs/account.p12", "ca": "certs/ca.cer", "password": "secret",
    "host": "tak.example.com", "stream_port": 8089, "mission_port": 8443, "enroll_port": 8446,
    "role": "west"
  },
  "client_cert": { "p12": "certs/maps.p12", "password": "secret", "hosts": ["maps.example.com"] },
  "map_sources": "maps",
  "map_lists": ["https://maps.example.com/terrains.json"],
  "elevation": "elevation"
}
```

* `tak_account`: the TAK Server account TABTAK uses when Arma hands out none and the player typed none. `ca` is optional; the ports are the defaults; `role` is `west`, `east`, `guer` or `civ`.
* `client_cert`: a client certificate, offered only to the map servers in `hosts`.
* `map_sources`: a folder of XML map sources. They are listed under Maps as if they were in the map sources folder.
* `map_lists`: `https` addresses of map lists, kept in step like TABTAK's own.
* `elevation`: a folder of DTED per terrain (`<worldName>/DTED/e036/n32.dt2`, also `.dt2.gz`), with an optional `index.json`.

Since TABTAK 0.9.50 a plugin can also name the map TABTAK opens on. This goes beside `provides`, not in it, so that older versions ignore it instead of refusing the plugin:

```json
"default_map": { "file": "Mission_Sat.xml", "terrains": ["altis", "stratis"] }
```

`file` is a map in `map_sources`. TABTAK opens on it, and puts it up when ArmaTAK reports one of `terrains` (Arma `worldName`s). On any other terrain that terrain's own map goes up. The player can still pick another map, or turn off **Open on satellite imagery** to open on the map used last. When two plugins name one, the first by folder name is used.

Every path is inside the plugin folder. Files beside `TABTAK.exe` (`tabtak-tak.p12`, `tabtak-client.p12`) win over a plugin's. When two plugins bring an account, the first by folder name is used. The plugin's page shows the player all of it before they turn it on. Anyone who has the folder has the keys in it, so give it only to people who may use them. `examples/certs-and-maps` in the SDK is a working example. Older versions of TABTAK say `"run" is missing` for a plugin without a program.

## Trust

* Every plugin is **off** until the player turns it on in **Settings > Plugins**. That page shows what the plugin asks to do.
* Turning a plugin on approves its files as they are: TABTAK takes a SHA-256 fingerprint of every file in the folder (`__pycache__` and `*.pyc` left out). If any file changes, the plugin is off again until the player turns it on again. Set `PluginDevMode=true` while you develop so it stays on across rebuilds.
* A unit can set `PluginsApprovedOnly=true` and list the allowed fingerprints in `plugins-approved.txt` beside `TABTAK.exe`, one per line (the 64-character fingerprint first, then anything you like, such as the name). The fingerprint is shown on each plugin's page.
* A plugin never gets TABTAK's TAK Server login, certificates or settings. It runs as the same Windows user as TABTAK, so it is a program like any other: only run plugins from people you trust.

## ArmaTAK and a plugin

A plugin with `arma` is one half of a feature; the other half is in ArmaTAK, which has to know the plugin's id. TABTAK only carries the messages, and puts the plugin's own id on them.

* To ArmaTAK, on its chat input port: a `y-a-p-c` event with `<__tabtak_plugin_cmd plugin="<id>" cmd="..." seq="n"><a v="..."/>...</__tabtak_plugin_cmd>`.
* From ArmaTAK, on TABTAK's own feed only (never from a TAK Server): a `y-a-p-s` event with `<__tabtak_plugin_data plugin="<id>" name="...">JSON</__tabtak_plugin_data>`.

## Starting and connecting

TABTAK starts the `run` file hidden, in the plugin folder, with these environment variables:

| Variable | Meaning |
|---|---|
| `TABTAK_PLUGIN_PORT` | TCP port on 127.0.0.1 to connect to |
| `TABTAK_PLUGIN_KEY` | one-time key for this start |
| `TABTAK_PLUGIN_ID` | the plugin's id |
| `TABTAK_PLUGIN_DATA` | a folder the plugin may keep files in (`%LOCALAPPDATA%\TABTAK\plugins\<id>`) |

Connect within 5 seconds and send `hello`. Each message is one JSON object on one line (UTF-8, ending `\n`, at most 1 MB). Every message has a `type`.

```json
{"type":"hello","key":"<TABTAK_PLUGIN_KEY>","api":1}
```

TABTAK answers:

```json
{"type":"welcome","tabtak":"0.9.28","api":1,"permissions":["position","cot.send"],"data_dir":"...","callsign":"ALPHA 1","self_uid":"...","world":"Salkhad"}
```

`self_uid` and `world` are only there with `position`. A wrong key closes the connection. Standard output and error are kept as the plugin's recent messages on its page.

When TABTAK closes, or the player turns the plugin off, it sends `{"type":"shutdown"}`, waits 0.8 s and then ends the process. A plugin that ran for over 20 s and then dies is started again, at most 3 times.

Limits: 400 messages a second; 4 tiles, 32 pages (300 items each), 16 layers (5000 items in all), 8 right-click entries and 8 details buttons per plugin; 2000 markers sent.

When TABTAK refuses a request it replies `{"type":"error","for":"<type>","text":"<why>","req":<your req>}` and notes it on the plugin's page. Any request may carry a `req` value, which is echoed back.

## Plugin to TABTAK

| type | fields | notes |
|---|---|---|
| `log` | `text` | a line on the plugin's page |
| `subscribe` | `contacts` (bool), `types` (list of CoT type prefixes) | needs `contacts` |
| `tile.add` | `id`, `name`, `glyph` or `icon`, `replaces` | a tile in the ≡ menu; `icon` is a PNG file in the plugin folder. `replaces` (optional) puts it in the place of a built-in tool instead, while the plugin runs. The one value is `harris`: the Harris panel for ACRE radios under **Radios**. If two plugins ask, the first gets it. TABTAK 0.9.39 and earlier ignore `replaces` and keep the tile in the menu |
| `tile.remove` | `id` | |
| `page.set` | `page`, `title`, `items` | creates or replaces a page (see Page items) |
| `page.open` | `page` | shows it in the side panel |
| `page.close` | | closes the panel if it shows one of this plugin's pages |
| `layer.set` | `layer`, `name`, `visible`, `items` | replaces the layer |
| `layer.update` | `layer`, `items`, `remove` (ids) | adds or replaces items by id |
| `layer.remove` | `layer` | |
| `context.add` | `id`, `label`, `target` (`contact`, `map` or `any`), `types` (CoT type prefix) | an entry in the map's right-click menu |
| `context.remove` | `id` | |
| `details.add` | `id`, `label`, `types` | a button on a marker's details page |
| `details.remove` | `id` | |
| `banner` | `text`, `seconds` (2 to 30) | a message across the top of the map |
| `map.goto` | `lat`, `lon`, `zoom` (optional) | needs `map` |
| `map.pick` | `id`, `text` | needs `map`; the next tap on the map answers with `map.picked`. A newer pick replaces one still waiting |
| `arma.send` | `cmd`, `args` (strings or numbers, at most 200 of 128 characters) | needs `arma`; TABTAK replies `{"type":"arma.sent","seq":...}` |
| `chat.send` | `text`, `to` (a contact's uid or a chat group's id; default All Chat Rooms) | needs `chat.send` |
| `cot.send` | `marker` {`uid`, `type`, `lat`, `lon`, `hae`, `callsign`, `remarks`, `color`} or `xml` | needs `cot.send`; TABTAK replies `{"type":"sent","uid":...}` |
| `cot.delete` | `uid` | only for markers this plugin sent |

`cot.send` is refused for your own uid, for a uid already on the map that the plugin didn't send, and for types starting `y-`, `t-x-` or `b-t-f` (ArmaTAK control messages and chat).

### Map items

`{"id":"a","kind":"circle","lat":32.4,"lon":36.7,"radius":500,"color":"#ffd040","width":2,"dashed":true,"label":"500 m"}`

| field | for |
|---|---|
| `kind` | `point`, `line`, `area`, `circle` or `text` |
| `lat`, `lon` | position (point, circle, text) |
| `points` | `[[lat,lon],...]` for line and area |
| `radius` | metres, for circle |
| `sidc` / `icon` / `glyph` | a point's look: a 2525C SIDC, a PNG in the plugin folder, or a TABTAK glyph name |
| `color`, `fill` | `#rrggbb` or `#aarrggbb` |
| `width`, `size`, `dashed`, `label` | line width (0.5 to 12), point size (6 to 96 px), dashes, a label |

A tap on a point sends `item`.

### Page items

| type | fields | event |
|---|---|---|
| `heading` | `text` | |
| `text` | `text`, `color`, `size` (9 to 22) | |
| `button` | `id`, `text`, `accent`, `half` | `click` {page, id} |
| `check` | `id`, `text`, `value` | `check` {page, id, value} |
| `field` | `id`, `value`, `label`, `numeric`, `password` | `field` {page, id, value, enter} |
| `keys` | `columns`, `height`, `keys` [{`id`,`text`,`sub`,`on`,`dim`,`options`}], `slider` | `click` {page, id}. A key with `options` [{`id`,`text`,`sub`,`on`}] (at most 100) opens them as a list that scrolls, and a tap on one sends `click` with that option's id, not the key's. `slider` {`id`,`value`,`min`,`max`,`step`} shows a slider in place of the keys, and letting go sends `click` with `id` followed by the value, such as `vol=70`. TABTAK 0.15.0 and earlier know neither: they show the keys, and a tap on a key with `options` sends its own id |
| `table` | `id`, `columns`, `weights`, `rows` [{`id`,`cells`,`color`}], `empty` | `row` {page, id, row} |
| `display` | `lines`, `tx`, `image` | a radio-style text display; `image` (optional) is a picture to show in place of the lines: a base64 PNG, at most 512 KB, 1024 px a side and twice as tall as it is wide, drawn across the panel. Always send `lines` too: they show if the picture can't be used, and TABTAK 0.9.39 and earlier don't know `image` |

## TABTAK to plugin

| type | fields | when |
|---|---|---|
| `welcome` | see above | after `hello` |
| `self` | `uid`, `callsign`, `lat`, `lon`, `hae`, `course`, `speed`, `world` | your position changed (needs `position`; at most once a second) |
| `view` | `lat`, `lon`, `zoom` | the map moved |
| `contact` | `uid`, `cot_type`, `how`, `callsign`, `lat`, `lon`, `hae`, `course`, `speed`, `remarks`, `sidc`, `group`, `role`, `drawing`, `live`, `mine`, `self` | something on the map changed (after `subscribe`) |
| `contact.removed` | `uid` | |
| `chat` | `conversation` (use it as `to` to answer; a chat group has its own id), `from`, `text`, `time` | needs `chat.read` |
| `tile` | `id` | the tile was tapped |
| `click`, `check`, `field`, `row` | see Page items | |
| `context` | `id`, `uid` (absent on an empty spot), `lat`, `lon`, `callsign` | a right-click entry was chosen |
| `details` | `id`, `uid`, `lat`, `lon`, `callsign` | a details button was tapped |
| `item` | `layer`, `id` | a layer point was tapped |
| `sent` | `uid`, `req` | after `cot.send` |
| `arma` | `name`, `data` | ArmaTAK sent this plugin something; needs `arma` |
| `arma.sent` | `seq`, `req` | an `arma.send` went out |
| `map.picked` | `id`, `lat`, `lon`, or `id`, `cancelled` | the answer to `map.pick` |
| `error` | `for`, `text`, `req` | a request was refused |
| `shutdown` | | stop now |

New fields may be added in later TABTAK versions; ignore fields you don't know.
