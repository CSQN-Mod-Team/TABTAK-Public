using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>
    /// Drawing a shape with taps (v0.8.8). Drags may not reach TABTAK inside the tablet, so every
    /// shape can be drawn with taps alone; free draw follows the pointer between two taps (and also works
    /// with a drag). Shapes are sent like ATAK's drawing tools: circle u-d-c-c, ellipse u-d-c-e,
    /// rectangle u-d-r, polyline and free draw u-d-f (a closed polyline repeats its first point).
    /// </summary>
    public class ShapeTool
    {
        public static readonly string[] Kinds = { "circle", "rectangle", "ellipse", "polyline", "free", SupportByFire };

        /// <summary>The 2525C support by fire task: a friendly, present G*GPOAS drawn from four control points,
        /// the two ends of the firing position and then the tips of the two arrows.</summary>
        public const string SupportByFire = "sbf", SupportByFireSidc = "GFGPOAS--------";
        public static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["circle"] = "Circle", ["rectangle"] = "Rectangle", ["ellipse"] = "Ellipse", ["polyline"] = "Polyline", ["free"] = "Free draw", [SupportByFire] = "Support by fire",
        };

        /// <summary>v0.9.46, the Measure tool's kinds: TAK's pinned range and bearing line (u-rb-a), range rings
        /// (u-r-b-c-c) and bullseye (u-r-b-bullseye). Two taps each: where it starts, then how far it reaches.</summary>
        public static readonly string[] MeasureKinds = { "rbline", "rings", "bullseye" };
        static ShapeTool() { Names["rbline"] = "R&B line"; Names["rings"] = "Range rings"; Names["bullseye"] = "Bullseye"; }
        /// <summary>How many rings a "rings" shape gets (1 to 5): the second tap sets the outer one.</summary>
        public int RingCount = 3;
        public static readonly int MeasureArgb = unchecked((int)0xFFE6B414);

        /// <summary>A route (b-m-r), drawn like a polyline that never closes. Made with the Routes tool.</summary>
        public const string RouteKind = "route";
        public string Kind = "circle";
        public readonly List<GeoPoint> Pts = new List<GeoPoint>();
        /// <summary>Free draw: following the pointer (between the first and second tap, or during a drag).</summary>
        public bool Following;
        public int Argb = unchecked((int)0xFFFF0000);
        /// <summary>Called with the finished shape (no name or uid yet).</summary>
        public Action<CotEvent> Finished;
        /// <summary>Called whenever the draft changes, so the panel can refresh.</summary>
        public Action Changed;

        /// <summary>Routes that follow roads: where a tapped point goes, and the line laid between the points (with their names).</summary>
        public Func<GeoPoint, GeoPoint> Snap;
        public Action<CotEvent, IList<GeoPoint>> Lay;

        public void Reset() { Pts.Clear(); Following = false; Changed?.Invoke(); }
        public void SetKind(string kind) { if (Kinds.Contains(kind) || MeasureKinds.Contains(kind) || kind == RouteKind) Kind = kind; Reset(); }

        public string Hint
        {
            get
            {
                int n = Pts.Count;
                switch (Kind)
                {
                    case "rbline": return n == 0 ? "R&B line: tap where it starts." : "R&B line: tap where it ends.";
                    case "rings": return n == 0 ? "Range rings: tap the centre." : "Range rings: tap where the outer ring should reach.";
                    case "bullseye": return n == 0 ? "Bullseye: tap the centre." : "Bullseye: tap where its edge should reach.";
                    case "circle": return n == 0 ? "Circle: tap the centre." : "Circle: tap the edge.";
                    case "rectangle": return n == 0 ? "Rectangle: tap one corner." : "Rectangle: tap the opposite corner.";
                    case "ellipse": return n == 0 ? "Ellipse: tap the centre." : n == 1 ? "Ellipse: tap the end of the long axis." : "Ellipse: tap to set the width.";
                    case SupportByFire:
                        return n == 0 ? "Support by fire: tap one end of the firing position." :
                            n == 1 ? "Support by fire: tap the other end of the firing position." :
                            n == 2 ? "Support by fire: tap where the arrow from the first end points." :
                            "Support by fire: tap where the arrow from the second end points.";
                    case RouteKind:
                        return n == 0 ? "Route: tap the start point." :
                            n == 1 ? "Route: tap the next point." :
                            "Route: tap the next point. Tap the last point again to finish.";
                    case "polyline":
                        return n == 0 ? "Polyline: tap the first point." :
                            n == 1 ? "Polyline: tap the next point." :
                            "Polyline: tap the next point. Tap the last point again to finish, or the first point to close it.";
                    default:
                        return Following ? "Free draw: move to draw, tap to stop." : "Free draw: tap to start, then move the pointer (or drag) to draw.";
                }
            }
        }

        public bool CanFinish => (Kind == "polyline" || Kind == "free" || Kind == RouteKind) && Pts.Count >= 2;

        /// <summary>A tap on the map. nearFirst/nearLast: the tap was on the first or last point (in pixels).</summary>
        public void Tap(double lat, double lon, bool nearFirst, bool nearLast)
        {
            var p = new GeoPoint(lat, lon);
            switch (Kind)
            {
                case "circle":
                case "rectangle":
                case "rbline":
                case "rings":
                case "bullseye":
                    Pts.Add(p);
                    if (Pts.Count == 2) Finish(); else Changed?.Invoke();
                    break;
                case "ellipse":
                    Pts.Add(p);
                    if (Pts.Count == 3) Finish(); else Changed?.Invoke();
                    break;
                case SupportByFire:
                    if (Pts.Count == 1 && Metres(Pts[0], p) < 0.5) return;   // a double tap on the first end
                    Pts.Add(p);
                    if (Pts.Count == 4) Finish(); else Changed?.Invoke();
                    break;
                case RouteKind:
                    if (Snap != null) p = Snap(p);
                    nearLast = nearLast || (Pts.Count > 0 && Metres(Pts[Pts.Count - 1], p) < 1);   // the same spot on the road
                    if (Pts.Count >= 2 && nearLast) { Finish(); return; }
                    if (Pts.Count >= 1 && nearLast) return;   // a double tap on the first point
                    Pts.Add(p); Changed?.Invoke();
                    break;
                case "polyline":
                    if (Pts.Count >= 3 && nearFirst) { Pts.Add(Pts[0]); Finish(); return; }
                    if (Pts.Count >= 2 && nearLast) { Finish(); return; }
                    if (Pts.Count >= 1 && nearLast) return;   // a double tap on the first point
                    Pts.Add(p); Changed?.Invoke();
                    break;
                default:
                    if (!Following) { Pts.Clear(); Pts.Add(p); Following = true; Changed?.Invoke(); }
                    else { Add(p, 0); Following = false; if (Pts.Count >= 2) Finish(); else Changed?.Invoke(); }
                    break;
            }
        }

        /// <summary>Free draw: the pointer moved. minMetres keeps about one point every few pixels.</summary>
        public void Move(double lat, double lon, double minMetres)
        {
            if (Kind == "free" && Following) Add(new GeoPoint(lat, lon), minMetres);
        }

        /// <summary>Free draw with a drag: the button went down here.</summary>
        public void DragStart(double lat, double lon) { if (Kind != "free") return; Pts.Clear(); Pts.Add(new GeoPoint(lat, lon)); Following = true; Changed?.Invoke(); }
        public void DragEnd(double lat, double lon) { if (Kind != "free" || !Following) return; Add(new GeoPoint(lat, lon), 0); Following = false; if (Pts.Count >= 2) Finish(); else Reset(); }

        void Add(GeoPoint p, double minMetres)
        {
            if (Pts.Count > 0 && Metres(Pts[Pts.Count - 1], p) < Math.Max(minMetres, 0.01)) return;
            Pts.Add(p);
        }

        public void Undo() { if (Pts.Count > 0) Pts.RemoveAt(Pts.Count - 1); if (Pts.Count == 0) Following = false; Changed?.Invoke(); }

        public void Finish()
        {
            var ev = Build(null);
            Following = false;
            Pts.Clear();
            if (ev != null) Finished?.Invoke(ev);
            Changed?.Invoke();
        }

        /// <summary>The shape as it stands, with the pointer as the next point (cursor may be null).</summary>
        public CotEvent Build(GeoPoint? cursor)
        {
            var pts = new List<GeoPoint>(Pts);
            int need = Kind == SupportByFire ? 4 : Kind == "ellipse" ? 3 : Kind == "polyline" || Kind == "free" || Kind == RouteKind ? int.MaxValue : 2;
            if (cursor.HasValue && pts.Count > 0 && pts.Count < need && !(Kind == "free" && !Following)) pts.Add(cursor.Value);
            if (pts.Count < 2) return null;
            var now = DateTime.UtcNow;
            var ev = new CotEvent { StrokeArgb = Argb, FillArgb = Argb & 0x00FFFFFF, Time = now, Start = now, Stale = now + CotWriter.MarkLife, Remarks = "From TABTAK" };
            var c = pts[0];
            switch (Kind)
            {
                case "circle":
                {
                    double r = Math.Max(1, Metres(c, pts[1]));
                    ev.Type = "u-d-c-c"; ev.Lat = c.Lat; ev.Lon = c.Lon;
                    ev.HasEllipse = true; ev.EllipseMajor = ev.EllipseMinor = r; ev.EllipseAngle = 360;
                    break;
                }
                case RouteKind:
                {
                    ev.Type = CotEvent.RouteType; ev.FillArgb = null;
                    if (Lay != null) Lay(ev, pts);
                    else { ev.Points.AddRange(pts); Routes.Renumber(ev); }
                    break;
                }
                case "rbline":
                {
                    if (Metres(c, pts[1]) < 0.5) return null;
                    ev.Type = CotEvent.RbLineType; ev.Lat = c.Lat; ev.Lon = c.Lon; ev.FillArgb = null;
                    ev.Points.Add(c); ev.Points.Add(pts[1]);
                    break;
                }
                case "rings":
                {
                    double outer = Math.Max(1, GeoMath.Distance(c.Lat, c.Lon, pts[1].Lat, pts[1].Lon));
                    int n = Math.Max(1, Math.Min(5, RingCount));
                    ev.Type = CotEvent.RangeCircleType; ev.Lat = c.Lat; ev.Lon = c.Lon; ev.FillArgb = 0;
                    ev.Rings = Enumerable.Range(1, n).Select(i => NiceStep(outer / n) * i).ToList();
                    ev.HasEllipse = true; ev.EllipseMajor = ev.EllipseMinor = ev.Rings[n - 1]; ev.EllipseAngle = 360;
                    break;
                }
                case "bullseye":
                {
                    double r = Math.Max(1, GeoMath.Distance(c.Lat, c.Lon, pts[1].Lat, pts[1].Lon));
                    ev.Type = CotEvent.BullseyeType; ev.Lat = c.Lat; ev.Lon = c.Lon; ev.FillArgb = null;
                    ev.Bullseye = new Bullseye { Distance = Math.Round(r), BearingRef = Bearings.UseMagnetic ? "M" : "T", Mils = Bearings.UseMils };
                    break;
                }
                case "ellipse":
                {
                    double major = Math.Max(1, Metres(c, pts[1]));
                    double angle = Bearing(c, pts[1]);
                    double minor = pts.Count > 2 ? Math.Abs(CrossTrack(c, angle, pts[2])) : major / 2;
                    ev.Type = "u-d-c-e"; ev.Lat = c.Lat; ev.Lon = c.Lon;
                    ev.HasEllipse = true; ev.EllipseMajor = major; ev.EllipseMinor = Math.Max(1, minor); ev.EllipseAngle = angle;
                    break;
                }
                case SupportByFire:
                {
                    // Arrows that cross were tapped the other way round: each tip goes with its own end.
                    if (pts.Count == 4 && Cross(pts[0], pts[2], pts[1], pts[3])) (pts[2], pts[3]) = (pts[3], pts[2]);
                    ev.Type = "u-d-f"; ev.Sidc = SupportByFireSidc; ev.FillArgb = 0;
                    ev.Points.AddRange(pts);
                    ev.Lat = (pts[0].Lat + pts[1].Lat) / 2; ev.Lon = (pts[0].Lon + pts[1].Lon) / 2;
                    break;
                }
                case "rectangle":
                {
                    var a = pts[0]; var b = pts[1];
                    ev.Type = "u-d-r"; ev.Closed = true;
                    ev.Points.AddRange(new[] { new GeoPoint(a.Lat, a.Lon), new GeoPoint(a.Lat, b.Lon), new GeoPoint(b.Lat, b.Lon), new GeoPoint(b.Lat, a.Lon) });
                    ev.Lat = (a.Lat + b.Lat) / 2; ev.Lon = (a.Lon + b.Lon) / 2;
                    break;
                }
                default:
                {
                    if (Kind == "free" && pts.Count > 400) pts = Thin(pts, 400);
                    ev.Type = "u-d-f";
                    ev.Points.AddRange(pts);
                    var f = pts[0]; var l = pts[pts.Count - 1];
                    ev.Closed = pts.Count > 2 && f.Lat == l.Lat && f.Lon == l.Lon;
                    ev.Lat = pts.Average(p => p.Lat); ev.Lon = pts.Average(p => p.Lon);
                    break;
                }
            }
            return ev;
        }

        /// <summary>A ring spacing a person would pick: the distance rounded to a round figure
        /// (146 m becomes 150 m), so the rings read as round numbers.</summary>
        public static double NiceStep(double metres)
        {
            if (!(metres > 0)) return 1;
            double pow = Math.Pow(10, Math.Floor(Math.Log10(metres)));
            double best = pow, bestErr = double.MaxValue;
            foreach (double k in new[] { 1, 1.5, 2, 2.5, 3, 4, 5, 6, 7.5, 8, 10 })
            {
                double err = Math.Abs(k * pow - metres);
                if (err < bestErr) { bestErr = err; best = k * pow; }
            }
            return Math.Max(1, best);
        }

        static List<GeoPoint> Thin(List<GeoPoint> pts, int max)
        {
            var o = new List<GeoPoint>();
            double step = (pts.Count - 1) / (double)(max - 1);
            for (int i = 0; i < max; i++) o.Add(pts[(int)Math.Round(i * step)]);
            return o;
        }

        static void Local(GeoPoint o, GeoPoint p, out double east, out double north)
        {
            north = (p.Lat - o.Lat) * 111320.0;
            east = (p.Lon - o.Lon) * 111320.0 * Math.Cos(o.Lat * Math.PI / 180);
        }

        public static double Metres(GeoPoint a, GeoPoint b) { Local(a, b, out double e, out double n); return Math.Sqrt(e * e + n * n); }
        public static double Bearing(GeoPoint a, GeoPoint b) { Local(a, b, out double e, out double n); double d = Math.Atan2(e, n) * 180 / Math.PI; return d < 0 ? d + 360 : d; }
        static double CrossTrack(GeoPoint c, double bearing, GeoPoint p)
        {
            Local(c, p, out double e, out double n);
            double a = bearing * Math.PI / 180;
            return e * Math.Cos(a) - n * Math.Sin(a);
        }

        /// <summary>Do the lines a-b and c-d cross?</summary>
        static bool Cross(GeoPoint a, GeoPoint b, GeoPoint c, GeoPoint d)
        {
            double Side(GeoPoint from, GeoPoint to, GeoPoint p)
            {
                Local(from, to, out double e1, out double n1); Local(from, p, out double e2, out double n2);
                return e1 * n2 - n1 * e2;
            }
            return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
        }

        /// <summary>Moves the whole shape so its anchor point is at lat, lon.</summary>
        public static void MoveTo(CotEvent ev, double lat, double lon)
        {
            double dLat = lat - ev.Lat, dLon = lon - ev.Lon;
            for (int i = 0; i < ev.Points.Count; i++) ev.Points[i] = new GeoPoint(ev.Points[i].Lat + dLat, ev.Points[i].Lon + dLon);
            if (ev.MilsymPoint.HasValue) ev.MilsymPoint = new GeoPoint(ev.MilsymPoint.Value.Lat + dLat, ev.MilsymPoint.Value.Lon + dLon);
            ev.Lat = lat; ev.Lon = lon;
        }
    }
}
