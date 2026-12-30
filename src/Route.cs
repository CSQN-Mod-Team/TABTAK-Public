using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>
    /// A route (TAK's b-m-r): points in order, each a &lt;link point&gt; with its name, as ATAK, WinTAK and ArmaTAK
    /// send them. The names kept in CotEvent.PointNames go with CotEvent.Points, one each.
    /// </summary>
    public static class Routes
    {
        /// <summary>A name TABTAK gave a point itself: it is given again when points are added or taken away.</summary>
        static readonly Regex AutoName = new Regex(@"^(SP|RP|CP[0-9]+)?$", RegexOptions.CultureInvariant);

        public const int MaxName = 40;
        /// <summary>The name (in CotEvent.PointNames) of a point that only shapes the line along a road.</summary>
        public const string Via = "\u0001";
        /// <summary>A road route is thinned to this many points: ArmaTAK takes 500, and it must fit one UDP packet.</summary>
        public const int MaxRoadPoints = 450;
        /// <summary>A tapped point this close to a road is put on it.</summary>
        public const double OnRoadWithin = 150;

        public static bool IsVia(CotEvent r, int i) => i > 0 && i < r.Points.Count - 1 && i < r.PointNames.Count && r.PointNames[i] == Via;

        /// <summary>Which points of the route are its own (not only there to shape a road): all of them, but for a road route.</summary>
        public static List<int> Waypoints(CotEvent r) => Enumerable.Range(0, r.Points.Count).Where(i => !IsVia(r, i)).ToList();

        /// <summary>Metres along the route between two of its points.</summary>
        public static double Between(IList<GeoPoint> pts, int from, int to)
        {
            double d = 0;
            for (int i = Math.Max(0, from) + 1; i <= to && i < pts.Count; i++)
                d += GeoMath.Distance(pts[i - 1].Lat, pts[i - 1].Lon, pts[i].Lat, pts[i].Lon);
            return d;
        }

        /// <summary>
        /// Lays a route through the waypoints along the roads: a leg with no way by road stays a straight line.
        /// names go with waypoints (null: SP, CP1 ... RP). Returns how many legs are straight. road: the way by
        /// road between two spots, or null.
        /// </summary>
        public static int Lay(CotEvent r, IList<GeoPoint> waypoints, IList<string> names, Func<GeoPoint, GeoPoint, List<GeoPoint>> road)
        {
            int straight = 0;
            var legs = new List<List<GeoPoint>>();
            for (int i = 1; i < waypoints.Count; i++)
            {
                var leg = road?.Invoke(waypoints[i - 1], waypoints[i]);
                if (leg == null) { straight++; leg = new List<GeoPoint>(); }
                legs.Add(leg);
            }
            // A waypoint sits where its road leg starts (the last one: where it ends) when that is near the tap.
            var at = waypoints.ToList();
            for (int i = 0; i < at.Count; i++)
            {
                var leg = i < legs.Count ? legs[i] : legs.Count > 0 ? legs[i - 1] : null;
                if (leg == null || leg.Count == 0) continue;
                var p = i < legs.Count ? leg[0] : leg[leg.Count - 1];
                if (GeoMath.Distance(p.Lat, p.Lon, at[i].Lat, at[i].Lon) <= OnRoadWithin) at[i] = p;
            }
            double tolerance = 3;
            List<GeoPoint> pts; List<string> labels;
            while (true)
            {
                pts = new List<GeoPoint>(); labels = new List<string>();
                for (int i = 0; i < at.Count; i++)
                {
                    pts.Add(at[i]);
                    labels.Add(names != null && i < names.Count ? names[i] : "");
                    if (i >= legs.Count || legs[i].Count == 0) continue;
                    var line = new List<GeoPoint> { at[i] };
                    line.AddRange(legs[i]);
                    line.Add(at[i + 1]);
                    var kept = Simplify(line, tolerance);
                    for (int k = 1; k < kept.Count - 1; k++) { pts.Add(kept[k]); labels.Add(Via); }
                }
                if (pts.Count <= MaxRoadPoints || tolerance > 2000) break;
                tolerance *= 1.6;
            }
            r.Points.Clear(); r.Points.AddRange(pts);
            r.PointNames.Clear(); r.PointNames.AddRange(labels);
            r.ByRoad = true;
            Renumber(r);
            return straight;
        }

        /// <summary>Douglas-Peucker: the fewest of the points that stay within <paramref name="tolerance"/> metres of the line.
        /// Points within a metre of the one before are dropped.</summary>
        public static List<GeoPoint> Simplify(IList<GeoPoint> line, double tolerance)
        {
            var p = new List<GeoPoint>();
            for (int i = 0; i < line.Count; i++)
                if (p.Count == 0 || GeoMath.Distance(p[p.Count - 1].Lat, p[p.Count - 1].Lon, line[i].Lat, line[i].Lon) > 1) p.Add(line[i]);
                else if (i == line.Count - 1) p[p.Count - 1] = line[i];
            if (p.Count < 3) return p;
            var keep = new bool[p.Count];
            keep[0] = keep[p.Count - 1] = true;
            var todo = new Stack<(int, int)>();
            todo.Push((0, p.Count - 1));
            while (todo.Count > 0)
            {
                var (a, b) = todo.Pop();
                double far = tolerance; int at = -1;
                for (int i = a + 1; i < b; i++)
                {
                    RouteFollow.Along(p[a], p[b], p[i].Lat, p[i].Lon, out double off);
                    if (off > far) { far = off; at = i; }
                }
                if (at < 0) continue;
                keep[at] = true; todo.Push((a, at)); todo.Push((at, b));
            }
            return p.Where((_, i) => keep[i]).ToList();
        }

        /// <summary>Seconds to drive so far at a speed in km/h.</summary>
        public static double DriveSeconds(double metres, double kmh) => metres / (Math.Max(1, kmh) / 3.6);

        public static string FormatTime(double seconds)
        {
            int min = (int)Math.Round(seconds / 60);
            return min < 1 ? "<1 min" : min < 60 ? min + " min" : $"{min / 60} h {min % 60:00} min";
        }

        /// <summary>What a point is called: its own name, else SP for the first, RP for the last, or its number.</summary>
        public static string Label(CotEvent r, int i)
        {
            string n = i >= 0 && i < r.PointNames.Count ? r.PointNames[i] : "";
            if (IsVia(r, i)) return "";
            if (!string.IsNullOrWhiteSpace(n) && n != Via) return n;
            return i == 0 ? "SP" : i == r.Points.Count - 1 ? "RP" : "Point " + (i + 1);
        }

        /// <summary>Names the points of a route made here: SP, CP1, CP2 ... RP. A name somebody typed stays.</summary>
        public static void Renumber(CotEvent r)
        {
            while (r.PointNames.Count < r.Points.Count) r.PointNames.Add("");
            if (r.PointNames.Count > r.Points.Count) r.PointNames.RemoveRange(r.Points.Count, r.PointNames.Count - r.Points.Count);
            int cp = 0;
            for (int i = 0; i < r.Points.Count; i++)
            {
                if (r.PointNames[i] == Via)
                {
                    if (i > 0 && i < r.Points.Count - 1) continue;
                    r.PointNames[i] = "";
                }
                if (!AutoName.IsMatch(r.PointNames[i] ?? "")) continue;
                r.PointNames[i] = i == 0 ? "SP" : i == r.Points.Count - 1 ? "RP" : "CP" + (++cp);
            }
            if (r.Points.Count > 0) { r.Lat = r.Points[0].Lat; r.Lon = r.Points[0].Lon; }
        }

        /// <summary>The route's length in metres along its legs, from point <paramref name="from"/> on.</summary>
        public static double Length(IList<GeoPoint> pts, int from = 0)
        {
            double d = 0;
            for (int i = Math.Max(0, from) + 1; i < pts.Count; i++)
                d += GeoMath.Distance(pts[i - 1].Lat, pts[i - 1].Lon, pts[i].Lat, pts[i].Lon);
            return d;
        }

        static string N(double v) => v.ToString("0.0000000", CultureInfo.InvariantCulture);
        static string T(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        static string X(string s) => SecurityElement.Escape(s ?? "");

        /// <summary>The route as ATAK writes one: every point a waypoint link with its name, then the route's attributes.</summary>
        public static string Xml(CotEvent r, TimeSpan life)
        {
            var now = DateTime.UtcNow;
            string colour = (r.StrokeArgb ?? unchecked((int)0xFFFF0000)).ToString(CultureInfo.InvariantCulture);
            string weight = (double.IsNaN(r.StrokeWeight) ? 3.0 : r.StrokeWeight).ToString("0.0#", CultureInfo.InvariantCulture);
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.Append($"<event version=\"2.0\" uid=\"{X(r.Uid)}\" type=\"{CotEvent.RouteType}\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now + life)}\" how=\"h-e\">");
            sb.Append($"<point lat=\"{N(r.Lat)}\" lon=\"{N(r.Lon)}\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail>");
            for (int i = 0; i < r.Points.Count; i++)
                if (IsVia(r, i))
                    sb.Append($"<link uid=\"{X(r.Uid)}-{i + 1}\" callsign=\"\" type=\"b-m-p-c\" point=\"{N(r.Points[i].Lat)},{N(r.Points[i].Lon)}\" relation=\"c\"/>");
                else
                    sb.Append($"<link uid=\"{X(r.Uid)}-{i + 1}\" callsign=\"{X(Label(r, i))}\" type=\"b-m-p-w\" point=\"{N(r.Points[i].Lat)},{N(r.Points[i].Lon)}\" remarks=\"\" relation=\"c\"/>");
            sb.Append($"<link_attr planningmethod=\"Infil\" color=\"{colour}\" method=\"Driving\" prefix=\"CP\" style=\"0\" type=\"Vehicle\" stroke=\"{weight}\" direction=\"Infil\" routetype=\"Primary\" order=\"Ascending Check Points\"/>");
            sb.Append($"<strokeColor value=\"{colour}\"/><strokeWeight value=\"{weight}\"/><color value=\"{colour}\"/><__routeinfo><__navcues/></__routeinfo>");
            sb.Append($"<contact callsign=\"{X(r.Callsign)}\"/><remarks>{X(r.Remarks)}</remarks><archive/><labels_on value=\"false\"/>{(r.ByRoad ? "<__tabtak roads=\"true\"/>" : "<__tabtak/>")}</detail></event>");
            return sb.ToString();
        }
    }

    /// <summary>What following a route has just done.</summary>
    public enum RouteStep { None, Reached, Arrived }

    /// <summary>
    /// Following a route: which point is next, and when it counts as reached. Points are numbered as on the route;
    /// backwards runs them from the last to the first.
    /// </summary>
    public class RouteFollow
    {
        public string Uid;
        public bool Backwards;
        /// <summary>Which point is next, counted in the direction of travel.</summary>
        public int Step;

        /// <summary>A point is reached within this many metres, more at speed (4 s of travel), up to <see cref="MaxReach"/>.</summary>
        public const double MinReach = 25, MaxReach = 150;
        /// <summary>Further than this from every leg, following starts at the first point instead of joining part way.</summary>
        public const double JoinWithin = 300;

        public static double Reach(double speed) => double.IsNaN(speed) ? MinReach : Math.Max(MinReach, Math.Min(MaxReach, speed * 4));

        /// <summary>The route's own number for a step.</summary>
        public int Index(int step, int count) => Backwards ? count - 1 - step : step;

        public List<GeoPoint> Ordered(IList<GeoPoint> pts) => Backwards ? pts.Reverse().ToList() : pts.ToList();

        /// <summary>Where to start: the end of the leg nearest to you, or the first point when you are away from the route.</summary>
        public void Join(IList<GeoPoint> route, double lat, double lon)
        {
            var p = Ordered(route);
            Step = 0;
            double best = JoinWithin;
            for (int i = 1; i < p.Count; i++)
            {
                double along = Along(p[i - 1], p[i], lat, lon, out double off);
                if (off >= best) continue;
                best = off;
                Step = i == 1 && along <= 0 ? 0 : i;
            }
        }

        /// <summary>
        /// Moves on when the next point is reached: within reach of it, or gone past the end of the leg to it while
        /// still close (a corner cut, or a fast aircraft between two position reports).
        /// </summary>
        public RouteStep Update(IList<GeoPoint> route, double lat, double lon, double speed, Func<int, bool> via = null)
        {
            var p = Ordered(route);
            if (p.Count == 0) return RouteStep.None;
            Step = Math.Max(0, Math.Min(Step, p.Count - 1));
            if (via != null && via(Index(Step, p.Count)))
            {
                // Along a road: move on with you through the points that only shape it, as far as the next real one.
                int to = NextStop(p.Count, via);
                double best = Math.Max(60, Reach(speed)), ahead = 0;
                int target = Step;
                // The leg you are on and the next are always looked at, however long, and more while they are close.
                for (int i = Math.Max(1, Step), first = i; i <= to && ahead < 700; i++)
                {
                    double along = Along(p[i - 1], p[i], lat, lon, out double off);
                    if (off < best) { best = off; target = along >= 1 ? Math.Min(i + 1, to) : i; }
                    if (i > first) ahead += GeoMath.Distance(p[i - 1].Lat, p[i - 1].Lon, p[i].Lat, p[i].Lon);
                }
                Step = Math.Max(Step, target);
                if (Step != to) return RouteStep.None;
            }
            double reach = Reach(speed), d = GeoMath.Distance(lat, lon, p[Step].Lat, p[Step].Lon);
            bool passed = Step > 0 && d < Math.Max(3 * reach, MaxReach) && Along(p[Step - 1], p[Step], lat, lon, out _) >= 1;
            if (d > reach && !passed) return RouteStep.None;
            if (Step == p.Count - 1) return RouteStep.Arrived;
            Step++;
            return RouteStep.Reached;
        }

        /// <summary>The step of the next point that is not only shaping a road (this one, when it is real).</summary>
        public int NextStop(int count, Func<int, bool> via)
        {
            int s = Math.Max(0, Math.Min(Step, count - 1));
            while (s < count - 1 && via(Index(s, count))) s++;
            return s;
        }

        /// <summary>The step of the real point before the next one.</summary>
        public int PreviousStop(int count, Func<int, bool> via)
        {
            int s = NextStop(count, via) - 1;
            while (s > 0 && via(Index(s, count))) s--;
            return Math.Max(0, s);
        }

        /// <summary>Metres still to go: to the next point, then along the rest of the route.</summary>
        public double Remaining(IList<GeoPoint> route, double lat, double lon)
        {
            var p = Ordered(route);
            if (p.Count == 0) return 0;
            int s = Math.Max(0, Math.Min(Step, p.Count - 1));
            return GeoMath.Distance(lat, lon, p[s].Lat, p[s].Lon) + Routes.Length(p, s);
        }

        /// <summary>How far along the leg a-b a position is (0 at a, 1 at b), and how far off the leg in metres.</summary>
        public static double Along(GeoPoint a, GeoPoint b, double lat, double lon, out double off)
        {
            double k = 111320.0, c = Math.Cos(a.Lat * Math.PI / 180);
            double bx = (b.Lon - a.Lon) * k * c, by = (b.Lat - a.Lat) * k, px = (lon - a.Lon) * k * c, py = (lat - a.Lat) * k;
            double len = bx * bx + by * by;
            double t = len <= 0 ? 0 : (px * bx + py * by) / len;
            double u = Math.Max(0, Math.Min(1, t));
            off = Math.Sqrt((px - u * bx) * (px - u * bx) + (py - u * by) * (py - u * by));
            return t;
        }
    }
}
