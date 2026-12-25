using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ArmaTakMap;

/// <summary>TABTAK shipped inside a mod: what it copies to the folder it runs from, and what it leaves alone.</summary>
static class BundleTests
{
    static void Put(string dir, string rel, string text)
    {
        string f = Path.Combine(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        File.WriteAllText(f, text);
    }

    static void List(string dir, params string[] rels)
    {
        using (var sha = SHA256.Create())
            File.WriteAllLines(Path.Combine(dir, Bundle.ListName), new[] { "# test" }.Concat(rels.Select(r =>
                string.Concat(sha.ComputeHash(File.ReadAllBytes(Path.Combine(dir, r))).Select(b => b.ToString("x2"))) + "  " + r)));
    }

    static string Text(string dir, string rel) { var f = Path.Combine(dir, rel); return File.Exists(f) ? File.ReadAllText(f) : null; }

    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "tabtak-bundle-" + Guid.NewGuid().ToString("N"));
        string mod = Path.Combine(root, "mod"), app = Path.Combine(root, "app");
        try
        {
            check(Bundle.Read(root) == null, "bundle: a folder without a list is not a bundle");
            Put(mod, "TABTAK.exe", "one"); Put(mod, "Plugins/a/plugin.json", "{}"); Put(mod, "Plugins/a/old.dat", "old");
            List(mod, "TABTAK.exe", "Plugins/a/plugin.json", "Plugins/a/old.dat");
            var first = Bundle.Read(mod);
            check(first != null && first.Count == 3 && !Bundle.Holds(app, first), "bundle: the list is read, and nothing is installed yet");

            Bundle.Install(mod, app);
            check(Bundle.Holds(app, first) && Text(app, "TABTAK.exe") == "one" && Bundle.From(app) == Path.GetFullPath(mod),
                  "bundle: installed, and it remembers where from");
            check(Bundle.IsInstalled(app, Path.Combine(root, "APP~1")) && !Bundle.IsInstalled(mod, app),
                  "bundle: the installed copy knows itself even when its folder is spelled another way");

            // The player's own files and plugins stay; a bundled plugin ends up with the bundle's files only.
            Put(app, "settings.ini", "mine"); Put(app, "Plugins/mine/plugin.json", "{}"); Put(app, "Plugins/a/stray.txt", "x");
            Put(mod, "TABTAK.exe", "two"); File.Delete(Path.Combine(mod, "Plugins/a/old.dat"));
            List(mod, "TABTAK.exe", "Plugins/a/plugin.json");
            var second = Bundle.Read(mod);
            check(!Bundle.Holds(app, second), "bundle: a newer bundle is noticed");

            // Half downloaded: the list is new, a file is not yet. Nothing changes.
            Put(mod, "TABTAK.exe", "tw");
            bool threw = false;
            try { Bundle.Install(mod, app); } catch (IOException) { threw = true; }
            check(threw && Text(app, "TABTAK.exe") == "one" && Text(app, "Plugins/a/old.dat") == "old" && Bundle.Holds(app, first),
                  "bundle: a half downloaded bundle changes nothing");

            Put(mod, "TABTAK.exe", "two");
            Bundle.Install(mod, app);
            check(Bundle.Holds(app, second) && Text(app, "TABTAK.exe") == "two", "bundle: the newer bundle is installed");
            check(Text(app, "Plugins/a/old.dat") == null && Text(app, "Plugins/a/stray.txt") == null, "bundle: what the bundle dropped, and strays in its plugin, are gone");
            check(Text(app, "settings.ini") == "mine" && Text(app, "Plugins/mine/plugin.json") == "{}", "bundle: the player's settings and own plugin stay");
            check(!Directory.Exists(Path.Combine(app, ".new")) && !Directory.Exists(Path.Combine(app, ".old")), "bundle: nothing is left over");

            File.Delete(Path.Combine(app, "TABTAK.exe"));
            check(!Bundle.Holds(app, second), "bundle: a file missing from the installed copy is put back");

            Put(root, "outside.txt", "no");
            foreach (var bad in new[] { "../outside.txt", "/etc/passwd", "a\\..\\b", "C:/x", ".old/x", ".previous/x", ".Previous/x" })
            {
                File.WriteAllLines(Path.Combine(mod, Bundle.ListName), new[] { new string('0', 64) + "  TABTAK.exe", new string('0', 64) + "  " + bad });
                check(Bundle.Read(mod) == null, "bundle: a list naming " + bad + " is refused");
            }

            Versions(check, Path.Combine(root, "v"));
            Starts(check, Path.Combine(root, "s"));
            Follows(check, Path.Combine(root, "f"));
            Libraries(check);
            Notes(check);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>Every file of a bundle folder, rewritten: rel=text.</summary>
    static string Make(string mod, params string[] files)
    {
        if (File.Exists(Path.Combine(mod, Bundle.ListName)))
            foreach (var rel in Bundle.Read(mod)?.Keys.ToList() ?? new List<string>()) File.Delete(Path.Combine(mod, rel));
        foreach (var f in files) Put(mod, f.Split('=')[0], f.Substring(f.IndexOf('=') + 1));
        List(mod, files.Select(f => f.Split('=')[0]).ToArray());
        return Bundle.Id(Bundle.Read(mod));
    }

    /// <summary>All files below a folder with their text, without TABTAK's own notes.</summary>
    static string Tree(string dir) => string.Join("|", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
        .Select(f => f.Substring(dir.Length + 1).Replace('\\', '/'))
        .Where(r => r != Bundle.FromName && r != Bundle.UpName && r != Bundle.BadName && !r.StartsWith(".", StringComparison.Ordinal))
        .OrderBy(r => r, StringComparer.Ordinal).Select(r => r + "=" + File.ReadAllText(Path.Combine(dir, r))));

    static bool Throws(Action a) { try { a(); return false; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { return true; } }

    static void Versions(Action<bool, string> check, string root)
    {
        string mod = Path.Combine(root, "mod"), app = Path.Combine(root, "app"), prev = Path.Combine(app, ".previous");
        string one = Make(mod, "TABTAK.exe=one", "README.md=r1", "Plugins/a/plugin.json=a1", "Plugins/a/old.dat=old");
        Put(mod, "Elevation/x.dt2", "heights");
        Bundle.Install(mod, app, "1.0");
        check(Bundle.Id(Bundle.Read(app)) == one && Bundle.Id(null) == null && !Directory.Exists(prev) && Bundle.Previous(app) == null,
              "bundle: the Id is the list's, and a first install keeps no earlier version");

        Put(app, "settings.ini", "mine"); Put(app, "Plugins/mine/plugin.json", "{}"); Put(app, "Plugins/a/stray.txt", "x"); Put(app, "Elevation/own.dt2", "own");
        string before = Tree(app);
        Bundle.MarkUp(app);
        string two = Make(mod, "TABTAK.exe=two", "README.md=r1", "Plugins/a/plugin.json=a2", "Plugins/b/plugin.json=b");
        Bundle.Install(mod, app, "1.0");
        check(Bundle.Previous(app) == "1.0" && Text(prev, "TABTAK.exe") == "one" && Text(prev, "Plugins/a/old.dat") == "old" && Text(prev, "Plugins/a/stray.txt") == "x"
              && Text(prev, "bundle.txt") != null && File.ReadAllLines(Path.Combine(prev, "files.txt")).Take(2).SequenceEqual(new[] { "version 1.0", "knows yes" }),
              "bundle: what an install replaced and dropped is kept");
        Bundle.CleanUp(app);
        check(Bundle.Previous(app) == "1.0", "bundle: cleaning up leaves the earlier version");
        File.Delete(Path.Combine(app, "README.md"));
        Bundle.Install(mod, app, "2.0");
        check(Bundle.Previous(app) == "1.0" && Text(app, "README.md") == "r1", "bundle: putting a missing file back keeps the version before");
        Bundle.GoBack(app);
        check(Tree(app) == before && !Directory.Exists(prev) && !Directory.Exists(Path.Combine(app, "Plugins/b")) && Bundle.Previous(app) == null,
              "bundle: going back restores every file, dropped and stray ones too, and removes new ones");
        check(Text(app, "settings.ini") == "mine" && Text(app, "Elevation/own.dt2") == "own" && Text(mod, "Elevation/x.dt2") == "heights" && Bundle.Elevation(app) != null,
              "bundle: the player's files and the Elevation folders are left alone by update and go back");
        check(Bundle.From(app) != null && Bundle.IsUp(app, one), "bundle: a version that knows this stays tied to the mod and counts as seen");

        // Failure in the middle: "z" is a file of the player's where the bundle now wants a folder.
        Put(app, "z", "mine");
        string three = Make(mod, "TABTAK.exe=three", "README.md=r3", "z/in.txt=z");
        before = Tree(app);
        check(Throws(() => Bundle.Install(mod, app, "1.0")) && Tree(app) == before && Bundle.Previous(app) == null && !Directory.Exists(prev),
              "bundle: a failure in the middle is undone and leaves nothing to go back to");
        File.Delete(Path.Combine(app, "z"));
        File.WriteAllText(prev, "in the way");
        check(Throws(() => Bundle.Install(mod, app, "1.0")) && Text(app, "TABTAK.exe") == "one", "bundle: an earlier version that can't be replaced fails the install cleanly");
        File.Delete(prev);

        File.Delete(Path.Combine(app, "bundle-up.txt"));
        before = Tree(app);
        Bundle.Install(mod, app, "1.0");
        Bundle.GoBack(app);
        check(Tree(app) == before && Bundle.From(app) == null, "bundle: a version that never wrote it was up is cut loose from the mod when put back");

        // Cut short: README swapped, TABTAK.exe moved away and not yet replaced, bundle.txt still the old one.
        Bundle.Install(mod, app, "1.0"); Bundle.GoBack(app);
        before = Tree(app);
        Directory.CreateDirectory(prev);
        File.WriteAllLines(Path.Combine(prev, "files.tmp"), new[] { "version 1.0", "knows yes", "old README.md", "new z/in.txt", "old TABTAK.exe", "old bundle.txt" });
        File.Move(Path.Combine(app, "README.md"), Path.Combine(prev, "README.md")); Put(app, "README.md", "r3"); Put(app, "z/in.txt", "z");
        File.Move(Path.Combine(app, "TABTAK.exe"), Path.Combine(prev, "TABTAK.exe"));
        check(!Bundle.Holds(app, Bundle.Read(mod)) && Bundle.Previous(app) == null, "bundle: a cut-short install is noticed, and is no version to go back to");
        Bundle.Install(mod, app, "1.0");
        check(Bundle.Id(Bundle.Read(app)) == three && Bundle.Previous(app) == "1.0", "bundle: it is taken back first, then installed whole");
        Bundle.GoBack(app);
        check(Tree(app) == before, "bundle: so going back gives one version, not a mix");

        // What makes a bundle incomplete has a type of its own.
        bool Incomplete() { try { Bundle.Install(mod, Path.Combine(root, "other"), "1.0"); return false; } catch (Bundle.IncompleteException) { return true; } }
        Put(mod, "README.md", "r");
        check(Incomplete(), "bundle: a file that does not match the list: incomplete");
        File.Delete(Path.Combine(mod, "README.md"));
        check(Incomplete(), "bundle: a missing file: incomplete");
        Put(mod, "README.md", "r3");
        File.Move(Path.Combine(mod, "bundle.txt"), Path.Combine(mod, "list.bak"));
        check(Incomplete(), "bundle: no list: incomplete");
        Put(mod, "bundle.txt", "nonsense");
        check(Incomplete(), "bundle: an unusable list: incomplete");
        File.Delete(Path.Combine(mod, "bundle.txt")); File.Move(Path.Combine(mod, "list.bak"), Path.Combine(mod, "bundle.txt"));

        // Ready, for the running copy.
        check(Bundle.Ready(app, mod) == three, "bundle: ready: a newer bundle that is all there");
        check(Bundle.Ready(app, Path.Combine(root, "nowhere")) == null, "bundle: ready: a mod that is gone");
        Put(mod, "README.md", "r");
        check(Bundle.Ready(app, mod) == null, "bundle: ready: not while a file is half downloaded");
        Put(mod, "README.md", "r3"); File.Delete(Path.Combine(mod, "z/in.txt"));
        check(Bundle.Ready(app, mod) == null, "bundle: ready: not while a file is missing");
        Put(mod, "z/in.txt", "z");
        using (var steam = new FileStream(Path.Combine(mod, "TABTAK.exe"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        using (var list = new FileStream(Path.Combine(mod, "bundle.txt"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            check(Bundle.Ready(app, mod) == three, "bundle: the mod's files are read while another program has them open to write");
            Bundle.Install(mod, app, "1.0");
            check(Text(app, "TABTAK.exe") == "three", "bundle: and installed");
        }
        check(Bundle.Ready(app, mod) == null, "bundle: ready: not the bundle that runs");
        Bundle.GoBack(app);
        Bundle.MarkBad(app, three);
        check(!Bundle.GivenUp(app, three) && Bundle.Ready(app, mod) == null, "bundle: after one failed start it is tried once more, but not offered");
        Bundle.MarkBad(app, three);
        check(Bundle.GivenUp(app, three) && Bundle.Ready(app, mod) == null, "bundle: after two it is not offered");
        Bundle.MarkBad(app, two);
        check(!Bundle.GivenUp(app, three) && !Bundle.GivenUp(app, two), "bundle: a different bundle starts the count again");
        Bundle.ForgetBad(app);
    }

    /// <summary>Start with real short-lived processes in place of TABTAK: the text of TABTAK.exe says how it behaves.</summary>
    static void Starts(Action<bool, string> check, string root)
    {
        string mod = Path.Combine(root, "mod"), app = Path.Combine(root, "app");
        string dataWas = Environment.GetEnvironmentVariable("TABTAK_LOCALAPPDATA");
        Environment.SetEnvironmentVariable("TABTAK_LOCALAPPDATA", Path.Combine(root, "data"));
        var launched = new List<string>(); var slow = new List<Process>();
        bool running = false, throws = false; int asked = 0, opensLater = -1;
        Process Launch(string exe, string args)
        {
            string kind = File.ReadAllText(exe).Split(' ')[1];
            launched.Add((Bundle.SameFolder(Path.GetDirectoryName(exe), app) ? "" : "elsewhere ") + args);
            bool tried = args.StartsWith(Bundle.TryWord);
            if (throws && tried) throw new IOException("not a program");
            if (tried && kind == "good") Bundle.SayUp(app);
            // "quit" ends at once with code 0 and never says it is up, like a TABTAK from before this code.
            string run = tried && kind == "crash" ? "exit 3" : tried && kind == "slow" ? "sleep" : args.Contains("--register") ? "exit 5" : "exit 0";
            bool win = Path.DirectorySeparatorChar == '\\';
            if (run == "sleep") run = win ? "ping -n 20 127.0.0.1 >nul" : "exec sleep 20";
            var p = Process.Start(new ProcessStartInfo(win ? "cmd.exe" : "/bin/sh", win ? "/c \"" + run + "\"" : "-c \"" + run + "\"") { UseShellExecute = false });
            if (kind == "slow") slow.Add(Process.GetProcessById(p.Id));
            return p;
        }
        int? Start(string here, int waitMs = 20000, params string[] args)
        {
            launched.Clear();
            return Bundle.Start(here, app, args, () => running || (opensLater >= 0 && opensLater++ > 0), Launch, exe => File.ReadAllText(exe).Split(' ')[0], waitMs, () => asked++);
        }
        string Ship(string exe) => Make(mod, "TABTAK.exe=" + exe);
        string Exe() => Text(app, "TABTAK.exe");
        try
        {
            string one = Ship("1.0 good");
            check(Start(mod, 20000, "--self-port", "1 2") == 0 && launched.SequenceEqual(new[] { "--bundle-try --self-port \"1 2\"" }) && Bundle.IsUp(app, one),
                  "start: a first install is watched, with the words passed on");
            check(Start(app) == null && launched.Count == 0 && Start(app, 20000, "--bundle-try") == null && Start(mod, 20000, "--bundle-skip") == null,
                  "start: nothing new, or told not to: carries on");
            string two = Ship("2.0 good");
            check(Start(app) == 0 && Exe() == "2.0 good" && Bundle.Previous(app) == "1.0" && Bundle.IsUp(app, two) && Settings.TakeStartupNote() == null,
                  "start: a good update stays, and the one before is kept");

            running = true; Ship("2.1 good");
            check(Start(app) == null && asked == 0 && Start(mod) == null && asked == 1 && Exe() == "2.0 good" && launched.Count == 0,
                  "start: nothing is swapped under a running TABTAK, and only the mod's copy says to close it");
            running = false;

            opensLater = 0;
            bool left = Start(app) == null && Exe() == "2.0 good" && launched.Count == 0;
            opensLater = 0;
            check(left && Start(mod) == null && asked == 2 && Exe() == "2.0 good", "start: nor under one that opened while this start waited for the lock");
            opensLater = -1;

            Put(app, ".new/staged", "x");
            using (var held = new ManualResetEvent(false))
            using (var release = new ManualResetEvent(false))
            {
                // Another start in the middle of its install.
                var other = new Thread(() =>
                {
                    using (var m = new Mutex(false, "TABTAK.SingleInstance.Bundle")) { m.WaitOne(); held.Set(); release.WaitOne(); m.ReleaseMutex(); }
                });
                other.Start(); held.WaitOne();
                running = true; Start(app); running = false;
                check(Text(app, ".new/staged") == "x", "start: another start's staged files are left alone");
                release.Set(); other.Join();
            }
            Ship("2.0 good"); Start(app);
            check(Text(app, ".new/staged") == null, "start: a leftover is cleared when nobody installs");

            foreach (var from in new[] { app, mod })
            {
                string at = Ship("2.5 crash");
                using (var held = new ManualResetEvent(false))
                {
                    // Another start that tries this bundle while this one waits for it, and sees it fail.
                    var other = new Thread(() =>
                    {
                        using (var m = new Mutex(false, "TABTAK.SingleInstance.Bundle"))
                        { m.WaitOne(); held.Set(); Thread.Sleep(1500); Bundle.MarkBad(app, at); m.ReleaseMutex(); }
                    });
                    other.Start(); held.WaitOne();
                    int? code = Start(from);
                    other.Join();
                    check((from == app ? code == null && launched.Count == 0 : code == 0 && launched.SequenceEqual(new[] { "--bundle-skip" }))
                          && Exe() == "2.0 good" && !Bundle.GivenUp(app, at),
                          "start: a second start at once does not use up the second try (" + (from == app ? "installed" : "the mod's") + " copy)");
                }
                Bundle.ForgetBad(app);
            }
            Ship("2.0 good"); Start(app);

            string three = Ship("3.0 crash");
            check(Start(app) == 0 && Exe() == "2.0 good" && launched.SequenceEqual(new[] { "--bundle-try", "--bundle-skip" }),
                  "start: a crash puts the old one back and starts it, leaving the bundle alone");
            string note = Settings.TakeStartupNote() ?? "";
            check(note.StartsWith("TABTAK 3.0 did not start (it closed with code 3), so TABTAK 2.0 was put back.") && note.EndsWith("The next start tries it once more."),
                  "start: the note says so: " + note);
            check(Start(app) == 0 && Exe() == "2.0 good" && Bundle.GivenUp(app, three), "start: the second try fails the same way");
            note = Settings.TakeStartupNote() ?? "";
            check(note.EndsWith("It stays this way until the mod brings another version."), "start: and the note says it stays");
            check(Start(app) == null && launched.Count == 0 && Exe() == "2.0 good", "start: no third try by the installed copy");
            check(Start(mod) == 0 && launched.SequenceEqual(new[] { "" }) && Exe() == "2.0 good", "start: the mod's copy starts the old one");

            Ship("4.0 good");
            check(Start(app) == 0 && Exe() == "4.0 good" && !File.Exists(Path.Combine(app, "bundle-bad.txt")), "start: another version is installed, and the count is cleared");

            Ship("5.0 slow");
            var clock = Stopwatch.StartNew();
            check(Start(app, 1500) == 0 && Exe() == "5.0 slow" && clock.ElapsedMilliseconds >= 1400 && Bundle.Previous(app) == "4.0" && Settings.TakeStartupNote() == null,
                  "start: still running after the wait is fine");
            Bundle.SayUp(app);   // it opens in the end

            string six = Ship("6.0 crash");
            check(Start(mod, 20000, "--register") == 5 && launched.SequenceEqual(new[] { "--register" }) && Exe() == "6.0 crash" && !Bundle.GivenUp(app, six),
                  "start: --register is not watched and gives the exit code");
            check(Start(app, 20000, "--register") == null, "start: the registering copy carries on");
            check(Start(app) == 0 && Exe() == "5.0 slow", "start: a version not yet seen to start is watched at the next start");
            Settings.TakeStartupNote(); Bundle.ForgetBad(app);

            Ship("7.0 good"); throws = true;
            check(Start(app) == 0 && Exe() == "5.0 slow" && (Settings.TakeStartupNote() ?? "").Contains("did not start (not a program)"), "start: a program that can't be launched counts as failed");
            throws = false;

            Bundle.ForgetBad(app); Ship("7.5 quit");
            check(Start(app) == 0 && launched.SequenceEqual(new[] { "--bundle-try" }) && Exe() == "7.5 quit" && !File.Exists(Path.Combine(app, "bundle-bad.txt")) && Settings.TakeStartupNote() == null,
                  "start: a normal end (code 0) without saying it is up is not a crash");
            Ship("5.0 slow"); Start(app, 1500); Bundle.SayUp(app);

            // An old copy that never said it was up.
            Bundle.ForgetBad(app); File.Delete(Path.Combine(app, "bundle-up.txt"));
            Ship("8.0 crash");
            check(Start(mod) == 0 && Exe() == "5.0 slow" && Bundle.From(app) == null && (Settings.TakeStartupNote() ?? "").EndsWith(" To get later versions, open TABTAK from the mod's folder."),
                  "start: put back a version without this code: it is cut loose and the note says how to go on");

            Bundle.ForgetBad(app); Ship("9.0 good"); Put(mod, "TABTAK.exe", "9.0 go");
            check(Start(mod) == 0 && launched.SequenceEqual(new[] { "--bundle-skip" }) && Exe() == "5.0 slow", "start: an incomplete bundle: the mod's copy starts the old one, skipping");
            check((Settings.TakeStartupNote() ?? "") == "The mod's new TABTAK is not complete yet, so this is still 5.0. Close TABTAK and open it again in a few minutes.", "start: with a note, once");
            File.WriteAllText(Path.Combine(app, Bundle.FromName), mod);
            check(Start(app) == null && launched.Count == 0 && Settings.TakeStartupNote() != null, "start: an incomplete bundle: the installed copy carries on with a note");

            // Whole, but it can't be installed: something is where .previous belongs.
            Ship("10.0 good");
            string prev = Path.Combine(app, ".previous");
            if (Directory.Exists(prev)) Directory.Delete(prev, true);
            File.WriteAllText(prev, "in the way");
            bool carried = Start(app) == null && Exe() == "5.0 slow";
            note = Settings.TakeStartupNote() ?? "";
            check(carried && note.StartsWith("The mod's new TABTAK could not be installed (") && note.EndsWith("), so this is still 5.0."), "start: any other failure says what it was: " + note);
            File.Delete(prev);
        }
        finally
        {
            foreach (var p in slow) try { p.Kill(); } catch { }
            Environment.SetEnvironmentVariable("TABTAK_LOCALAPPDATA", dataWas);
        }
    }

    /// <summary>The mod's folder moves: Steam's library on another drive.</summary>
    static void Follows(Action<bool, string> check, string root)
    {
        string dataWas = Environment.GetEnvironmentVariable("TABTAK_LOCALAPPDATA");
        Environment.SetEnvironmentVariable("TABTAK_LOCALAPPDATA", Path.Combine(root, "data"));
        string app = Path.Combine(root, "app"), here = null;
        string Item(string library) => Path.Combine(root, library, "SteamApps", "workshop", "content", "1", "2", "tabtak");
        bool running = false; int launched = 0, asked = 0; string[] libraries = null; var swap = Bundle.Swap;
        Process Launch(string exe, string args)
        {
            launched++;
            if (args.StartsWith(Bundle.TryWord)) Bundle.SayUp(app);
            bool win = Path.DirectorySeparatorChar == '\\';
            return Process.Start(new ProcessStartInfo(win ? "cmd.exe" : "/bin/sh", win ? "/c exit 0" : "-c \"exit 0\"") { UseShellExecute = false });
        }
        int? Start(string folder, params string[] args)
        {
            here = folder; launched = 0;
            return Bundle.Start(folder, app, args, () => running, Launch, exe => File.ReadAllText(exe), 5000, () => { }, libraries == null ? (Func<System.Collections.Generic.IEnumerable<string>>)null
                : () => { asked++; return libraries.Select(l => l == null ? null : Path.Combine(root, l)); });
        }
        string From() => Bundle.From(app);
        bool Follows(string library) => From() == Path.GetFullPath(Item(library));
        void Move(string library, string to) => Directory.Move(Path.Combine(root, library), Path.Combine(root, to));
        string[] Lines() => Bundle.TakeNotes(app).ToArray();
        try
        {
            Make(Item("c"), "TABTAK.exe=1.0"); Put(Item("c"), "Elevation/cell", "x");
            Start(Item("c"));
            check(Follows("c") && Lines().Length == 0, "moved: an install notes the mod's folder");

            // Opened from the folder the mod has now.
            Move("c", "d");
            check(Start(Item("d")) == 0 && Follows("d") && launched == 1 && Bundle.Elevation(app) == Path.Combine(Item("d"), "Elevation"),
                  "moved: the mod's copy points the installed one at its new folder, and the heights are found");
            var lines = Lines();
            check(lines.Length == 1 && lines[0].Contains(Path.GetFullPath(Item("d"))) && Lines().Length == 0, "moved: one line for the log, handed out once");
            string spelled = Item("d") + Path.DirectorySeparatorChar;
            File.WriteAllText(Path.Combine(app, Bundle.FromName), spelled);
            check(Start(Item("d")) == 0 && File.ReadAllText(Path.Combine(app, Bundle.FromName)) == spelled && Lines().Length == 0, "moved: nothing is written for the same folder spelled another way");
            Move("d", "e"); running = true;
            check(Start(Item("e")) == 0 && Follows("e"), "moved: also while TABTAK is open with this version");

            Make(Item("other"), "TABTAK.exe=2.0"); Start(Item("other"));
            check(Follows("e") && asked == 0, "moved: not for a bundle that waits for TABTAK to close");
            running = false;
            Put(Item("other"), "TABTAK.exe", "2.");
            Start(Item("other"));
            check(Follows("e"), "moved: not for a bundle that is not complete");
            Put(Item("other"), "TABTAK.exe", "2.0"); File.WriteAllText(Path.Combine(app, ".previous"), "in the way");
            Start(Item("other"));
            check(Follows("e"), "moved: not for a bundle that could not be installed");
            File.Delete(Path.Combine(app, ".previous"));

            string given = Bundle.Id(Bundle.Read(Item("other")));
            Bundle.MarkBad(app, given); Bundle.MarkBad(app, given);
            check(Start(Item("other")) == 0 && Follows("other"), "moved: a mod with the given up bundle is still where the mod is");
            Bundle.ForgetBad(app);

            File.Delete(Path.Combine(app, Bundle.FromName));
            check(Start(Item("e")) == 0 && From() == null, "moved: an app cut loose from the mod on purpose stays so");

            // The write fails: said, and the start goes on.
            File.WriteAllText(Path.Combine(app, Bundle.FromName), Item("c")); Lines();
            Bundle.Swap = (a, b) => throw new IOException("it is locked");
            bool went = Start(Item("e")) == 0 && launched == 1 && From() == Item("c");
            Bundle.Swap = swap; lines = Lines();
            check(went && lines.Length == 1 && lines[0].Contains("it is locked") && Directory.GetFiles(app, Bundle.FromName + "*").Length == 1,
                  "moved: a failed write is logged, leaves nothing behind and doesn't stop the start");

            // The installed copy looks for a folder that is gone in Steam's libraries.
            File.WriteAllText(Path.Combine(app, Bundle.FromName), Item("e")); libraries = new[] { "none", null, "f" };
            check(Start(app) == null && asked == 0 && Follows("e"), "moved: Steam is not asked while the folder is there");
            Make(Item("x"), "TABTAK.exe=1.0"); libraries = new[] { "x" };
            check(Start(Item("x")) == 0 && asked == 0, "moved: nor by the mod's copy");
            File.WriteAllText(Path.Combine(app, Bundle.FromName), Item("e"));
            Move("e", "f"); libraries = new[] { "none" }; Lines();
            check(Start(app) == null && asked == 1 && From() == Item("e") && Lines().Length == 0, "moved: nothing found: as before, and nothing said");
            libraries = null;
            check(Start(app) == null && From() == Item("e"), "moved: without a lookup: as before");
            libraries = new[] { "none", null, "f", "x" };
            check(Start(app) == null && launched == 0 && Follows("f") && Bundle.Elevation(app) != null && Lines().Length == 1,
                  "moved: found in another library, the first that holds a bundle");
            Move("f", "g"); Make(Item("g"), "TABTAK.exe=3.0"); libraries = new[] { "g", "x" };
            check(Start(app) == 0 && File.ReadAllText(Path.Combine(app, "TABTAK.exe")) == "3.0" && Follows("g"), "moved: a new version there is installed in the same start");
            Move("g", "h"); libraries = new[] { "h" };
            running = true;
            check(Start(app, "--bundle-skip") == null && From() == Path.GetFullPath(Item("g")) && Start(app, "--bundle-try") == null && From() == Path.GetFullPath(Item("g")),
                  "moved: the start words still leave everything alone");
            running = false;
            var fails = new Func<System.Collections.Generic.IEnumerable<string>>(() => throw new UnauthorizedAccessException("no Steam"));
            check(Bundle.Start(app, app, new string[0], () => false, Launch, exe => "", 5000, libraries: fails) == null && From() == Path.GetFullPath(Item("g")),
                  "moved: a lookup that fails changes nothing");
            libraries = new[] { "h" }; asked = 0;
            File.WriteAllText(Path.Combine(app, Bundle.FromName), Path.Combine(root, "gone", "tabtak"));
            check(Start(app) == null && asked == 0, "moved: a folder that was not in a Steam library is not looked for");
        }
        finally
        {
            Bundle.Swap = swap;
            Environment.SetEnvironmentVariable("TABTAK_LOCALAPPDATA", dataWas);
        }
    }

    static void Libraries(Action<bool, string> check)
    {
        const string now = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t\t\"label\"\t\t\"\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"228980\"\t\t\"123\"\n\t\t}\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\Games\"\n\t}\n}\n";
        const string before = "\"LibraryFolders\"\r\n{\r\n\t\"TimeNextStatsReport\"\t\t\"1600000000\"\r\n\t\"ContentStatsID\"\t\t\"-42\"\r\n\t\"1\"\t\t\"D:\\\\SteamLibrary\"\r\n\t\"2\"\t\t\"E:\\\\Spiele\\\\Steam\"\r\n}\r\n";
        check(Bundle.SteamLibraries(now).SequenceEqual(new[] { @"C:\Program Files (x86)\Steam", @"D:\Games" }), "steam: the libraries of today's libraryfolders.vdf, in order");
        check(Bundle.SteamLibraries(before).SequenceEqual(new[] { @"D:\SteamLibrary", @"E:\Spiele\Steam" }), "steam: and of the older one");
        check(Bundle.SteamLibraries("").Count == 0 && Bundle.SteamLibraries(null).Count == 0 && Bundle.SteamLibraries("not a vdf \"path\"").Count == 0, "steam: nothing from anything else");
    }

    static void Notes(Action<bool, string> check)
    {
        const string text = "# Changelog\r\n\r\nIntro - not a bullet.\r\n\r\n## 0.11.0 (not released yet)\r\n\r\nFor mods.\r\n\r\n- **Bold** and `code` with a\r\n  [link](https://example.org/x) on two lines.\r\n- Second.\r\n\r\n## 0.10.0 (2026-01-01)\r\n\r\n- Ten.\r\n\r\n## 0.9.54 (2026-01-01)\r\n\r\n- Old.\r\n";
        var all = WhatsNew.Sections(text);
        check(all.Count == 3 && all[0].Version == "0.11.0" && all[0].Bullets.SequenceEqual(new[] { "Bold and code with a link on two lines.", "Second." }),
              "what's new: sections and bullets, wrapped lines joined and markup removed");
        check(WhatsNew.Since(text, "0.9.54", "0.11.0").Select(s => s.Version).SequenceEqual(new[] { "0.11.0", "0.10.0" })
              && WhatsNew.Since(text, "0.9.9", "0.10.0").Select(s => s.Version).SequenceEqual(new[] { "0.10.0", "0.9.54" }) && WhatsNew.Since(text, "0.11.0", "0.11.0").Count == 0,
              "what's new: the versions after the old one up to this one, compared number by number");
        check(new[] { "", null, "0.11.0" }.All(before => WhatsNew.Page(text, before, "0.11.0").Select(s => s.Version).SequenceEqual(new[] { "0.11.0" }))
              && WhatsNew.Page(text, "0.9.54", "0.11.0").Count == 2, "what's new: with the version before unknown, this version's section only");
        // The tests run from the tests folder.
        string version = Regex.Match(File.ReadAllText("../src/ArmaTakMap.csproj"), "<Version>(.*?)</Version>").Groups[1].Value;
        check(WhatsNew.Sections(File.ReadAllText("../CHANGELOG.md")).Any(s => s.Version == version && s.Bullets.Count > 0), "what's new: CHANGELOG.md has a section for " + version);
    }
}
