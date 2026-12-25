#!/usr/bin/env python3
"""End to end: the real no-updater TABTAK.exe inside a stand-in mod folder, updated, broken and repaired.

    python3 -I tests/test_bundle_update.py <TABTAK.exe v1> <TABTAK.exe v2> [<data folder>]

Both are NO_UPDATER builds of different versions. The v3 that does not start is a stub compiled here (csc.exe of the
.NET Framework on Windows, mcs on Linux). Runs on Windows, and on Linux with Mono and Xvfb (started here when there is
no DISPLAY). Nothing is tried while any TABTAK is running. Everything goes to a scratch folder (LOCALAPPDATA and
TABTAK_LOCALAPPDATA point there for every program started), and only programs running from the test's own folders are
ever stopped. With a data folder, the scratch TABTAK data folder is a link to it (a junction on Windows), so that TABTAK
always runs from the same path and Windows asks its firewall question once. What that folder held before is put aside
for the run and comes back; what the test put there is removed.
The mod's folder is also moved, as Steam does with a library moved to another drive. That the installed copy then finds
it through Steam's list of libraries is tried on Linux only, where Mono keeps the registry in files of the test's own; on
Windows it would take the real registry, so there only the unit tests cover it.
Exit code 77: nothing was tried (a TABTAK is already running, the data folder's app is not empty or it is the real
TABTAK folder, or no compiler).
"""
import hashlib, os, shutil, subprocess, sys, tempfile, time

WIN = os.name == "nt"
FAILS = []
WINDOW_WAIT = 60   # the first start of a new EXE on Windows: .NET starts up and the virus scanner reads it
STUB_VERSION = "9.9.10"
STUB = """using System;
using System.Reflection;
[assembly: AssemblyVersion("%s.0")]
[assembly: AssemblyFileVersion("%s.0")]
[assembly: AssemblyInformationalVersion("%s")]
static class Stub { static void Main() { throw new InvalidOperationException("a TABTAK that does not start"); } }
""" % (STUB_VERSION, STUB_VERSION, STUB_VERSION)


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


def compiler():
    if WIN:
        csc = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), r"Microsoft.NET\Framework64\v4.0.30319\csc.exe")
        return csc if os.path.isfile(csc) else None
    return shutil.which("mcs")


def compile_stub(folder):
    """A TABTAK.exe that dies at once of an unhandled exception, with a version of its own."""
    source, exe = os.path.join(folder, "stub.cs"), os.path.join(folder, "stub", "TABTAK.exe")
    write(source, STUB)
    os.makedirs(os.path.dirname(exe))
    dash = "/" if WIN else "-"
    subprocess.run([compiler(), dash + "nologo", dash + "target:winexe", dash + "out:" + exe, source], cwd=folder, check=True)
    return exe


def same(path):
    """One spelling for a path, whether or not it goes through a link."""
    return os.path.normcase(os.path.realpath(path))


def remove(path):
    if os.path.isdir(path) and not os.path.islink(path):
        shutil.rmtree(path)
    else:
        os.remove(path)


class Linked:
    """The scratch data folder as a link to a folder that stays where it is from run to run."""
    def __init__(self, link, folder):
        self.link, self.folder = link, folder
        self.made = not os.path.isdir(folder)
        os.makedirs(folder, exist_ok=True)
        before = os.listdir(folder)
        self.aside = os.path.join(folder, "before-test-%d" % os.getpid())
        os.mkdir(self.aside)
        for name in before:
            os.rename(os.path.join(folder, name), os.path.join(self.aside, name))
        try:
            os.makedirs(os.path.dirname(link), exist_ok=True)
            if WIN:
                import _winapi
                _winapi.CreateJunction(folder, link)
            else:
                os.symlink(folder, link)
        except OSError:
            self.close()
            raise

    def close(self):
        """The link goes first, never what is behind it through it. Then what the test put in the folder."""
        if os.path.lexists(self.link):
            os.rmdir(self.link) if WIN else os.unlink(self.link)
        for attempt in range(20):   # Windows holds a killed program's files for a moment
            try:
                for name in os.listdir(self.folder):
                    if name != os.path.basename(self.aside):
                        remove(os.path.join(self.folder, name))
                break
            except OSError:
                if attempt == 19:
                    raise
                time.sleep(0.5)
        for name in os.listdir(self.aside):
            os.rename(os.path.join(self.aside, name), os.path.join(self.folder, name))
        os.rmdir(self.aside)
        if self.made:
            os.rmdir(self.folder)


class Trial:
    def __init__(self, root, folder=None):
        self.root = root
        self.linked = None
        self.mod = os.path.join(root, "mod", "tabtak")
        self.data = os.path.join(root, "local", "TABTAK")
        self.app = os.path.join(self.data, "app")
        local = os.path.join(root, "local")
        self.env = dict(os.environ, LOCALAPPDATA=local, TABTAK_LOCALAPPDATA=local, HOME=os.path.join(root, "home"))
        if not WIN:
            self.env["MONO_REGISTRY_PATH"] = os.path.join(root, "registry")   # Mono's registry, in files of the test's own
        os.makedirs(os.path.join(root, "home"))
        if folder:
            self.linked = Linked(self.data, folder)
        write(os.path.join(self.data, "settings.ini"), "SelfPort=24611\nTeamPort=24612\nMapSync=false\nUsageData=off\nListenSaMulticast=false\n")
        write(os.path.join(self.mod, "Elevation", "cell.txt"), "the mod's heights, not in bundle.txt")
        write(os.path.join(self.app, "Elevation", "own.txt"), "the player's")

    def ship(self, exe, name):
        """Puts a bundle in the mod's folder, and returns its Id."""
        files = {"TABTAK.exe": read(exe), "README.md": ("# TABTAK " + name).encode()}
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
        """The TABTAKs that run from the test's own folders. No other one is ever stopped."""
        # Both spellings: the system may name a program by the path it was started with, or by where a link leads.
        roots = [self.root] + ([os.path.join(self.linked.folder, "app")] if self.linked else [])
        prefixes = tuple({os.path.join(spell(r), "") for r in roots for spell in (os.path.normcase, same)})
        return [(pid, path) for pid, path in processes()
                if path and (os.path.normcase(path).startswith(prefixes) or same(path).startswith(prefixes))]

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
        inside = os.path.join(same(self.root), "")
        for name in ("LOCALAPPDATA", "TABTAK_LOCALAPPDATA"):
            if not same(self.env.get(name) or os.sep).startswith(inside):
                raise RuntimeError(name + " does not point into the test's folder, so nothing is started")
        return subprocess.Popen([exe] if WIN else ["mono", exe], env=self.env, cwd=folder,
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def log(self):
        return text(os.path.join(self.data, "logs", "tabtak.log"))

    def running(self, seconds=WINDOW_WAIT):
        """The installed copy is up, its window open, and still there a moment later."""
        app = same(os.path.join(self.app, "TABTAK.exe"))
        end = time.time() + seconds
        while time.time() < end:
            if " window open, " in self.log() and any(same(p) == app for _, p in self.ours()):
                time.sleep(2)
                return any(same(p) == app for _, p in self.ours())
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

    def follows(self):
        """Does the installed copy take the mod's folder as the one to follow?"""
        named = text(os.path.join(self.app, "bundle-from.txt")).strip()
        return bool(named) and same(named) == same(self.mod)

    def move(self, *parts):
        """The mod's folder goes elsewhere; nothing stays behind."""
        to = os.path.join(self.root, *parts)
        os.makedirs(os.path.dirname(to), exist_ok=True)
        os.rename(self.mod, to)
        self.mod = to

    def previous(self):
        return text(os.path.join(self.app, ".previous", "files.txt")).splitlines()

    def forget_log(self):
        shutil.rmtree(os.path.join(self.data, "logs"), ignore_errors=True)


def trial(t, v1, v2, v3):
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

    three = t.ship(v3, "three")
    for start, last in (("first", "The next start tries it once more."), ("second", "It stays this way until the mod brings another version.")):
        began = time.time()
        p = t.start(t.app)
        code = t.exit_code(p)
        took = time.time() - began
        check(code == 0 and t.has(v2), "a v3 that does not start, %s try: v2 is back (exit %s)" % (start, code))
        print("      going back took %.1f s" % took)
        check(t.running(), "and running")
        log = t.log()
        check("Startup note: " in log and "TABTAK %s did not start" % STUB_VERSION in log and "was put back" in log and last in log,
              "the note is shown and logged, naming TABTAK %s: %s" % (STUB_VERSION, last))
        if FAILS:
            print("---- log of this start\n" + log[-3000:])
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


def moved(t, v1, v2):
    """Steam moves its library: the installed copy has to follow the mod's folder."""
    library = ("steamapps", "workshop", "content", "1", "2", "tabtak")
    t.move("drive-d", *library)
    p = t.start(t.mod)
    check(t.running() and t.follows() and t.has(v1), "the same version opened from a moved mod folder: the installed copy follows it there")
    check("TABTAK now follows the mod's folder" in t.log(), "and the log says so")
    t.move("drive-e", *library)
    p = t.start(t.mod)
    check(t.exit_code(p) == 0 and t.follows(), "also while TABTAK is open")
    t.stop(); t.forget_log()

    five = t.ship(v2, "five")
    p = t.start(t.app)
    check(t.exit_code(p) == 0 and t.has(v2) and t.up() == five, "an update in the new place arrives through a start of the installed copy")
    check(t.running(), "and it is running")
    t.stop(); t.forget_log()

    if WIN:
        print("      not tried on Windows: finding a moved library through Steam (unit tests only, it takes the registry)")
        return
    steam = os.path.join(t.root, "steam")
    write(os.path.join(t.root, "registry", "CurrentUser", "software", "valve", "steam", "values.xml"),
          '<values>\n<value name="SteamPath"\ntype="string">%s</value>\n</values>\n' % steam)
    library_folder = os.path.join(t.root, "drive-f")
    write(os.path.join(steam, "steamapps", "libraryfolders.vdf"), '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' % library_folder)
    t.move("drive-f", *library)
    six = t.ship(v1, "six")
    p = t.start(t.app)
    check(t.exit_code(p) == 0 and t.follows() and t.has(v1) and t.up() == six,
          "the library moved and only the installed copy is started: it finds the mod through Steam and takes the update")
    check(t.running() and "TABTAK now follows the mod's folder" in t.log(), "and it is running, with the move in its log")
    t.stop(); t.forget_log()


def refusal(folder, real):
    """Why nothing may be tried, or None. real is the player's own LOCALAPPDATA."""
    running = processes()
    if running:
        return "a TABTAK is already running (%s): close it first. Nothing was started, stopped or changed." % ", ".join(
            "process %d %s" % (pid, path) for pid, path in running)
    if folder:
        if real:
            own, given = os.path.join(same(os.path.join(real, "TABTAK")), ""), os.path.join(same(folder), "")
            if given.startswith(own) or own.startswith(given):
                return "the data folder is, holds or is inside your own TABTAK folder: " + folder
        app = os.path.join(folder, "app")
        if os.path.exists(app) and (not os.path.isdir(app) or os.listdir(app)):
            return "the data folder already holds an app folder with something in it: " + app
    if not compiler():
        return "no C# compiler for the stub (%s)" % ("csc.exe of the .NET Framework 4" if WIN else "mcs")
    return None


def main(v1, v2, folder=None):
    folder = os.path.abspath(folder) if folder else None
    real = os.environ.get("LOCALAPPDATA")
    root = os.path.realpath(tempfile.mkdtemp(prefix="tabtak-mod-"))
    # Every program started from here on, TABTAK or not, is kept away from the player's own AppData.
    os.environ["LOCALAPPDATA"] = os.environ["TABTAK_LOCALAPPDATA"] = os.path.join(root, "local")
    why = refusal(folder, real)
    if why:
        print("SKIP  " + why)
        shutil.rmtree(root, ignore_errors=True)
        return 77
    if WIN and not os.environ.get("TABTAK_TEST_ERROR_BOX"):
        # No "has stopped working" box for the stub: the programs started from here inherit this. With the variable set,
        # Windows does what it does for a player.
        import ctypes
        ctypes.windll.kernel32.SetErrorMode(0x8003)
    xvfb = None
    if not WIN and not os.environ.get("DISPLAY"):
        r, w = os.pipe()
        xvfb = subprocess.Popen(["Xvfb", "-displayfd", str(w), "-screen", "0", "1400x1000x24"], pass_fds=[w],
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        os.close(w)
        with os.fdopen(r) as f:
            os.environ["DISPLAY"] = ":" + f.readline().strip()
    t = None
    try:
        t = Trial(root, folder)
        trial(t, os.path.abspath(v1), os.path.abspath(v2), compile_stub(root))
        moved(t, os.path.abspath(v1), os.path.abspath(v2))
    except Exception as e:
        check(False, "the trial stopped: %r" % e)
    finally:
        if t:
            if FAILS:
                print("---- log\n" + t.log()[-3000:])
            t.stop()
            if t.linked:
                try:
                    t.linked.close()
                except OSError as e:
                    check(False, "the data folder is not as it was: %r" % e)
        if xvfb:
            xvfb.terminate()
            xvfb.wait()
        link = os.path.join(root, "local", "TABTAK")
        if folder and os.path.lexists(link) and same(link) != os.path.normcase(link):
            print("not removed, a link is still in it: " + root)   # rmtree must never get to go through it
        else:
            shutil.rmtree(root, ignore_errors=True)
    print("%d failed" % len(FAILS))
    return 1 if FAILS else 0


if __name__ == "__main__":
    if len(sys.argv) not in (3, 4):
        sys.exit(__doc__)
    sys.exit(main(*sys.argv[1:]))
