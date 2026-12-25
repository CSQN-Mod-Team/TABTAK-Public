using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ArmaTakMap
{
    /// <summary>
    /// One DTED database for the whole world: &lt;elevation folder&gt;/combined/DTED/eXXX/nYY.dt2 (or .dt1, .dt0), plain or gzipped.
    /// Cells are read from disk as they are needed and only the last few are kept.
    /// </summary>
    public class CombinedElevation : ISlowElevation
    {
        public const string Folder = "combined";
        const int Keep = 3;

        readonly string _dted;
        readonly object _lock = new object();   // never held while a file is read
        /// <summary>The cells asked for last, newest at the end; null for one the database does not have.</summary>
        readonly List<KeyValuePair<string, Lazy<ElevationGrid>>> _cells = new List<KeyValuePair<string, Lazy<ElevationGrid>>>();
        // What SampleSoon wants read next.
        string _wanted; Action _ready; bool _reading;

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

        /// <summary>One cell's grid, or null if the database has none there (or it can't be read). Waits for the disk.</summary>
        public ElevationGrid Cell(string name) => Slot(name)?.Value;

        /// <summary>The cell's place in memory; the file is read when its value is first asked for, once for everyone who waits.</summary>
        Lazy<ElevationGrid> Slot(string name)
        {
            lock (_lock)
            {
                int i = _cells.FindIndex(c => c.Key == name);
                Lazy<ElevationGrid> cell = null;
                if (i >= 0) { cell = _cells[i].Value; _cells.RemoveAt(i); }
                else if (CellPath(name) is string path) cell = new Lazy<ElevationGrid>(() => Read(name, path));
                _cells.Add(new KeyValuePair<string, Lazy<ElevationGrid>>(name, cell));
                // Cells the database does not have are counted apart, so that they never push out one with heights.
                bool Alike(KeyValuePair<string, Lazy<ElevationGrid>> c) => (c.Value == null) == (cell == null);
                if (_cells.Count(Alike) > Keep) _cells.RemoveAt(_cells.FindIndex(Alike));
                return cell;
            }
        }

        static ElevationGrid Read(string name, string path)
        {
            try { var g = ElevationGrid.LoadDted(TerrainElevation.ReadCell(path)); g.ComputeRange(); return g; }
            catch (Exception ex) { AppLog.Info("Elevation cell " + name + " not read: " + ex.Message); return null; }
        }

        public double Sample(double lat, double lon) => CellAt(lat, lon) is string name ? Cell(name)?.Sample(lat, lon) ?? double.NaN : double.NaN;

        public double SampleSoon(double lat, double lon, Action ready)
        {
            if (!(CellAt(lat, lon) is string name)) return double.NaN;
            lock (_lock)
            {
                int i = _cells.FindIndex(c => c.Key == name);
                bool known = i >= 0 ? _cells[i].Value?.IsValueCreated != false : !Has(name);
                if (known) return Sample(lat, lon);
                _wanted = name; _ready = ready;
                if (_reading) return double.NaN;
                _reading = true;
            }
            Task.Run((Action)ReadWanted);
            return double.NaN;
        }

        /// <summary>Reads the cell that was wanted last; those that were only passed on the way there are left out.</summary>
        void ReadWanted()
        {
            string name; Action ready;
            lock (_lock) { name = _wanted; ready = _ready; _wanted = null; _ready = null; }
            Cell(name);
            lock (_lock) { if (_wanted == null) _reading = false; else Task.Run((Action)ReadWanted); }
            ready?.Invoke();
        }

        static string CellAt(double lat, double lon) => lat >= -90 && lat < 90 && lon >= -180 && lon < 180 ? CellName(lat, lon) : null;
    }

    /// <summary>The terrain's own heights where it has them, the combined database everywhere else.</summary>
    public class LayeredElevation : ISlowElevation
    {
        readonly ElevationGrid _top;
        readonly ISlowElevation _under;
        public LayeredElevation(ElevationGrid top, ISlowElevation under) { _top = top; _under = under; }

        public double Sample(double lat, double lon)
        {
            double z = _top.Sample(lat, lon);
            return double.IsNaN(z) ? _under.Sample(lat, lon) : z;
        }

        public double SampleSoon(double lat, double lon, Action ready)
        {
            double z = _top.Sample(lat, lon);
            return double.IsNaN(z) ? _under.SampleSoon(lat, lon, ready) : z;
        }
    }
}
