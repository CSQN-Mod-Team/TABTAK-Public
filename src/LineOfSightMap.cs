using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ArmaTakMap
{
    /// <summary>Line of sight on the map: the two ends, and the line between them green where the ground can be seen
    /// from the first end and red where it can't.</summary>
    public partial class MapView
    {
        public static readonly Color LosSeen = Color.FromArgb(40, 220, 90), LosHidden = Color.FromArgb(255, 60, 60), LosUnsure = Color.FromArgb(170, 170, 170);

        /// <summary>The ends shown (null = not picked) and what was found between them (null = still working it out).</summary>
        public GeoPoint? LosFrom, LosTo;
        public LosResult Los;

        /// <summary>What the last paint wrote on the line of sight (for the release check).</summary>
        public string LosLabel { get; private set; } = "";

        /// <summary>The contact or marker under a point on the map, or null.</summary>
        public CotEvent ItemNear(double lat, double lon)
        {
            var p = View.ToScreen(lat, lon);
            return NearestAt(Point.Round(p));
        }

        public static string LosVerdictWord(LosResult r)
            => r == null ? "Looking…" : r.Verdict == LosVerdict.Visible ? "Visible" : r.Verdict == LosVerdict.Blocked ? "Hidden" : "Can't tell";

        void DrawLos(Graphics g)
        {
            LosLabel = "";
            if (LosFrom == null && LosTo == null) return;
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (LosFrom != null && LosTo != null)
            {
                var a = View.ToScreen(LosFrom.Value.Lat, LosFrom.Value.Lon);
                var b = View.ToScreen(LosTo.Value.Lat, LosTo.Value.Lon);
                var r = Los;
                PointF At(double f) => new PointF((float)(a.X + (b.X - a.X) * f), (float)(a.Y + (b.Y - a.Y) * f));
                using (var halo = new Pen(Color.FromArgb(180, 0, 0, 0), S(6)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(halo, a, b);
                void Stretch(double f0, double f1, Color c)
                {
                    using (var pen = new Pen(c, S(3))) g.DrawLine(pen, At(f0), At(f1));
                }
                if (r == null || r.Seen.Length < 2) Stretch(0, 1, LosUnsure);
                else
                {
                    // Runs of one colour, so that a long line is a few strokes and not thousands.
                    Color Of(int i) => double.IsNaN(r.Ground[i]) || double.IsNaN(r.FromEye) ? LosUnsure : r.Seen[i] ? LosSeen : LosHidden;
                    int n = r.Seen.Length - 1, from = 0;
                    for (int i = 1; i <= n; i++)
                        if (i == n || Of(i + 1) != Of(i)) { Stretch(from / (double)n, i / (double)n, Of(i)); from = i; }
                    if (r.Verdict == LosVerdict.Blocked && r.Distance > 0)
                    {
                        var x = At(r.BlockDistance / r.Distance); float s = S(7);
                        using (var halo = new Pen(Color.Black, S(5.5f))) { g.DrawLine(halo, x.X - s, x.Y - s, x.X + s, x.Y + s); g.DrawLine(halo, x.X - s, x.Y + s, x.X + s, x.Y - s); }
                        using (var pen = new Pen(Color.White, S(2.5f))) { g.DrawLine(pen, x.X - s, x.Y - s, x.X + s, x.Y + s); g.DrawLine(pen, x.X - s, x.Y + s, x.X + s, x.Y - s); }
                    }
                }
                LosLabel = LosVerdictWord(r);
                DrawLabel(g, LosLabel, b.X + S(10), b.Y - S(22), 255, 2);
            }
            foreach (var (end, first) in new[] { (LosFrom, true), (LosTo, false) })
            {
                if (end == null) continue;
                var p = View.ToScreen(end.Value.Lat, end.Value.Lon);
                float rad = S(first ? 6 : 5);
                using (var fill = new SolidBrush(first ? Color.White : Color.Black)) g.FillEllipse(fill, p.X - rad, p.Y - rad, rad * 2, rad * 2);
                using (var pen = new Pen(first ? Color.Black : Color.White, S(2))) g.DrawEllipse(pen, p.X - rad, p.Y - rad, rad * 2, rad * 2);
            }
            g.Restore(st);
        }
    }

    /// <summary>The ground between the two ends seen from the side, with the straight line of sight over it.</summary>
    public class LosProfileItem : PanelItem
    {
        public LosResult Result;
        public override float Measure(Graphics g, SidePanel p, float width) => p.S(150);

        public override void Draw(Graphics g, SidePanel p)
        {
            var r = Result;
            using (var bg = new SolidBrush(Color.FromArgb(14, 16, 18))) g.FillRectangle(bg, Rect);
            double low = double.MaxValue, high = double.MinValue;
            void Fit(double v) { if (!double.IsNaN(v)) { low = Math.Min(low, v); high = Math.Max(high, v); } }
            foreach (var v in r.Ground) Fit(v);
            Fit(r.FromEye); Fit(r.ToEye);
            if (low > high || r.Distance <= 0) return;
            double pad = Math.Max(5, (high - low) * 0.08);
            var plot = RectangleF.FromLTRB(Rect.X + p.S(4), Rect.Y + p.S(18), Rect.Right - p.S(4), Rect.Bottom - p.S(18));
            float X(double d) => (float)(plot.X + plot.Width * d / r.Distance);
            float Y(double h) => (float)(plot.Bottom - plot.Height * (h - (low - pad)) / (high - low + 2 * pad));

            // The ground, one column per screen pixel: the highest of the steps in it, so that no ridge is thinned away.
            using (var ground = new Pen(Color.FromArgb(150, 120, 80), 1.5f))
            {
                int n = r.Ground.Length, columns = Math.Max(1, (int)plot.Width);
                for (int c = 0; c < columns; c++)
                {
                    int i0 = (int)((long)c * n / columns), i1 = Math.Max(i0 + 1, (int)((long)(c + 1) * n / columns));
                    double top = double.NaN;
                    for (int i = i0; i < i1 && i < n; i++) if (!double.IsNaN(r.Ground[i]) && !(r.Ground[i] <= top)) top = r.Ground[i];
                    if (!double.IsNaN(top)) g.DrawLine(ground, plot.X + c, plot.Bottom, plot.X + c, Y(top));
                }
            }
            if (!double.IsNaN(r.FromEye) && !double.IsNaN(r.ToEye))
            {
                using (var pen = new Pen(r.Verdict == LosVerdict.Blocked ? MapView.LosHidden : r.Verdict == LosVerdict.Visible ? MapView.LosSeen : MapView.LosUnsure, p.S(2)))
                    g.DrawLine(pen, X(0), Y(r.FromEye), X(r.Distance), Y(r.ToEye));
                if (r.Verdict == LosVerdict.Blocked)
                    using (var mark = new Pen(Color.White, p.S(1.5f))) g.DrawEllipse(mark, X(r.BlockDistance) - p.S(4), Y(r.BlockHeight) - p.S(4), p.S(8), p.S(8));
            }
            using (var f = F(p, 11)) using (var b = new SolidBrush(Color.Silver))
            using (var right = new StringFormat { Alignment = StringAlignment.Far })
            {
                g.DrawString(Units.FtMsl(high), f, b, Rect.X + p.S(4), Rect.Y + p.S(2));
                g.DrawString(Units.FtMsl(low), f, b, Rect.X + p.S(4), Rect.Bottom - p.S(16));
                g.DrawString(GeoMath.FormatDistance(r.Distance), f, b, new RectangleF(Rect.X, Rect.Bottom - p.S(16), Rect.Width - p.S(4), p.S(16)), right);
            }
        }
    }
}
