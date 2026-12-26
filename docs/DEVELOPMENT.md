# Working on TABTAK

The README is the user-facing description. This page is for whoever changes the code. How the parts fit together is in
[ARCHITECTURE.md](ARCHITECTURE.md), and how several sessions share this repository in [AGENTS.md](../AGENTS.md).

## Where things are

| Folder | What it holds |
|---|---|
| `src/` | The app. One project, `ArmaTakMap.csproj`, which builds `TABTAK.exe`. |
| `tests/` | Unit tests (`Program.cs`), the feature checks that drive the real window (`ReleaseCheck/`), and test data. |
| `tools/` | Build, release and data scripts: the release check, the public build, the update file, the user guide, symbols, the base map. |
| `docs/` | These notes, and the user manual PDF that is built into the app. |
| `sdk/` | The plugin SDK (MIT): protocol, Python helper, examples. |
| `iconpacks/` | The optional icon pack (GPL-3.0), kept separate from the app. |
| `tabtest/` | TABTEST, a small sender of test Cursor-on-Target for trying TABTAK without Arma. |
| `changes/` | One note per pull request; the release makes the changelog from them. |
| `latest.json` | The update file that installed copies read. Changes only with a release. |

The project and namespace are still called `ArmaTakMap`, the app's first name. Build scripts and the release
check refer to that path, so it stays.

## Before you merge

1. `tools/release-check.sh <version> out/` (Linux) or `tools\release-check.ps1 <version> out` (Windows).
2. It must end with `GATE PASSED`. The report is `out/release-check-<version>.md`.
3. `python3 tools/agents.py check --gated <commit the release check passed on>` must say `READY TO MERGE`.
4. Paste both results into the pull request.

`tests/test_agents.py` tests that tool; run it when you change `tools/agents.py`.

There is no hosted build service on this repository. The release check on your own machine is the gate.

## Version numbers

- New maps and bug fixes only: raise the last number (0.9.54 -> 0.9.55).
- Any new feature: raise the middle number and start the last at 0 (0.9.54 -> 0.10.0).

Versions are compared number by number, so 0.10.0 is newer than 0.9.54, also to copies already installed.

## Bumping the version

Change all four together; the release check fails if they differ:

- `src/ArmaTakMap.csproj` (`<Version>`)
- `src/app.manifest` (`assemblyIdentity version`)
- `README.md`, first line
- `latest.json` (`version`), as part of the release steps below

Then `python3 tools/agents.py collect <version> --date <yyyy-mm-dd>` moves the notes in `changes/` into `CHANGELOG.md` and
says whether the number fits what they hold. When the guide's "what's new" page changes, add a
`tools/guide/changes-<version>.html`.

## Releasing

Installed copies install whatever `latest.json` on `main` names, so the release and `latest.json` go out together.

One session does this, on a release pull request of its own, and nobody else changes the release files meanwhile.

When a fix has to go out while finished features wait on `main` for the next version: branch from the last release's tag,
put only the fix in, release that commit, then merge the branch into `main`.

1. Run the release check.
2. Build with `tools/public-build.sh <out> <ffmpeg-dir>` and zip the files, with `TABTAK.exe` at the top level.
3. `tools/release-json.py <version> <zip>` writes the zip's address, size and SHA-256 into `latest.json`.
   Do not build the zip again after this.
4. Put `latest.json` and the zip in one folder and sign it with `TABTAK-Sign.exe` (`tools/sign/README.md`) on the PC
   that has the release key. Commit the signed `latest.json`. From 0.9.48 on, TABTAK refuses a release without this.
5. Upload that exact zip to a draft release `v<version>`.
6. Push `main`, then publish the release straight after.
7. `tools/release-json.py --check` downloads the published zip, compares it and checks the signature.

The no-updater edition (`NO_UPDATER=1 tools/public-build.sh`) is built from the same source. Its zip is not named in
`latest.json` and needs no signature.
Add it to each release as `TABTAK-<version>-no-updater.zip`, beside the ordinary zip. The release check builds it and looks for anything of the updater in it.
Its guide is `NO_UPDATER=1 node tools/guide/build.js …`; its manual is inside the EXE, made by
`tools/guide/manual-no-updater.py` (run it again when the manual changes).

The updater writes only the files it knows (`src/Updater.cs`). A release that adds a new file or folder beside
`TABTAK.exe` needs the updater taught about it one version earlier.

## Shipping TABTAK inside a mod

`tools/bundle.py <out> <plugins-dir> <ffmpeg-dir>` makes a `tabtak` folder to put inside something that updates
itself, such as a Steam Workshop mod: the no-updater edition, the plugins given, and `bundle.txt`, a list of every
file with its SHA-256. Run from that folder, TABTAK copies itself to `%LOCALAPPDATA%\TABTAK\app` and runs there,
and at each start takes on what the folder holds by then (`src/Bundle.cs`). The plugins' fingerprints are built into
that EXE, so they are on without being asked until the player turns one off; no released TABTAK does this. The
folder holds whatever the plugins hold, keys included, so it goes only where those may go, never into this repository
or a release.

That copy never goes online. Three things make its updates easier (`src/Bundle.cs`, `src/BundleUi.cs`):

- **Ready.** While TABTAK runs it looks at the mod's folder every 30 s. When another bundle is wholly there, a banner
  offers a restart (in the Field Tablet: close and open again).
- **What's new.** After an update a banner opens the changelog sections since the version before. `CHANGELOG.md` is
  built into the EXE.
- **Going back.** What an install replaces or drops is kept in `app\.previous`, `bundle.txt` included. The new
  `TABTAK.exe` is started with `--bundle-try` by the copy that installed it, which waits until `bundle-up.txt` says it is
  up (5 s after its window opened, or a normal close). When it ends before that with an exit code other than 0,
  `.previous` is put back, the old one starts and says so. A bundle gets two tries, so that a TABTAK only killed in its
  first seconds is not refused for good; after that (`bundle-bad.txt`) it waits for the mod to bring another one. **Try
  it again** clears the count. After the first failure the running copy no longer offers that bundle (the next start
  tries it), and two starts at the same moment use one try.

This protects updates **from** 0.11.0 on: a copy older than that installs without keeping anything, and does not watch.
Going back to a version that never wrote `bundle-up.txt` also removes `bundle-from.txt`, since it would install the
broken bundle again; TABTAK is then opened from the mod's folder to get later versions.

`tests/test_bundle_update.py <v1 exe> <v2 exe>` tries this with two real no-updater builds (the release check runs it).

Elevation too large to copy goes in a folder `Elevation` beside `bundle.txt`'s files, added after `bundle.py` and not
listed in `bundle.txt`. The copy in the data folder reads it where the mod has it: per-terrain folders, and a
combined database (`Elevation/combined`, with its `index.json`). `tools/pack-elevation.py <elevation> <out>` writes
such a folder with every cell packed (`.dt2d.gz`), much smaller than gzipped DTED and with the same heights.

## Line endings and formatting

`.gitattributes` keeps scripts and `latest.json` on Unix line endings. `.editorconfig` sets UTF-8 and 4 spaces.
