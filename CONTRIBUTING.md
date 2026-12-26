# How this repository works

TABTAK's source is published so you can read it and build it for your own use. It is not open source (see
"Licence and third-party code" in the README), so code from outside is not merged. The plugin SDK in `sdk/` is
MIT-licensed: writing a plugin is the way to add to TABTAK without changing it.

## Found a bug or want a feature?

- In TABTAK: **Report a bug** in the menu fills in the details for you.
- Or open an [issue](https://github.com/CSQN-Mod-Team/TABTAK-Public/issues). Say what you did, what you expected,
  what happened, and your TABTAK version (it is in the window title).
- Security problems: see [SECURITY.md](SECURITY.md). Please do not put them in a public issue.

## Rules for changes

1. Work on a branch and open a pull request into `main`. One subject per pull request. Several sessions work here at
   once: [AGENTS.md](AGENTS.md) says how they keep out of each other's way, and it goes for everybody.
2. Before merging, run the release check (`tools/release-check.sh`, or `tools\release-check.ps1` on Windows) and
   paste its last lines into the pull request. Merge only when it ends with `GATE PASSED`, on a
   branch that holds the newest `main`, and `tools/agents.py check` says `READY TO MERGE`. Changes that touch only
   documentation need only the second.
3. A version bump changes four places together, and the release check compares them: `src/ArmaTakMap.csproj`,
   `src/app.manifest`, the first line of `README.md`, and `latest.json`. Only a release does this, and it writes
   the `CHANGELOG.md` section from the notes in [`changes/`](changes/README.md). Every other pull request adds a note there.
4. `latest.json` on `main` is what installed copies of TABTAK read to find an update. Change it only as part of
   a release, with the release's download ready (see `docs/DEVELOPMENT.md`).
5. One tag and one release per shipped version, named `v<version>`. Never rename, move or delete a published
   tag or release file: installed copies download from those addresses.
6. Keys, certificates and passwords are never committed. The files in `tests/data/content-pack/certs/` are
   throwaway test fixtures.
7. Commit messages say what changed for the user, for example `TABTAK 0.9.44: zooming quickly no longer stutters`.

More detail for people working on the code is in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).
