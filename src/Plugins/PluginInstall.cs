using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace ArmaTakMap.Plugins
{
    /// <summary>
    /// v0.9.50: puts a plugin that was dropped onto TABTAK (its zip, its folder or its plugin.json) into the Plugins
    /// folder, in place of an older copy with the same id. It only copies: nothing of the plugin runs, and it stays off
    /// until the player turns it on. A new version has other files than the ones approved, so it needs that again too.
    ///
    /// The files are first put together and checked in Plugins\.installing, on the same drive, and then moved in. When
    /// anything is wrong the copy that was there is left, or put back, as it was.
    /// </summary>
    public static class PluginInstall
    {
        /// <summary>The same limits as PluginHost.Fingerprint, which refuses larger plugins.</summary>
        public const int MaxFiles = 5000;
        public static long MaxBytes = 500L << 20;
        const string Work = ".installing";

        /// <summary>A plugin in what was dropped: a folder in a zip (Root "" is the top of the zip), or a folder.</summary>
        public class Source
        {
            public string Dropped, Zip, Root;
            public string Label => Path.GetFileName(Dropped.TrimEnd('\\', '/'));
        }

        /// <summary>A plugin that was checked and is ready to be moved in, or why it can't be.</summary>
        public class Ready
        {
            public Source From;
            public string Folder, Fingerprint, Error;
            public PluginManifest Manifest;
        }

        public class Done
        {
            public string Id, Text;
            public bool Failed;
        }

        // ---------- what was dropped ----------

        /// <summary>
        /// The plugins in a dropped file or folder; empty when it is something else (a data package, an overlay).
        /// A lone plugin.json counts wherever it is. Where there are several, only those at the top, one folder down or
        /// in a folder "Plugins" count, so the SDK's zip does not install its examples.
        /// </summary>
        public static List<Source> Find(string path)
        {
            var none = new List<Source>();
            try
            {
                if (Directory.Exists(path))
                    return Pick(FoldersWithPlugin(path), path).Select(r => new Source { Dropped = path, Root = r.Length == 0 ? path : Path.Combine(path, r.Replace('/', Path.DirectorySeparatorChar)) }).ToList();
                if (string.Equals(Path.GetFileName(path), "plugin.json", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                    return new List<Source> { new Source { Dropped = path, Root = Path.GetDirectoryName(Path.GetFullPath(path)) } };
                if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase)) return none;
                using (var z = ZipFile.OpenRead(path))
                {
                    var names = z.Entries.Select(e => Slashes(e.FullName)).ToList();
                    if (names.Contains("MANIFEST/manifest.xml", StringComparer.OrdinalIgnoreCase)) return none;   // an ATAK data package
                    var roots = names.Where(n => n.Equals("plugin.json", StringComparison.OrdinalIgnoreCase) || n.EndsWith("/plugin.json", StringComparison.OrdinalIgnoreCase))
                        .Where(n => !n.StartsWith("__MACOSX/", StringComparison.Ordinal))
                        .Select(n => n.Substring(0, n.Length - "plugin.json".Length).TrimEnd('/')).ToList();
                    return Pick(roots, path).Select(r => new Source { Dropped = path, Zip = path, Root = r }).ToList();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { return none; }
        }

        static List<string> Pick(List<string> roots, string dropped)
        {
            // A plugin.json inside another plugin's folder is that plugin's own business.
            roots = roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            roots = roots.Where(r => !roots.Any(o => o != r && (o.Length == 0 || r.StartsWith(o + "/", StringComparison.OrdinalIgnoreCase)))).ToList();
            if (roots.Count <= 1) return roots;
            return roots.Where(r =>
            {
                var parts = r.Split('/');
                string parent = parts.Length > 1 ? parts[parts.Length - 2] : Path.GetFileName(dropped.TrimEnd('\\', '/'));
                return parts.Length == 1 || parent.Equals("Plugins", StringComparison.OrdinalIgnoreCase);
            }).ToList();
        }

        /// <summary>Folders with a plugin.json, at most 4 deep and 3000 looked at: someone may drop a whole drive.</summary>
        static List<string> FoldersWithPlugin(string top)
        {
            var found = new List<string>();
            var look = new Queue<(string rel, int depth)>();
            look.Enqueue(("", 0));
            for (int seen = 0; look.Count > 0 && seen < 3000; seen++)
            {
                var (rel, depth) = look.Dequeue();
                string dir = rel.Length == 0 ? top : Path.Combine(top, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(Path.Combine(dir, "plugin.json"))) { found.Add(rel); continue; }
                if (depth == 4) continue;
                try
                {
                    foreach (var d in new DirectoryInfo(dir).GetDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                        if (d.Name != Work && (d.Attributes & FileAttributes.ReparsePoint) == 0) look.Enqueue((rel.Length == 0 ? d.Name : rel + "/" + d.Name, depth + 1));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            return found;
        }

        static string Slashes(string s) => s.Replace('\\', '/');

        // ---------- getting it ready (any thread) ----------

        /// <summary>Copies the plugin into the work folder and checks it. Nothing in use is touched.</summary>
        public static Ready Prepare(Source s, string pluginsFolder)
        {
            var r = new Ready { From = s };
            try
            {
                // Dropped from the Plugins folder itself: it is where it belongs.
                if (s.Zip == null && IsInside(s.Root, pluginsFolder)) r.Folder = Path.GetFullPath(s.Root);
                else
                {
                    r.Folder = Path.Combine(Path.GetFullPath(pluginsFolder), Work, Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(r.Folder);
                    if (s.Zip != null) Unzip(s, r.Folder); else CopyFolder(s.Root, r.Folder);
                }
                r.Manifest = PluginManifest.Read(r.Folder);
                r.Error = r.Manifest.Error;
                if (r.Error == null) r.Fingerprint = PluginHost.Fingerprint(r.Folder);
            }
            catch (Exception ex) { r.Error = ex.Message; }
            if (r.Error != null) Discard(r, pluginsFolder);
            return r;
        }

        static bool IsInside(string dir, string folder) =>
            Path.GetFullPath(dir).StartsWith(Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        static bool InWork(Ready r, string pluginsFolder) => r.Folder != null && IsInside(r.Folder, Path.Combine(pluginsFolder, Work));

        static void Unzip(Source s, string to)
        {
            using (var z = ZipFile.OpenRead(s.Zip))
            {
                string root = s.Root.Length == 0 ? "" : s.Root + "/";
                var copy = new Copier(to);
                foreach (var e in z.Entries)
                {
                    string name = Slashes(e.FullName);
                    if (!name.StartsWith(root, StringComparison.OrdinalIgnoreCase) || name.EndsWith("/", StringComparison.Ordinal)) continue;
                    copy.File(name.Substring(root.Length), e.Open);
                }
            }
        }

        static void CopyFolder(string from, string to)
        {
            var copy = new Copier(to);
            void Walk(DirectoryInfo d, string rel)
            {
                foreach (var f in d.GetFiles()) copy.File(rel + f.Name, f.OpenRead);
                foreach (var sub in d.GetDirectories())
                    if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) Walk(sub, rel + sub.Name + "/");
            }
            Walk(new DirectoryInfo(from), "");
        }

        /// <summary>Writes files below one folder and nowhere else, within the size limits (counted as written, not as the zip claims).</summary>
        class Copier
        {
            readonly string _to; int _files; long _bytes;
            readonly byte[] _buf = new byte[81920];
            public Copier(string to) { _to = to; }

            public void File(string rel, Func<Stream> open)
            {
                var parts = rel.Split('/');
                if (parts.Contains("__pycache__")) return;
                if (parts.Any(p => p.Length == 0 || p.Trim(' ', '.').Length == 0 || p.Contains(':'))) throw new IOException("it has a file outside its own folder (" + rel + ")");
                string path = Path.GetFullPath(Path.Combine(_to, string.Join(Path.DirectorySeparatorChar.ToString(), parts)));
                if (!IsInside(path, _to)) throw new IOException("it has a file outside its own folder (" + rel + ")");
                if (++_files > MaxFiles) throw new IOException("it has more than " + MaxFiles + " files");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var i = open())
                using (var o = new FileStream(path, FileMode.CreateNew))
                {
                    int n;
                    while ((n = i.Read(_buf, 0, _buf.Length)) > 0)
                    {
                        if ((_bytes += n) > MaxBytes) throw new IOException("it is larger than " + (MaxBytes >> 20) + " MB");
                        o.Write(_buf, 0, n);
                    }
                }
            }
        }

        // ---------- putting it in (the window's thread) ----------

        /// <summary>Moves the plugins that are ready into the Plugins folder and reads the folder again.</summary>
        public static List<Done> Finish(PluginHost host, IEnumerable<Ready> ready)
        {
            var done = new List<Done>();
            bool reload = false;
            var ids = new HashSet<string>();
            foreach (var r in ready)
            {
                if (r.Error != null) { done.Add(new Done { Failed = true, Text = r.From.Label + " was not installed: " + r.Error }); continue; }
                var m = r.Manifest;
                string name = (m.Name + " " + m.Version).Trim();
                try
                {
                    if (!ids.Add(m.Id)) throw new IOException("another plugin in the same drop has the id " + m.Id);
                    if (!InWork(r, host.Folder)) { reload = true; done.Add(new Done { Id = m.Id, Text = name + " is already in the Plugins folder." }); continue; }
                    var old = host.Plugins.FirstOrDefault(p => p.Id == m.Id);
                    if (old != null && old.Fingerprint == r.Fingerprint && old.Manifest.Error == null)
                    {
                        done.Add(new Done { Id = m.Id, Text = name + " is already installed, with the same files." });
                        continue;
                    }
                    reload = true;
                    string to = old != null ? old.Manifest.Folder : FreeFolder(host.Folder, m.Id);
                    if (old != null) host.LetGo(old);
                    Swap(r.Folder, to, Path.Combine(host.Folder, Work, Guid.NewGuid().ToString("N")));
                    string was = old == null ? null : old.Manifest.Version == m.Version || old.Manifest.Version.Length == 0 ? "the copy that was there" : "version " + old.Manifest.Version;
                    done.Add(new Done { Id = m.Id, Text = was == null ? name + " is installed." : name + " is installed, in place of " + was + "." });
                }
                catch (Exception ex) { done.Add(new Done { Failed = true, Text = name + " was not installed: " + ex.Message }); }
                finally { Discard(r, host.Folder); }
            }
            foreach (var d in done) { if (d.Failed) AppLog.Warn("Plugin install: " + d.Text); else AppLog.Info("Plugin install: " + d.Text); }
            if (reload) host.Load(host.Folder);
            return done;
        }

        /// <summary>Plugins\id, or id-2, id-3… when a folder that isn't this plugin has that name.</summary>
        static string FreeFolder(string plugins, string id)
        {
            string to = Path.Combine(plugins, id);
            for (int n = 2; Directory.Exists(to) || File.Exists(to); n++) to = Path.Combine(plugins, id + "-" + n);
            return to;
        }

        static void Swap(string from, string to, string aside)
        {
            bool had = Directory.Exists(to);
            if (had) Move(to, aside);
            try { Move(from, to); }
            catch { if (had) Move(aside, to); throw; }
            if (had) Remove(aside);
        }

        /// <summary>Windows keeps a program's files locked for a moment after it ends, so try for two seconds.</summary>
        static void Move(string from, string to)
        {
            for (int n = 1; ; n++)
            {
                try { Directory.Move(from, to); return; }
                catch (Exception ex) when (n < 14 && (ex is IOException || ex is UnauthorizedAccessException)) { System.Threading.Thread.Sleep(150); }
            }
        }

        static void Discard(Ready r, string pluginsFolder)
        {
            if (InWork(r, pluginsFolder)) Remove(r.Folder);
        }

        /// <summary>Deletes a work folder, and the folder of work folders once it is empty.</summary>
        static void Remove(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                    Directory.Delete(dir, true);
                }
                string work = Path.GetDirectoryName(dir);
                if (Directory.Exists(work) && !Directory.EnumerateFileSystemEntries(work).Any()) Directory.Delete(work);
            }
            catch (Exception ex) { AppLog.Warn("Plugin install: " + dir + " can't be removed: " + ex.Message); }
        }
    }
}
