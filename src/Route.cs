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

        /// <summary>What a point is called: its own name, else SP for the first, RP for the last, or its number.</summary>
        public static string Label(CotEvent r, int i)
        {
            string n = i >= 0 && i < r.PointNames.Count ? r.PointNames[i] : "";
            if (!string.IsNullOrWhiteSpace(n)) return n;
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
                sb.Append($"<link uid=\"{X(r.Uid)}-{i + 1}\" callsign=\"{X(Label(r, i))}\" type=\"b-m-p-w\" point=\"{N(r.Points[i].Lat)},{N(r.Points[i].Lon)}\" remarks=\"\" relation=\"c\"/>");
            sb.Append($"<link_attr planningmethod=\"Infil\" color=\"{colour}\" method=\"Driving\" prefix=\"CP\" style=\"0\" type=\"Vehicle\" stroke=\"{weight}\" direction=\"Infil\" routetype=\"Primary\" order=\"Ascending Check Points\"/>");
            sb.Append($"<strokeColor value=\"{colour}\"/><strokeWeight value=\"{weight}\"/><color value=\"{colour}\"/><__routeinfo><__navcues/></__routeinfo>");
            sb.Append($"<contact callsign=\"{X(r.Callsign)}\"/><remarks>{X(r.Remarks)}</remarks><archive/><labels_on value=\"false\"/><__tabtak/></detail></event>");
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
        public RouteStep Update(IList<GeoPoint> route, double lat, double lon, double speed)
        {
            var p = Ordered(route);
            if (p.Count == 0) return RouteStep.None;
            Step = Math.Max(0, Math.Min(Step, p.Count - 1));
            double reach = Reach(speed), d = GeoMath.Distance(lat, lon, p[Step].Lat, p[Step].Lon);
            bool passed = Step > 0 && d < Math.Max(3 * reach, MaxReach) && Along(p[Step - 1], p[Step], lat, lon, out _) >= 1;
            if (d > reach && !passed) return RouteStep.None;
            if (Step == p.Count - 1) return RouteStep.Arrived;
            Step++;
            return RouteStep.Reached;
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
