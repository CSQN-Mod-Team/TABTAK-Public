using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.45: installs a new TABTAK over this one when you press Update now.
    ///
    /// Only TABTAK's own files are ever written (Target below says which). Settings, markers, map sources, Plugins,
    /// Iconsets, Elevation, certificates and everything else beside TABTAK.exe are left as they are, whatever a
    /// download contains.
    ///
    /// 1. Download: https, from this project's GitHub releases only, and it must have the size and SHA-256 that
    ///    latest.json gives.
    /// 2. Stage: the files are unpacked to TABTAK-update beside TABTAK.exe, and the new TABTAK.exe is started once
    ///    with --version-check to see that it runs on this PC and is the version announced.
    /// 3. Apply: each old file is moved to TABTAK-previous and the new one takes its place, TABTAK.exe last (Windows
    ///    lets a running program be renamed). If any step fails, every step is undone.
    /// 4. Restart: the old TABTAK waits for the new one to say it is up, and puts the old files back when it crashes.
    /// TABTAK-previous stays, for Go back.
    /// </summary>
    public static class Updater
    {
        public const string WorkName = "TABTAK-update", PreviousName = "TABTAK-previous";
        const string ReleaseRoot = "/Roborob1234/TABTAK-Public/releases/download/";
        const string ListName = "files.txt";
        public const long MaxBytes = 200L * 1024 * 1024;

        // ---------- what may be downloaded and written ----------

        /// <summary>A zip of this project's GitHub release for that version. A test address on this PC is allowed only
        /// when the version file came from this PC too.</summary>
        public static bool SafeDownload(string url, string version, string source)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || !u.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
            if (u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0 && u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                return u.AbsolutePath.StartsWith(ReleaseRoot + "v" + version + "/", StringComparison.OrdinalIgnoreCase);
            return u.Scheme == Uri.UriSchemeHttp && u.IsLoopback && Uri.TryCreate(source ?? "", UriKind.Absolute, out var s) && s.Scheme == Uri.UriSchemeHttp && s.IsLoopback;
        }

        /// <summary>Where a file in the release zip goes, relative to TABTAK's folder, or null for a file the updater
        /// doesn't install. exeName is what this TABTAK.exe is called, so a renamed copy stays where it is.</summary>
        public static string Target(string entry, string exeName)
        {
            string e = (entry ?? "").Replace('\\', '/');
            if (e.Equals("TABTAK.exe", StringComparison.OrdinalIgnoreCase)) return exeName;
            if (e.Equals("TABTAK.exe.config", StringComparison.OrdinalIgnoreCase)) return exeName + ".config";
            if (e == "README.md" || e == "THIRD-PARTY-NOTICES.md") return e;
            if (Regex.IsMatch(e, @"^TABTAK-[0-9.]+-Guide\.pdf\z")) return e;
            if (Regex.IsMatch(e, @"^[A-Za-z0-9_][A-Za-z0-9_.\-]*\.dll\z")) return e;
            if (Regex.IsMatch(e, @"^video/[A-Za-z0-9_][A-Za-z0-9_.\-]*[A-Za-z0-9_]\z")) return Path.Combine("video", e.Substring(6));
            return null;
        }

        /// <summary>Text and guides: the update goes on without them when one can't be replaced (open in a reader).</summary>
        static bool IsDocument(string rel) => rel.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        /// <summary>A README.md that isn't TABTAK's (TABTAK.exe kept in a shared folder) is not ours to replace.</summary>
        static bool NotOurs(string rel, string path)
        {
            if (rel != "README.md" || !File.Exists(path)) return false;
            return !(File.ReadLines(path).FirstOrDefault() ?? "").StartsWith("# TABTAK", StringComparison.Ordinal);
        }

        // ---------- download ----------

        /// <summary>Downloads the release to a file and checks its size and SHA-256. Throws, and leaves no file, when
        /// anything is off.</summary>
        public static void Download(UpdateInfo u, string toFile, Action<int> percent)
        {
            if (!u.CanInstall) throw new InvalidOperationException("this version has no download TABTAK can check");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Directory.CreateDirectory(Path.GetDirectoryName(toFile));
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(u.Download);
                req.UserAgent = "TABTAK/" + Settings.AppVersion + " (update)";
                req.Timeout = 30000; req.ReadWriteTimeout = 30000;
                string got;
                using (var resp = req.GetResponse())
                {
                    if (resp.ResponseUri.Scheme != Uri.UriSchemeHttps && !resp.ResponseUri.IsLoopback) throw new InvalidDataException("the download was sent to an address that isn't https");
                    using (var s = resp.GetResponseStream())
                    using (var f = File.Create(toFile))
                    using (var sha = SHA256.Create())
                    {
                        var buf = new byte[65536]; int n; long total = 0;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > u.Size) throw new InvalidDataException("the download is bigger than it should be");
                            f.Write(buf, 0, n); sha.TransformBlock(buf, 0, n, null, 0);
                            percent?.Invoke((int)(total * 100 / u.Size));
                        }
                        if (total != u.Size) throw new InvalidDataException("the download stopped early");
                        sha.TransformFinalBlock(buf, 0, 0);
                        got = string.Concat(sha.Hash.Select(b => b.ToString("x2")));
                    }
                }
                if (!got.Equals(u.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("the download is not the released file (its SHA-256 is different)");
            }
            catch { TryDelete(toFile); throw; }
        }

        // ---------- stage ----------

        /// <summary>Unpacks TABTAK's own files to TABTAK-update beside the program and checks the new TABTAK.exe.
        /// Nothing installed is touched. Returns the files, relative to TABTAK's folder.</summary>
        public static List<string> Stage(string zip, string exe, string version, Func<string, string, int> run = null)
        {
            string dir = Path.GetDirectoryName(exe), exeName = Path.GetFileName(exe), staged = Path.Combine(dir, WorkName, "new");
            CleanUp(exe);
            var files = new List<string>();
            try
            {
                Directory.CreateDirectory(staged);
                long total = 0;
                using (var fs = File.OpenRead(zip))
                using (var z = new ZipArchive(fs, ZipArchiveMode.Read))
                    foreach (var en in z.Entries)
                    {
                        string rel = Target(en.FullName, exeName);
                        if (rel == null) { if (!en.FullName.EndsWith("/")) AppLog.Info("Update: " + en.FullName + " is not one of TABTAK's own files, left out."); continue; }
                        if (files.Contains(rel, StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException(en.FullName + " is in the download twice");
                        string to = Path.Combine(staged, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        using (var i = en.Open())
                        using (var o = File.Create(to))
                        {
                            var buf = new byte[65536]; int n;
                            while ((n = i.Read(buf, 0, buf.Length)) > 0)
                            {
                                if ((total += n) > 2 * MaxBytes) throw new InvalidDataException("the download unpacks to too much");
                                o.Write(buf, 0, n);
                            }
                        }
                        files.Add(rel);
                    }
                string newExe = Path.Combine(staged, exeName);
                if (!files.Contains(exeName)) throw new InvalidDataException("the download has no TABTAK.exe");
                var name = AssemblyName.GetAssemblyName(newExe);
                if (name.Name != "TABTAK" || UpdateCheck.Compare(name.Version.ToString(), version) != 0)
                    throw new InvalidDataException("the download holds " + name.Name + " " + name.Version + ", not TABTAK " + version);
                int code = (run ?? RunAndWait)(newExe, "--version-check " + version);
                if (code != 0) throw new InvalidDataException("the new TABTAK.exe does not run on this PC (code " + code + ")");
                return files;
            }
            catch { CleanUp(exe); throw; }
        }

        /// <summary>Under Mono (the release check) a program is started through mono; on Windows by itself.</summary>
        static ProcessStartInfo StartInfo(string exe, string args)
        {
            bool win = Path.DirectorySeparatorChar == '\\';
            return new ProcessStartInfo(win ? exe : "mono", win ? args : "\"" + exe + "\" " + args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        }

        static int RunAndWait(string exe, string args)
        {
            using (var p = Process.Start(StartInfo(exe, args)))
            {
                if (p.WaitForExit(60000)) return p.ExitCode;
                try { p.Kill(); } catch { }
                throw new TimeoutException("the new TABTAK.exe did not answer");
            }
        }

        // ---------- apply, undo, go back ----------

        /// <summary>Moves files and remembers each move, so all of them can be undone.</summary>
        sealed class Moves
        {
            readonly List<KeyValuePair<string, string>> _done = new List<KeyValuePair<string, string>>();
            public void Move(string from, string to)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                MoveWithRetry(from, to);
                _done.Add(new KeyValuePair<string, string>(from, to));
            }
            public void Undo(int keep = 0)
            {
                while (_done.Count > keep)
                {
                    var m = _done[_done.Count - 1]; _done.RemoveAt(_done.Count - 1);
                    try { MoveWithRetry(m.Value, m.Key); }
                    catch (Exception ex) { AppLog.Error("Update: could not move " + m.Value + " back to " + m.Key, ex); }
                }
            }
            public int Count => _done.Count;
        }

        /// <summary>Virus scanners hold new files open for a moment, so a refused move is tried again for a second.</summary>
        static void MoveWithRetry(string from, string to)
        {
            for (int i = 0; ; i++)
                try { File.Move(from, to); return; }
                catch (Exception ex) when (i < 5 && File.Exists(from) && !File.Exists(to) && (ex is IOException || ex is UnauthorizedAccessException)) { Thread.Sleep(200); }
        }

        /// <summary>Puts the staged files in place. On any error everything is put back and the error is thrown.</summary>
        public static void Apply(string exe, List<string> files, string oldVersion)
        {
            string dir = Path.GetDirectoryName(exe), exeName = Path.GetFileName(exe);
            string staged = Path.Combine(dir, WorkName, "new"), prev = Path.Combine(dir, PreviousName);
            var moves = new Moves(); var list = new List<string> { "version " + oldVersion };
            try
            {
                ForgetPrevious(exe);
                // The program goes last: until then a PC that loses power still starts the old TABTAK.
                foreach (string rel in files.OrderBy(f => f == exeName ? 1 : 0))
                {
                    string at = Path.Combine(dir, rel), from = Path.Combine(staged, rel);
                    if (NotOurs(rel, at) || (File.Exists(at) && Same(at, from))) continue;
                    int before = moves.Count; bool had = File.Exists(at);
                    try
                    {
                        if (had) moves.Move(at, Path.Combine(prev, rel));
                        moves.Move(from, at);
                        list.Add((had ? "old " : "new ") + rel);
                    }
                    catch (Exception ex) when (IsDocument(rel)) { moves.Undo(before); AppLog.Error("Update: " + rel + " was not replaced", ex); }
                }
                string guide = "TABTAK-" + oldVersion + "-Guide.pdf";
                if (!files.Contains(guide) && files.Any(f => f.EndsWith("-Guide.pdf")) && File.Exists(Path.Combine(dir, guide)))
                    try { moves.Move(Path.Combine(dir, guide), Path.Combine(prev, guide)); list.Add("old " + guide); }
                    catch (Exception ex) { AppLog.Error("Update: " + guide + " was not put away", ex); }
                Directory.CreateDirectory(prev);
                File.WriteAllLines(Path.Combine(prev, ListName), list, new UTF8Encoding(false));
            }
            catch
            {
                moves.Undo();
                TryDelete(Path.Combine(prev, ListName));
                RemoveEmpty(prev);
                CleanUp(exe);
                throw;
            }
            CleanUp(exe);
        }

        static string[] ReadPrevious(string exe)
        {
            try { string f = Path.Combine(Path.GetDirectoryName(exe), PreviousName, ListName); return File.Exists(f) ? File.ReadAllLines(f) : new string[0]; }
            catch { return new string[0]; }
        }

        /// <summary>The version Go back would restore, or null.</summary>
        public static string PreviousVersion(string exe)
        {
            var l = ReadPrevious(exe);
            return l.Length > 1 && l[0].StartsWith("version ") && File.Exists(Path.Combine(Path.GetDirectoryName(exe), PreviousName, Path.GetFileName(exe))) ? l[0].Substring(8) : null;
        }

        /// <summary>The files an update put away or added, as listed in TABTAK-previous. Only names the updater could
        /// have written itself are accepted.</summary>
        static IEnumerable<KeyValuePair<bool, string>> PreviousFiles(string exe)
        {
            string exeName = Path.GetFileName(exe);
            foreach (string line in ReadPrevious(exe).Skip(1))
            {
                if (line.Length < 5 || !(line.StartsWith("old ") || line.StartsWith("new "))) continue;
                string rel = line.Substring(4);
                if (rel == exeName || rel == exeName + ".config" || Target(rel, exeName) == rel) yield return new KeyValuePair<bool, string>(line[0] == 'o', rel);
            }
        }

        /// <summary>Puts the version before the last update back (that TABTAK runs from the next start). All or nothing.</summary>
        public static void GoBack(string exe)
        {
            string dir = Path.GetDirectoryName(exe), exeName = Path.GetFileName(exe);
            string prev = Path.Combine(dir, PreviousName), undone = Path.Combine(dir, WorkName, "undone");
            if (PreviousVersion(exe) == null) throw new InvalidOperationException("there is no earlier version to go back to");
            var list = PreviousFiles(exe).OrderBy(f => f.Value == exeName ? 1 : 0).ToList();
            CleanUp(exe);
            // A file of an earlier update that is still in use can't be cleaned up, so each go gets its own folder.
            undone = Path.Combine(undone, DateTime.UtcNow.Ticks.ToString());
            var moves = new Moves();
            try
            {
                foreach (var f in list)
                {
                    string at = Path.Combine(dir, f.Value), old = Path.Combine(prev, f.Value);
                    if (f.Key && !File.Exists(old)) { if (IsDocument(f.Value)) continue; throw new FileNotFoundException(old + " is missing"); }
                    int before = moves.Count;
                    try
                    {
                        if (File.Exists(at)) moves.Move(at, Path.Combine(undone, f.Value));
                        if (f.Key) moves.Move(old, at);
                    }
                    catch (Exception) when (IsDocument(f.Value)) { moves.Undo(before); }
                }
            }
            catch { moves.Undo(); throw; }
            TryDelete(Path.Combine(prev, ListName));
            RemoveEmpty(prev);
            CleanUp(exe);
        }

        /// <summary>Deletes what the update before this one put away: the listed files only, never anything else in there.</summary>
        static void ForgetPrevious(string exe)
        {
            string prev = Path.Combine(Path.GetDirectoryName(exe), PreviousName);
            foreach (var f in PreviousFiles(exe).ToList()) if (File.Exists(Path.Combine(prev, f.Value))) File.Delete(Path.Combine(prev, f.Value));
            TryDelete(Path.Combine(prev, ListName));
            RemoveEmpty(prev);
        }

        /// <summary>Removes the updater's own work folder. Files still in use stay until the next start.</summary>
        public static void CleanUp(string exe)
        {
            string work = Path.Combine(Path.GetDirectoryName(exe), WorkName);
            foreach (string sub in new[] { "new", "undone" })
            {
                string d = Path.Combine(work, sub);
                if (!Directory.Exists(d)) continue;
                try { foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) TryDelete(f); } catch { }
                RemoveEmpty(d);
            }
            RemoveEmpty(work);
        }

        static void RemoveEmpty(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (string d in Directory.GetDirectories(dir)) RemoveEmpty(d);
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch { }
        }

        static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }

        static bool Same(string a, string b)
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            using (var sha = SHA256.Create())
            using (var x = File.OpenRead(a))
            using (var y = File.OpenRead(b))
                return sha.ComputeHash(x).SequenceEqual(sha.ComputeHash(y));
        }

        /// <summary>A copy of the small files that hold your settings and markers, in before-update, made before every
        /// update. The updater never writes the originals; this is for the unlikely case a new version spoils them.</summary>
        public static void CopySettings(string settingsFile, string userDir)
        {
            string to = Path.Combine(userDir, "before-update");
            Directory.CreateDirectory(to);
            foreach (string f in new[] { settingsFile, Path.Combine(userDir, "mymarkers.cot"), Path.Combine(userDir, "mission-items.txt"), Path.Combine(userDir, "plugins", "enabled.txt") })
                if (File.Exists(f)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        }

        // ---------- restart ----------

        static string UpFile(string exe) => Path.Combine(Path.GetDirectoryName(exe), WorkName, "up.txt");

        /// <summary>The new TABTAK, started with --updated, says it is up (5 s after its window opened, or on a normal close).</summary>
        public static void SayUp(string exe)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(UpFile(exe))); File.WriteAllText(UpFile(exe), Settings.AppVersion); } catch { }
        }

        /// <summary>
        /// Run by the old TABTAK after its window has closed. Starts the installed version and waits until it is up. If
        /// that one ends without ever being up, the old files are put back and the old version starts again, with a note.
        /// Returns true when the new version stayed.
        /// </summary>
        public static bool Restart(string exe, string args, string newVersion, string oldVersion, bool watch, Func<string, string, Process> start = null, int waitMs = 60000)
        {
            start = start ?? ((e, a) => Process.Start(StartInfo(e, a)));
            TryDelete(UpFile(exe));
            string why = null;
            try
            {
                using (var p = start(exe, (watch ? "--updated " : "") + args))
                {
                    if (!watch) return true;
                    var until = DateTime.UtcNow.AddMilliseconds(waitMs);
                    while (DateTime.UtcNow < until)
                    {
                        bool ended = p.WaitForExit(200);
                        if (File.Exists(UpFile(exe))) { TryDelete(UpFile(exe)); RemoveEmpty(Path.GetDirectoryName(UpFile(exe))); return true; }
                        if (ended) { why = "it closed with code " + p.ExitCode; break; }
                    }
                    if (why == null) return true;   // still running, only slow to open
                }
            }
            catch (Exception ex) { why = ex.Message; }
            try { GoBack(exe); }
            catch (Exception ex)
            {
                Settings.AddStartupNote("TABTAK " + newVersion + " did not start (" + why + "), and the old version could not be put back (" + ex.Message + "). It is in the folder " + PreviousName + ".");
                return false;
            }
            Settings.AddStartupNote("TABTAK " + newVersion + " did not start (" + why + "), so TABTAK " + oldVersion + " was put back. Your settings and plugins are as they were.");
            try { using (start(exe, args)) { } } catch { }
            return false;
        }

        /// <summary>Command line words back into one string, quoted the way Windows splits them.</summary>
        public static string Quote(IEnumerable<string> args) =>
            string.Join(" ", args.Select(a => a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 ? a
                : "\"" + Regex.Replace(Regex.Replace(a, @"(\\*)""", "$1$1\\\""), @"(\\+)\z", "$1$1") + "\""));
    }
}
