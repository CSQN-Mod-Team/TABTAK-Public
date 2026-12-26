#!/usr/bin/env python3
"""Lets agents that work on this repo at once see each other, and checks a branch right before it is merged.

  tools/agents.py start <slug> --kind feature|fix|internal --files a b c [--about "text"]    write changes/<slug>.md
  tools/agents.py who                                                                        other active branches
  tools/agents.py check [--gated COMMIT]                                                     right before merging
  tools/agents.py collect <version> --date YYYY-MM-DD [--only slug ...]                      release: notes to CHANGELOG.md

Each branch adds one change note, changes/<slug>.md, and leaves CHANGELOG.md alone, so two branches do not conflict:

  <!-- kind: feature -->                          feature, fix, or internal (nothing users see; needs no bullet)
  <!-- files: src/VideoUi.cs, src/Video*.cs -->   paths or globs the branch means to change
  - **Videos.** Lists every stream being sent right now.

All commands take --no-fetch; who, start and check take --days N (a branch is active for 7 days after its last commit).
"""
import argparse, fnmatch, os, re, subprocess, sys, time

MAIN = "refs/remotes/origin/main"   # the full name: there may be a tag called main
CSPROJ = "src/ArmaTakMap.csproj"
KINDS = ("feature", "fix", "internal")
GATED = ("src", "tests", "tools", "sdk", "tabtest", "iconpacks")   # what the release check looks at
NEEDS_NOTE = ("src/", "sdk/", "iconpacks/")


class Stop(Exception):
    pass


def git(*args, ok=(0,)):
    p = subprocess.run(["git", "-c", "core.quotepath=false"] + list(args), stdout=subprocess.PIPE,
                       stderr=subprocess.PIPE, encoding="utf-8", errors="replace")
    if ok is not None and p.returncode not in ok:
        raise Stop("git %s failed: %s" % (" ".join(args), p.stderr.strip()))
    return p


def out(*args):
    return git(*args).stdout.strip()


def show(ref, path):
    """A file as it is in a commit, or "" when it is not there."""
    p = git("show", "%s:%s" % (ref, path), ok=None)
    return p.stdout if p.returncode == 0 else ""


def merge_base(a, b):
    return git("merge-base", a, b, ok=(0, 1)).stdout.strip() or None


def is_ancestor(a, b):
    return git("merge-base", "--is-ancestor", a, b, ok=(0, 1)).returncode == 0


def diff(a, b, *paths):
    """[(status letter, path)]. No rename detection: a moved file touches both names."""
    parts = git("diff", "--name-status", "--no-renames", "-z", a, b, "--", *paths).stdout.split("\0")
    return list(zip(parts[0::2], parts[1::2]))


def is_note(path):
    return bool(re.match(r"changes/[^/]+\.md$", path)) and path != "changes/README.md"


def parse(text):
    """(kind, declared files, the text without comments)."""
    kind = re.search(r"<!--\s*kind:\s*(.*?)\s*-->", text)
    files = re.search(r"<!--\s*files:\s*(.*?)\s*-->", text, re.S)
    files = [f.strip() for f in files.group(1).split(",") if f.strip()] if files else []
    body = re.sub(r"<!--.*?-->[ \t]*\n?", "", text.lstrip("\ufeff"), flags=re.S).strip("\n")
    return kind.group(1) if kind else None, files, body


def problem(text):
    """What is wrong with a change note, or None."""
    kind, _, body = parse(text)
    if kind not in KINDS:
        return "no valid kind (%s)" % ", ".join(KINDS)
    if kind != "internal" and not re.search(r"^- \S", body, re.M):
        return 'a %s needs a "- " bullet saying what users see' % kind
    if re.search(r"^\s*(-\s+)?##(?!#)", body, re.M):
        return "a level 2 heading would break CHANGELOG.md"


def title(slug, text):
    kind, _, body = parse(text)
    bullet = re.search(r"^- (.+)", body, re.M)
    words = bullet.group(1).replace("**", "").strip() if bullet else slug
    return "%s: %s" % (kind or "?", words if len(words) <= 80 else words[:77] + "...")


def overlaps(a, others):
    return any(a == b or fnmatch.fnmatchcase(a, b) or fnmatch.fnmatchcase(b, a) for b in others)


def fetch(args):
    if not args.no_fetch:
        # Every branch: session clones only track main.
        p = git("fetch", "--prune", "origin", "+refs/heads/*:refs/remotes/origin/*", ok=None)
        if p.returncode:
            raise Stop("could not fetch from origin, so other branches may be out of date:\n%s" % p.stderr.strip())
    if git("rev-parse", "--verify", "--quiet", MAIN, ok=None).returncode:
        raise Stop("there is no %s; fetch from origin first" % MAIN)


def branches(days):
    """The other agents' active branches, and how many could not be compared with main."""
    mine = git("symbolic-ref", "-q", "HEAD", ok=(0, 1)).stdout.strip().replace("refs/heads/", "refs/remotes/origin/", 1)
    found, unrelated = [], 0
    for line in out("for-each-ref", "--format=%(refname) %(committerdate:unix)", "refs/remotes/origin").splitlines():
        ref, when = line.rsplit(" ", 1)
        if ref in (MAIN, mine, "refs/remotes/origin/HEAD") or time.time() - int(when) > days * 86400:
            continue
        if is_ancestor(ref, MAIN):
            continue
        base = merge_base(MAIN, ref)
        if not base:
            unrelated += 1
            continue
        # Squash or rebase merged: not an ancestor, but merging it would change nothing. Old git or a conflict: listed.
        p = git("merge-tree", "--write-tree", MAIN, ref, ok=None)
        if not p.returncode and p.stdout.split("\n")[0] == out("rev-parse", MAIN + "^{tree}"):
            continue
        changes = diff(base, ref)
        notes = [(os.path.basename(p)[:-3], show(ref, p)) for s, p in changes if s == "A" and is_note(p)]
        changed = {p for _, p in changes if not is_note(p)}
        files = changed.union(*[parse(t)[1] for _, t in notes])
        found.append({"ref": ref, "name": ref.replace("refs/remotes/origin/", ""), "age": time.time() - int(when),
                      "notes": notes, "changed": changed, "files": sorted(files)})
    return sorted(found, key=lambda b: b["age"]), unrelated


def my_files():
    """What this clone has declared, committed or not yet committed."""
    base = merge_base(MAIN, "HEAD") or MAIN
    changed = {p for _, p in diff(base, "HEAD")}
    parts = iter(git("status", "--porcelain", "-z", "--untracked-files=all").stdout.split("\0"))
    for entry in parts:
        if entry:
            changed.add(entry[3:])
            if entry[0] in "RC":
                changed.add(next(parts))   # the old name
    files = set(changed)
    for path in changed:
        if is_note(path) and os.path.isfile(path) and not show(base, path):
            with open(path, encoding="utf-8", errors="replace") as f:
                files.update(parse(f.read())[1])
    return {f for f in files if not is_note(f)}


def age(seconds):
    for size, unit in ((86400, "day"), (3600, "hour"), (60, "minute")):
        if seconds >= size:
            n = int(seconds // size)
            return "%d %s%s ago" % (n, unit, "" if n == 1 else "s")
    return "just now"


def report(found, mine):
    for b in found:
        print("%s  (%s)" % (b["name"], age(b["age"])))
        for slug, text in b["notes"]:
            print("  " + title(slug, text))
        if not b["notes"]:
            print("  (no change note)")
        shared = [f for f in b["files"] if overlaps(f, mine)]
        rest = [f for f in b["files"] if f not in shared]
        for f in shared:
            print("  !! %s   <-- yours too" % f)
        for f in rest[:15]:
            print("     %s" % f)
        if len(rest) > 15:
            print("     ... and %d more" % (len(rest) - 15))


def skipped(unrelated):
    if unrelated:
        print("(%d branch(es) with no history in common with main are not shown.)" % unrelated)


def who(args):
    fetch(args)
    found, unrelated = branches(args.days)
    if found:
        report(found, my_files())
    else:
        print("Nobody else is working on this repo right now.")
    skipped(unrelated)
    return 0


def start(args):
    if not re.fullmatch(r"[a-z0-9-]+", args.slug):
        raise Stop("the slug may only have a-z, 0-9 and -")
    path = "changes/%s.md" % args.slug
    if os.path.exists(path):
        raise Stop("%s exists already" % path)
    fetch(args)
    files = [f.strip().replace("\\", "/") for a in args.files for f in a.split(",") if f.strip()]
    text = "<!-- kind: %s -->\n<!-- files: %s -->\n" % (args.kind, ", ".join(files))
    if args.about:
        text += "- %s\n" % " ".join(args.about.split())
    os.makedirs("changes", exist_ok=True)
    with open(path, "x", encoding="utf-8", newline="\n") as f:
        f.write(text)
    print("Wrote " + path)
    found, unrelated = branches(args.days)
    hits = [b for b in found if any(overlaps(f, files) for f in b["files"])]
    if hits:
        print("\nOthers are on the same files. Agree who does what before you change them:")
        report(hits, files)
    else:
        print("No other active branch touches these files.")
    skipped(unrelated)
    if args.kind != "internal" and not args.about:
        print('\nBefore merging, add a "- " bullet to %s saying what users will see.' % path)
    print("\nNEXT  commit %s, push the branch and open a draft pull request, before the real work, so the others can"
          " see it." % path)
    return 0


def version(ref):
    m = re.search(r"<Version>\s*(.*?)\s*</Version>", show(ref, CSPROJ))
    return m.group(1) if m else None


def release_owned(path, base):
    """Files that only the release pull request may change."""
    if path in ("latest.json", "CHANGELOG.md", "src/app.manifest"):
        return True
    if re.match(r"(docs/[^/]*\.pdf|tools/guide/changes-[^/]*\.html)$", path):
        return True
    return path == "README.md" and show(base, path).split("\n")[0].rstrip() != show("HEAD", path).split("\n")[0].rstrip()


def check(args):
    fetch(args)
    failed = []

    def say(level, what):
        print("%s  %s" % (level, what))
        if level == "FAIL":
            failed.append(what)

    base = merge_base(MAIN, "HEAD")
    if not base:
        raise Stop("this branch has no history in common with main")
    if out("status", "--porcelain", "--untracked-files=no"):
        say("FAIL", "there are uncommitted changes to tracked files")
    else:
        say("PASS", "everything tracked is committed")
    if is_ancestor(MAIN, "HEAD"):
        say("PASS", "the branch has everything on main")
    else:
        say("FAIL", "main has moved: git merge origin/main, then test again. Missing:")
        for line in out("log", "--oneline", "-5", "HEAD.." + MAIN).splitlines():
            print("        " + line)

    changes = diff(base, "HEAD")
    changed = [p for _, p in changes]
    now = version("HEAD")
    # Also unlike the merge base: a branch that is only behind a release is not one itself.
    if now != version(MAIN) and now != version(base):
        left = [p for p in out("ls-tree", "-r", "--name-only", "HEAD", "--", "changes").splitlines() if is_note(p)]
        if left:
            say("WARN", "release %s: these notes stay for the next version: %s" % (now, ", ".join(left)))
        if re.search(r"^## %s \(" % re.escape(now or ""), show("HEAD", "CHANGELOG.md"), re.M):
            say("PASS", "CHANGELOG.md has a section for %s" % now)
        else:
            say("FAIL", 'release %s: CHANGELOG.md has no "## %s (" section' % (now, now))
    else:
        before = len(failed)
        for p in changed:
            if release_owned(p, base):
                what = "the first line of README.md" if p == "README.md" else p
                say("FAIL", "%s belongs to the release pull request; describe the change in changes/ instead" % what)
        notes = [p for s, p in changes if s != "D" and is_note(p)]
        if not notes and any(p.startswith(NEEDS_NOTE) for p in changed):
            say("FAIL", "the program changed but there is no change note: tools/agents.py start <slug> ...")
        for p in notes:
            wrong = problem(show("HEAD", p))
            if wrong:
                say("FAIL", "%s: %s" % (p, wrong))
        if len(failed) == before:
            say("PASS", "change notes are in order and no release file is touched")

    found, _ = branches(args.days)
    for b in found:
        p = git("merge-tree", "--write-tree", "--name-only", "--no-messages", "HEAD", b["ref"], ok=None)
        if p.returncode == 1:
            say("WARN", "conflicts with %s in: %s" % (b["name"], ", ".join(p.stdout.split("\n")[1:]).strip(", ")))
            continue
        if p.returncode:
            say("WARN", "no trial merges: git 2.38 or newer is needed (%s)" % (p.stderr.strip().split("\n")[0]))
            break
        shared = sorted(b["changed"].intersection(changed))
        if shared:
            say("WARN", "%s changes the same files, tell that thread: %s" % (b["name"], ", ".join(shared)))

    if args.gated:
        p = git("rev-parse", "--verify", "--quiet", args.gated + "^{commit}", ok=None)
        if p.returncode:
            say("FAIL", "--gated %s is not a commit here" % args.gated)
        else:
            since = [f for _, f in diff(p.stdout.strip(), "HEAD", *GATED)]
            if since:
                more = " and %d more" % (len(since) - 10) if len(since) > 10 else ""
                say("FAIL", "the release check has to run again, changed since: %s%s" % (", ".join(since[:10]), more))
            else:
                say("PASS", "nothing it checks has changed since the release check passed")
    elif any(p.startswith(tuple(d + "/" for d in GATED)) for p in changed):
        say("WARN", "pass --gated with the commit the release check passed on")

    print("NOT READY (%d)" % len(failed) if failed else "READY TO MERGE")
    return 1 if failed else 0


def collect(args):
    fetch(args)
    with open("CHANGELOG.md", "rb") as f:
        raw = f.read().decode("utf-8")
    eol = "\r\n" if "\r\n" in raw else "\n"
    log = raw.replace("\r\n", "\n")
    if re.search(r"^## %s(\s|$)" % re.escape(args.version), log, re.M):
        raise Stop("CHANGELOG.md has a section for %s already" % args.version)

    paths = sorted("changes/" + n for n in (os.listdir("changes") if os.path.isdir("changes") else []))
    paths = [p for p in paths if is_note(p)]
    if args.only:
        missing = [s for s in args.only if "changes/%s.md" % s not in paths]
        if missing:
            raise Stop("no such note: " + ", ".join(missing))
        paths = [p for p in paths if os.path.basename(p)[:-3] in args.only]
    bullets = {k: [] for k in KINDS}
    for p in paths:   # read and check them all before anything is changed
        with open(p, encoding="utf-8-sig") as f:
            text = f.read()
        if problem(text):
            raise Stop("%s: %s" % (p, problem(text)))
        kind, _, body = parse(text)
        bullets[kind].append(body)

    pending = re.search(r"^## Not released yet[ \t]*\n(.*?)(?=^## |\Z)", log, re.M | re.S)
    body = [pending.group(1).strip("\n")] if pending else []
    body = [b for b in body + bullets["feature"] + bullets["fix"] if b]
    if not body:
        raise Stop("there is nothing to collect")
    if pending:
        log = log[:pending.start()] + log[pending.end():]
    first = re.search(r"^## ", log, re.M)
    at = first.start() if first else len(log)
    section = "## %s (%s)\n\n%s\n" % (args.version, args.date, "\n".join(body))
    log = log[:at].rstrip("\n") + "\n\n" + section + ("\n" + log[at:] if log[at:] else "")
    with open("CHANGELOG.md", "wb") as f:
        f.write(log.replace("\n", eol).encode("utf-8"))
    for p in paths:
        os.remove(p)
    print("CHANGELOG.md has %s, from %d note(s)." % (args.version, len(paths)))

    old = version(MAIN) or ""
    m = re.match(r"(\d+)\.(\d+)\.(\d+)$", old)
    if m:
        x, y, z = map(int, m.groups())
        fits = "%d.%d.0" % (x, y + 1) if bullets["feature"] else "%d.%d.%d" % (x, y, z + 1)
        why = "there is a new feature" if bullets["feature"] else "there are no feature notes"
        print("After %s the number that fits is %s: %s." % (old, fits, why))
        if fits != args.version:
            print("WARN  you asked for %s" % args.version)
    return 0


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(errors="replace")   # a cp1252 console cannot show every character
    common = argparse.ArgumentParser(add_help=False, argument_default=argparse.SUPPRESS)   # before or after the command
    common.add_argument("--no-fetch", action="store_true", help="use what was fetched last")
    common.add_argument("--days", type=float, help="how long a branch counts as active (7)")
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0], parents=[common])
    subs = parser.add_subparsers(dest="command", required=True)
    s = subs.add_parser("start", parents=[common], help="write this branch's change note")
    s.add_argument("slug")
    s.add_argument("--kind", required=True, choices=KINDS)
    s.add_argument("--files", required=True, nargs="+")
    s.add_argument("--about")
    subs.add_parser("who", parents=[common], help="what the others are working on")
    s = subs.add_parser("check", parents=[common], help="right before merging")
    s.add_argument("--gated", metavar="COMMIT", help="the commit the release check last passed on")
    s = subs.add_parser("collect", parents=[common], help="release: fold the notes into CHANGELOG.md")
    s.add_argument("version")
    s.add_argument("--date", required=True)
    s.add_argument("--only", nargs="+", metavar="slug")
    args = parser.parse_args(argv)
    args.no_fetch = getattr(args, "no_fetch", False)
    args.days = getattr(args, "days", 7)
    try:
        os.chdir(out("rev-parse", "--show-toplevel"))   # the repo we are in, not the one this file is in
        return {"start": start, "who": who, "check": check, "collect": collect}[args.command](args)
    except (Stop, OSError, UnicodeError) as e:
        print("ERROR  %s" % e, file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
