#!/usr/bin/env python3
"""Makes the TABTAK folder that ships inside a mod: the edition without the updater, the plugins given (on without
asking in this build only), and bundle.txt, which lists every file.

  tools/bundle.py <out-dir> <plugins-dir> [ffmpeg-dir]

<plugins-dir> holds one folder per plugin, each with its plugin.json. The result is <out-dir>/tabtak. It holds
whatever the plugins hold, keys included: keep it wherever those keys may go, and nowhere else.
"""
import hashlib, os, shutil, subprocess, sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def files_under(folder):
    for root, dirs, names in os.walk(folder):
        dirs[:] = [d for d in dirs if d != "__pycache__"]
        for name in names:
            if not name.lower().endswith(".pyc"):
                full = os.path.join(root, name)
                yield full, os.path.relpath(full, folder).replace(os.sep, "/")


def fingerprint(folder):
    """The same as PluginHost.Fingerprint."""
    sha = hashlib.sha256()
    for full, rel in sorted(files_under(folder), key=lambda f: f[1].lower()):
        sha.update(rel.lower().encode() + b"\0")
        with open(full, "rb") as f:
            sha.update(f.read())
        sha.update(b"\0")
    return sha.hexdigest()


def main(out, plugins, ffmpeg=None):
    out = os.path.abspath(out)
    folders = sorted(d for d in os.listdir(plugins) if os.path.isfile(os.path.join(plugins, d, "plugin.json")))
    if not folders:
        sys.exit("no plugin folders in " + plugins)
    build = os.path.join(out, "build")
    os.makedirs(build, exist_ok=True)
    prints = os.path.join(out, "bundled-plugins.txt")
    with open(prints, "w", newline="\n") as f:
        f.write("".join(fingerprint(os.path.join(plugins, d)) + "\n" for d in folders))
    env = dict(os.environ, NO_UPDATER="1", BUNDLED_PLUGINS=prints)
    args = ["bash", os.path.join(HERE, "tools", "public-build.sh"), build] + ([os.path.abspath(ffmpeg)] if ffmpeg else [])
    subprocess.run(args, check=True, env=env)

    target = os.path.join(out, "tabtak")
    shutil.rmtree(target, ignore_errors=True)
    os.makedirs(target)
    for name in ("TABTAK.exe", "TABTAK.exe.config"):
        shutil.copy(os.path.join(build, name), target)
    for extra in ("README.md", "THIRD-PARTY-NOTICES.md"):
        shutil.copy(os.path.join(HERE, extra), target)
    if ffmpeg:
        shutil.copytree(os.path.join(build, "video"), os.path.join(target, "video"))
    for d in folders:
        shutil.copytree(os.path.join(plugins, d), os.path.join(target, "Plugins", d),
                        ignore=shutil.ignore_patterns("__pycache__", "*.pyc"))
    lines = []
    for full, rel in sorted(files_under(target), key=lambda f: f[1].lower()):
        with open(full, "rb") as f:
            lines.append(hashlib.sha256(f.read()).hexdigest() + "  " + rel)
    with open(os.path.join(target, "bundle.txt"), "w", newline="\n") as f:
        f.write("# TABTAK bundle: every file, with its SHA-256.\n" + "\n".join(lines) + "\n")
    print("BUNDLE OK: %s (%d files, plugins: %s)%s" % (target, len(lines), ", ".join(folders),
                                                      "" if ffmpeg else "  NOTE: no ffmpeg-dir, so no video folder"))


if __name__ == "__main__":
    if len(sys.argv) not in (3, 4):
        sys.exit(__doc__)
    main(*sys.argv[1:])
