using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>A map TABTAK can show: an online source (XML), an MBTiles file, an image or a tile folder.</summary>
    public class Tileset
    {
        public string Path, Name, World;
        public bool Online => Path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
        public override string ToString() => Name;
    }

    /// <summary>
    /// Maps per Arma terrain (v0.8.9). ArmaTAK sends the loaded terrain's worldName; a map is made for a
    /// terrain when its file name is &lt;worldName&gt;_&lt;Layer&gt; (e.g. altis_Topo.xml, Salkhad_Sat.mbtiles,
    /// chernarus_summer_Topo.xml): everything before the last underscore, in any case.
    /// </summary>
    public static class Terrain
    {
        /// <summary>The terrain a map file is named for, or "" when its name has no underscore.</summary>
        public static string WorldOf(string path)
        {
            string n = path.TrimEnd('\\', '/');
            n = n.Substring(Math.Max(n.LastIndexOf('\\'), n.LastIndexOf('/')) + 1);
            if (n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".mbtiles", StringComparison.OrdinalIgnoreCase)
                || n.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase)
                || n.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                || n.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                n = System.IO.Path.GetFileNameWithoutExtension(n);
            int u = n.LastIndexOf('_');
            return u > 0 ? n.Substring(0, u).ToLowerInvariant() : "";
        }

        /// <summary>A map for this terrain: named for it, or a plugin's default map that covers it (v0.9.50).</summary>
        public static bool IsFor(Tileset t, string world) => !string.IsNullOrEmpty(world)
            && (t.World == world || (IsDefault(t) && Plugins.PluginPacks.DefaultMap.DefaultMapTerrains.Contains(world)));

        /// <summary>v0.9.50: the map a plugin asks TABTAK to open on.</summary>
        public static bool IsDefault(Tileset t)
        {
            var d = Plugins.PluginPacks.DefaultMap;
            return d != null && string.Equals(t.Path, System.IO.Path.Combine(d.MapSources, d.DefaultMap), StringComparison.OrdinalIgnoreCase);
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _named =
            new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Notes a terrain's name from a map made for it: "&lt;terrain&gt; Satellite" or "&lt;terrain&gt; Topo".</summary>
        static void Learn(string world, string map)
        {
            foreach (var end in new[] { " Satellite", " Topo" })
                if (world.Length > 0 && map != null && map.Length > end.Length && map.EndsWith(end, StringComparison.Ordinal)) _named[world] = map.Substring(0, map.Length - end.Length);
        }

        /// <summary>
        /// A readable terrain name. The map server's own when one of its maps is on this PC ("sw70land" -> "Golan
        /// Heights 70 km"), else made from the world name ("chernarus_summer" -> "Chernarus Summer").
        /// </summary>
        public static string Pretty(string world)
        {
            if (string.IsNullOrEmpty(world)) return "";
            if (_named.TryGetValue(world, out string name)) return name;
            return string.Join(" ", world.Split('_').Where(p => p.Length > 0).Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));
        }

        /// <summary>Every map on this PC: XMLs and MBTiles in the map source folders, plus imagery opened before.</summary>
        public static List<Tileset> All(IEnumerable<string> sourceDirs, IEnumerable<string> myMaps)
        {
            var list = new List<Tileset>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in sourceDirs.Where(Directory.Exists))
                foreach (var f in Directory.GetFiles(d, "*.xml").Concat(Directory.GetFiles(d, "*.mbtiles")).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (!seen.Add(System.IO.Path.GetFileName(f))) continue;
                    string name;
                    if (f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) { try { name = CustomMapSource.Load(f).Name; } catch { continue; } Learn(WorldOf(f), name); }
                    else name = System.IO.Path.GetFileNameWithoutExtension(f);
                    list.Add(new Tileset { Path = f, Name = name, World = WorldOf(f) });
                }
            foreach (var p in myMaps)
            {
                if (string.IsNullOrWhiteSpace(p) || !(File.Exists(p) || Directory.Exists(p))) continue;
                if (!seen.Add(System.IO.Path.GetFileName(p.TrimEnd('\\', '/')))) continue;
                list.Add(new Tileset { Path = p, Name = System.IO.Path.GetFileName(p.TrimEnd('\\', '/')), World = WorldOf(p) });
            }
            return list;
        }

        /// <summary>The layer part of a map's file name (after the last underscore), e.g. "Sat" for Salkhad_Sat.xml.</summary>
        public static string LayerOf(string path)
        {
            string n = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
            string ext = System.IO.Path.GetExtension(n);
            if (ext.Length > 0 && ext.Length <= 8) n = n.Substring(0, n.Length - ext.Length);
            int u = n.LastIndexOf('_');
            return u > 0 ? n.Substring(u + 1) : "";
        }

        /// <summary>
        /// A satellite imagery map: layer Sat, Satellite or Imagery (&lt;worldName&gt;_Sat.xml), or "Satellite" /
        /// "Imagery" in its name (Salkhad Satellite).
        /// </summary>
        public static bool IsSatellite(Tileset t)
        {
            string layer = LayerOf(t.Path).ToLowerInvariant();
            if (layer.StartsWith("sat", StringComparison.Ordinal) || layer.StartsWith("imagery", StringComparison.Ordinal)) return true;
            string name = t.Name ?? "";
            return name.IndexOf("satellite", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("imagery", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static int Rank(Tileset t) => IsSatellite(t) ? 0 : LayerOf(t.Path).StartsWith("topo", StringComparison.OrdinalIgnoreCase) ? 1 : 2;

        /// <summary>The map to show for a terrain: a plugin's default map that covers it, then satellite imagery first, then topo, then the rest; offline before online.</summary>
        public static Tileset Best(IEnumerable<Tileset> all, string world)
            => all.Where(t => IsFor(t, world))
                  .OrderBy(t => IsDefault(t) ? 0 : 1)
                  .ThenBy(Rank)
                  .ThenBy(t => t.Online ? 1 : 0)
                  .FirstOrDefault();

        /// <summary>
        /// The satellite imagery TABTAK opens on (v0.9.5): for the terrain if one is known, else any satellite
        /// map on this PC (a fresh install knows no terrain yet). Null when there is none.
        /// </summary>
        /// v0.9.19: every start
        /// put up the first satellite map by file name, Salkhad_Sat, over the Salkhad_SatDCS chosen before. Now the
        /// satellite map that was up last (<paramref name="last"/>) stays, and otherwise one with the DCS map around
        /// it (layer ...DCS, e.g. Salkhad_SatDCS) comes before the plain one.
        public static Tileset Satellite(IEnumerable<Tileset> all, string world, string last = null)
        {
            var sats = all.Where(IsSatellite).Where(t => string.IsNullOrEmpty(world) || IsFor(t, world)).ToList();
            var keep = string.IsNullOrEmpty(last) ? null : sats.FirstOrDefault(t => string.Equals(t.Path, last, StringComparison.OrdinalIgnoreCase)
                || string.Equals(FileName(t.Path), FileName(last), StringComparison.OrdinalIgnoreCase));
            return keep ?? sats.OrderBy(t => t.Online ? 1 : 0).ThenBy(t => IsDcs(t) ? 0 : 1).FirstOrDefault();
        }

        static string FileName(string p) { p = p.TrimEnd('\\', '/'); int i = Math.Max(p.LastIndexOf('\\'), p.LastIndexOf('/')); return i >= 0 ? p.Substring(i + 1) : p; }

        /// <summary>A map with the DCS World map around the Arma imagery (layer ending in DCS, e.g. Salkhad_SatDCS).</summary>
        public static bool IsDcs(Tileset t) => LayerOf(t.Path).EndsWith("DCS", StringComparison.OrdinalIgnoreCase);

        public class Catalog { public List<CatalogTerrain> Terrains = new List<CatalogTerrain>(); }
        public class CatalogTerrain { public string World, Name; public List<CatalogSource> Sources = new List<CatalogSource>(); public CatalogRoads Roads; }
        /// <summary>A terrain's road file on the map list: where it is and the area it covers (south, west, north, east).</summary>
        public class CatalogRoads { public string Url, Base; public double[] Bounds; }
        /// <summary>A map source on the map list. Base is the URL of the map list it came from (its XML is relative to it).</summary>
        public class CatalogSource { public string Name, Xml, Base; }

        /// <summary>
        /// v0.9.38: the map lists to use. TerrainCatalog= may name several, separated by |, and a build can carry more
        /// (catalogs.txt, one URL per line, from the optional private extras). Duplicates are dropped.
        /// </summary>
        public static List<string> CatalogUrls(string setting)
        {
            var list = new List<string>();
            void Add(string u)
            {
                u = (u ?? "").Trim();
                if (u.Length == 0 || u.StartsWith("#", StringComparison.Ordinal) || list.Contains(u, StringComparer.OrdinalIgnoreCase)) return;
                if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback))) list.Add(u);
            }
            foreach (var u in (setting ?? "").Split('|')) Add(u);
            foreach (var u in BuiltInMaps.ExtraCatalogs) Add(u);
            foreach (var u in Plugins.PluginPacks.MapLists) Add(u);   // v0.9.39
            return list;
        }

        /// <summary>Downloads and reads the map list (terrains.json). Throws on network errors.</summary>
        public static Catalog FetchCatalog(string catalogUrl) => ParseCatalog(Get(catalogUrl), catalogUrl);

        /// <summary>
        /// Downloads every map list and merges them by terrain. Throws only when none could be read; errors holds the
        /// ones that failed.
        /// </summary>
        public static Catalog FetchCatalogs(IEnumerable<string> urls, List<string> errors = null, List<string> fetched = null)
        {
            var merged = new Catalog(); Exception first = null; int ok = 0;
            foreach (var u in urls)
            {
                Catalog c;
                try { c = FetchCatalog(u); ok++; fetched?.Add(u); }
                catch (Exception ex) { first = first ?? ex; errors?.Add(u + ": " + ex.Message); continue; }
                foreach (var t in c.Terrains)
                {
                    var m = merged.Terrains.FirstOrDefault(x => string.Equals(x.World, t.World, StringComparison.OrdinalIgnoreCase));
                    if (m == null) { merged.Terrains.Add(t); continue; }
                    if (string.IsNullOrWhiteSpace(m.Name)) m.Name = t.Name;
                    if (m.Roads == null) m.Roads = t.Roads;
                    foreach (var s in t.Sources)
                        if (!m.Sources.Any(x => string.Equals(x.Xml, s.Xml, StringComparison.OrdinalIgnoreCase) && x.Base == s.Base)) m.Sources.Add(s);
                }
            }
            if (ok == 0 && first != null) throw first;
            return merged;
        }

        /// <summary>Reads terrains.json: {"terrains":[{"world","name","sources":[{"name","xml"}]}]}.</summary>
        public static Catalog ParseCatalog(string json, string baseUrl = null)
        {
            var cat = new Catalog();
            var root = new Json(json).Value() as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("terrains", out var ts) && ts is List<object> list)) return cat;
            string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) ? v as string : null;
            foreach (var o in list.OfType<Dictionary<string, object>>())
            {
                // The terrain's name becomes part of a file name: a plain worldName only (as for the name ArmaTAK reports).
                string world = Str(o, "world");
                var t = new CatalogTerrain { World = CotParser.CleanWorld(world) == null ? null : world.Trim(), Name = Str(o, "name") };
                if (o.TryGetValue("sources", out var ss) && ss is List<object> sl)
                    foreach (var so in sl.OfType<Dictionary<string, object>>()) t.Sources.Add(new CatalogSource { Name = Str(so, "name"), Xml = Str(so, "xml"), Base = baseUrl });
                if (o.TryGetValue("roads", out var rs) && rs is Dictionary<string, object> rd && rd.TryGetValue("bounds", out var bs)
                    && bs is List<object> bl && bl.Count == 4 && bl.All(v => v is double) && !string.IsNullOrEmpty(Str(rd, "url")))
                    t.Roads = new CatalogRoads { Url = Str(rd, "url"), Base = baseUrl, Bounds = bl.Cast<double>().ToArray() };
                if (!string.IsNullOrEmpty(t.World)) cat.Terrains.Add(t);
            }
            return cat;
        }

        /// <summary>A small JSON reader (objects, arrays, strings, numbers, true/false/null).</summary>
        public class Json
        {
            readonly string _s; int _i;
            public Json(string s) { _s = s ?? ""; }
            void Ws() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
            char Peek() { Ws(); if (_i >= _s.Length) throw new FormatException("Unexpected end of JSON"); return _s[_i]; }
            int _depth;
            public object Value()
            {
                // A map list of "[[[[..." must not overflow the stack (that cannot be caught and closes TABTAK).
                if (++_depth > 64) throw new FormatException("JSON nested too deep");
                try { return Read(); } finally { _depth--; }
            }
            object Read()
            {
                char c = Peek();
                if (c == '{')
                {
                    _i++; var d = new Dictionary<string, object>();
                    if (Peek() == '}') { _i++; return d; }
                    while (true)
                    {
                        string k = (string)Value(); if (Peek() != ':') throw new FormatException("Expected :"); _i++;
                        d[k] = Value();
                        c = Peek(); _i++;
                        if (c == '}') return d; if (c != ',') throw new FormatException("Expected , or }");
                    }
                }
                if (c == '[')
                {
                    _i++; var l = new List<object>();
                    if (Peek() == ']') { _i++; return l; }
                    while (true)
                    {
                        l.Add(Value());
                        c = Peek(); _i++;
                        if (c == ']') return l; if (c != ',') throw new FormatException("Expected , or ]");
                    }
                }
                if (c == '"')
                {
                    _i++; var sb = new StringBuilder();
                    while (_i < _s.Length && _s[_i] != '"')
                    {
                        char ch = _s[_i++];
                        if (ch != '\\') { sb.Append(ch); continue; }
                        char e = _s[_i++];
                        switch (e)
                        {
                            case 'n': sb.Append('\n'); break; case 't': sb.Append('\t'); break; case 'r': sb.Append('\r'); break;
                            case 'b': sb.Append('\b'); break; case 'f': sb.Append('\f'); break;
                            case 'u': sb.Append((char)Convert.ToInt32(_s.Substring(_i, 4), 16)); _i += 4; break;
                            default: sb.Append(e); break;
                        }
                    }
                    _i++;
                    return sb.ToString();
                }
                int st = _i;
                while (_i < _s.Length && ",}] \t\r\n".IndexOf(_s[_i]) < 0) _i++;
                string w = _s.Substring(st, _i - st);
                if (w == "true") return true; if (w == "false") return false; if (w == "null") return null;
                return double.Parse(w, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        internal static string Get(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "TABTAK/" + Settings.AppVersion + " (Arma 3 CoT map)";
            req.Timeout = 15000;
            ClientCert.Attach(req);
            // Catalog and map XMLs are small: refuse anything over 1 MB (security review S7).
            using (var resp = req.GetResponse())
            using (var s = resp.GetResponseStream())
                return Encoding.UTF8.GetString(OnlineTileLayer.ReadCapped(s, 1 << 20));
        }

        /// <summary>Downloads a file of at most cap bytes (road files).</summary>
        internal static byte[] GetBytes(string url, int cap)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "TABTAK/" + Settings.AppVersion + " (Arma 3 CoT map)";
            req.Timeout = 30000;
            ClientCert.Attach(req);
            using (var resp = req.GetResponse())
            using (var s = resp.GetResponseStream())
                return OnlineTileLayer.ReadCapped(s, cap);
        }

        /// <summary>
        /// Downloads the map source XMLs listed for a terrain in the map lists into dir. Returns the files written
        /// (checked to be map sources), and the map list's name for the terrain. Throws on network errors.
        /// </summary>
        public static List<string> Download(string catalogUrl, string world, string dir, out string prettyName)
        {
            prettyName = null;
            var files = new List<string>();
            var rec = new List<KeyValuePair<string, string>>();
            var cat = FetchCatalogs(CatalogUrls(catalogUrl));
            var t = cat.Terrains?.FirstOrDefault(x => string.Equals(x.World, world, StringComparison.OrdinalIgnoreCase));
            if (t == null) return files;
            prettyName = t.Name;
            Directory.CreateDirectory(dir);
            foreach (var s in t.Sources ?? new List<CatalogSource>())
            {
                var u = SourceUri(s, catalogUrl);
                string name = u == null ? null : LocalName(u, t.World);
                if (name == null) continue;
                string xml = Get(u.ToString());
                if (WriteSource(dir, name, xml) != null) { files.Add(System.IO.Path.Combine(dir, name)); rec.Add(new KeyValuePair<string, string>(name, s.Base ?? catalogUrl)); }
            }
            MapSync.Record(dir, rec);
            return files;
        }

        /// <summary>
        /// Where a map list entry's XML is, or null when it may not be fetched. Security review S7: map XMLs only over
        /// https, and only from the map list's own server (http only for a map list on this PC, e.g. for testing).
        /// </summary>
        public static Uri SourceUri(CatalogSource s, string fallbackBase = null)
        {
            string b = s.Base ?? fallbackBase;
            if (string.IsNullOrEmpty(s.Xml) || string.IsNullOrEmpty(b) || !Uri.TryCreate(b, UriKind.Absolute, out var baseUri)) return null;
            if (!Uri.TryCreate(baseUri, s.Xml, out var u)) return null;
            bool secure = u.Scheme == "https" || (u.Scheme == "http" && baseUri.IsLoopback);
            if (!secure || !string.Equals(u.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)) return null;
            return u;
        }

        /// <summary>The file name a map list XML is kept under: its own name, with the terrain in front when it lacks it.</summary>
        public static string LocalName(Uri u, string world)
        {
            string name = System.IO.Path.GetFileName(u.AbsolutePath);
            if (!name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || name.StartsWith(".", StringComparison.Ordinal)) return null;
            // Keep the terrain in the file name so the map is matched to it later.
            if (!string.Equals(WorldOf(name), world, StringComparison.OrdinalIgnoreCase)) name = world.ToLowerInvariant() + "_" + name;
            return name;
        }

        /// <summary>The full path of a file directly in dir, or null when the name would leave it.</summary>
        public static string Inside(string dir, string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name == "." || name == "..") return null;
            string root = System.IO.Path.GetFullPath(dir).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            string dest = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, name));
            return dest.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? dest : null;
        }

        /// <summary>
        /// Writes a downloaded XML into dir under name when it reads as a map source. Returns "added", "updated" or
        /// "same", or null when it is not a map source (nothing is written then).
        /// </summary>
        public static string WriteSource(string dir, string name, string xml)
        {
            string dest = Inside(dir, name);
            if (dest == null) return null;
            if (File.Exists(dest))
            {
                try { if (File.ReadAllText(dest, Encoding.UTF8) == xml) return "same"; } catch { }
            }
            string tmp = dest + ".part";
            File.WriteAllText(tmp, xml, new UTF8Encoding(false));
            try { CustomMapSource.Load(tmp); }
            catch { File.Delete(tmp); return null; }
            bool had = File.Exists(dest);
            if (had) File.Delete(dest);
            File.Move(tmp, dest);
            return had ? "updated" : "added";
        }
    }
}
