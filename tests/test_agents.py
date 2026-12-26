#!/usr/bin/env python3
"""tools/agents.py in throwaway repos: a bare "origin" and two clones that play two agents.

    python3 tests/test_agents.py

Needs git 2.38 or newer. Nothing outside a temporary folder is touched. The exit code is the number of failed checks.
"""
import os, subprocess, sys, tempfile, time

TOOL = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "tools", "agents.py")
FAILS, COUNT = [], [0]
ENV = dict(os.environ)


def check(ok, what, output=""):
    COUNT[0] += 1
    print(("PASS  " if ok else "FAIL  ") + what, flush=True)
    if not ok:
        FAILS.append(what)
        if output:
            print("      " + output.strip().replace("\n", "\n      "))


def run(cwd, args, env=None, code=0):
    p = subprocess.run(args, cwd=cwd, env=dict(ENV, **(env or {})), stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                       encoding="utf-8", errors="replace")
    if code is not None and p.returncode != code:
        raise RuntimeError("%s gave %d:\n%s" % (" ".join(args), p.returncode, p.stdout))
    return p


def git(cwd, *args, **kw):
    return run(cwd, ["git"] + list(args), **kw).stdout.strip()


def tool(cwd, *args, **kw):
    p = run(cwd, [sys.executable, TOOL] + list(args), env=kw.get("env"), code=None)
    return p.returncode, p.stdout


def write(repo, path, text):
    path = os.path.join(repo, path)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)


def read(repo, path):
    with open(os.path.join(repo, path), "rb") as f:
        return f.read().decode("utf-8")


def commit(repo, files, message="change", **kw):
    for path, text in files.items():
        write(repo, path, text)
    git(repo, "add", "-A")
    git(repo, "commit", "-qm", message, **kw)


def note(kind, words="", files="src/A.cs"):
    return "<!-- kind: %s -->\n<!-- files: %s -->\n%s" % (kind, files, "- %s\n" % words if words else "")


def csproj(v):
    return "<Project>\n  <Version>%s</Version>\n</Project>\n" % v


def fresh(repo, name, start="origin/main"):
    git(repo, "fetch", "-q", "origin", "+refs/heads/*:refs/remotes/origin/*")
    git(repo, "checkout", "-qf", "--no-track", "-B", name, start)
    git(repo, "clean", "-qfd")


def push(repo):
    git(repo, "push", "-qf", "origin", "HEAD")


def drop(repo, *names):
    for name in names:
        git(repo, "push", "-q", "origin", "--delete", name)


CHANGELOG = "# Changelog\n\nWhat changed.\n\n## Not released yet\n\n- Old pending.\n\n## 0.11.0 (2026-01-01)\n\n- Before.\n"
BASE = {"src/ArmaTakMap.csproj": csproj("0.11.0"), "src/A.cs": "one\ntwo\nthree\n", "src/B.cs": "b\n",
        "src/VideoUi.cs": "v\n", "src/app.manifest": "m\n", "latest.json": "{}\n", "CHANGELOG.md": CHANGELOG,
        "README.md": "# TABTAK (v0.11.0)\n\nA map.\n", "docs/guide.pdf": "pdf\n",
        "tools/guide/changes-0.11.0.html": "h\n", "changes/README.md": "How to write a note.\n"}


def seeing_each_other(a, b):
    fresh(a, "agent-a")
    code, text = tool(a, "who")
    check(code == 0 and "Nobody else is working" in text, "who: nobody else at first", text)
    fresh(b, "agent-b")
    code, text = tool(b, "start", "videos", "--kind", "feature", "--files", "src/Video*.cs", "src/B.cs",
                      "--about", "**Videos.** Lists streams \u2192 all.")
    check(code == 0 and "draft pull request" in text and os.path.isfile(os.path.join(b, "changes/videos.md")),
          "start writes the note and says what is next", text)
    check(tool(b, "start", "videos", "--kind", "fix", "--files", "x")[0] == 2, "start refuses a note that exists")
    check(tool(b, "start", "Bad_Slug", "--kind", "fix", "--files", "x")[0] == 2, "start refuses a bad slug")
    commit(b, {})
    push(b)

    code, text = tool(a, "start", "menu", "--kind", "fix", "--files", "src/VideoUi.cs", "src/A.cs", "--about", "Menu.")
    check("agent-b" in text and "!! src/Video*.cs" in text and "!! src/B.cs" not in text,
          "start shows the branch whose glob covers my file", text)
    code, text = tool(a, "who", env={"PYTHONIOENCODING": "cp1252"})
    check(code == 0 and "feature: Videos. Lists streams ?" in text, "who prints on a cp1252 console", text)
    check("!! src/Video*.cs" in text and "   src/B.cs" in text and "!! src/B.cs" not in text,
          "who marks only the files that are mine too", text)
    write(a, "src/B.cs", "mine now\n")
    check("!! src/B.cs" in tool(a, "--no-fetch", "who")[1], "who counts uncommitted files as mine")

    fresh(b, "merged")
    git(b, "push", "-q", "origin", "HEAD")
    fresh(b, "stale")
    then = "%d +0000" % (time.time() - 30 * 86400)
    commit(b, {"src/B.cs": "stale\n"}, env={"GIT_COMMITTER_DATE": then})
    push(b)
    git(b, "checkout", "-q", "--orphan", "unrelated")
    git(b, "commit", "-qm", "alone")
    push(b)
    text = tool(a, "who")[1]
    check("merged" not in text and "stale" not in text, "who leaves out merged and old branches", text)
    check("1 branch(es) with no history" in text, "who counts branches with nothing in common", text)
    check("stale" in tool(a, "who", "--days", "60")[1], "--days widens what counts as active")
    drop(b, "agent-b", "merged", "stale", "unrelated")
    check("Nobody else" in tool(a, "who")[1], "who forgets deleted branches")

    fresh(b, "squashed")
    commit(b, {"src/Squashed.cs": "s\n"})
    push(b)
    before = tool(a, "who")[1]
    fresh(b, "squasher")
    git(b, "merge", "-q", "--squash", "squashed")
    commit(b, {})
    git(b, "push", "-q", "origin", "HEAD:refs/heads/main")
    text = tool(a, "who")[1]
    check("squashed" in before and "Nobody else" in text, "who leaves out a squash-merged branch", text)
    drop(b, "squashed")


def checking(a, b):
    def expect(files, code, has, what, *args):
        fresh(a, "work")
        if files:
            commit(a, files)
        got, text = tool(a, "check", *args)
        check(got == code and has in text, what, text)
        return text

    good = {"src/A.cs": "one\ntwo\nTHREE\n", "changes/menu.md": note("fix", "Menu.")}
    text = expect(good, 0, "READY TO MERGE", "check passes a good branch")
    check("WARN  pass --gated" in text, "check asks for --gated when the program changed", text)
    write(a, "src/A.cs", "dirty\n")
    check("FAIL  there are uncommitted" in tool(a, "check")[1], "uncommitted changes fail")
    for path in ("latest.json", "CHANGELOG.md", "src/app.manifest", "docs/guide.pdf", "tools/guide/changes-0.11.0.html"):
        expect(dict(good, **{path: "other\n"}), 1, "FAIL  %s belongs to the release" % path, path + " fails")
    expect({"README.md": "# TABTAK (v9)\n\nA map.\n"}, 1, "FAIL  the first line of README.md", "README's first line fails")
    expect({"README.md": "# TABTAK (v0.11.0)\n\nA better map.\n"}, 0, "READY", "other README lines are fine")
    expect({"src/A.cs": "x\n"}, 1, "no change note", "program change without a note fails")
    expect({"sdk/x.cs": "x\n"}, 1, "no change note", "sdk change without a note fails")
    expect({"iconpacks/x": "x\n"}, 1, "NOT READY (1)", "iconpacks change without a note fails")
    expect({"changes/bad.md": "- x\n"}, 1, "no valid kind", "a note without a kind fails")
    expect({"changes/bad.md": note("feature")}, 1, 'needs a "- " bullet', "a feature without a bullet fails")
    expect({"changes/bad.md": note("fix", "x\n## 9.9")}, 1, "level 2 heading", "a heading in a note fails")
    expect({"changes/in.md": note("internal"), "src/A.cs": "x\n"}, 0, "READY", "an internal note needs no bullet")

    release = {"src/ArmaTakMap.csproj": csproj("0.12.0"), "latest.json": "new\n", "changes/later.md": note("fix", "L.")}
    expect(release, 1, 'no "## 0.12.0 (" section', "a release without a CHANGELOG section fails")
    text = expect(dict(release, **{"CHANGELOG.md": CHANGELOG + "\n## 0.12.0 (2026-02-02)\n"}), 0, "READY",
                  "a release may change the release files")
    check("WARN  release 0.12.0: these notes stay" in text and "changes/later.md" in text,
          "a release warns about notes left over", text)

    fresh(a, "work")
    commit(a, good)
    gated = git(a, "rev-parse", "HEAD")
    commit(a, {"README.md": "# TABTAK (v0.11.0)\n\nMore.\n"})
    code, text = tool(a, "check", "--gated", gated)
    check(code == 0 and "PASS  nothing it checks has changed" in text, "--gated passes when only other files changed", text)
    commit(a, {"tests/new.py": "x\n"})
    code, text = tool(a, "check", "--gated", gated)
    check(code == 1 and "run again" in text and "tests/new.py" in text, "--gated fails after a test changed", text)
    check("is not a commit" in tool(a, "check", "--gated", "nonsense")[1], "--gated fails a bad commit")

    fresh(b, "clash")
    commit(b, {"src/A.cs": "one\ntwo\nclash\n", "changes/clash.md": note("fix", "Clash.")})
    push(b)
    fresh(b, "near")
    commit(b, {"src/B.cs": "near\n"})
    push(b)
    text = expect(dict(good, **{"src/B.cs": "near\n"}), 0, "READY", "conflicts and shared files do not fail")
    check("WARN  conflicts with clash in: src/A.cs" in text, "a conflict is warned about", text)
    check("WARN  near changes the same files" in text and "src/B.cs" in text, "shared files are warned about", text)
    drop(b, "near", "clash")

    # A tag named main must not be taken for the branch; then main moves on.
    git(b, "tag", "main", git(b, "rev-list", "--max-parents=0", "origin/main"))
    git(b, "push", "-q", "origin", "refs/tags/main")
    fresh(a, "first")
    commit(a, {"changes/first.md": note("fix", "First."), "src/B.cs": "first\n"})
    fresh(b, "second", "refs/remotes/origin/main")
    commit(b, {"changes/second.md": note("feature", "Second."), "src/VideoUi.cs": "second\n"}, "second")
    git(b, "push", "-q", "origin", "HEAD:refs/heads/main")
    git(a, "fetch", "-q", "--tags", "origin")
    code, text = tool(a, "check")
    check(code == 1 and "git merge origin/main" in text and "second" in text, "a branch behind main fails", text)
    git(a, "merge", "-q", "--no-edit", "refs/remotes/origin/main")
    code, text = tool(a, "check")
    check(code == 0, "two branches with notes merge without conflict, tag main or not", text)


def collecting(a):
    notes = {"changes/b-feature.md": note("feature", "Bee."), "changes/a-fix.md": note("fix", "Aye."),
             "changes/c-feature.md": note("feature", "Sea."), "changes/d.md": note("internal", "Hidden.")}
    fresh(a, "release", "refs/remotes/origin/main")
    for name in os.listdir(os.path.join(a, "changes")):
        if name != "README.md":
            os.remove(os.path.join(a, "changes", name))
    commit(a, dict(notes, **{"CHANGELOG.md": CHANGELOG.replace("\n", "\r\n")}))
    code, text = tool(a, "collect", "0.11.1", "--date", "2026-03-03", "--only", "a-fix")
    check(code == 0 and "number that fits is 0.11.1" in text and "WARN" not in text, "only fixes: last number", text)
    check(os.path.isfile(os.path.join(a, "changes/d.md")) and not os.path.exists(os.path.join(a, "changes/a-fix.md")),
          "--only deletes only what it collected")
    git(a, "checkout", "-q", "--", ".")
    code, text = tool(a, "collect", "0.11.1", "--date", "2026-03-03")
    check(code == 0 and "number that fits is 0.12.0" in text and "WARN  you asked for 0.11.1" in text,
          "a feature: middle number, and a warning", text)
    got = read(a, "CHANGELOG.md")
    want = ("# Changelog\n\nWhat changed.\n\n## 0.11.1 (2026-03-03)\n\n- Old pending.\n- Bee.\n- Sea.\n- Aye.\n\n"
            "## 0.11.0 (2026-01-01)\n\n- Before.\n")
    check(got.replace("\r\n", "\n") == want, "collect: pending, features, fixes; internal left out", got)
    check(got.count("\n") == got.count("\r\n"), "collect keeps CRLF")
    check(os.listdir(os.path.join(a, "changes")) == ["README.md"], "collect deletes the notes, internal too")
    code, text = tool(a, "collect", "0.11.1", "--date", "2026-03-03")
    check(code == 2 and "already" in text, "collect refuses a version twice", text)
    code, text = tool(a, "collect", "0.13.0", "--date", "2026-03-03")
    check(code == 2 and "nothing to collect" in text, "collect refuses when there is nothing", text)


def main():
    sys.stdout.reconfigure(errors="replace")
    # On Windows git's read-only object files can stop the clean-up, which is no failed check.
    loose = {"ignore_cleanup_errors": True} if sys.version_info >= (3, 10) else {}
    with tempfile.TemporaryDirectory(**loose) as tmp:
        config = os.path.join(tmp, "gitconfig")
        write(tmp, "gitconfig", "[init]\ndefaultBranch = main\n[core]\nautocrlf = false\n")
        for who in ("AUTHOR", "COMMITTER"):
            ENV.update({"GIT_%s_NAME" % who: "Agent", "GIT_%s_EMAIL" % who: "agent@example.invalid"})
        ENV.update(GIT_CONFIG_GLOBAL=config, GIT_CONFIG_NOSYSTEM="1", HOME=tmp, PYTHONIOENCODING="utf-8")
        origin, seed, a, b = (os.path.join(tmp, n) for n in ("origin.git", "seed", "a", "b"))
        git(tmp, "init", "-q", "--bare", origin)
        git(tmp, "clone", "-q", origin, seed)
        commit(seed, BASE, "start")
        git(seed, "push", "-q", "origin", "HEAD:refs/heads/main")
        for clone in (a, b):
            git(tmp, "clone", "-q", "--single-branch", origin, clone)   # as sessions do: only main is tracked
        seeing_each_other(a, b)
        checking(a, b)
        collecting(a)
        git(a, "remote", "set-url", "origin", os.path.join(tmp, "gone"))
        code, text = tool(a, "who")
        check(code == 2 and "could not fetch" in text, "a failed fetch is a clear error, exit 2", text)
    print("%d checks, %d failed" % (COUNT[0], len(FAILS)))
    return len(FAILS)


if __name__ == "__main__":
    sys.exit(main())
