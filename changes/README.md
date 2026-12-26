# Change notes

One file per pull request, so that two of them never edit the same lines. The next release turns the notes into its
section of `CHANGELOG.md` and deletes them. Make one with `python3 tools/agents.py start`:

```
<!-- kind: feature -->
<!-- files: src/VideoUi.cs, src/VideoProbe.cs -->
- **Videos.** A tool that lists every stream being sent right now.
```

- `kind` is `feature` (raises the middle version number), `fix` (the last one, also for new maps) or `internal`
  (nothing a user would notice; no text needed).
- `files` is what you mean to change, as paths or patterns. Other sessions see it before your code is there.
- The text is for users: what is different for them, in a line or two, each point starting with `- `.
