using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>
    /// TABTAK shipped inside something else that keeps it up to date, such as a Steam Workshop mod. A bundle.txt
    /// beside TABTAK.exe lists every file of the bundle. TABTAK does not run from there, so that the files can be
    /// replaced while it is open: it copies itself to app\ in its data folder and runs from there, and at every start
    /// takes on whatever the bundle folder holds by then. Only the edition without the updater does this (tools/bundle.py).
    /// </summary>
    public static class Bundle
    {
        public const string ListName = "bundle.txt", FromName = "bundle-from.txt", ExeName = "TABTAK.exe";
        const string Staging = ".new", Aside = ".old";

        public static string AppDir => Path.Combine(Settings.UserDir, "app");

        public static bool SameFolder(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        /// <summary>Is the copy in this folder the installed one? Also by the note an install leaves there, so that the
        /// same folder spelled another way (a short name, a linked AppData) never starts itself over and over.</summary>
        public static bool IsInstalled(string here, string app) => SameFolder(here, app) || File.Exists(Path.Combine(here, FromName));

        /// <summary>The files of the bundle in a folder (relative path with '/', SHA-256), or null without a usable list.</summary>
        public static Dictionary<string, string> Read(string dir)
        {
            try
            {
                string file = Path.Combine(dir, ListName);
                if (!File.Exists(file)) return null;
                var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in File.ReadAllLines(file, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    var m = Regex.Match(line, "^([0-9a-fA-F]{64})\\s+(.+)$");
                    if (!m.Success || !Safe(m.Groups[2].Value)) return null;
                    files[m.Groups[2].Value] = m.Groups[1].Value.ToLowerInvariant();
                }
                return files.ContainsKey(ExeName) ? files : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary>A path that stays inside its folder.</summary>
        static bool Safe(string rel) =>
            rel.IndexOfAny(new[] { '\\', ':' }) < 0 && rel[0] != '/' &&
            rel.Split('/').All(part => part.Length > 0 && part != "." && part != ".." && part != Staging && part != Aside);

        /// <summary>True when the folder to run from already holds this bundle.</summary>
        public static bool Holds(string dir, Dictionary<string, string> bundle)
        {
            var have = Read(dir);
            return have != null && have.Count == bundle.Count &&
                   bundle.All(f => have.TryGetValue(f.Key, out var h) && h == f.Value && File.Exists(Full(dir, f.Key)));
        }

        static string Full(string dir, string rel) => Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));

        static string Hash(string file)
        {
            using (var sha = SHA256.Create())
            using (var s = File.OpenRead(file))
                return string.Concat(sha.ComputeHash(s).Select(b => b.ToString("x2")));
        }

        /// <summary>
        /// Makes dst hold the bundle in src. Every file is copied aside and checked first, so a bundle that is only
        /// half downloaded changes nothing. Files in use (a running TABTAK.exe) are moved out of the way, not written
        /// over; if a step fails, what was moved is put back. A plugin folder of the bundle ends up with the bundle's
        /// files only. Other files in dst (settings, a plugin the player added) stay.
        /// </summary>
        public static void Install(string src, string dst)
        {
            var bundle = Read(src) ?? throw new IOException("no usable " + ListName + " in " + src);
            Directory.CreateDirectory(dst);
            CleanUp(dst);
            var old = Read(dst) ?? new Dictionary<string, string>();
            string staging = Path.Combine(dst, Staging), aside = Path.Combine(dst, Aside, DateTime.UtcNow.Ticks.ToString());

            var changed = new List<string>();
            foreach (var f in bundle)
            {
                string target = Full(dst, f.Key);
                if (File.Exists(target) && Hash(target) == f.Value) continue;
                string staged = Full(staging, f.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(staged));
                File.Copy(Full(src, f.Key), staged, true);
                if (Hash(staged) != f.Value) throw new IOException(f.Key + " does not match the bundle's list: is it still downloading?");
                changed.Add(f.Key);
            }

            var gone = new HashSet<string>(old.Keys.Where(k => !bundle.ContainsKey(k) && Safe(k)), StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in bundle.Keys.Where(k => k.StartsWith("Plugins/", StringComparison.OrdinalIgnoreCase))
                         .Select(k => k.Split('/')).Where(p => p.Length > 2).Select(p => p[1]).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string folder = Path.Combine(dst, "Plugins", plugin);
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(dst.TrimEnd('\\', '/').Length + 1).Replace('\\', '/');
                    if (!bundle.ContainsKey(rel)) gone.Add(rel);
                }
            }

            var moved = new List<(string From, string To)>();
            void Move(string from, string to)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Move(from, to);
                moved.Add((from, to));
            }
            try
            {
                foreach (var rel in changed.Concat(gone))
                    if (File.Exists(Full(dst, rel))) Move(Full(dst, rel), Full(aside, rel));
                foreach (var rel in changed) Move(Full(staging, rel), Full(dst, rel));
                File.Copy(Path.Combine(src, ListName), Path.Combine(dst, ListName), true);
            }
            catch
            {
                for (int i = moved.Count - 1; i >= 0; i--)
                    try { File.Move(moved[i].To, moved[i].From); } catch { }
                throw;
            }
            File.WriteAllText(Path.Combine(dst, FromName), Path.GetFullPath(src), Encoding.UTF8);
            CleanUp(dst);
        }

        /// <summary>Deletes what earlier installs left behind; a file still in use waits for a later start.</summary>
        public static void CleanUp(string dst)
        {
            foreach (var name in new[] { Staging, Aside })
                try { var d = Path.Combine(dst, name); if (Directory.Exists(d)) Directory.Delete(d, true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>
        /// The Elevation folder a bundle carries, read where it is: too large to copy, so it is not in bundle.txt.
        /// Null when the running copy did not come from a bundle, or the bundle has none.
        /// </summary>
        public static string Elevation(string appDir)
        {
            var from = From(appDir);
            if (string.IsNullOrEmpty(from)) return null;
            string dir = Path.Combine(from, "Elevation");
            return Directory.Exists(dir) ? dir : null;
        }

        /// <summary>Where the running copy's bundle came from, or null.</summary>
        public static string From(string appDir)
        {
            try { var f = Path.Combine(appDir, FromName); return File.Exists(f) ? File.ReadAllText(f, Encoding.UTF8).Trim() : null; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }
    }
}
