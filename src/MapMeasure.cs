using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>A place being navigated to (v0.9.46): a contact or marker that is followed as it moves, or a fixed point.</summary>
    public class NavTarget
    {
        /// <summary>The item followed, or null for a fixed point.</summary>
        public string Uid;
        public double Lat, Lon;
        public string Name = "";
        /// <summary>The followed item is no longer on the map: Lat and Lon are where it was last.</summary>
        public bool Lost;
        /// <summary>More to say after the time (following a route: what is left of it).</summary>
        public string Extra = "";
    }

    /// <summary>
    /// v0.9.46, drawn by the map: TAK's range and bearing objects (pinned line, range rings, bullseye), telestration
    /// strokes, outlines riding on markers, and "Navigate to" with its arrow at the map's edge.
    /// </summary>
    public partial class MapView
    {
        // ---------- line weight ----------

        /// <summary>The width a shape's line is drawn at. TAK's usual weight, 3, is the 2.5 px every shape had before
        /// v0.9.46; a weight of 1 to 10 scales from there.</summary>
        public static float LineWidth(double strokeWeight)
            => 2.5f * (float)(double.IsNaN(strokeWeight) ? 3.0 : Math.Max(1.0, Math.Min(10.0, strokeWeight))) / 3f;

        /// <summary>Stops a measurement that is waiting for a tap (Measure from here, or the Measure tool), as
        /// pressing the tool again would. False when nothing is being measured: shape drawing is left alone.</summary>
        bool CancelMeasure()
        {
            if (Drawing == null || !ShapeTool.MeasureKinds.Contains(Drawing.Kind)) return false;
            DrawingEnded?.Invoke();
            Invalidate();
            return true;
        }

        // ---------- range and bearing objects ----------

        /// <summary>What the last paint wrote on range and bearing objects (for the release check).</summary>
        public readonly List<string> MeasureLabels = new List<string>();

        static Color MeasureColor(CotEvent e)
        {
            if (!e.StrokeArgb.HasValue) return RbColor;
            var c = Color.FromArgb(e.StrokeArgb.Value);
            return c.A < 60 ? Color.FromArgb(255, c) : c;
        }

        void MeasureLabel(Graphics g, string text, float x, float y, int priority = 3)
        {
            MeasureLabels.Add(text);
            DrawLabel(g, text, x, y, 255, priority);
        }

        /// <summary>The text on a pinned range and bearing line: bearing from its start, then its length.</summary>
        public static string RbLineText(CotEvent e)
        {
            var a = e.Points[0]; var b = e.Points[1];
            return RbText(GeoMath.Distance(a.Lat, a.Lon, b.Lat, b.Lon), GeoMath.Bearing(a.Lat, a.Lon, b.Lat, b.Lon), a.Lat, a.Lon);
        }

        /// <summary>Draws a range and bearing object. False when the event is not one.</summary>
        bool DrawMeasure(Graphics g, CotEvent e)
        {
            if (!e.IsMeasure) return false;
            var color = MeasureColor(e);
            float w = S(LineWidth(e.StrokeWeight) * 0.8f);
            using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), w + S(2)) { LineJoin = LineJoin.Round })
            using (var pen = new Pen(color, w) { LineJoin = LineJoin.Round })
            using (var fill = new SolidBrush(color))
            {
                if (e.IsRbLine) DrawRbLine(g, e, halo, pen, fill);
                else if (e.Bullseye != null) DrawBullseye(g, e, halo, pen, fill);
                else DrawRings(g, e, halo, pen, fill);
            }
            if (e.Uid == SelectedUid)
            {
                var c = View.ToScreen(e.Lat, e.Lon);
                using (var pen = new Pen(Color.Yellow, S(2))) g.DrawEllipse(pen, c.X - S(12), c.Y - S(12), S(24), S(24));
            }
            return true;
        }

        /// <summary>The range rings, pinned line or bullseye whose drawn line is under a screen point, or null. Their
        /// centre dot alone was too little to hit: off the screen for big or old ones, or under your own symbol.</summary>
        CotEvent MeasureAt(Point p)
        {
            CotEvent best = null; double bestD = S(12);
            foreach (var t in Visible(TracksNow()))
            {
                var e = t.Event;
                if (!e.IsMeasure || !Drawable(e)) continue;
                double d = double.MaxValue;
                if (e.IsRbLine) d = FromSegment(p, View.ToScreen(e.Points[0].Lat, e.Points[0].Lon), View.ToScreen(e.Points[1].Lat, e.Points[1].Lon));
                else
                    foreach (double radius in e.Bullseye != null ? new List<double> { e.Bullseye.Distance } : e.Rings)
                    {
                        var pts = EllipsePoints(e.Lat, e.Lon, radius, radius, 0);
                        for (int i = 0; i < pts.Length; i++) d = Math.Min(d, FromSegment(p, pts[i], pts[(i + 1) % pts.Length]));
                    }
                if (d < bestD) { bestD = d; best = e; }
            }
            return best;
        }

        static double FromSegment(PointF p, PointF a, PointF b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
            double at = len <= 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len));
            double x = a.X + at * dx - p.X, y = a.Y + at * dy - p.Y;
            return Math.Sqrt(x * x + y * y);
        }

        /// <summary>What a range and bearing object's page says under its type: the measurement itself.</summary>
        public static IEnumerable<string> MeasureDetail(CotEvent e)
        {
            if (e.IsRbLine) yield return "Bearing and length: " + RbLineText(e);
            else if (e.Bullseye != null)
                yield return "Radius " + GeoMath.FormatDistance(e.Bullseye.Distance) + ", bearings " + (e.Bullseye.BearingRef == "M" ? "magnetic" : e.Bullseye.BearingRef == "G" ? "grid" : "true")
                    + (e.Bullseye.Mils ? ", in mils" : "") + (e.Bullseye.EdgeToCenter ? ", read towards the centre" : "");
            else if (e.Rings != null) yield return "Rings at " + string.Join(", ", e.Rings.Select(GeoMath.FormatDistance));
        }

        void DrawRbLine(Graphics g, CotEvent e, Pen halo, Pen pen, Brush fill)
        {
            var a = View.ToScreen(e.Points[0].Lat, e.Points[0].Lon);
            var b = View.ToScreen(e.Points[1].Lat, e.Points[1].Lon);
            g.DrawLine(halo, a, b); g.DrawLine(pen, a, b);
            // An arrowhead at the far end, a dot at the start.
            double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
            float len = S(13), half = S(5.5f);
            if (Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y) > len)
            {
                var back = new PointF(b.X - (float)Math.Cos(ang) * len, b.Y - (float)Math.Sin(ang) * len);
                var head = new[]
                {
                    b,
                    new PointF(back.X - (float)Math.Sin(ang) * half, back.Y + (float)Math.Cos(ang) * half),
                    new PointF(back.X + (float)Math.Sin(ang) * half, back.Y - (float)Math.Cos(ang) * half),
                };
                g.DrawPolygon(halo, head); g.FillPolygon(fill, head);
            }
            float r = S(4);
            g.DrawEllipse(halo, a.X - r, a.Y - r, r * 2, r * 2); g.FillEllipse(fill, a.X - r, a.Y - r, r * 2, r * 2);
            // The measurement is the point of the line, so it shows even with labels off.
            // It sits clear of the line: above a line that runs across the screen, beside one that runs up it.
            bool across = Math.Abs(b.X - a.X) > Math.Abs(b.Y - a.Y);
            MeasureLabel(g, RbLineText(e), (a.X + b.X) / 2 + (across ? -S(30) : S(9)), (a.Y + b.Y) / 2 - (across ? S(21) : S(7)), 2);
            if (ShowLabels && !string.IsNullOrEmpty(e.Callsign)) DrawLabel(g, e.Callsign, a.X + S(9), a.Y + S(8), 220, 3);
        }

        void DrawRings(Graphics g, CotEvent e, Pen halo, Pen pen, Brush fill)
        {
            var c = View.ToScreen(e.Lat, e.Lon);
            foreach (double radius in e.Rings)
            {
                var pts = EllipsePoints(e.Lat, e.Lon, radius, radius, 0);
                g.DrawPolygon(halo, pts); g.DrawPolygon(pen, pts);
                // Each ring says how far out it is, where it crosses north of the centre.
                GeoMath.Destination(e.Lat, e.Lon, 0, radius, out double la, out double lo);
                var top = View.ToScreen(la, lo);
                if (c.Y - top.Y > S(14)) MeasureLabel(g, GeoMath.FormatDistance(radius), top.X + S(5), top.Y - S(7));
            }
            float r = S(3.5f);
            g.DrawEllipse(halo, c.X - r, c.Y - r, r * 2, r * 2); g.FillEllipse(fill, c.X - r, c.Y - r, r * 2, r * 2);
            if (ShowLabels && !string.IsNullOrEmpty(e.Callsign)) DrawLabel(g, e.Callsign, c.X + S(8), c.Y + S(8), 220, 3);
        }

        /// <summary>A bullseye bearing as written on its edge: "090", or "1600" in mils.</summary>
        public static string BullseyeTick(double bearing, bool mils)
            => mils ? ((int)Math.Round(bearing * 6400.0 / 360.0 / 100.0) * 100 % 6400).ToString("0000") : ((int)Math.Round(bearing) % 360).ToString("000");

        /// <summary>The bearing from a bullseye to a point, in its own north (magnetic when it says so), 0 to 360.</summary>
        public static double BullseyeBearing(CotEvent e, double lat, double lon)
        {
            double b = GeoMath.Bearing(e.Lat, e.Lon, lat, lon);
            if (e.Bullseye != null && e.Bullseye.BearingRef == "M") b -= Magnetic.Declination(e.Lat, e.Lon);
            if (e.Bullseye != null && e.Bullseye.EdgeToCenter) b += 180;
            return ((b % 360) + 360) % 360;
        }

        void DrawBullseye(Graphics g, CotEvent e, Pen halo, Pen pen, Brush fill)
        {
            var be = e.Bullseye;
            var c = View.ToScreen(e.Lat, e.Lon);
            // Its north: magnetic bearings sit the declination away from true ones.
            double north = be.BearingRef == "M" ? Magnetic.Declination(e.Lat, e.Lon) : 0;
            PointF At(double bearing, double metres)
            {
                GeoMath.Destination(e.Lat, e.Lon, bearing + north + (be.EdgeToCenter ? 180 : 0), metres, out double la, out double lo);
                return View.ToScreen(la, lo);
            }
            var edge = EllipsePoints(e.Lat, e.Lon, be.Distance, be.Distance, 0);
            g.DrawPolygon(halo, edge); g.DrawPolygon(pen, edge);
            float radiusPx = (float)(be.Distance / Math.Max(1e-9, View.MetersPerPixel));
            // Degrees: a tick every 10, a longer one and a number every 30. Mils: every 400 and 800.
            double minor = be.Mils ? 22.5 : 10, major = be.Mils ? 45 : 30;
            if (radiusPx < S(70)) { minor = major; major = 90; }
            using (var thin = new Pen(Color.FromArgb(150, pen.Color), Math.Max(1f, pen.Width * 0.5f)))
            {
                for (double b = 0; b < 360 - 1e-6; b += minor)
                {
                    bool big = Math.Abs(b / major - Math.Round(b / major)) < 1e-6;
                    var outer = At(b, be.Distance); var inner = At(b, be.Distance * (big ? 0.88 : 0.94));
                    g.DrawLine(halo, inner, outer); g.DrawLine(pen, inner, outer);
                    if (big && Math.Abs(b % 90) < 1e-6) g.DrawLine(thin, c, inner);   // spokes to the four quarters
                    if (!big || radiusPx < S(28)) continue;
                    var lp = At(b, be.Distance * 1.02);
                    string text = BullseyeTick(b, be.Mils);
                    // Outside the ring: to the right of it on the east side, to the left on the west.
                    float dx = lp.X >= c.X - 1 ? S(4) : -S(30) - (be.Mils ? S(8) : 0), dy = lp.Y < c.Y ? -S(14) : S(2);
                    if (Math.Abs(lp.X - c.X) < S(6)) dx = -S(11);
                    MeasureLabel(g, text, lp.X + dx, lp.Y + dy, 4);
                }
            }
            float r = S(4);
            g.DrawEllipse(halo, c.X - r, c.Y - r, r * 2, r * 2); g.FillEllipse(fill, c.X - r, c.Y - r, r * 2, r * 2);
            string name = NoNames ? "" : !string.IsNullOrEmpty(e.Callsign) ? e.Callsign : be.Title;
            string what = (string.IsNullOrEmpty(name) ? "Bullseye" : name) + "  " + GeoMath.FormatDistance(be.Distance) + " " + (be.BearingRef == "G" ? "T" : be.BearingRef);
            MeasureLabel(g, what, c.X + S(8), c.Y + S(8), 2);
        }

        // ---------- telestration strokes and marker outlines ----------

        void DrawStrokes(Graphics g, CotEvent e, Pen pen)
        {
            foreach (var stroke in e.Strokes)
            {
                var pts = stroke.Select(p => View.ToScreen(p.Lat, p.Lon)).ToArray();
                if (pts.Length >= 2) g.DrawLines(pen, pts);
            }
        }

        /// <summary>An outline riding on a marker, under the marker itself.</summary>
        void DrawOutline(Graphics g, CotEvent e)
        {
            if (e.Outline == null || e.Outline.Count < 2) return;
            var pts = e.Outline.Select(p => View.ToScreen(p.Lat, p.Lon)).ToArray();
            var stroke = e.OutlineArgb.HasValue ? Color.FromArgb(e.OutlineArgb.Value) : MarkerColor(e);
            if (stroke.A < 60) stroke = Color.FromArgb(255, stroke);
            using (var pen = new Pen(stroke, S(LineWidth(e.StrokeWeight))) { LineJoin = LineJoin.Round })
            {
                if (e.OutlineClosed && pts.Length >= 3)
                {
                    if (e.OutlineFillArgb.HasValue && Color.FromArgb(e.OutlineFillArgb.Value).A > 0)
                        using (var b = new SolidBrush(Color.FromArgb(e.OutlineFillArgb.Value))) g.FillPolygon(b, pts);
                    g.DrawPolygon(pen, pts);
                }
                else g.DrawLines(pen, pts);
            }
        }

        // ---------- Navigate to ----------

        public static readonly Color NavColor = Color.FromArgb(0, 225, 255);
        public const int MaxNav = 4;
        /// <summary>What is being navigated to, oldest first.</summary>
        public readonly List<NavTarget> Nav = new List<NavTarget>();
        public event Action NavChanged;
        /// <summary>The pills at the bottom of the map on the last paint: text, where, and its stop button (for the release check).</summary>
        public readonly List<(string Text, RectangleF Rect, RectangleF Stop)> NavPills = new List<(string, RectangleF, RectangleF)>();
        /// <summary>The arrows at the map's edge on the last paint: whose, its tip, and the screen angle it points along in degrees (0 = right, 90 = down).</summary>
        public readonly List<(string Name, PointF Tip, double Angle)> NavArrows = new List<(string, PointF, double)>();

        public bool IsNavTarget(string uid) => uid != null && Nav.Any(n => n.Uid == uid);

        /// <summary>Starts navigating to an item (uid) or a fixed point (uid null). Past MaxNav the oldest goes.</summary>
        public void StartNav(string uid, double lat, double lon, string name)
        {
            if (uid != null) Nav.RemoveAll(n => n.Uid == uid);
            Nav.Add(new NavTarget { Uid = uid, Lat = lat, Lon = lon, Name = string.IsNullOrWhiteSpace(name) ? "Point" : name.Trim() });
            while (Nav.Count > MaxNav) Nav.RemoveAt(0);
            NavChanged?.Invoke();
            Invalidate();
        }

        public void StopNav(NavTarget t) { if (Nav.Remove(t)) { NavChanged?.Invoke(); Invalidate(); } }
        public void StopNav(string uid) { if (Nav.RemoveAll(n => n.Uid == uid) > 0) { NavChanged?.Invoke(); Invalidate(); } }
        public void StopAllNav() { if (Nav.Count == 0) return; Nav.Clear(); NavChanged?.Invoke(); Invalidate(); }

        /// <summary>Moves each followed target to where its item is now.</summary>
        void UpdateNav(List<Track> all)
        {
            if (Nav.Count == 0) return;
            foreach (var n in Nav)
            {
                if (n.Uid == null) continue;
                var t = all.FirstOrDefault(x => x.Event.Uid == n.Uid);
                n.Lost = t == null;
                if (t == null) continue;
                n.Lat = t.Event.Lat; n.Lon = t.Event.Lon;
                if (!string.IsNullOrEmpty(t.Event.DisplayName)) n.Name = t.Event.DisplayName;
            }
        }

        /// <summary>"12 min", "1 h 05 min"; null when not closing on it.</summary>
        public static string EtaText(double metres, double speed, double course, double bearing)
        {
            if (double.IsNaN(speed) || speed < 0.5) return null;
            // Speed made good towards it; with no course, the speed itself.
            double closing = double.IsNaN(course) ? speed : speed * Math.Cos((course - bearing) * Math.PI / 180);
            if (closing < 0.5) return null;
            double s = metres / closing;
            if (s < 60) return "<1 min";
            if (s < 3600) return $"{Math.Round(s / 60):0} min";
            if (s > 99 * 3600) return null;
            int m = (int)Math.Round(s / 60);
            return $"{m / 60} h {m % 60:00} min";
        }

        /// <summary>A target's line on its pill: name, then bearing and range from own position, then the time to get there.</summary>
        public static string NavText(NavTarget n, CotEvent me)
        {
            string name = n.Name.Length > 22 ? n.Name.Substring(0, 21) + "…" : n.Name;
            if (me == null) return name + "   no own position";
            double d = GeoMath.Distance(me.Lat, me.Lon, n.Lat, n.Lon), b = GeoMath.Bearing(me.Lat, me.Lon, n.Lat, n.Lon);
            string eta = EtaText(d, me.Speed, me.ShowsHeading || me.Speed > 0.5 ? me.Course : double.NaN, b);
            return name + "   " + RbText(d, b, me.Lat, me.Lon) + (eta != null ? "   " + eta : "") + (n.Lost ? "   (last seen)" : "") + (string.IsNullOrEmpty(n.Extra) ? "" : "   " + n.Extra);
        }

        /// <summary>Lines from own position to each target, a ring on each, and an arrow at the edge for one that is off the map.</summary>
        void DrawNav(Graphics g, Track me, List<Track> all)
        {
            NavArrows.Clear();
            if (Nav.Count == 0) return;
            UpdateNav(all);
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Where an arrow may sit: clear of the top bar, the left buttons and the readouts along the bottom.
            var inset = RectangleF.FromLTRB(S(74), S(ScreenMode ? 112 : 70), VW - S(26), Height - S(112));
            var centre = new PointF(VW / 2f, Height / 2f);
            foreach (var n in Nav)
            {
                var p = View.ToScreen(n.Lat, n.Lon);
                if (me != null)
                {
                    var a = View.ToScreen(me.Event.Lat, me.Event.Lon);
                    using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), S(4.2f)))
                    using (var pen = new Pen(NavColor, S(2.2f)) { DashPattern = new[] { 5f, 2.5f } })
                    { g.DrawLine(halo, a, p); ViewClip.DrawDashed(g, pen, new[] { a, p }); }
                }
                bool onMap = p.X >= 0 && p.Y >= 0 && p.X <= VW && p.Y <= Height;
                if (onMap)
                {
                    float r = S(15);
                    using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), S(4.6f))) g.DrawEllipse(halo, p.X - r, p.Y - r, r * 2, r * 2);
                    using (var pen = new Pen(NavColor, S(2.4f))) g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);
                    continue;
                }
                if (inset.Width < S(40) || inset.Height < S(40)) continue;
                // Off the map: an arrow where the way to it leaves the map, with its name and how far.
                double dx = p.X - centre.X, dy = p.Y - centre.Y;
                double k = Math.Min(dx == 0 ? double.MaxValue : (dx > 0 ? inset.Right - centre.X : centre.X - inset.Left) / Math.Abs(dx),
                                    dy == 0 ? double.MaxValue : (dy > 0 ? inset.Bottom - centre.Y : centre.Y - inset.Top) / Math.Abs(dy));
                var tip = new PointF((float)(centre.X + dx * k), (float)(centre.Y + dy * k));
                double ang = Math.Atan2(dy, dx);
                float len = S(26), half = S(11);
                var back = new PointF(tip.X - (float)Math.Cos(ang) * len, tip.Y - (float)Math.Sin(ang) * len);
                var tri = new[]
                {
                    tip,
                    new PointF(back.X - (float)Math.Sin(ang) * half, back.Y + (float)Math.Cos(ang) * half),
                    new PointF(back.X + (float)Math.Sin(ang) * half, back.Y - (float)Math.Cos(ang) * half),
                };
                using (var halo = new Pen(Color.FromArgb(200, 0, 0, 0), S(3)) { LineJoin = LineJoin.Round }) g.DrawPolygon(halo, tri);
                using (var b = new SolidBrush(NavColor)) g.FillPolygon(b, tri);
                NavArrows.Add((n.Name, tip, ang * 180 / Math.PI));
                string text = (n.Name.Length > 16 ? n.Name.Substring(0, 15) + "…" : n.Name)
                    + (me != null ? "  " + GeoMath.FormatDistance(GeoMath.Distance(me.Event.Lat, me.Event.Lon, n.Lat, n.Lon)) : "");
                using (var f = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var sz = g.MeasureString(text, f);
                    // Behind the arrow, towards the middle of the map, kept on it.
                    float lx = back.X - (float)Math.Cos(ang) * (sz.Width / 2 + S(10)) - sz.Width / 2, ly = back.Y - (float)Math.Sin(ang) * (sz.Height / 2 + S(10)) - sz.Height / 2;
                    lx = Math.Max(S(4), Math.Min(VW - sz.Width - S(14), lx)); ly = Math.Max(S(60), Math.Min(Height - sz.Height - S(8), ly));
                    var r = new RectangleF(lx, ly, sz.Width + S(10), sz.Height + S(4));
                    if (ScreenMode) _blocked.Add(r);
                    using (var path = RoundRect(r, S(5))) using (var bg = new SolidBrush(Color.FromArgb(215, 12, 24, 30))) using (var pen = new Pen(NavColor, S(1.2f)))
                    { g.FillPath(bg, path); g.DrawPath(pen, path); }
                    using (var tb = new SolidBrush(NavColor)) g.DrawString(text, f, tb, r.X + S(5), r.Y + S(2));
                }
            }
            g.Restore(st);
        }

        /// <summary>One pill per target along the bottom of the map: tap it to centre on the target, × to stop.</summary>
        void DrawNavPills(Graphics g, Track me)
        {
            NavPills.Clear();
            if (Nav.Count == 0) return;
            using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fx = new Font("Segoe UI", S(17), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                float h = S(32), stopW = S(34), gap = S(5);
                // In the gap between the grid readout and the own-position box when the map is wide enough, else above them.
                float bottom = Height - (VW >= S(980) ? S(12) : S(104));
                if (VW < S(980) && !ManualRect.IsEmpty) bottom = Math.Min(bottom, ManualRect.Y - gap);   // and above its button
                if (CleanDocked) bottom = (ManualRect.IsEmpty ? CleanLineRect.Y : ManualRect.Y) - gap;
                if (CleanDocked && !FilterPillRect.IsEmpty) bottom = Math.Min(bottom, FilterPillRect.Y - gap);
                for (int i = Nav.Count - 1; i >= 0; i--)
                {
                    string text = "▶ " + NavText(Nav[i], me?.Event);
                    var sz = g.MeasureString(text, f);
                    float w = Math.Min(VW - S(20), sz.Width + S(20) + stopW);
                    var r = new RectangleF(Math.Max(S(10), (VW - w) / 2), bottom - h, w, h);
                    var stop = new RectangleF(r.Right - stopW, r.Y, stopW, h);
                    using (var path = RoundRect(r, S(6))) using (var bg = new SolidBrush(Color.FromArgb(225, 12, 24, 30))) using (var pen = new Pen(NavColor, S(1.5f)))
                    { g.FillPath(bg, path); g.DrawPath(pen, path); }
                    var state = g.Save();
                    g.SetClip(RectangleF.FromLTRB(r.X, r.Y, stop.X, r.Bottom), CombineMode.Intersect);
                    using (var tb = new SolidBrush(NavColor)) g.DrawString(text, f, tb, r.X + S(10), r.Y + (h - sz.Height) / 2);
                    g.Restore(state);
                    using (var pen = new Pen(Color.FromArgb(150, NavColor), S(1))) g.DrawLine(pen, stop.X, r.Y + S(6), stop.X, r.Bottom - S(6));
                    using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("×", fx, Brushes.White, stop, fmt);
                    NavPills.Add((text, r, stop));
                    _buttons.Add((Rectangle.Round(stop), "navstop:" + i));
                    _buttons.Add((Rectangle.Round(RectangleF.FromLTRB(r.X, r.Y, stop.X, r.Bottom)), "nav:" + i));
                    bottom = r.Y - gap;
                }
            }
        }

        /// <summary>A tap on a pill: its × stops that target, the rest of it centres the map on the target.</summary>
        bool NavButton(string id)
        {
            bool stop = id.StartsWith("navstop:", StringComparison.Ordinal);
            if (!stop && !id.StartsWith("nav:", StringComparison.Ordinal)) return false;
            if (!int.TryParse(id.Substring(id.IndexOf(':') + 1), out int i) || i < 0 || i >= Nav.Count) return true;
            if (stop) StopNav(Nav[i]);
            else { FollowSelf = false; CenterOn(Nav[i].Lat, Nav[i].Lon); }
            return true;
        }
    }
}
