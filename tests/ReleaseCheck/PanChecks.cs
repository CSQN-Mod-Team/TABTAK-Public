using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using ArmaTakMap;

/// <summary>Panning while zoomed far in: the world map and dashed lines are cut to the view before they are drawn.</summary>
static partial class Program
{
    static void PanChecks()
    {
        // Cutting: a square around the view, a corner of it, and one beside it.
        var box = new RectangleF(0, 0, 100, 80);
        List<ViewClip.Pt> P(params double[] v) => Enumerable.Range(0, v.Length / 2).Select(i => new ViewClip.Pt(v[2 * i], v[2 * i + 1])).ToList();
        double Size(PointF[] a) { double s = 0; for (int i = 0; i < a.Length; i++) { var p = a[i]; var q = a[(i + 1) % a.Length]; s += (double)p.X * q.Y - (double)q.X * p.Y; } return Math.Abs(s / 2); }
        Check("pan", "an area is cut to the view: all of it, a corner, none", () =>
            Math.Abs(Size(ViewClip.Area(P(-1e6, -1e6, 1e6, -1e6, 1e6, 1e6, -1e6, 1e6), box)) - 8000) < 0.01
            && Math.Abs(Size(ViewClip.Area(P(50, 40, 1e6, 40, 1e6, 1e6, 50, 1e6), box)) - 2000) < 0.01
            && ViewClip.Area(P(200, 0, 300, 0, 300, 50), box) == null);
        var cut = ViewClip.Line(P(-1000, 40, 50, 40, 50, 500, 70, 500, 70, 40, 90, 40), box);
        Check("pan", "a line that leaves the view and returns becomes two pieces that know where they start", () =>
            cut.Count == 2 && cut[0].Start == 1000 && cut[0].Points.Length == 3 && cut[0].Points[2] == new PointF(50, 80)
            && cut[1].Start == 1050 + 460 + 20 + 420 && cut[1].Points.Last() == new PointF(90, 40));

        // The cut world map is the same picture: a small view against the middle of a much larger one.
        foreach (var v in new[] { (33.89, 35.48, 13.0, "coast"), (32.7, 35.6, 12.4, "borders") })
            using (var small = new Bitmap(600, 400, PixelFormat.Format32bppPArgb)) using (var large = new Bitmap(3000, 2400, PixelFormat.Format32bppPArgb))
            {
                foreach (var b in new[] { small, large })
                    using (var g = Graphics.FromImage(b)) WorldLayer.Shared.Draw(g, new Viewport { CenterLat = v.Item1, CenterLon = v.Item2, Zoom = v.Item3, Width = b.Width, Height = b.Height }, 1);
                using (var middle = large.Clone(new Rectangle(1200, 1000, 600, 400), PixelFormat.Format32bppPArgb))
                {
                    var d = Diff(small, middle, new Rectangle(0, 0, 600, 400));
                    int colours = 0; var seen = new HashSet<int>();
                    for (int y = 0; y < 400; y += 2) for (int x = 0; x < 600; x += 2) if (seen.Add(small.GetPixel(x, y).ToArgb())) colours++;
                    Check("pan", $"the world map cut to the view looks the same as before ({v.Item4}: mean diff {d.mean:0.00}, {d.share:P1} pixels differ)", () => colours > 2 && d.mean < 1.5 && d.share < 0.01);
                }
            }

        // A dashed line keeps its dashes where they were.
        using (var a = new Bitmap(500, 300, PixelFormat.Format32bppPArgb)) using (var b = new Bitmap(500, 300, PixelFormat.Format32bppPArgb))
        {
            var pts = new[] { new PointF(-3000, 20), new PointF(250, 150), new PointF(4000, 290) };
            foreach (var style in new[] { DashStyle.Dash, DashStyle.Dot, DashStyle.Custom })
            {
                using (var pen = new Pen(Color.White, 4))
                using (var ga = Graphics.FromImage(a)) using (var gb = Graphics.FromImage(b))
                {
                    if (style == DashStyle.Custom) pen.DashPattern = new[] { 5f, 2.5f }; else pen.DashStyle = style;
                    ga.Clear(Color.Black); gb.Clear(Color.Black); ga.SmoothingMode = gb.SmoothingMode = SmoothingMode.AntiAlias;
                    ga.DrawLines(pen, pts); ViewClip.DrawDashed(gb, pen, pts);
                }
                var d = Diff(a, b, new Rectangle(0, 0, 500, 300));
                Check("pan", $"a long {style} line cut to the view keeps its dashes in place (mean diff {d.mean:0.00})", () => d.mean < 0.5);
            }
        }

        // The cost no longer grows with the zoom. Southern Afghanistan: a big country and long borders all around.
        double Ms(double zoom)
        {
            using (var b = new Bitmap(1920, 1080, PixelFormat.Format32bppPArgb)) using (var g = Graphics.FromImage(b))
            {
                var vp = new Viewport { CenterLat = 31.6, CenterLon = 65.7, Zoom = zoom, Width = b.Width, Height = b.Height };
                double best = double.MaxValue;
                for (int i = 0; i < 3; i++) { var sw = Stopwatch.StartNew(); WorldLayer.Shared.Draw(g, vp, 1); best = Math.Min(best, sw.Elapsed.TotalMilliseconds); }
                return best;
            }
        }
        double far = Ms(12.4), near = Ms(20.4);
        Check("pan", $"the world map takes no longer zoomed far in ({near:0} ms at zoom 20, {far:0} ms at zoom 12)", () => near < far * 3 + 15);
    }
}
