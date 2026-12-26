## What changed

<!-- One or two sentences, from the user's point of view. -->

## Release check

<!-- Paste the last lines of tools/release-check.sh (it must end with GATE PASSED), or write "documentation only".
     Then the last lines of: python3 tools/agents.py check --gated <commit it passed on> -->

## Not tested

<!-- What the release check cannot cover and nobody has tried yet (for example: on Windows, in the tablet, in game). -->

## Checklist

- [ ] A note in `changes/` says what is different for users
- [ ] The branch holds the newest `main`, and the release check ran after that merge
- [ ] Only for a release: the version is the same in the project, the manifest, the README title and `latest.json`,
      and `CHANGELOG.md` has its section
- [ ] No keys, certificates or passwords in the change
