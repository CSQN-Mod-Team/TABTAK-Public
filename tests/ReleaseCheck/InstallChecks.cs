using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ArmaTakMap;
using ArmaTakMap.Plugins;

static partial class Program
{
    /// <summary>Drops files on the map the way Explorer does.</summary>
    static void Drop(params string[] files)
    {
        var data = new DataObject(DataFormats.FileDrop, files);
        var e = new DragEventArgs(data, 0, 200, 200, DragDropEffects.Copy | DragDropEffects.Move, DragDropEffects.None);
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(Control).GetMethod("OnDragEnter", F).Invoke(Map, new object[] { e });
        Check("plugin drop", "the pointer shows that " + string.Join(", ", files.Select(Path.GetFileName)) + " can be dropped", () => e.Effect == DragDropEffects.Copy);
        typeof(Control).GetMethod("OnDragDrop", F).Invoke(Map, new object[] { e });
    }

    static string ZipOf(string file, params (string name, string text)[] entries)
    {
        using (var z = new ZipArchive(File.Create(file), ZipArchiveMode.Create))
            foreach (var (name, text) in entries)
                using (var w = new StreamWriter(z.CreateEntry(name).Open())) w.Write(text);
        return file;
    }

    /// <summary>v0.9.50: a plugin dropped onto TABTAK is installed, or replaces the copy that is there, and stays off until it is turned on.</summary>
    static void InstallChecks()
    {
        const string A = "plugin drop";
        var host = Form.PluginHostForChecks;
        string top = Path.Combine(Path.GetTempPath(), "tabtak-drop-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string dir = Path.Combine(top, "tabtak", "Plugins"), from = Path.Combine(top, "downloads");
        Directory.CreateDirectory(from);
        string store = PluginHost.StoreFile, folderWas = Live.PluginFolder, takWas = Live.TakBuiltIn;
        if (File.Exists(store)) File.Delete(store);
        Live.PluginFolder = dir; Live.TakBuiltIn = "off"; Live.Save();
        Call(Form, "ClosePanel"); Pump(100);
        host.Load(dir);   // the folder does not exist yet, as in a new TABTAK
        Func<string, Plugin> P = id => host.Plugins.FirstOrDefault(x => x.Id == id);
        Func<string, bool> says = t => Map.Side.Items.OfType<TextItem>().Any(i => i.Text.Contains(t));
        Func<string> panel = () => Page + ": " + string.Join(" / ", Map.Side.Items.OfType<TextItem>().Select(i => i.Text).Take(4));
        Func<bool> clean = () => !Directory.Exists(Path.Combine(dir, ".installing"));

        // A plugin that provides things, zipped as a unit would hand it out: INSTALL.txt and Plugins/<id>/ inside.
        string unit = Path.Combine(from, "unit");
        CopyTree(Path.Combine(Repo, "tests", "data", "content-pack"), Path.Combine(unit, "Plugins", "content-pack"));
        Directory.CreateDirectory(Path.Combine(unit, "Plugins", "content-pack", "elevation"));
        File.WriteAllText(Path.Combine(unit, "Plugins", "content-pack", "elevation", "index.json"), "{}");
        File.WriteAllText(Path.Combine(unit, "INSTALL.txt"), "Unzip into the TABTAK folder.");
        string zip1 = Path.Combine(from, "unit-1.0.0.zip"), zip2 = Path.Combine(from, "unit-1.1.0.zip");
        ZipFile.CreateFromDirectory(unit, zip1);
        string json = Path.Combine(unit, "Plugins", "content-pack", "plugin.json");
        File.WriteAllText(json, File.ReadAllText(json).Replace("\"1.0.0\"", "\"1.1.0\""));
        File.WriteAllText(Path.Combine(unit, "Plugins", "content-pack", "new.txt"), "new");
        ZipFile.CreateFromDirectory(unit, zip2);

        Drop(zip1);
        Check(A, "a dropped plugin zip is installed in Plugins\\<id>", () => WaitFor(() => P("content-pack") != null, 8000) && File.Exists(Path.Combine(dir, "content-pack", "certs", "tak.p12")));
        Pump(300);
        Check(A, "only the plugin is copied, not the rest of the zip, and no work folder is left", () => Directory.GetFileSystemEntries(dir).Length == 1 && clean());
        Check(A, "its page opens with what it provides and Turn on (" + panel() + ")", () => Page == "plugin:content-pack" && says("is installed. Press Turn on") && says("A TAK Server account") && PanelButton("Turn on") != null);
        Check(A, "it is off: nothing it provides is used", () => !P("content-pack").On && P("content-pack").Approved == null && PluginPacks.MapDirs.Length == 0);
        CheckPageRender("plugin-dropped");
        Shot("plugin-dropped");
        PanelButton("Turn on").OnClick(); Pump(300);
        Check(A, "Turn on works on it (" + P("content-pack").Status + ")", () => P("content-pack").On && PluginPacks.MapDirs.Length == 1 && !says("is installed."));

        Drop(zip1);
        Check(A, "dropping the same version again changes nothing and leaves it on", () => WaitFor(() => says("already installed"), 8000) && P("content-pack").On && clean());
        File.WriteAllText(Path.Combine(dir, "content-pack", "gone.txt"), "a file the new version lacks");
        host.Load(dir); host.Enable(P("content-pack")); Pump(200);
        Drop(zip2);
        Check(A, "a newer version replaces the one there, all of its files", () => WaitFor(() => P("content-pack")?.Manifest.Version == "1.1.0", 8000)
            && File.Exists(Path.Combine(dir, "content-pack", "new.txt")) && !File.Exists(Path.Combine(dir, "content-pack", "gone.txt")) && host.Plugins.Count == 1);
        Pump(300);
        Check(A, "the update says which version it replaced, and is off until turned on again (" + panel() + ")", () => says("in place of version 1.0.0") && !P("content-pack").On && PluginPacks.MapDirs.Length == 0 && PanelButton("Turn on again") != null && clean());
        PanelButton("Turn on again").OnClick(); Pump(300);
        Check(A, "and goes on again", () => P("content-pack").On);

        // Broken and hostile zips. The plugin that is there stays as it is, and on.
        string print = P("content-pack").Fingerprint;
        string bad = "{\"id\":\"content-pack\",\"name\":\"Test pack\",\"version\":\"9\",\"run\":\"main.py\"}";
        Action<string, string, string> refused = (what, file, why) =>
        {
            Call(Form, "ClosePanel"); Pump(100);
            Drop(file);
            Check(A, what + " is refused with the reason", () => WaitFor(() => Page == "plugins" && says("was not installed") && says(why), 8000));
            Check(A, what + " leaves the installed plugin on and unchanged, and nothing behind", () => P("content-pack").On && PluginHost.Fingerprint(Path.Combine(dir, "content-pack")) == print && clean() && host.Plugins.Count == 1);
        };
        refused("a plugin whose program is missing", ZipOf(Path.Combine(from, "broken.zip"), ("plugin.json", bad)), "is not in the folder");
        Shot("plugin-refused");
        foreach (var (what, name) in new[] { ("a path with ..", "x/../../../evil.txt"), ("a backslash path with ..", "x\\..\\..\\evil.txt"), ("a drive path", "x/C:/evil.txt"), ("an absolute path", "x//evil.txt") })
            refused("a zip with " + what, ZipOf(Path.Combine(from, "evil.zip"), ("x/plugin.json", bad), ("x/main.py", ""), (name, "evil")), "outside its own folder");
        Check(A, "no file was written outside the Plugins folder", () => Directory.GetFiles(top, "evil.txt", SearchOption.AllDirectories).Length == 0 && !File.Exists(Path.Combine(Path.GetTempPath(), "evil.txt")));
        long max = PluginInstall.MaxBytes; PluginInstall.MaxBytes = 1000;
        refused("a plugin that is too large", ZipOf(Path.Combine(from, "large.zip"), ("plugin.json", bad), ("main.py", new string('#', 5000))), "larger than");
        PluginInstall.MaxBytes = max;

        // A plugin with a program, as a folder; then an update while it runs.
        string rings = Path.Combine(from, "my range rings");
        CopyTree(Path.Combine(Repo, "sdk", "examples", "range-rings-py"), rings);
        File.Copy(Path.Combine(Repo, "sdk", "python", "tabtak_plugin.py"), Path.Combine(rings, "tabtak_plugin.py"), true);
        Drop(rings);
        Check(A, "a dropped plugin folder is installed under its id, and not started", () => WaitFor(() => P("range-rings-py") != null, 8000) && P("range-rings-py").Process == null && Directory.Exists(Path.Combine(dir, "range-rings-py")) && Directory.Exists(rings));
        Check(A, "the other plugin stays on", () => P("content-pack").On);
        Pump(300); PanelButton("Turn on").OnClick();
        Check(A, "it runs once turned on", () => WaitFor(() => P("range-rings-py").Connected, 8000));
        var running = P("range-rings-py").Process;
        int pid = running.Id;
        string rj = Path.Combine(rings, "plugin.json");
        File.WriteAllText(rj, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(rj), "\"version\": *\"[^\"]*\"", "\"version\": \"99.0\""));
        Drop(rj);
        Check(A, "dropping its plugin.json updates it, also while it runs", () => WaitFor(() => P("range-rings-py")?.Manifest.Version == "99.0", 10000));
        Check(A, "the old program was stopped and the new one waits for Turn on", () => WaitFor(() => { try { return Process.GetProcessById(pid).HasExited; } catch (ArgumentException) { return true; } }, 4000) && P("range-rings-py").Process == null && !P("range-rings-py").On);

        // What is not a plugin still goes to the import question; both together work.
        Drop(Path.Combine(Repo, "tests", "data", "test_package.zip")); Pump(300);
        Check(A, "a data package still asks how to open it", () => Page == "import-choice");
        Call(Form, "ClosePanel"); Pump(100);
        Drop(Path.Combine(dir, "content-pack")); Pump(500);
        Check(A, "a folder dropped from the Plugins folder itself is left where it is", () => WaitFor(() => says("already in the Plugins folder"), 8000) && P("content-pack").On);
        string second = ZipOf(Path.Combine(from, "second.zip"), ("second/plugin.json", "{\"id\":\"second\",\"name\":\"Second\",\"version\":\"1\",\"run\":\"main.py\"}"), ("second/main.py", ""));
        Drop(second, Path.Combine(Repo, "tests", "data", "test_package.zip"));
        Check(A, "a plugin and a data package dropped together: the plugin is installed and the package asked about", () => WaitFor(() => P("second") != null, 8000) && Page == "import-choice" && Map.Toast.Contains("Second 1 is installed"));
        Call(Form, "ClosePanel"); Pump(100);

        // Which folders count.
        Check(A, "a zip of a whole TABTAK folder gives the plugins in its Plugins folder", () => PluginInstall.Find(ZipOf(Path.Combine(from, "full.zip"), ("TABTAK/TABTAK.exe", ""), ("TABTAK/Plugins/a1/plugin.json", "{}"), ("TABTAK/Plugins/b1/plugin.json", "{}"))).Select(s => s.Root).SequenceEqual(new[] { "TABTAK/Plugins/a1", "TABTAK/Plugins/b1" }));
        Check(A, "the SDK's zip does not install its examples", () => PluginInstall.Find(ZipOf(Path.Combine(from, "sdk.zip"), ("SDK/examples/a1/plugin.json", "{}"), ("SDK/examples/b1/plugin/plugin.json", "{}"))).Count == 0);
        Check(A, "a zip that isn't one is no plugin", () => { var f = Path.Combine(from, "text.zip"); File.WriteAllText(f, "hello"); return PluginInstall.Find(f).Count == 0; });

        // A real plugin zip, named by whoever runs this. Its account is read but never connected.
        string real = Environment.GetEnvironmentVariable("TABTAK_GATE_PLUGIN_ZIP");
        if (!string.IsNullOrEmpty(real))
        {
            int before = host.Plugins.Count;
            Drop(real);
            Check(A, "the plugin in " + Path.GetFileName(real) + " is installed", () => WaitFor(() => host.Plugins.Count > before, 20000));
            Pump(300);
            var p = P(Page.Substring("plugin:".Length));
            Check(A, $"{p.Manifest.Name} {p.Manifest.Version} can be turned on", () => { PanelButton("Turn on").OnClick(); Pump(500); return p.On; });
        }

        foreach (var p in host.Plugins.Where(x => x.Approved != null).ToList()) host.Disable(p);
        Live.PluginFolder = folderWas; Live.TakBuiltIn = takWas; Live.Save();
        host.Load(PluginHost.DefaultFolder(Live));
        if (File.Exists(store)) File.Delete(store);
        Call(Form, "ClosePanel"); Pump(100);
        try { Directory.Delete(top, true); } catch { }
    }
}
