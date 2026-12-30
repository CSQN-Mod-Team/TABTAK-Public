using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// The roads of one Arma terrain, read from a road file (&lt;world&gt;.roads.gz), and the way along them from one
    /// spot to another. The file is text: "TABTAKROADS 1", the worldName, "south west north east", then one road
    /// piece per line: its class (0 main road, 1 road, 2 track) and its points in millionths of a degree, the first
    /// absolute and the rest as differences from the point before. Nothing of it is built into TABTAK.
    /// </summary>
    public class RoadGraph
    {
        public const string Ext = ".roads.gz";
        /// <summary>A tap further than this from every road is not put on one.</summary>
        public const double SnapWithin = 400;

        const double JoinNodes = 2.0;    // metres: ends this close are one point
        const double JoinEnds = 12.0;    // metres: a road that stops this short of another is joined to it
        const double Cell = 100.0;
        /// <summary>How much longer a road feels than it is, so a main road is preferred to a track beside it.</summary>
        static readonly double[] Weight = { 1.0, 1.15, 1.7 };
        const int MaxNodes = 1500000, MaxChars = 80 << 20;

        public string World = "";
        public double South, West, North, East;

        struct Edge { public int A, B; public float Length; public byte Class; }

        readonly List<double> _x = new List<double>(), _y = new List<double>();
        readonly List<Edge> _edges = new List<Edge>();
        readonly Dictionary<long, List<int>> _nodeCells = new Dictionary<long, List<int>>();
        readonly Dictionary<long, List<int>> _edgeCells = new Dictionary<long, List<int>>();
        List<int>[] _at;    // the edges at each node
        int[] _part;        // which connected piece of the network each node is in
        double _lat0, _lon0, _kx;
        const double Ky = 111320.0;

        public int Nodes => _x.Count;

        public bool Covers(double lat, double lon) => lat >= South && lat <= North && lon >= West && lon <= East;
        public double Area => (North - South) * (East - West);

        double X(double lon) => (lon - _lon0) * _kx;
        double Y(double lat) => (lat - _lat0) * Ky;
        GeoPoint Geo(double x, double y) => new GeoPoint(_lat0 + y / Ky, _lon0 + x / _kx);

        // ---------- reading ----------

        /// <summary>The worldName and bounds at the head of a road file, without reading the roads.</summary>
        public static RoadGraph ReadHead(string path)
        {
            using (var f = File.OpenRead(path))
            using (var z = new GZipStream(f, CompressionMode.Decompress))
            using (var r = new StreamReader(z))
                return Head(r);
        }

        static RoadGraph Head(TextReader r)
        {
            if (r.ReadLine() != "TABTAKROADS 1") throw new InvalidDataException("not a road file");
            var g = new RoadGraph { World = (r.ReadLine() ?? "").Trim().ToLowerInvariant() };
            var b = (r.ReadLine() ?? "").Split(' ');
            double N(int i) => double.Parse(b[i], CultureInfo.InvariantCulture);
            if (b.Length != 4) throw new InvalidDataException("a road file without bounds");
            g.South = N(0); g.West = N(1); g.North = N(2); g.East = N(3);
            if (!(g.South >= -90 && g.North <= 90 && g.South <= g.North && g.West >= -180 && g.East <= 180 && g.West <= g.East))
                throw new InvalidDataException("a road file with impossible bounds");
            g._lat0 = (g.South + g.North) / 2; g._lon0 = (g.West + g.East) / 2;
            g._kx = Ky * Math.Max(0.01, Math.Cos(g._lat0 * Math.PI / 180));
            return g;
        }

        public static RoadGraph Load(string path)
        {
            using (var f = File.OpenRead(path))
                return Load(f);
        }

        public static RoadGraph Load(Stream gz)
        {
            using (var z = new GZipStream(gz, CompressionMode.Decompress, true))
            using (var r = new StreamReader(z))
            {
                var g = Head(r);
                long chars = 0;
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if ((chars += line.Length) > MaxChars) throw new InvalidDataException("the road file is too large");
                    g.AddPiece(line);
                }
                g.Finish();
                return g;
            }
        }

        void AddPiece(string line)
        {
            var p = line.Split(' ');
            if (p.Length < 5 || !int.TryParse(p[0], out int c) || c < 0 || c > 2) return;
            long lat = 0, lon = 0;
            int prev = -1;
            for (int i = 1; i + 1 < p.Length; i += 2)
            {
                if (!long.TryParse(p[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long a) ||
                    !long.TryParse(p[i + 1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long b)) return;
                lat += a; lon += b;
                if (Math.Abs(lat) > 90000000 || Math.Abs(lon) > 180000000) return;
                int n = Node(X(lon / 1e6), Y(lat / 1e6));
                if (prev >= 0 && prev != n) AddEdge(prev, n, (byte)c);
                prev = n;
            }
        }

        // Not the two halves of a long: a long hashes as the XOR of its halves, so a grid of cells would pile up.
        static long Key(int cx, int cy) => cx * 1000003L + cy;
        static int C(double v) => (int)Math.Floor(v / Cell);

        static void Put(Dictionary<long, List<int>> cells, long key, int value)
        {
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
            list.Add(value);
        }

        int Node(double x, double y)
        {
            for (int cx = C(x - JoinNodes); cx <= C(x + JoinNodes); cx++)
                for (int cy = C(y - JoinNodes); cy <= C(y + JoinNodes); cy++)
                    if (_nodeCells.TryGetValue(Key(cx, cy), out var list))
                        foreach (int i in list)
                            if (Math.Abs(_x[i] - x) <= JoinNodes && Math.Abs(_y[i] - y) <= JoinNodes) return i;
            if (_x.Count >= MaxNodes) throw new InvalidDataException("the road file has too many points");
            _x.Add(x); _y.Add(y);
            Put(_nodeCells, Key(C(x), C(y)), _x.Count - 1);
            return _x.Count - 1;
        }

        double Dist(int a, int b) { double dx = _x[a] - _x[b], dy = _y[a] - _y[b]; return Math.Sqrt(dx * dx + dy * dy); }

        void AddEdge(int a, int b, byte cls)
        {
            int e = _edges.Count;
            _edges.Add(new Edge { A = a, B = b, Length = (float)Dist(a, b), Class = cls });
            Index(e);
        }

        void Index(int e)
        {
            var ed = _edges[e];
            for (int cx = C(Math.Min(_x[ed.A], _x[ed.B])); cx <= C(Math.Max(_x[ed.A], _x[ed.B])); cx++)
                for (int cy = C(Math.Min(_y[ed.A], _y[ed.B])); cy <= C(Math.Max(_y[ed.A], _y[ed.B])); cy++)
                    Put(_edgeCells, Key(cx, cy), e);
        }

        /// <summary>Where on a segment the nearest spot to (x, y) is (0 to 1), and how far off it.</summary>
        double Project(Edge e, double x, double y, out double off)
        {
            double ax = _x[e.A], ay = _y[e.A], bx = _x[e.B] - ax, by = _y[e.B] - ay, len = bx * bx + by * by;
            double t = len <= 0 ? 0 : Math.Max(0, Math.Min(1, ((x - ax) * bx + (y - ay) * by) / len));
            double dx = x - ax - t * bx, dy = y - ay - t * by;
            off = Math.Sqrt(dx * dx + dy * dy);
            return t;
        }

        /// <summary>
        /// Joins roads that stop just short of each other (the game draws a side road up to the edge of the road it
        /// meets), then works out which points can be reached from which.
        /// </summary>
        void Finish()
        {
            var degree = new int[_x.Count];
            foreach (var e in _edges) { degree[e.A]++; degree[e.B]++; }
            int ends = degree.Length;
            for (int n = 0; n < ends; n++)
            {
                if (degree[n] != 1) continue;
                double x = _x[n], y = _y[n], best = JoinEnds, bestT = 0;
                int found = -1;
                for (int cx = C(x - JoinEnds); cx <= C(x + JoinEnds); cx++)
                    for (int cy = C(y - JoinEnds); cy <= C(y + JoinEnds); cy++)
                        if (_edgeCells.TryGetValue(Key(cx, cy), out var list))
                            foreach (int i in list)
                            {
                                var e = _edges[i];
                                // Not its own road: that segment, or one that ends where its own does.
                                if (e.A == n || e.B == n) continue;
                                double t = Project(e, x, y, out double off);
                                if (off < best) { best = off; bestT = t; found = i; }
                            }
                if (found < 0) continue;
                var hit = _edges[found];
                int to;
                if (bestT * hit.Length <= JoinNodes) to = hit.A;
                else if ((1 - bestT) * hit.Length <= JoinNodes) to = hit.B;
                else
                {
                    to = Node(_x[hit.A] + (_x[hit.B] - _x[hit.A]) * bestT, _y[hit.A] + (_y[hit.B] - _y[hit.A]) * bestT);
                    if (to != hit.A && to != hit.B)
                    {
                        _edges[found] = new Edge { A = hit.A, B = to, Length = (float)Dist(hit.A, to), Class = hit.Class };
                        AddEdge(to, hit.B, hit.Class);
                    }
                }
                if (to != n) AddEdge(n, to, hit.Class);
            }
            _at = new List<int>[_x.Count];
            for (int i = 0; i < _at.Length; i++) _at[i] = new List<int>(2);
            for (int i = 0; i < _edges.Count; i++) { _at[_edges[i].A].Add(i); _at[_edges[i].B].Add(i); }
            _part = new int[_x.Count];
            var stack = new Stack<int>();
            for (int i = 0, part = 0; i < _part.Length; i++)
            {
                if (_part[i] != 0) continue;
                _part[i] = ++part; stack.Push(i);
                while (stack.Count > 0)
                {
                    int n = stack.Pop();
                    foreach (int ei in _at[n])
                    {
                        int m = _edges[ei].A == n ? _edges[ei].B : _edges[ei].A;
                        if (_part[m] == 0) { _part[m] = part; stack.Push(m); }
                    }
                }
            }
        }

        // ---------- the way ----------

        /// <summary>A spot on a road.</summary>
        public struct Spot
        {
            internal int Edge;
            internal double T;
            /// <summary>How far the tap was from it, metres.</summary>
            public double Off;
            public GeoPoint At;
        }

        /// <summary>The roads near a spot, nearest first: the nearest of each connected piece of the network.</summary>
        List<Spot> Near(double lat, double lon)
        {
            double x = X(lon), y = Y(lat);
            var best = new Dictionary<int, Spot>();
            for (int cx = C(x - SnapWithin); cx <= C(x + SnapWithin); cx++)
                for (int cy = C(y - SnapWithin); cy <= C(y + SnapWithin); cy++)
                    if (_edgeCells.TryGetValue(Key(cx, cy), out var list))
                        foreach (int i in list)
                        {
                            var e = _edges[i];
                            double t = Project(e, x, y, out double off);
                            if (off > SnapWithin) continue;
                            int part = _part[e.A];
                            if (best.TryGetValue(part, out var had) && had.Off <= off) continue;
                            best[part] = new Spot { Edge = i, T = t, Off = off, At = Geo(_x[e.A] + (_x[e.B] - _x[e.A]) * t, _y[e.A] + (_y[e.B] - _y[e.A]) * t) };
                        }
            return best.Values.OrderBy(s => s.Off).ToList();
        }

        /// <summary>The nearest spot on a road, or null when none is within <see cref="SnapWithin"/>.</summary>
        public Spot? Snap(double lat, double lon)
        {
            var n = Near(lat, lon);
            return n.Count > 0 ? n[0] : (Spot?)null;
        }

        /// <summary>
        /// The way by road from one spot to another: from the road nearest the first, along the roads, to the road
        /// nearest the second. Null when either is away from every road or the two roads don't connect.
        /// </summary>
        public List<GeoPoint> Route(GeoPoint from, GeoPoint to)
        {
            var a = Near(from.Lat, from.Lon);
            var b = Near(to.Lat, to.Lon);
            // A short stub by a tap may lead nowhere: take the closest pair that is connected.
            var pair = a.SelectMany(s => b.Where(t => _part[_edges[s.Edge].A] == _part[_edges[t.Edge].A]).Select(t => new { s, t }))
                        .OrderBy(p => p.s.Off + p.t.Off).FirstOrDefault();
            if (pair == null) return null;
            return Between(pair.s, pair.t);
        }

        List<GeoPoint> Between(Spot s, Spot t)
        {
            var se = _edges[s.Edge];
            var te = _edges[t.Edge];
            if (s.Edge == t.Edge) return new List<GeoPoint> { s.At, t.At };
            // A* over the points, weighted by the kind of road; it ends at the far spot by one of its segment's ends.
            double tx = X(t.At.Lon), ty = Y(t.At.Lat);
            double H(int n) { double dx = _x[n] - tx, dy = _y[n] - ty; return Math.Sqrt(dx * dx + dy * dy); }
            var cost = new Dictionary<int, double>();
            var came = new Dictionary<int, int>();
            var open = new Heap();
            void Reach(int n, double c, int from)
            {
                if (cost.TryGetValue(n, out double had) && had <= c) return;
                cost[n] = c; came[n] = from;
                open.Push(c + H(n), c, n);
            }
            Reach(se.A, s.T * se.Length * Weight[se.Class], -1);
            Reach(se.B, (1 - s.T) * se.Length * Weight[se.Class], -1);
            double best = double.MaxValue;
            int last = -1;
            while (open.Count > 0)
            {
                open.Pop(out double rank, out double c, out int n);
                if (rank >= best) break;
                if (c > cost[n]) continue;
                if (n == te.A || n == te.B)
                {
                    double whole = c + (n == te.A ? t.T : 1 - t.T) * te.Length * Weight[te.Class];
                    if (whole < best) { best = whole; last = n; }
                }
                foreach (int ei in _at[n])
                {
                    var e = _edges[ei];
                    Reach(e.A == n ? e.B : e.A, c + e.Length * Weight[e.Class], n);
                }
            }
            if (last < 0) return null;
            var path = new List<GeoPoint> { t.At };
            for (int n = last; n >= 0; n = came[n]) path.Add(Geo(_x[n], _y[n]));
            path.Add(s.At);
            path.Reverse();
            return path;
        }

        /// <summary>A binary heap, smallest first (.NET Framework has none).</summary>
        class Heap
        {
            readonly List<(double Rank, double Cost, int Node)> _items = new List<(double, double, int)>();
            public int Count => _items.Count;

            public void Push(double rank, double cost, int node)
            {
                _items.Add((rank, cost, node));
                int i = _items.Count - 1;
                while (i > 0)
                {
                    int up = (i - 1) / 2;
                    if (_items[up].Rank <= _items[i].Rank) break;
                    (_items[up], _items[i]) = (_items[i], _items[up]);
                    i = up;
                }
            }

            public void Pop(out double rank, out double cost, out int node)
            {
                (rank, cost, node) = _items[0];
                _items[0] = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                int i = 0;
                while (true)
                {
                    int c = 2 * i + 1;
                    if (c >= _items.Count) return;
                    if (c + 1 < _items.Count && _items[c + 1].Rank < _items[c].Rank) c++;
                    if (_items[i].Rank <= _items[c].Rank) return;
                    (_items[i], _items[c]) = (_items[c], _items[i]);
                    i = c;
                }
            }
        }
    }
}
