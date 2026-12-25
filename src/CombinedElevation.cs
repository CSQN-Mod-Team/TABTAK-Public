using System;
using System.Collections.Generic;
using System.IO;

namespace ArmaTakMap
{
    /// <summary>
    /// One DTED database for the whole world: &lt;elevation folder&gt;/combined/DTED/eXXX/nYY.dt2 (or .dt1, .dt0), plain or gzipped.
    /// Cells are read from disk as they are needed and only the last few are kept.
    /// </summary>
    public class CombinedElevation : IElevationSource
    {
        public const string Folder = "combined";
        const int Keep = 3;

        readonly string _dted;
        readonly object _lock = new object();
        readonly List<KeyValuePair<string, ElevationGrid>> _cells = new List<KeyValuePair<string, ElevationGrid>>();

        CombinedElevation(string dted) { _dted = dted; }

        /// <summary>The database under an elevation folder, or null if there is none.</summary>
        public static CombinedElevation Find(string root)
        {
            if (string.IsNullOrEmpty(root)) return null;
            string dted = Path.Combine(root, Folder, "DTED");
            return Directory.Exists(dted) ? new CombinedElevation(dted) : null;
        }

        public string Root => _dted;

        /// <summary>The cell holding a position, as "e036/n32".</summary>
        public static string CellName(double lat, double lon)
        {
            int y = (int)Math.Floor(lat), x = (int)Math.Floor(lon);
            return (x < 0 ? "w" : "e") + Math.Abs(x).ToString("000") + "/" + (y < 0 ? "s" : "n") + Math.Abs(y).ToString("00");
        }

        string CellPath(string name)
        {
            string stem = Path.Combine(_dted, name.Replace('/', Path.DirectorySeparatorChar));
            foreach (var ext in new[] { ".dt2d.gz", ".dt2", ".dt2.gz", ".dt1", ".dt1.gz", ".dt0", ".dt0.gz" })
                if (File.Exists(stem + ext)) return stem + ext;
            return null;
        }

        public bool Has(string name) => CellPath(name) != null;

        HashSet<string> _worlds;

        /// <summary>
        /// Whether the database was made from this Arma terrain's heights, going by the index.json beside its DTED
        /// folder: then it may answer for a terrain that has no folder of its own.
        /// </summary>
        public bool Holds(string world)
        {
            if (string.IsNullOrEmpty(world)) return false;
            lock (_lock)
            {
                if (_worlds == null)
                {
                    _worlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        string index = Path.Combine(Path.GetDirectoryName(_dted), "index.json");
                        if (File.Exists(index) && new Terrain.Json(File.ReadAllText(index)).Value() is Dictionary<string, object> top
                            && top.TryGetValue("order_low_to_high", out var o) && o is List<object> sources)
                            foreach (var source in sources)
                                if (source is string s && s.StartsWith("Arma ", StringComparison.Ordinal)) _worlds.Add(s.Substring(5));
                    }
                    catch (Exception ex) { AppLog.Info("Elevation index not read: " + ex.Message); }
                }
                return _worlds.Contains(world.Trim());
            }
        }

        /// <summary>One cell's grid, or null if the database has none there (or it can't be read).</summary>
        public ElevationGrid Cell(string name)
        {
            lock (_lock)
            {
                int i = _cells.FindIndex(c => c.Key == name);
                if (i >= 0)
                {
                    var had = _cells[i];
                    _cells.RemoveAt(i); _cells.Add(had);
                    return had.Value;
                }
                ElevationGrid g = null;
                string path = CellPath(name);
                if (path != null)
                    try { g = ElevationGrid.LoadDted(TerrainElevation.ReadCell(path)); g.ComputeRange(); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { g = null; }
                _cells.Add(new KeyValuePair<string, ElevationGrid>(name, g));
                if (_cells.Count > Keep) _cells.RemoveAt(0);
                return g;
            }
        }

        public double Sample(double lat, double lon)
        {
            if (double.IsNaN(lat) || double.IsNaN(lon) || lat < -90 || lat >= 90 || lon < -180 || lon >= 180) return double.NaN;
            return Cell(CellName(lat, lon))?.Sample(lat, lon) ?? double.NaN;
        }
    }

    /// <summary>The terrain's own heights where it has them, the combined database everywhere else.</summary>
    public class LayeredElevation : IElevationSource
    {
        readonly IElevationSource _top, _under;
        public LayeredElevation(IElevationSource top, IElevationSource under) { _top = top; _under = under; }

        public double Sample(double lat, double lon)
        {
            double z = _top.Sample(lat, lon);
            return double.IsNaN(z) ? _under.Sample(lat, lon) : z;
        }
    }
}
