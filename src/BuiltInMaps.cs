using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.21: the mapsources XMLs (when present in the tree) are built into the EXE and written to
    /// UserDir\mapsources on every start, so a copy of TABTAK.exe alone still lists those maps.
    /// All of a terrain's layers ship together: TABTAK fetches terrains.json for a terrain only when mapsources has no
    /// XML for it, so shipping one Salkhad XML alone would hide the others.
    /// </summary>
    public static class BuiltInMaps
    {
        const string Prefix = "ArmaTakMap.mapsources.";

        public static string[] Names => typeof(BuiltInMaps).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .Select(n => n.Substring(Prefix.Length)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();

        public static byte[] Read(string fileName)
        {
            using (var s = typeof(BuiltInMaps).Assembly.GetManifestResourceStream(Prefix + fileName))
            {
                if (s == null) return null;
                var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
            }
        }

        /// <summary>Writes each built-in XML into dir when it is missing or differs. Returns how many files were written.</summary>
        public static int Install(string dir = null)
        {
            int written = 0;
            try
            {
                dir = dir ?? Path.Combine(Settings.UserDir, "mapsources");
                Directory.CreateDirectory(dir);
                foreach (var name in Names)
                {
                    try
                    {
                        var bytes = Read(name);
                        if (bytes == null) continue;
                        string path = Path.Combine(dir, name);
                        if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes)) continue;
                        File.WriteAllBytes(path, bytes);
                        written++;
                    }
                    catch { /* a locked or read-only file: keep what is there */ }
                }
            }
            catch { }
            return written;
        }

        // ---------- v0.9.38: map server snapshot and extra map lists ----------

        const string SnapPrefix = "ArmaTakMap.catalogmaps.";

        static string Text(string resource)
        {
            using (var s = typeof(BuiltInMaps).Assembly.GetManifestResourceStream(resource))
                return s == null ? null : new StreamReader(s, Encoding.UTF8).ReadToEnd();
        }

        /// <summary>Extra map list URLs this build carries (catalogs.txt, optional private extras).</summary>
        public static string[] ExtraCatalogs => (Text("ArmaTakMap.catalogs.txt") ?? "")
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal)).ToArray();

        /// <summary>
        /// The map sources on the map server when this EXE was built (tools/sync-maps.py at release): file name and the
        /// map list it came from.
        /// </summary>
        public static List<KeyValuePair<string, string>> Snapshot
        {
            get
            {
                var list = new List<KeyValuePair<string, string>>();
                foreach (var line in (Text(SnapPrefix + "sources.txt") ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = line.Split('\t');
                    if (p.Length == 2 && p[0].EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) list.Add(new KeyValuePair<string, string>(p[0], p[1]));
                }
                return list;
            }
        }

        /// <summary>World name to terrain name, from the snapshot's "&lt;terrain&gt; Satellite" and "&lt;terrain&gt; Topo" map names.</summary>
        public static Dictionary<string, string> SnapshotNames()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in Snapshot)
                try
                {
                    string map = System.Xml.Linq.XDocument.Parse(Text(SnapPrefix + kv.Key)).Root?.Element("name")?.Value.Trim() ?? "", world = Terrain.WorldOf(kv.Key);
                    foreach (var end in new[] { " Satellite", " Topo" })
                        if (world.Length > 0 && map.Length > end.Length && map.EndsWith(end, StringComparison.Ordinal)) names[world] = map.Substring(0, map.Length - end.Length);
                }
                catch { /* a map source without a readable name: the world name does */ }
            return names;
        }

        /// <summary>
        /// Puts the built-in snapshot of the map server's map sources into dir, once per TABTAK version, so a PC that
        /// has never reached the map server still lists every terrain's maps. Files already here are left as they are.
        /// The map server sync takes over from there (and removes any the server no longer lists).
        /// </summary>
        public static int InstallSnapshot(string dir = null)
        {
            int written = 0;
            try
            {
                dir = dir ?? Path.Combine(Settings.UserDir, "mapsources");
                Directory.CreateDirectory(dir);
                var man = MapSync.Manifest.Load(dir);
                if (man.Snapshot == Settings.AppVersion) return 0;
                foreach (var kv in Snapshot)
                {
                    string xml = Text(SnapPrefix + kv.Key);
                    if (xml == null) continue;
                    string path = Path.Combine(dir, kv.Key);
                    try
                    {
                        // A copy already here (from the map server, newer than this EXE) stays as it is.
                        if (!File.Exists(path))
                        {
                            if (Terrain.WriteSource(dir, kv.Key, xml) == null) continue;
                            written++;
                        }
                        man.Files[kv.Key] = kv.Value;
                    }
                    catch { }
                }
                man.Snapshot = Settings.AppVersion;
                man.Save(dir);
            }
            catch { }
            return written;
        }
    }
}
