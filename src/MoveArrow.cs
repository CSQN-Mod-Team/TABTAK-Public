using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ArmaTakMap
{
    // The little arrow beside the icon of a unit that is moving, as ATAK shows it.
    public partial class MapView
    {
        /// <summary>Faster than this (m/s) a unit is moving; as for a real EUD's course.</summary>
        const double MovingOver = 0.3;

        static bool IsMoving(CotEvent e) => !e.ManualFix && !double.IsNaN(e.Course) && e.Speed > MovingOver;

        /// <summary>An arrowhead just outside <paramref name="icon"/>, on the side the unit is going. Returns its bounds.</summary>
        RectangleF DrawMoveArrow(Graphics g, PointF p, RectangleF icon, double course, Color c)
        {
            double a = course * Math.PI / 180;
            float x = (float)Math.Sin(a), y = -(float)Math.Cos(a);
            // How far along the course the icon's edge is.
            float toSide = Math.Abs(x) < 1e-3f ? float.MaxValue : (x > 0 ? icon.Right - p.X : p.X - icon.Left) / Math.Abs(x);
            float toEnd = Math.Abs(y) < 1e-3f ? float.MaxValue : (y > 0 ? icon.Bottom - p.Y : p.Y - icon.Top) / Math.Abs(y);
            float from = Math.Min(toSide, toEnd) + S(2), tip = from + S(10), half = S(7);
            PointF At(float along, float across) => new PointF(p.X + x * along - y * across, p.Y + y * along + x * across);
            var pts = new[] { At(tip, 0), At(from, half), At(from + S(3), 0), At(from, -half) };
            using (var path = new GraphicsPath())
            {
                path.AddPolygon(pts);
                using (var dark = new Pen(Color.FromArgb(c.A, 20, 20, 20), S(2.5f)) { LineJoin = LineJoin.Round }) g.DrawPath(dark, path);
                using (var fill = new SolidBrush(c)) g.FillPath(fill, path);
                return path.GetBounds();
            }
        }
    }
}
