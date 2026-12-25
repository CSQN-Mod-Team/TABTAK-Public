#!/usr/bin/env python3
"""End to end: the real no-updater TABTAK.exe inside a stand-in mod folder, updated, broken and repaired.

    python3 -I tests/test_bundle_update.py <TABTAK.exe v1> <TABTAK.exe v2>

Both are NO_UPDATER builds of different versions; nothing is built here. Runs on Windows, and on Linux with Mono and
Xvfb (started here when there is no DISPLAY). Everything goes to a scratch folder (TABTAK_LOCALAPPDATA), and only the
processes started from it are stopped. Exit code 77: a TABTAK is already running, nothing was tried.
"""
import hashlib, os, shutil, subprocess, sys, tempfile, time

WIN = os.name == "nt"
FAILS = []


def check(ok, what):
    print(("PASS  " if ok else "FAIL  ") + what, flush=True)
    if not ok:
        FAILS.append(what)
    return ok


def processes():
    """(pid, path of the TABTAK.exe it runs) for every TABTAK on this PC."""
    found = []
    if WIN:
        out = subprocess.run(["powershell", "-NoProfile", "-Command",
                              "Get-CimInstance Win32_Process -Filter \"Name='TABTAK.exe'\" | ForEach-Object { '{0}|{1}' -f $_.ProcessId, $_.ExecutablePath }"],
                             capture_output=True, text=True, check=True).stdout
        for line in out.splitlines():
            if "|" in line:
                pid, path = line.split("|", 1)
                found.append((int(pid), path.strip()))
        return found
    for pid in filter(str.isdigit, os.listdir("/proc")):
        try:
            words = open("/proc/%s/cmdline" % pid, "rb").read().decode("utf-8", "replace").split("\0")
            state = open("/proc/%s/stat" % pid).read().rsplit(")", 1)[1].split()[0]
        except OSError:
            continue
        if state != "Z" and "mono" in os.path.basename(words[0]):
            found += [(int(pid), w) for w in words[1:] if os.path.basename(w) == "TABTAK.exe"][:1]
    return found


def read(path):
    try:
        with open(path, "rb") as f:
            return f.read()
    except OSError:
        return None


def text(path):
    return (read(path) or b"").decode("utf-8-sig", "replace")


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data if isinstance(data, bytes) else data.encode())


class Trial:
    def __init__(self, root):
        self.root = root
        self.mod = os.path.join(root, "mod", "tabtak")
        self.data = os.path.join(root, "local", "TABTAK")
        self.app = os.path.join(self.data, "app")
        self.env = dict(os.environ, TABTAK_LOCALAPPDATA=os.path.join(root, "local"), HOME=os.path.join(root, "home"))
        os.makedirs(os.path.join(root, "home"))
        write(os.path.join(self.data, "settings.ini"), "SelfPort=24611\nTeamPort=24612\nMapSync=false\nUsageData=off\nListenSaMulticast=false\n")
        write(os.path.join(self.mod, "Elevation", "cell.txt"), "the mod's heights, not in bundle.txt")
        write(os.path.join(self.app, "Elevation", "own.txt"), "the player's")

    def ship(self, exe, name, broken=False):
        """Puts a bundle in the mod's folder, and returns its Id."""
        data = read(exe)
        if broken:
            # The .NET metadata's signature spoilt: the program starts and dies at once, its version still readable.
            data = data.replace(b"BSJB", b"XXXX", 1)
        files = {"TABTAK.exe": data, "README.md": ("# TABTAK " + name).encode()}
        if read(exe + ".config") is not None:
            files["TABTAK.exe.config"] = read(exe + ".config")
        lines = []
        for rel in sorted(files, key=str.lower):
            write(os.path.join(self.mod, rel), files[rel])
            lines.append(hashlib.sha256(files[rel]).hexdigest() + "  " + rel)
        write(os.path.join(self.mod, "bundle.txt"), "# trial\n" + "\n".join(lines) + "\n")
        ids = "".join(l.split("  ")[0] + "  " + l.split("  ")[1].lower() + "\n" for l in lines)
        return hashlib.sha256(ids.encode()).hexdigest()

    def ours(self):
        root = os.path.normcase(self.root)
        return [(pid, path) for pid, path in processes() if os.path.normcase(path).startswith(root)]

    def stop(self):
        for _ in range(100):
            left = self.ours()
            if not left:
                return
            for pid, _ in left:
                try:
                    os.kill(pid, 9)
                except OSError:
                    pass
            time.sleep(0.2)

    def start(self, folder):
        exe = os.path.join(folder, "TABTAK.exe")
        return subprocess.Popen([exe] if WIN else ["mono", exe], env=self.env, cwd=folder,
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def log(self):
        return text(os.path.join(self.data, "logs", "tabtak.log"))

    def running(self, seconds=30):
        """The installed copy is up, its window open, and still there a moment later."""
        app = os.path.normcase(os.path.join(self.app, "TABTAK.exe"))
        end = time.time() + seconds
        while time.time() < end:
            if " window open, " in self.log() and any(os.path.normcase(p) == app for _, p in self.ours()):
                time.sleep(2)
                return any(os.path.normcase(p) == app for _, p in self.ours())
            time.sleep(0.3)
        return False

    def exit_code(self, p):
        try:
            return p.wait(120)
        except subprocess.TimeoutExpired:
            return None

    def has(self, exe):
        return read(os.path.join(self.app, "TABTAK.exe")) == read(exe)

    def up(self):
        return text(os.path.join(self.app, "bundle-up.txt")).strip()

    def bad(self):
        return text(os.path.join(self.app, "bundle-bad.txt")).strip()

    def previous(self):
        return text(os.path.join(self.app, ".previous", "files.txt")).splitlines()

    def forget_log(self):
        shutil.rmtree(os.path.join(self.data, "logs"), ignore_errors=True)


def trial(t, v1, v2):
    one = t.ship(v1, "one")
    p = t.start(t.mod)
    check(t.exit_code(p) == 0, "first start from the mod hands over and ends")
    check(t.has(v1) and t.up() == one, "the first install runs from app and is seen to start")
    check(t.running() and not t.previous(), "it is running, with nothing to go back to")
    t.stop(); t.forget_log()

    two = t.ship(v2, "two")
    p = t.start(t.app)
    check(t.exit_code(p) == 0 and t.has(v2) and t.up() == two, "v2 arrives: the next start installs it and it says it is up")
    old = t.previous()
    check(len(old) > 2 and old[0].startswith("version ") and old[1] == "knows yes" and "old TABTAK.exe" in old, "the version before is kept: " + " / ".join(old[:2]))
    check(t.running(), "v2 is running")
    version_two = old[0]
    t.stop(); t.forget_log()

    three = t.ship(v2, "three", broken=True)
    for start, last in (("first", "The next start tries it once more."), ("second", "It stays this way until the mod brings another version.")):
        p = t.start(t.app)
        code = t.exit_code(p)
        check(code == 0 and t.has(v2), "a v3 that does not start, %s try: v2 is back (exit %s)" % (start, code))
        check(t.running(), "and running")
        log = t.log()
        check("Startup note: " in log and "did not start" in log and "was put back" in log and last in log, "the note is shown and logged: " + last)
        check(t.bad() == "%s %d" % (three, 1 if start == "first" else 2), "the failed start is counted")
        t.stop(); t.forget_log()

    p = t.start(t.app)
    check(t.running() and p.poll() is None, "third start: the copy started is the one that runs")
    check(t.has(v2) and t.bad() == three + " 2" and not t.previous(), "and v3 is not tried again")
    t.stop(); t.forget_log()

    four = t.ship(v1, "four")
    p = t.start(t.app)
    check(t.exit_code(p) == 0 and t.has(v1) and t.up() == four and not t.bad(), "a good v4 is installed, and the count is gone")
    check(t.running() and t.previous()[:1] != [version_two], "v4 is running, with v2 to go back to")
    check(text(os.path.join(t.app, "Elevation", "own.txt")) == "the player's" and not os.path.exists(os.path.join(t.app, "Elevation", "cell.txt"))
          and text(os.path.join(t.mod, "Elevation", "cell.txt")).startswith("the mod's"), "the Elevation folders were left alone")


def main(v1, v2):
    if processes():
        print("SKIP  a TABTAK is already running: close it first")
        return 77
    xvfb = None
    if not WIN and not os.environ.get("DISPLAY"):
        r, w = os.pipe()
        xvfb = subprocess.Popen(["Xvfb", "-displayfd", str(w), "-screen", "0", "1400x1000x24"], pass_fds=[w],
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        os.close(w)
        with os.fdopen(r) as f:
            os.environ["DISPLAY"] = ":" + f.readline().strip()
    t = Trial(os.path.realpath(tempfile.mkdtemp(prefix="tabtak-mod-")))
    try:
        trial(t, os.path.abspath(v1), os.path.abspath(v2))
    except Exception as e:
        check(False, "the trial stopped: %r" % e)
    finally:
        if FAILS:
            print("---- log\n" + t.log()[-3000:])
        t.stop()
        if xvfb:
            xvfb.terminate()
            xvfb.wait()
        shutil.rmtree(t.root, ignore_errors=True)
    print("%d failed" % len(FAILS))
    return 1 if FAILS else 0


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    sys.exit(main(*sys.argv[1:]))
