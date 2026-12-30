using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>Routes on the map: a solid line with a dot at every point, and point names where there is room.</summary>
    public partial class MapView
    {
        /// <summary>The route being followed and the leg to the next point, drawn heavier; null when none.</summary>
        public string FollowedRoute;
        public GeoPoint[] FollowedLeg;
        /// <summary>The point names the last paint wrote on routes (for the release check).</summary>
        public readonly List<string> RouteLabels = new List<string>();

        /// <summary>Draws a route. False when the event is not one.</summary>
        bool DrawRoute(Graphics g, CotEvent e)
        {
            if (!e.IsRoute) return false;
            var colour = MeasureColor(e);
            var pts = e.Points.Select(p => View.ToScreen(p.Lat, p.Lon)).ToArray();
            bool followed = e.Uid == FollowedRoute, chosen = e.Uid == SelectedUid;
            float w = S(LineWidth(e.StrokeWeight) * (followed || chosen ? 1.5f : 1f));
            using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), w + S(2)) { LineJoin = LineJoin.Round })
            using (var pen = new Pen(colour, w) { LineJoin = LineJoin.Round })
            {
                ViewClip.DrawDashed(g, halo, pts);
                ViewClip.DrawDashed(g, pen, pts);
                if (followed && FollowedLeg != null)
                {
                    var leg = FollowedLeg.Select(p => View.ToScreen(p.Lat, p.Lon)).ToArray();
                    using (var next = new Pen(NavColor, w + S(1)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) ViewClip.DrawDashed(g, next, leg);
                }
            }
            float r = S(followed || chosen ? 5 : 4);
            using (var fill = new SolidBrush(colour))
            using (var ring = new Pen(Color.White, S(1.3f)))
            {
                var last = new PointF(-10000, -10000);
                for (int i = 0; i < pts.Length; i++)
                {
                    var p = pts[i];
                    if (Routes.IsVia(e, i)) continue;   // it only shapes the line along a road
                    if (p.X < -r || p.Y < -r || p.X > VW + r || p.Y > Height + r) continue;
                    g.FillEllipse(fill, p.X - r, p.Y - r, r * 2, r * 2);
                    g.DrawEllipse(ring, p.X - r, p.Y - r, r * 2, r * 2);
                    // The ends always have their names; the others where they don't crowd each other, or on the route in hand.
                    bool end = i == 0 || i == pts.Length - 1;
                    bool room = Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) > S(followed || chosen ? 28 : 70);
                    if (!ShowLabels || NoNames || !(end || room)) continue;
                    string name = Routes.Label(e, i);
                    RouteLabels.Add(name);
                    DrawLabel(g, name, p.X + S(7), p.Y - S(16), 230, end ? 3 : 4);
                    last = p;
                }
            }
            if (ShowLabels && !string.IsNullOrEmpty(e.Callsign) && pts.Length >= 2)
            {
                int mid = (pts.Length - 1) / 2;
                DrawLabel(g, e.Callsign, (pts[mid].X + pts[mid + 1].X) / 2 + S(6), (pts[mid].Y + pts[mid + 1].Y) / 2 + S(2), 220, 3);
            }
            return true;
        }

        /// <summary>The route whose line is under a screen point, or null.</summary>
        CotEvent RouteAt(Point p)
        {
            CotEvent best = null; double bestD = S(12);
            foreach (var t in Visible(TracksNow()))
            {
                var e = t.Event;
                if (!e.IsRoute || !Drawable(e)) continue;
                for (int i = 1; i < e.Points.Count; i++)
                {
                    double d = FromSegment(p, View.ToScreen(e.Points[i - 1].Lat, e.Points[i - 1].Lon), View.ToScreen(e.Points[i].Lat, e.Points[i].Lon));
                    if (d < bestD) { bestD = d; best = e; }
                }
            }
            return best;
        }
    }
}
