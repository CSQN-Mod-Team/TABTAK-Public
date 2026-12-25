using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
            foreach (var bad in new[] { "../outside.txt", "/etc/passwd", "a\\..\\b", "C:/x", ".old/x" })
            {
                File.WriteAllLines(Path.Combine(mod, Bundle.ListName), new[] { new string('0', 64) + "  TABTAK.exe", new string('0', 64) + "  " + bad });
                check(Bundle.Read(mod) == null, "bundle: a list naming " + bad + " is refused");
            }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
