# For coding agents

Several agents work on this repository at the same time, each in its own session. These rules keep them out of each
other's way. People follow the same rules (see [CONTRIBUTING.md](CONTRIBUTING.md)).

This repository is public. Never write keys, passwords, server addresses, or names of people or groups into code,
commits, pull requests or notes.

## Starting

1. Work in your own clone or your own `git worktree`, never in a folder another session uses. One branch per task,
   made from the newest `origin/main`.
2. Say what you are about to change, before you write code:
   `python3 tools/agents.py start <name> --kind feature|fix|internal --files src/Thing.cs "src/Other*.cs"`
   It writes `changes/<name>.md` and shows who else is in those files.
3. Commit that note, push the branch and open a **draft** pull request at once. A branch nobody can see is how two
   agents end up doing the same work.
4. When another branch has one of your files, tell that session what you are changing, or wait until it has merged.
   `python3 tools/agents.py who` lists everybody at any time.

## Working

- One subject per branch, small, merged the same day where possible. Large branches collide far more often.
- **Put new code in a new file.** `src/MainForm.cs` and `src/MapView.cs` are partial classes that every feature hooks
  into: add your feature as its own file and only the lines that call it there. The same goes for tests: a new
  `tests/ReleaseCheck/<Name>Checks.cs`, with one line in `Program.cs`.
- Do not tidy, rename, move or reformat code you are not changing. If a move is needed, it is a pull request of its own.
- **Only the release pull request changes these:** `latest.json`, `CHANGELOG.md`, the version in `src/ArmaTakMap.csproj`
  and `src/app.manifest`, the first line of `README.md`, `docs/*.pdf` and `tools/guide/changes-*.html`. What users will
  notice goes in your `changes/` note, which the release turns into the changelog.
- When `main` moves, merge it into your branch. No rebase or force-push of a branch others can see. Never change,
  reset or delete another session's branch.
- When a conflict is in code you did not write, keep what both sides meant. Read the other pull request first, and ask
  that session if it is not clear.

## Merging

There is no hosted build service, so this is the queue. One at a time, in this order:

1. `git fetch origin`, then merge `origin/main` into your branch.
2. Run the release check on **that** commit: `tools/release-check.sh <version> <out>`. Two changes can each pass alone and
   fail together, so a pass from before the merge does not count.
3. Commit what is left, then `python3 tools/agents.py check --gated <the commit the release check passed on>`.
   It must say `READY TO MERGE`. If `main` has moved again, it says so: go back to 1.
4. Paste the last lines of both into the pull request, mark it ready and merge at once, with a merge commit.
5. Tell the sessions that share files with you what changed.

A change to documentation only needs step 3, without `--gated`.

## Releasing

One session makes the release and is the only one in the release files. The steps are in
[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md#releasing). Do not raise the version, publish, tag or touch `latest.json`
because your own change is finished.

## Finding your way

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): the parts, what talks to what, and which file holds what.
- [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md): building, checking, version numbers, releasing.
- [sdk/PROTOCOL.md](sdk/PROTOCOL.md): the plugin protocol.

Things that break easily:

- All of the screen is drawn by `MapView`. Child windows do not show inside the in-game tablet.
- `TABTAK.exe`, `src/ArmaTakMap.csproj` and several class and method names are looked up by name from outside. Do not rename them.
- A new file beside the EXE needs `src/Updater.cs` to know it one version earlier.
- `src/` must also build without the updater (`-p:NoUpdater=true`).
