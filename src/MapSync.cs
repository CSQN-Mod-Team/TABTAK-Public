using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.38: keeps this PC in step with the map server. Before, TABTAK fetched a terrain's maps from the map list
    /// (terrains.json) only while it had no map at all for that terrain, so a layer the server added later (a new
    /// satellite map, a new terrain) or a changed map source never reached a PC that already had one. Now every map
    /// source on every map list is fetched at start, every MapSyncHours, and soon after a check that failed (so it
    /// catches up when the PC comes back online). Only the small map source XMLs are fetched; tiles still come as the
    /// map is viewed, and are cached.
    ///
    /// The map server's copy wins for every file named on a map list. Files written by the sync are listed in
    /// mapsources\.mapsync with the map list they came from; only those are ever removed, and only when their map list
    /// was read and no longer names them, so map sources you added yourself under other names are never touched.
    /// </summary>
    public static class MapSync
    {
        public const int MaxSources = 2000;

        public class Result
        {
            public int Added, Updated, Same, Removed, Terrains;
            public List<string> Errors = new List<string>();
            /// <summary>File names added or changed.</summary>
            public List<string> Changed = new List<string>();
            public Terrain.Catalog Catalog;
            public DateTime At = DateTime.UtcNow;
            public int Sources => Added + Updated + Same;
        }

        /// <summary>The sync's record of the files it wrote: name -> map list URL.</summary>
        public class Manifest
        {
            public const string FileName = ".mapsync";
            public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public static Manifest Load(string dir)
            {
                var m = new Manifest();
                string p = Path.Combine(dir, FileName);
                if (!File.Exists(p)) return m;
                foreach (var line in File.ReadAllLines(p))
                {
                    var parts = line.Split('\t');
                    if (parts.Length != 2) continue;
                    if (!parts[0].StartsWith("#", StringComparison.Ordinal)) m.Files[parts[0]] = parts[1];
                }
                return m;
            }

            public void Save(string dir)
            {
                var sb = new StringBuilder("# Map sources written by TABTAK's map server sync (file<TAB>map list). Others in this folder are yours.\n");
                foreach (var kv in Files.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) sb.Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
                string p = Path.Combine(dir, FileName), tmp = p + ".part";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(p)) File.Delete(p);
                File.Move(tmp, p);
            }
        }

        /// <summary>
        /// Fetches every map list and every map source on them into dir. Throws when no map list could be read
        /// (offline); a map list or a source that fails alone is listed in Errors and its files are kept.
        /// </summary>
        public static Result Run(IEnumerable<string> catalogUrls, string dir)
        {
            var res = new Result();
            var fetched = new List<string>();
            var urls = catalogUrls.ToList();
            if (urls.Count == 0) throw new InvalidOperationException("no map list is set");
            res.Catalog = Terrain.FetchCatalogs(urls, res.Errors, fetched);
            res.Terrains = res.Catalog.Terrains.Count;
            Directory.CreateDirectory(dir);
            var man = Manifest.Load(dir);
            var keep = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int n = 0;
            foreach (var t in res.Catalog.Terrains)
                foreach (var s in t.Sources)
                {
                    if (++n > MaxSources) { res.Errors.Add("more than " + MaxSources + " map sources on the map lists: the rest were left out"); goto done; }
                    var u = Terrain.SourceUri(s);
                    string name = u == null ? null : Terrain.LocalName(u, t.World);
                    if (name == null || keep.ContainsKey(name)) continue;
                    try
                    {
                        string r = Terrain.WriteSource(dir, name, Terrain.Get(u.ToString()));
                        if (r == null) { res.Errors.Add(u + ": not a map source"); continue; }
                        keep[name] = s.Base;
                        if (r == "added") { res.Added++; res.Changed.Add(name); }
                        else if (r == "updated") { res.Updated++; res.Changed.Add(name); }
                        else res.Same++;
                    }
                    catch (Exception ex)
                    {
                        res.Errors.Add(u + ": " + ex.Message);
                        if (man.Files.TryGetValue(name, out var was)) keep[name] = was;   // keep what we had
                    }
                }
            done:
            var next = new Manifest();
            foreach (var kv in keep) next.Files[kv.Key] = kv.Value;
            foreach (var kv in man.Files)
            {
                if (next.Files.ContainsKey(kv.Key) || keep.ContainsKey(kv.Key)) continue;
                // Gone from a map list that was read: remove it. From a map list that could not be read: keep it.
                if (fetched.Contains(kv.Value, StringComparer.OrdinalIgnoreCase) && n <= MaxSources)
                {
                    try { string p = Terrain.Inside(dir, kv.Key); if (p != null && File.Exists(p)) { File.Delete(p); res.Removed++; } }
                    catch { next.Files[kv.Key] = kv.Value; }
                }
                else next.Files[kv.Key] = kv.Value;
            }
            next.Save(dir);
            return res;
        }

        /// <summary>v0.9.39: removes the files that came from map lists no longer in use (their plugin was turned off).</summary>
        public static int Forget(string dir, ICollection<string> lists)
        {
            int removed = 0;
            try
            {
                var m = Manifest.Load(dir);
                foreach (var kv in m.Files.Where(f => lists.Contains(f.Value, StringComparer.OrdinalIgnoreCase)).ToList())
                {
                    try { string p = Terrain.Inside(dir, kv.Key); if (p != null && File.Exists(p)) File.Delete(p); m.Files.Remove(kv.Key); removed++; } catch { }
                }
                if (removed > 0) m.Save(dir);
            }
            catch { }
            return removed;
        }

        /// <summary>
        /// v0.9.50: removes the files that came from map lists not in use: the one built in up to v0.9.49, or one taken
        /// out of the settings or a plugin while TABTAK was closed. Your own files are not in the record, so they stay.
        /// </summary>
        public static int ForgetUnused(string dir, ICollection<string> inUse)
        {
            try { return Forget(dir, Manifest.Load(dir).Files.Values.Distinct(StringComparer.OrdinalIgnoreCase).Except(inUse, StringComparer.OrdinalIgnoreCase).ToList()); }
            catch { return 0; }
        }

        /// <summary>Notes files fetched for one terrain (Look for maps…) as the sync's, so later syncs keep them current.</summary>
        public static void Record(string dir, IEnumerable<KeyValuePair<string, string>> files)
        {
            try { var m = Manifest.Load(dir); foreach (var kv in files) if (kv.Value != null) m.Files[kv.Key] = kv.Value; m.Save(dir); } catch { }
        }
    }
}
