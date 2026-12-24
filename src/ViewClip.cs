using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// Cuts lines and areas to the part near the view before they are drawn. Windows' GDI+ works through all of a shape,
    /// also what is far off screen: zoomed in, a country border is millions of pixels long and took seconds to draw.
    /// </summary>
    public static class ViewClip
    {
        public struct Pt { public double X, Y; public Pt(double x, double y) { X = x; Y = y; } }

        /// <summary>A piece of a line, and how far along the whole line it starts (so that dashes stay where they were).</summary>
        public class Piece { public PointF[] Points; public double Start; }

        /// <summary>Draws a line, or the outline of an area, with a dashed or dotted pen: only the part near what g shows
        /// (its clip). A plain line needs none of this, GDI+ is quick with those.</summary>
        public static void DrawDashed(Graphics g, Pen pen, PointF[] pts, bool closed = false)
        {
            if (pen.DashStyle == DashStyle.Solid || pts.Length < 2) { if (closed) g.DrawPolygon(pen, pts); else g.DrawLines(pen, pts); return; }
            var box = g.VisibleClipBounds; float edge = 16 + 4 * pen.Width; box.Inflate(edge, edge);
            if (pts.All(box.Contains)) { if (closed) g.DrawPolygon(pen, pts); else g.DrawLines(pen, pts); return; }
            var line = pts.Select(p => new Pt(p.X, p.Y)).ToList();
            if (closed) line.Add(line[0]);
            foreach (var piece in Line(line, box)) { DashFrom(pen, piece.Start); g.DrawLines(pen, piece.Points); }
            pen.DashOffset = 0;
        }

        static readonly bool Mono = Type.GetType("Mono.Runtime") != null;

        /// <summary>Makes the pen's dashes begin as they would this many pixels along the line.</summary>
        public static void DashFrom(Pen pen, double start)
        {
            // Dash and gap together, in pen widths.
            double period = pen.DashStyle == DashStyle.Custom ? pen.DashPattern.Sum() : pen.DashStyle == DashStyle.Dot ? 2 : pen.DashStyle == DashStyle.Dash ? 4 : pen.DashStyle == DashStyle.DashDot ? 6 : 8;
            double offset = start / pen.Width % period;
            pen.DashOffset = (float)(Mono ? offset * pen.Width : offset);   // Windows counts in pen widths, Mono in pixels
        }

        /// <summary>The area cut to the box; null when nothing of it is inside. Its new edges run along the box, so the
        /// box must be larger than the view by more than the width of the outline.</summary>
        public static PointF[] Area(List<Pt> pts, RectangleF box)
        {
            var from = pts;
            for (int side = 0; side < 4 && from.Count > 0; side++)
            {
                var to = new List<Pt>();
                var a = from[from.Count - 1]; double da = Inside(a, side, box);
                foreach (var b in from)
                {
                    double db = Inside(b, side, box);
                    if (da >= 0 != db >= 0) { double t = da / (da - db); to.Add(new Pt(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t)); }
                    if (db >= 0) to.Add(b);
                    a = b; da = db;
                }
                from = to;
            }
            return from.Count < 3 ? null : ToPoints(from);
        }

        /// <summary>How far inside one side of the box a point is; negative outside.</summary>
        static double Inside(Pt p, int side, RectangleF box) =>
            side == 0 ? p.X - box.Left : side == 1 ? box.Right - p.X : side == 2 ? p.Y - box.Top : box.Bottom - p.Y;

        /// <summary>The pieces of a line that are inside the box.</summary>
        public static List<Piece> Line(List<Pt> pts, RectangleF box)
        {
            var pieces = new List<Piece>(); var run = new List<Pt>();
            double along = 0, start = 0;
            void End() { if (run.Count >= 2) pieces.Add(new Piece { Points = ToPoints(run), Start = start }); run.Clear(); }
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy), t0 = 0, t1 = 1;
                if (Cut(-dx, a.X - box.Left, ref t0, ref t1) && Cut(dx, box.Right - a.X, ref t0, ref t1)
                    && Cut(-dy, a.Y - box.Top, ref t0, ref t1) && Cut(dy, box.Bottom - a.Y, ref t0, ref t1))
                {
                    if (t0 > 0) End();
                    if (run.Count == 0) { run.Add(new Pt(a.X + dx * t0, a.Y + dy * t0)); start = along + length * t0; }
                    run.Add(t1 < 1 ? new Pt(a.X + dx * t1, a.Y + dy * t1) : b);
                    if (t1 < 1) End();
                }
                else End();
                along += length;
            }
            End();
            return pieces;
        }

        // Liang-Barsky: narrows t0..t1 to the part of a segment on the inner side of one edge.
        static bool Cut(double p, double q, ref double t0, ref double t1)
        {
            if (p == 0) return q >= 0;
            double t = q / p;
            if (p < 0) { if (t > t1) return false; if (t > t0) t0 = t; }
            else { if (t < t0) return false; if (t < t1) t1 = t; }
            return true;
        }

        /// <summary>The points to draw a trail with, or null when it is beside the view. Points less than a step from the one
        /// before are left out, except the last: that is where the contact is.</summary>
        public static PointF[] Trail(IEnumerable<PointF> pts, RectangleF view, float step)
        {
            var kept = new List<PointF>(); var last = PointF.Empty;
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            foreach (var p in pts)
            {
                left = Math.Min(left, p.X); top = Math.Min(top, p.Y); right = Math.Max(right, p.X); bottom = Math.Max(bottom, p.Y);
                last = p;
                if (kept.Count == 0 || Math.Abs(p.X - kept[kept.Count - 1].X) >= step || Math.Abs(p.Y - kept[kept.Count - 1].Y) >= step) kept.Add(p);
            }
            if (kept.Count == 0 || right < view.Left || left > view.Right || bottom < view.Top || top > view.Bottom) return null;
            if (kept[kept.Count - 1] != last || kept.Count == 1) kept.Add(last);
            return kept.ToArray();
        }

        public static PointF[] ToPoints(List<Pt> pts)
        {
            var r = new PointF[pts.Count];
            for (int i = 0; i < r.Length; i++) r[i] = new PointF((float)pts[i].X, (float)pts[i].Y);
            return r;
        }
    }
}
