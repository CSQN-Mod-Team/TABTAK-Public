using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// Elevation that follows the Arma terrain (v0.9.1): a folder holding one sub-folder per terrain, named by
    /// Arma's worldName in lower case, each with its DTED cells (&lt;world&gt;/DTED/eXXX/nYY.dt2), and an index.json
    /// listing every terrain's cells and bounds. Several terrains share the same 1-degree cell (Altis and Stratis,
    /// the Chernaruses...), so only one terrain's folder is used at a time: its cells are joined into one grid.
    /// The folder is read from disk; nothing from it is built into TABTAK.
    /// </summary>
    public static class TerrainElevation
    {
        /// <summary>The Elevation= value that follows the terrain (the default since v0.9.1).</summary>
        public const string Mode = "terrain";

        public class Entry
        {
            public string World, Title, Dir;
            public double South = double.NaN, North = double.NaN, West = double.NaN, East = double.NaN;
            public readonly List<string> Cells = new List<string>();   // full paths
            public bool HasBounds => !double.IsNaN(South) && !double.IsNaN(North) && !double.IsNaN(West) && !double.IsNaN(East);
            public bool Contains(double lat, double lon) => HasBounds && lat >= South && lat <= North && lon >= West && lon <= East;
            public double Area => HasBounds ? (North - South) * (East - West) : double.MaxValue;
            public string Name => string.IsNullOrEmpty(Title) ? Terrain.Pretty(World) : Title;
        }

        /// <summary>The folder to use: the setting, else "Elevation" beside TABTAK.exe (C:\TABTAK\Elevation).</summary>
        public static string Root(Settings s) =>
            string.IsNullOrWhiteSpace(s.ElevationFolder) ? Path.Combine(Settings.ExeDir, "Elevation") : s.ElevationFolder.Trim();

        static readonly Dictionary<string, KeyValuePair<DateTime, List<Entry>>> _cache = new Dictionary<string, KeyValuePair<DateTime, List<Entry>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every terrain in the folder: from index.json, else from its sub-folders. Empty if there is none.</summary>
        public static List<Entry> Index(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return new List<Entry>();
            string idx = Path.Combine(root, "index.json");
            DateTime stamp = File.Exists(idx) ? File.GetLastWriteTimeUtc(idx) : Directory.GetLastWriteTimeUtc(root);
            if (_cache.TryGetValue(root, out var had) && had.Key == stamp) return had.Value;
            List<Entry> list;
            try { list = File.Exists(idx) ? ParseIndex(root, File.ReadAllText(idx)) : Scan(root); }
            catch (Exception) { list = Scan(root); }
            _cache[root] = new KeyValuePair<DateTime, List<Entry>>(stamp, list);
            return list;
        }

        /// <summary>index.json: {"terrains":{"altis":{"title","folder":"altis/DTED","cells":["DTED/e025/n39.dt2"],"bounds":{"south","north","west","east"}}}}</summary>
        public static List<Entry> ParseIndex(string root, string json)
        {
            var list = new List<Entry>();
            var top = new Terrain.Json(json).Value() as Dictionary<string, object>;
            if (top == null || !(top.TryGetValue("terrains", out var t) && t is Dictionary<string, object> terrains)) return list;
            string rootFull = Path.GetFullPath(root);
            foreach (var kv in terrains)
            {
                if (!(kv.Value is Dictionary<string, object> o)) continue;
                string world = kv.Key.Trim().ToLowerInvariant();
                string folder = o.TryGetValue("folder", out var f) ? f as string : null;
                // "folder" is "<world>/DTED"; cells are relative to the terrain's own folder ("DTED/e025/n39.dt2").
                string first = string.IsNullOrEmpty(folder) ? world : folder.Replace('\\', '/').Split('/')[0];
                var e = new Entry { World = world, Title = o.TryGetValue("title", out var ti) ? ti as string : null, Dir = Path.Combine(root, first) };
                if (o.TryGetValue("bounds", out var b) && b is Dictionary<string, object> bd)
                {
                    double D(string k) => bd.TryGetValue(k, out var v) && v is double d ? d : double.NaN;
                    e.South = D("south"); e.North = D("north"); e.West = D("west"); e.East = D("east");
                }
                if (o.TryGetValue("cells", out var c) && c is List<object> cells)
                    foreach (var cell in cells.OfType<string>())
                    {
                        string p = Path.GetFullPath(Path.Combine(e.Dir, cell.Replace('/', Path.DirectorySeparatorChar)));
                        if (p.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) && File.Exists(p)) e.Cells.Add(p);
                    }
                if (e.Cells.Count == 0) e.Cells.AddRange(Dted(e.Dir));
                if (e.Cells.Count > 0) list.Add(e);
            }
            return list;
        }

        static List<Entry> Scan(string root)
        {
            var list = new List<Entry>();
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (string.Equals(Path.GetFileName(dir), CombinedElevation.Folder, StringComparison.OrdinalIgnoreCase)) continue;   // the combined database is not a terrain
                var e = new Entry { World = Path.GetFileName(dir).ToLowerInvariant(), Dir = dir };
                e.Cells.AddRange(Dted(dir));
                if (e.Cells.Count > 0) list.Add(e);
            }
            return list;
        }

        static IEnumerable<string> Dted(string dir) => !Directory.Exists(dir) ? Enumerable.Empty<string>()
            : Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Where(IsDted).OrderBy(p => p);

        /// <summary>.dt0, .dt1 or .dt2, also gzipped (.dt2.gz, v0.9.39).</summary>
        static bool IsDted(string p)
        {
            string n = p.ToLowerInvariant();
            if (n.EndsWith(".gz", StringComparison.Ordinal)) n = n.Substring(0, n.Length - 3);
            return n.EndsWith(".dt2d", StringComparison.Ordinal) || n.EndsWith(".dt0", StringComparison.Ordinal) || n.EndsWith(".dt1", StringComparison.Ordinal) || n.EndsWith(".dt2", StringComparison.Ordinal);
        }

        const int MaxCell = 200 << 20;

        internal static byte[] ReadCell(string p)
        {
            if (!p.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(p);
            using (var f = File.OpenRead(p))
            using (var z = new System.IO.Compression.GZipStream(f, System.IO.Compression.CompressionMode.Decompress))
            using (var ms = new MemoryStream())
            {
                var buf = new byte[81920]; int n;
                while ((n = z.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > MaxCell) throw new InvalidDataException(Path.GetFileName(p) + " is too large.");
                }
                return p.EndsWith(".dt2d.gz", StringComparison.OrdinalIgnoreCase) ? Unpack(ms.ToArray()) : ms.ToArray();
            }
        }

        /// <summary>
        /// A packed cell (.dt2d.gz, tools/pack-elevation.py) back as DTED. Packed: the DTED header, then every post's
        /// difference from the one before it in its record, all low bytes first and then all high bytes. Neighbouring
        /// posts are close, so gzip makes this much smaller than plain DTED with no height changed.
        /// </summary>
        internal static byte[] Unpack(byte[] d)
        {
            const int Head = 80 + 648 + 2700;
            int Number(int at) => d[at] >= '0' && d[at] <= '9' && d[at + 1] >= '0' && d[at + 1] <= '9' && d[at + 2] >= '0' && d[at + 2] <= '9' && d[at + 3] >= '0' && d[at + 3] <= '9'
                ? (d[at] - '0') * 1000 + (d[at + 1] - '0') * 100 + (d[at + 2] - '0') * 10 + (d[at + 3] - '0') : 0;
            int nLon = d.Length < Head ? 0 : Number(47), nLat = d.Length < Head ? 0 : Number(51);
            long posts = (long)nLon * nLat;
            if (posts == 0 || d.Length != Head + posts * 2) throw new InvalidDataException("Not a packed elevation cell.");
            int rec = 8 + nLat * 2 + 4;
            var o = new byte[Head + (long)nLon * rec];
            Buffer.BlockCopy(d, 0, o, 0, Head);
            int low = Head, high = Head + (int)posts;
            for (int c = 0; c < nLon; c++)
            {
                short v = 0;
                for (int r = 0, i = Head + c * rec + 8; r < nLat; r++, i += 2)
                {
                    v = unchecked((short)(v + (short)(d[low++] | d[high++] << 8)));
                    int x = v < 0 ? 0x8000 | -v : v;
                    o[i] = (byte)(x >> 8); o[i + 1] = (byte)x;
                }
            }
            return o;
        }

        /// <summary>The terrain ArmaTAK named.</summary>
        public static Entry ForWorld(List<Entry> list, string world) =>
            string.IsNullOrEmpty(world) ? null : list.FirstOrDefault(e => string.Equals(e.World, world.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>No terrain name (older ArmaTAK): the smallest terrain whose bounds hold this position.</summary>
        public static Entry ForPosition(List<Entry> list, double lat, double lon) =>
            list.Where(e => e.Contains(lat, lon)).OrderBy(e => e.Area).FirstOrDefault();

        /// <summary>One grid from a terrain's cells (each cropped to where it has heights).</summary>
        public static ElevationGrid Load(Entry e)
        {
            var grids = e.Cells.Select(p => ElevationGrid.LoadDted(ReadCell(p))).ToList();
            var g = grids.Count == 1 ? grids[0] : Mosaic(grids);
            g.ComputeRange();
            g.Note = "DTED heights are above mean sea level (" + e.Name + ").";
            return g;
        }

        static ElevationGrid Mosaic(List<ElevationGrid> grids)
        {
            double pw = grids.Min(g => g.GeoRef.PixelW), ph = grids.Min(g => -g.GeoRef.PixelH);
            double west = grids.Min(g => g.GeoRef.OriginX), north = grids.Max(g => g.GeoRef.OriginY);
            double east = grids.Max(g => g.GeoRef.OriginX + g.Width * g.GeoRef.PixelW);
            double south = grids.Min(g => g.GeoRef.OriginY + g.Height * g.GeoRef.PixelH);
            int w = (int)Math.Round((east - west) / pw), h = (int)Math.Round((north - south) / ph);
            if ((long)w * h > 400_000_000L) throw new InvalidDataException("The terrain's elevation is too large to load.");
            var data = new float[(long)w * h];
            for (long i = 0; i < data.LongLength; i++) data[i] = float.NaN;
            foreach (var g in grids)
            {
                // Target pixels inside this cell, filled from the cell's nearest post (cells share their edge posts).
                int c0 = Math.Max(0, (int)Math.Floor((g.GeoRef.OriginX - west) / pw + 1e-6));
                int c1 = Math.Min(w - 1, (int)Math.Ceiling((g.GeoRef.OriginX + g.Width * g.GeoRef.PixelW - west) / pw - 1e-6) - 1);
                int r0 = Math.Max(0, (int)Math.Floor((north - g.GeoRef.OriginY) / ph + 1e-6));
                int r1 = Math.Min(h - 1, (int)Math.Ceiling((north - (g.GeoRef.OriginY + g.Height * g.GeoRef.PixelH)) / ph - 1e-6) - 1);
                for (int r = r0; r <= r1; r++)
                {
                    double lat = north - (r + 0.5) * ph;
                    int sr = (int)Math.Floor((lat - g.GeoRef.OriginY) / g.GeoRef.PixelH);
                    if (sr < 0 || sr >= g.Height) continue;
                    for (int c = c0; c <= c1; c++)
                    {
                        double lon = west + (c + 0.5) * pw;
                        int sc = (int)Math.Floor((lon - g.GeoRef.OriginX) / g.GeoRef.PixelW);
                        if (sc < 0 || sc >= g.Width) continue;
                        float v = g.Data[(long)sr * g.Width + sc];
                        if (!float.IsNaN(v)) data[(long)r * w + c] = v;
                    }
                }
            }
            return new ElevationGrid
            {
                Width = w, Height = h, Data = data,
                GeoRef = new GeoRef { OriginX = west, OriginY = north, PixelW = pw, PixelH = -ph, Crs = Crs.Wgs84 },
            };
        }
    }
}
