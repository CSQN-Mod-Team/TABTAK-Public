using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using ArmaTakMap;

/// <summary>
/// v0.9.45: the updater. First on made-up TABTAK folders (what is replaced, what is never touched, every way it can
/// fail), then for real: this app downloads and installs a release over itself and goes back.
/// </summary>
static partial class Program
{
    const string Up = "updater";

    static string Sha(string file) { using (var s = SHA256.Create()) using (var f = File.OpenRead(file)) return string.Concat(s.ComputeHash(f).Select(b => b.ToString("x2"))); }

    /// <summary>Every file under a folder with its hash, except the updater's own folders.</summary>
    static string Fingerprint(string dir, params string[] skip) => string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
        .Select(f => f.Substring(dir.Length + 1).Replace('\\', '/')).Where(f => !f.StartsWith("TABTAK-") && !skip.Contains(f)).OrderBy(f => f, StringComparer.Ordinal).Select(f => f + " " + Sha(Path.Combine(dir, f))));

    /// <summary>A tiny program called TABTAK with a version: it answers --version-check with checkCode and ends any other
    /// start with runCode, after runMs.</summary>
    static void FakeExe(string path, string version, int checkCode, int runCode, string name = "TABTAK", int runMs = 0)
    {
        string dir = Path.GetDirectoryName(path); Directory.CreateDirectory(dir);
        var ab = AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName(name) { Version = new Version(version + ".0") }, AssemblyBuilderAccess.Save, dir);
        var mb = ab.DefineDynamicModule(name, Path.GetFileName(path) + ".tmp.exe");
        var tb = mb.DefineType("P", TypeAttributes.Public);
        var m = tb.DefineMethod("Main", MethodAttributes.Public | MethodAttributes.Static, typeof(int), new[] { typeof(string[]) });
        var il = m.GetILGenerator(); var run = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldlen); il.Emit(OpCodes.Conv_I4); il.Emit(OpCodes.Ldc_I4_2); il.Emit(OpCodes.Bne_Un, run);
        il.Emit(OpCodes.Ldc_I4, checkCode); il.Emit(OpCodes.Ret);
        il.MarkLabel(run);
        if (runMs > 0) { il.Emit(OpCodes.Ldc_I4, runMs); il.Emit(OpCodes.Call, typeof(Thread).GetMethod("Sleep", new[] { typeof(int) })); }
        il.Emit(OpCodes.Ldc_I4, runCode); il.Emit(OpCodes.Ret);
        tb.CreateType(); ab.SetEntryPoint(m, PEFileKinds.ConsoleApplication);
        ab.Save(Path.GetFileName(path) + ".tmp.exe");
        // Windows holds on to a program for a moment after it ended.
        for (int i = 0; File.Exists(path); i++) try { File.Delete(path); } catch (UnauthorizedAccessException) when (i < 50) { Thread.Sleep(100); }
        File.Move(path + ".tmp.exe", path);
    }

    static void MakeZip(string zip, params string[] nameAndFileOrText)
    {
        if (File.Exists(zip)) File.Delete(zip);
        using (var fs = File.Create(zip)) using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            for (int i = 0; i < nameAndFileOrText.Length; i += 2)
                using (var o = z.CreateEntry(nameAndFileOrText[i]).Open())
                {
                    var b = nameAndFileOrText[i + 1].StartsWith("@") ? File.ReadAllBytes(nameAndFileOrText[i + 1].Substring(1)) : Encoding.UTF8.GetBytes(nameAndFileOrText[i + 1]);
                    o.Write(b, 0, b.Length);
                }
    }

    /// <summary>A key made for this run. TABTAK is told to trust it, as the real key never leaves its owner's PC.</summary>
    static readonly RSACryptoServiceProvider TestKey = new RSACryptoServiceProvider(3072) { PersistKeyInCsp = false }, OtherKey = new RSACryptoServiceProvider(3072) { PersistKeyInCsp = false };
    static string Pub(RSA k) => Convert.ToBase64String(k.ExportParameters(false).Modulus);
    static string SignJson(string json, string source = null, RSA key = null) => UpdateSign.Put(json, UpdateSign.Sign(UpdateCheck.Parse(json, source), key ?? TestKey));

    static string Fails(Action a) { try { a(); return null; } catch (Exception ex) { return ex.Message; } }

    static void Put(string dir, string rel, string text) { string f = Path.Combine(dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); }

    /// <summary>What users keep beside TABTAK.exe.</summary>
    static void UserFiles(string dir)
    {
        Put(dir, "settings.ini", "Zoom=12\nTakUser=me"); Put(dir, "mymarkers.cot", "<markers/>");
        Put(dir, "Plugins/unit/plugin.json", "{\"id\":\"unit\"}"); Put(dir, "Plugins/unit/certs/map.p12", "key"); Put(dir, "Plugins/unit/tool.dll", "dll");
        Put(dir, "Elevation/altis/DTED/e025/n39.dt2", "dted"); Put(dir, "Iconsets/pack.zip", "icons"); Put(dir, "mapsources/mine.xml", "<map/>");
        Put(dir, "tabtak-tak.p12", "tak"); Put(dir, "tabtak-client.p12", "client"); Put(dir, "plugins-approved.txt", "abc"); Put(dir, "notes.txt", "mine");
        Put(dir, "video/my-clip.mp4", "clip");
    }

    static void UpdaterChecks()
    {
        const string gh = "https://github.com/Roborob1234/TABTAK-Public/releases/download/";
        // ---- what it will download ----
        Check(Up, "only this project's own release for that version may be downloaded, over https", () =>
            UpdateCheck.SafeDownload(gh + "v9.9.9/TABTAK-9.9.9-public.zip", "9.9.9", UpdateCheck.DefaultUrl)
            && !UpdateCheck.SafeDownload(gh + "v9.9.8/TABTAK-9.9.8-public.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload(gh + "v9.9.9/../../../../../evil/x/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload("http://github.com/Roborob1234/TABTAK-Public/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload("https://github.com.example.org/Roborob1234/TABTAK-Public/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload("https://github.com@example.org/Roborob1234/TABTAK-Public/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload("https://github.com/someone/TABTAK-Public/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload(gh + "v9.9.9/TABTAK.exe", "9.9.9", null)
            && !UpdateCheck.SafeDownload("http://127.0.0.1:1/a.zip", "9.9.9", UpdateCheck.DefaultUrl) && UpdateCheck.SafeDownload("http://127.0.0.1:1/a.zip", "9.9.9", "http://127.0.0.1:1/latest.json"));
        const string gh2 = "https://github.com/CSQN-Mod-Team/TABTAK-Public/releases/download/";
        Check(Up, "a release at the repository's new address may be downloaded too, under the same rules", () =>
            UpdateCheck.SafeDownload(gh2 + "v9.9.9/TABTAK-9.9.9-public.zip", "9.9.9", UpdateCheck.DefaultUrl)
            && !UpdateCheck.SafeDownload(gh2 + "v9.9.8/TABTAK-9.9.8-public.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload(gh2 + "v9.9.9/../../../../../evil/x/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload(gh2.Replace("https:", "http:") + "v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload("https://github.com/CSQN-Mod-Team/Other/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload("https://github.com/CSQN-Mod-Team-x/TABTAK-Public/releases/download/v9.9.9/a.zip", "9.9.9", null)
            && !UpdateCheck.SafeDownload(gh2 + "v9.9.9/TABTAK.exe", "9.9.9", null));
        string h64 = new string('a', 64);
        string[] shipped = UpdateSign.Trusted;
        Check(Up, "this TABTAK carries a release key and a spare, both 3072 bits and different", () => shipped.Length == 2 && shipped.Distinct().Count() == 2 && shipped.All(k => Convert.FromBase64String(k).Length == 384));
        UpdateSign.Trusted = new[] { Pub(TestKey) };
        string J0(string down, string size, string sha) => "{\"version\":\"9.9.9\",\"url\":\"https://github.com/x\",\"download\":\"" + down + "\",\"size\":" + size + ",\"sha256\":\"" + sha + "\"}";
        string J(string down, string size, string sha) => SignJson(J0(down, size, sha));
        // ---- signatures ----
        string plain = J0(gh + "v9.9.9/a.zip", "100", h64).Replace("}", ",\"notes\":\"Good things.\"}"), good = SignJson(plain);
        Check(Up, "a release signed with the release key can be installed", () => UpdateCheck.Parse(good).Signed && UpdateCheck.Parse(good).CanInstall);
        Check(Up, "an unsigned release, an empty or a garbled signature can't", () => !UpdateCheck.Parse(plain).CanInstall && !UpdateCheck.Parse(UpdateSign.Put(plain, "")).CanInstall
            && !UpdateCheck.Parse(UpdateSign.Put(plain, "not base64!")).CanInstall && !UpdateCheck.Parse(UpdateSign.Put(plain, Convert.ToBase64String(new byte[384]))).CanInstall && !UpdateCheck.Parse(UpdateSign.Put(plain, Convert.ToBase64String(new byte[10]))).CanInstall);
        Check(Up, "a release signed with another key can't", () => !UpdateCheck.Parse(SignJson(plain, null, OtherKey)).CanInstall);
        Check(Up, "a signed release changed afterwards can't: version, size, SHA-256, page address or notes", () => new[] { new[] { "9.9.9", "9.9.10" }, new[] { "\"size\":100", "\"size\":101" }, new[] { "aaaa\"", "aaab\"" },
            new[] { "github.com/x\"", "github.com/y\"" }, new[] { "Good things", "Bad things" } }.All(c => { string t = good.Replace(c[0], c[1]); var u = UpdateCheck.Parse(t); return t != good && u.HasDownload && !u.Signed && !u.CanInstall; }));
        Check(Up, "an old signed release can't be announced as a newer one", () => { string old = SignJson(plain.Replace("9.9.9", "0.9.1")); return UpdateCheck.Parse(old).CanInstall && !UpdateCheck.IsNewer(UpdateCheck.Parse(old), Settings.AppVersion) && !UpdateCheck.Parse(old.Replace("0.9.1", "9.9.9")).CanInstall; });
        Check(Up, "another program's release signed with the same key can't pass for TABTAK", () => { var u = UpdateCheck.Parse(plain); return !UpdateCheck.Parse(UpdateSign.Put(plain, UpdateSign.Sign(UpdateSign.Text("armatak-dcs-gateway", u.Version, u.Size, u.Sha256) + "url=" + u.Url + "\nnotes=" + u.Notes + "\n", TestKey))).CanInstall; });
        Check(Up, "a release signed with the spare key can be installed", () => { UpdateSign.Trusted = new[] { Pub(TestKey), Pub(OtherKey) }; bool ok = UpdateCheck.Parse(SignJson(plain, null, OtherKey)).CanInstall; UpdateSign.Trusted = new[] { Pub(TestKey) }; return ok; });
        Check(Up, "without any key nothing can be installed", () => { UpdateSign.Trusted = new string[0]; bool no = !UpdateCheck.Parse(good).CanInstall; UpdateSign.Trusted = new[] { Pub(TestKey) }; return no; });
        Check(Up, "the download itself refuses an unsigned release too", () => (Fails(() => Updater.Download(UpdateCheck.Parse(plain), Path.Combine(Path.GetTempPath(), "tabtak-never.zip"), null)) ?? "").Contains("not signed"));
        Check(Up, "Update now needs an address, a size and a SHA-256; without them the page is still offered", () =>
            UpdateCheck.Parse(J(gh + "v9.9.9/a.zip", "100", h64)).CanInstall && !UpdateCheck.Parse(J(gh + "v9.9.9/a.zip", "100", "")).CanInstall
            && !UpdateCheck.Parse(J(gh + "v9.9.9/a.zip", "0", h64)).CanInstall && !UpdateCheck.Parse(J(gh + "v9.9.9/a.zip", "900000000", h64)).CanInstall
            && UpdateCheck.Parse(J(gh2 + "v9.9.9/a.zip", "100", h64)).CanInstall && !UpdateCheck.Parse(J0(gh2 + "v9.9.9/a.zip", "100", h64)).CanInstall
            && !UpdateCheck.Parse(J("https://example.org/a.zip", "100", h64)).CanInstall && UpdateCheck.Parse(J("https://example.org/a.zip", "100", h64)).Url.Length > 0);
        // ---- what it will write ----
        Check(Up, "TABTAK's own files are installed, under the name this copy has", () => Updater.Target("TABTAK.exe", "Map.exe") == "Map.exe" && Updater.Target("TABTAK.exe.config", "Map.exe") == "Map.exe.config"
            && Updater.Target("video/ffmpeg.exe", "T.exe") == Path.Combine("video", "ffmpeg.exe") && Updater.Target("TABTAK-9.9.9-Guide.pdf", "T.exe") != null && Updater.Target("README.md", "T.exe") != null);
        Check(Up, "nothing else ever is: settings, plugins, elevation, icon packs, certificates, paths out of the folder", () => new[] { "settings.ini", "mymarkers.cot", "Plugins/unit/plugin.json", "plugins/a.dll", "Elevation/a.dt2",
            "Iconsets/a.zip", "mapsources/a.xml", "tabtak-tak.p12", "tabtak-client.p12", "plugins-approved.txt", "../TABTAK.exe", "video/../settings.ini", "video/../../a.exe", "video/a/b", "video/..", "video\\..\\a", "C:/a.dll", "/a.dll",
            "a.dll:x", "video/a:b", "video/", "TABTAK.exe\n", "other.exe", "" }.All(n => Updater.Target(n, "TABTAK.exe") == null));

        string root = Path.Combine(Path.GetTempPath(), "tabtak-updater-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string dir = Path.Combine(root, "My TABTAK"), exe = Path.Combine(dir, "TABTAK.exe"), src = Path.Combine(root, "src"), zip = Path.Combine(root, "r.zip");
        Directory.CreateDirectory(dir);
        FakeExe(exe, "9.9.7", 0, 0); FakeExe(Path.Combine(src, "good.exe"), "9.9.8", 0, 0); FakeExe(Path.Combine(src, "crash.exe"), "9.9.8", 0, 7);
        FakeExe(Path.Combine(src, "sick.exe"), "9.9.8", 5, 0); FakeExe(Path.Combine(src, "other.exe"), "9.9.8", 0, 0, "Other");
        UserFiles(dir);
        Put(dir, "TABTAK.exe.config", "old config"); Put(dir, "README.md", "# TABTAK (v9.9.7)"); Put(dir, "THIRD-PARTY-NOTICES.md", "same"); Put(dir, "TABTAK-9.9.7-Guide.pdf", "old guide"); Put(dir, "video/ffmpeg.exe", "old ffmpeg");
        string[] ours = { "TABTAK.exe", "TABTAK.exe.config", "README.md", "THIRD-PARTY-NOTICES.md", "video/ffmpeg.exe", "extra.dll" };
        string user = Fingerprint(dir, ours), all = Fingerprint(dir);
        void Zip(string program, params string[] more) => MakeZip(zip, new[] { "TABTAK.exe", "@" + Path.Combine(src, program), "TABTAK.exe.config", "new config", "README.md", "# TABTAK (v9.9.8)", "THIRD-PARTY-NOTICES.md", "same",
            "TABTAK-9.9.8-Guide.pdf", "new guide", "video/ffmpeg.exe", "new ffmpeg", "extra.dll", "added" }.Concat(more).ToArray());
        bool Clean() => !Directory.Exists(Path.Combine(dir, Updater.WorkName));

        // ---- refused before anything is changed ----
        Zip("other.exe");
        string e1 = Fails(() => Updater.Stage(zip, exe, "9.9.8"));
        Check(Up, "a download that holds another program is refused, and nothing changes", () => (e1 ?? "").Contains("not TABTAK 9.9.8") && Fingerprint(dir) == all && Clean());
        Zip("good.exe");
        string e2 = Fails(() => Updater.Stage(zip, exe, "9.9.9"));
        Check(Up, "a version other than the one announced is refused", () => (e2 ?? "").Contains("not TABTAK 9.9.9") && Fingerprint(dir) == all && Clean());
        Zip("sick.exe");
        string e3 = Fails(() => Updater.Stage(zip, exe, "9.9.8"));
        Check(Up, "a new TABTAK.exe that doesn't run on this PC is refused", () => (e3 ?? "").Contains("does not run on this PC") && Fingerprint(dir) == all && Clean());
        MakeZip(zip, "README.md", "# TABTAK");
        string e4 = Fails(() => Updater.Stage(zip, exe, "9.9.8"));
        File.WriteAllText(zip, "not a zip");
        string e5 = Fails(() => Updater.Stage(zip, exe, "9.9.8"));
        Check(Up, "a download without TABTAK.exe, or that isn't a zip, is refused", () => (e4 ?? "").Contains("no TABTAK.exe") && e5 != null && Fingerprint(dir) == all && Clean());

        // ---- a good update, with a zip that also tries to write user files ----
        Zip("good.exe", "settings.ini", "Zoom=1", "Plugins/unit/plugin.json", "{}", "../outside.txt", "x", "tabtak-tak.p12", "x");
        var files = Updater.Stage(zip, exe, "9.9.8");
        Check(Up, "unpacking changes nothing that is installed", () => Fingerprint(dir) == all);
        Updater.Apply(exe, files, "9.9.7");
        Check(Up, "the update puts the new files in place", () => AssemblyName.GetAssemblyName(exe).Version.ToString() == "9.9.8.0" && File.ReadAllText(Path.Combine(dir, "TABTAK.exe.config")) == "new config"
            && File.ReadAllText(Path.Combine(dir, "video", "ffmpeg.exe")) == "new ffmpeg" && File.Exists(Path.Combine(dir, "extra.dll")) && File.Exists(Path.Combine(dir, "TABTAK-9.9.8-Guide.pdf")) && !File.Exists(Path.Combine(dir, "TABTAK-9.9.7-Guide.pdf")));
        Check(Up, "settings, markers, plugins, elevation, icon packs, maps and certificates are byte for byte the same, whatever the zip held", () => Fingerprint(dir, ours) == user && !File.Exists(Path.Combine(root, "outside.txt")) && Clean());
        Check(Up, "the version before is kept in TABTAK-previous", () => Updater.PreviousVersion(exe) == "9.9.7" && !File.Exists(Path.Combine(dir, Updater.PreviousName, "THIRD-PARTY-NOTICES.md")));
        Updater.GoBack(exe);
        Check(Up, "Go back restores every file and removes what the update added", () => Fingerprint(dir) == all && File.ReadAllText(Path.Combine(dir, "TABTAK-9.9.7-Guide.pdf")) == "old guide" && !File.Exists(Path.Combine(dir, "TABTAK-9.9.8-Guide.pdf"))
            && Updater.PreviousVersion(exe) == null && !Directory.Exists(Path.Combine(dir, Updater.PreviousName)) && Clean());

        // ---- an update that breaks half way ----
        Zip("good.exe");
        files = Updater.Stage(zip, exe, "9.9.8");
        File.Delete(Path.Combine(dir, Updater.WorkName, "new", "TABTAK.exe"));
        Directory.CreateDirectory(Path.Combine(dir, Updater.WorkName, "new", "TABTAK.exe"));
        string e6 = Fails(() => Updater.Apply(exe, files, "9.9.7"));
        Check(Up, "an update that fails half way is undone completely", () => e6 != null && Fingerprint(dir) == all && File.Exists(Path.Combine(dir, "TABTAK-9.9.7-Guide.pdf")) && !File.Exists(Path.Combine(dir, "TABTAK-9.9.8-Guide.pdf")) && Updater.PreviousVersion(exe) == null);
        if (Directory.Exists(Path.Combine(dir, Updater.WorkName))) Directory.Delete(Path.Combine(dir, Updater.WorkName), true);

        // ---- a new version that ends as soon as it opens ----
        Settings.TakeStartupNote();
        Zip("crash.exe");
        Updater.Apply(exe, Updater.Stage(zip, exe, "9.9.8"), "9.9.7");
        bool stayed = Updater.Restart(exe, "", "9.9.8", "9.9.7", true);
        string note = Settings.TakeStartupNote() ?? "";
        Check(Up, "a new version that crashes at its first start is taken out again, and the old one says so", () => !stayed && AssemblyName.GetAssemblyName(exe).Version.ToString() == "9.9.7.0" && Fingerprint(dir) == all
            && note.Contains("TABTAK 9.9.8 did not start") && note.Contains("9.9.7 was put back"));
        // ---- while the program runs, as it does when you press Update now ----
        FakeExe(exe, "9.9.7", 0, 0, runMs: 20000);
        string running = Fingerprint(dir);
        using (var p = Process.Start(new ProcessStartInfo(Path.DirectorySeparatorChar == '\\' ? exe : "mono", Path.DirectorySeparatorChar == '\\' ? "" : "\"" + exe + "\"") { UseShellExecute = false }))
        {
            Thread.Sleep(1500);
            Zip("good.exe");
            string e7 = Fails(() => Updater.Apply(exe, Updater.Stage(zip, exe, "9.9.8"), "9.9.7"));
            Check(Up, "TABTAK.exe is replaced while it runs, and keeps running", () => e7 == null && !p.HasExited && AssemblyName.GetAssemblyName(exe).Version.ToString() == "9.9.8.0" && Updater.PreviousVersion(exe) == "9.9.7");
            string e8 = Fails(() => Updater.GoBack(exe));
            Check(Up, "and put back while it runs", () => e8 == null && !p.HasExited && Fingerprint(dir) == running);
            try { p.Kill(); p.WaitForExit(5000); } catch { }
        }
        // A file another program holds open: Windows refuses to move it, so the whole update is undone.
        if (Path.DirectorySeparatorChar == '\\')
            using (File.Open(Path.Combine(dir, "video", "ffmpeg.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string e9 = Fails(() => Updater.Apply(exe, Updater.Stage(zip, exe, "9.9.8"), "9.9.7"));
                Check(Up, "a locked file stops the update and everything is put back", () => e9 != null && Fingerprint(dir) == running && Updater.PreviousVersion(exe) == null);
            }
        // ---- somebody else's README, and a hand-edited list ----
        Put(dir, "README.md", "# My mods folder");
        Zip("good.exe");
        Updater.Apply(exe, Updater.Stage(zip, exe, "9.9.8"), "9.9.7");
        Check(Up, "a README.md that isn't TABTAK's is left alone", () => File.ReadAllText(Path.Combine(dir, "README.md")) == "# My mods folder");
        File.AppendAllText(Path.Combine(dir, Updater.PreviousName, "files.txt"), "new settings.ini\nnew ../r.zip\nnew Plugins/unit/plugin.json\n");
        Updater.GoBack(exe);
        Check(Up, "Go back never moves a file the updater couldn't have written", () => File.Exists(Path.Combine(dir, "settings.ini")) && File.Exists(zip) && Fingerprint(dir, ours) == user);
        Check(Up, "start options are passed on as they were", () => Updater.Quote(new[] { "--imagery", "C:\\My Maps\\", "a\"b", "" }) == "--imagery \"C:\\My Maps\\\\\" \"a\\\"b\" \"\"");
        try { Directory.Delete(root, true); } catch { }

        if (Form != null) UpdateInAppChecks();
        UpdateSign.Trusted = shipped;
    }

    /// <summary>The Updates page installs a release over the running app. TABTAK_GATE_NEXT is this TABTAK built as 9.9.9.</summary>
    static void UpdateInAppChecks()
    {
        string next = GateNext;
        Check(Up, "the next version to update to was built (TABTAK_GATE_NEXT)", () => File.Exists(next ?? ""));
        if (!File.Exists(next ?? "")) return;
        string exe = Settings.ExePath, dir = Settings.ExeDir, root = Path.Combine(Path.GetTempPath(), "tabtak-inapp-" + Guid.NewGuid().ToString("N").Substring(0, 8)), zip = Path.Combine(root, "TABTAK-9.9.9-public.zip");
        Directory.CreateDirectory(root);
        MakeZip(zip, "TABTAK.exe", "@" + next, "TABTAK.exe.config", File.ReadAllText(next + ".config"), "README.md", "# TABTAK (v9.9.9)", "video/ffmpeg-LICENSE.txt", "licence", "Plugins/x/plugin.json", "{}");
        byte[] release = File.ReadAllBytes(zip), served = release; string sha = Sha(zip);
        int port; { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
        string answer = SignJson("{\"version\":\"9.9.9\",\"url\":\"https://github.com/Roborob1234/TABTAK-Public/releases\",\"notes\":\"Stand-in release.\",\"download\":\"http://127.0.0.1:" + port + "/TABTAK-9.9.9-public.zip\",\"size\":" + release.Length + ",\"sha256\":\"" + sha + "\"}", "http://127.0.0.1:" + port + "/latest.json"), signed = answer;
        var http = new HttpListener(); http.Prefixes.Add("http://127.0.0.1:" + port + "/"); http.Start();
        new Thread(() =>
        {
            try
            {
                while (http.IsListening)
                {
                    var ctx = http.GetContext();
                    var b = ctx.Request.Url.AbsolutePath.EndsWith(".zip") ? served : Encoding.UTF8.GetBytes(answer);
                    ctx.Response.OutputStream.Write(b, 0, b.Length); ctx.Response.Close();
                }
            }
            catch { }
        }) { IsBackground = true }.Start();
        string savedUrl = Cfg.UpdateUrl; Cfg.UpdateUrl = "http://127.0.0.1:" + port + "/latest.json";
        Put(dir, "Plugins-check/unit/plugin.json", "{}");
        string mine = Path.Combine(dir, "Plugins", "updatecheck", "plugin.json"); Put(dir, "Plugins/updatecheck/plugin.json", "{\"id\":\"updatecheck\"}");
        string markers = Path.Combine(Settings.UserDir, "mymarkers.cot"), markersBefore = File.Exists(markers) ? Sha(markers) : "";
        string exeBefore = Sha(exe);
        bool Says(string t) => Map.Side.Items.OfType<TextItem>().Any(i => i.Text.Contains(t));
        bool Done() => WaitFor(() => !(bool)Field(Form, "_installing"), 60000);

        // Somebody got into the GitHub account and lists a release of their own: right size and SHA-256, but no key.
        answer = signed.Replace("Stand-in release.", "Get it from example.org.");
        Map.Toast = null; ShowPageNow("update"); Tap(PanelButton("Check now").Rect);
        WaitFor(() => !(bool)Field(Form, "_updateChecking"), 5000); Pump(200);
        Check(Up, "a release that isn't signed is not offered: no Update now, a warning, and none of its notes", () => !Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text.StartsWith("Update now")) && Says("it isn't signed") && Says("Don't install it by hand") && !Says("example.org") && (Map.Toast ?? "").Contains("isn't signed"));
        Call(Form, "InstallUpdate"); Pump(300);
        Check(Up, "and can't be installed any other way", () => !(bool)Field(Form, "_installing") && Sha(exe) == exeBefore);
        CheckPageRender("update-unsigned"); Shot("update-unsigned");

        answer = signed;
        Map.Toast = null; ShowPageNow("update"); Tap(PanelButton("Check now").Rect);
        WaitFor(() => !(bool)Field(Form, "_updateChecking"), 5000); Pump(200);
        Check(Up, "the Updates page offers Update now with the size, and still the download page", () => PanelButton("Update now (") != null && PanelButton("Open the download page") != null && Says("plugins are not touched"));
        CheckPageRender("update-now"); Shot("update-now");

        served = release.Select((b, i) => i == release.Length / 2 ? (byte)(b ^ 1) : b).ToArray();
        Tap(PanelButton("Update now").Rect); Done(); Pump(200);
        Check(Up, "a download that was changed is refused and nothing is installed", () => Says("The update was not installed") && Says("SHA-256") && Sha(exe) == exeBefore && !Directory.Exists(Path.Combine(dir, Updater.WorkName)) && !File.Exists(Path.Combine(Settings.UserDir, "update.zip")));
        CheckPageRender("update-refused");
        served = release.Take(release.Length / 2).ToArray();
        Tap(PanelButton("Update now").Rect); Done(); Pump(200);
        Check(Up, "a download that stops early is refused", () => Says("stopped early") && Sha(exe) == exeBefore);

        served = release;
        Tap(PanelButton("Update now").Rect); Done(); Pump(200);
        Check(Up, "Update now installs the release over the running TABTAK", () => Sha(exe) == Sha(next) && Says("TABTAK 9.9.9 is installed") && PanelButton("Restart TABTAK now") != null && !Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text.StartsWith("Update now")));
        Check(Up, "plugins and markers are as they were, and a copy of the settings was made first", () => File.ReadAllText(mine) == "{\"id\":\"updatecheck\"}" && !Directory.Exists(Path.Combine(dir, "Plugins", "x")) && (File.Exists(markers) ? Sha(markers) : "") == markersBefore
            && File.Exists(Path.Combine(Settings.UserDir, "before-update", Path.GetFileName(Cfg.Path))));
        CheckPageRender("update-installed"); Shot("update-installed");

        // The installed copy starts as its own program, with this folder's settings on other ports, and says it is up.
        string run = Path.Combine(root, "run"), runExe = Path.Combine(run, "TABTAK.exe"); Directory.CreateDirectory(run);
        File.Copy(exe, runExe); File.Copy(exe + ".config", runExe + ".config");
        File.WriteAllText(Path.Combine(run, "settings.ini"), "SelfPort=" + (SelfPort + 700) + "\nTeamPort=" + (TeamPort + 700) + "\nChatPort=" + (ArmaTakChatPort + 700) + "\nUpdateCheck=false\nMapSync=false\nTakServer=false\nTakBuiltIn=off\n");
        Process started = null; int starts = 0;
        bool stayed = Updater.Restart(runExe, "", "9.9.9", Settings.AppVersion, true, (e, a) =>
        {
            starts++; bool win = Path.DirectorySeparatorChar == '\\';
            started = Process.Start(new ProcessStartInfo(win ? e : "mono", win ? a : "\"" + e + "\" " + a) { UseShellExecute = false });
            return Process.GetProcessById(started.Id);
        });
        bool alive = started != null && !started.HasExited;
        Check(Up, "the new version starts, opens its window and reports that it is up", () => stayed && starts == 1 && alive);
        try { started.Kill(); started.WaitForExit(5000); } catch { }

        // The app is still the old version until it restarts: put it back for the rest of the checks.
        SetField(Form, "_installed", null); ShowPageNow("update");
        Check(Up, "the page offers to go back to the version before", () => PanelButton("Go back to " + Settings.AppVersion) != null);
        CheckPageRender("update-goback"); Shot("update-goback");
        Tap(PanelButton("Go back to").Rect); Pump(200);
        Check(Up, "going back asks once more", () => PanelButton("Tap again to go back to") != null && Sha(exe) == Sha(next));
        Tap(PanelButton("Tap again").Rect); Pump(200);
        Check(Up, "and puts the old TABTAK back", () => Sha(exe) == exeBefore && PanelButton("Restart TABTAK now") != null && File.Exists(mine));
        SetField(Form, "_installed", null); SetField(Form, "_update", null);
        http.Stop(); Cfg.UpdateUrl = savedUrl; Cfg.Save();
        try { Directory.Delete(Path.Combine(dir, "Plugins", "updatecheck"), true); Directory.Delete(Path.Combine(dir, "Plugins-check"), true); Directory.Delete(root, true); } catch { }
        Call(Form, "ClosePanel"); Pump(200); Map.Toast = null;
    }

    static void SetField(object o, string name, object value) => o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(o, value);
}
