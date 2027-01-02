using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ArmaTakMap
{
    // Your own position: which way you point, and whether it is still arriving.
    public partial class MapView
    {
        /// <summary>A position older than this is no longer live (as in the position box).</summary>
        const double LostGpsAfter = 10;

        /// <summary>"GPS 25 s ago" as last drawn under your marker; null while GPS arrives.</summary>
        public string OwnAgeText { get; private set; }

        System.Windows.Forms.Timer _ageTimer;

        void DrawSelf(Graphics g, Track me)
        {
            var e = me.Event;
            var p = View.ToScreen(e.Lat, e.Lon);
            double age = (DateTime.UtcNow - me.ReceivedUtc).TotalSeconds;
            bool stale = !e.ManualFix && age > LostGpsAfter;
            bool course = !e.ManualFix && !double.IsNaN(e.Course);
            float r;
            bool arrow = false;
            if (ShowTeamDots && !ShowOwnSymbol && TeamDots.TryRgb(e.TeamOrDot, out _))
            {   // our own team dot, with the red ring that says it is you
                r = S(DotRadius);
                bool moving = IsMoving(e);
                if (course && !moving) DrawOwnHeading(g, p, e.Course, 0, r * 2.6f);
                DrawTeamDot(g, e, p, 255);
                if (moving) DrawMoveArrow(g, p, RectangleF.Inflate(_lastIcon, S(3), S(3)), e.Course, Color.White);   // outside the red ring
                using (var ring = new Pen(Color.FromArgb(230, 40, 40), S(3))) g.DrawEllipse(ring, p.X - r - S(2), p.Y - r - S(2), (r + S(2)) * 2, (r + S(2)) * 2);
                r += S(3);
            }
            else if (e.ManualFix || ShowOwnSymbol)
            {   // our 2525C symbol, with the red edge that says it is you. With no GPS, set by hand, it is the HQ symbol.
                r = S(21);
                using (var edge = new Pen(Color.FromArgb(230, 40, 40), S(3))) g.DrawRectangle(edge, p.X - r, p.Y - S(15), r * 2, S(30));
                DrawUnitSymbol(g, e, p, S(11), 255);
                if (IsMoving(e)) DrawMoveArrow(g, p, new RectangleF(p.X - r, p.Y - S(15), r * 2, S(30)), e.Course, Color.White);
                else if (course)
                {   // from the frame's edge, not across what is written in the symbol
                    double a = e.Course * Math.PI / 180;
                    float edgeAt = (float)Math.Min(r / Math.Max(1e-6, Math.Abs(Math.Sin(a))), S(15) / Math.Max(1e-6, Math.Abs(Math.Cos(a))));
                    DrawOwnHeading(g, p, e.Course, edgeAt, edgeAt + S(14));
                }
            }
            else
            {
                DrawOwnArrow(g, p, course ? e.Course : double.NaN, stale);
                r = S(14); arrow = true;
            }

            OwnAgeText = stale ? "GPS " + Age(age) + " ago" : null;
            if (stale) DrawLostGps(g, p, arrow && course ? e.Course : double.NaN);
            if (!ScreenMode && !e.ManualFix) RepaintForAge(age);

            if (ScreenMode) { ScreenSelf(e, p); return; }
            if (!ShowLabels || string.IsNullOrEmpty(e.DisplayName)) return;
            // On the side away from the heading, so it never lies over it.
            var box = LabelPicture(e.DisplayName, 255).Box;
            bool left = course && e.Course % 360 > 0 && e.Course % 360 < 180;
            float gap = r + S(4);
            DrawLabel(g, e.DisplayName, left ? p.X - gap - box.Right : p.X + gap - box.X, p.Y - box.Y - box.Height / 2, 255, 0);
        }

        /// <summary>An arrowhead turned to the course, a dot without one; grey when the position is old.</summary>
        void DrawOwnArrow(Graphics g, PointF p, double course, bool stale)
        {
            using (var path = new GraphicsPath())
            {
                if (double.IsNaN(course)) path.AddEllipse(-S(9), -S(9), S(18), S(18));
                else path.AddPolygon(new[] { new PointF(0, -S(14)), new PointF(S(10), S(12)), new PointF(0, S(6)), new PointF(-S(10), S(12)) });
                var st = g.Save();
                g.TranslateTransform(p.X, p.Y);
                if (!double.IsNaN(course)) g.RotateTransform((float)course);
                // The pens are centred on the edge and the fill covers their inner half: 2 white, then 1 dark.
                using (var dark = new Pen(Color.FromArgb(20, 20, 20), S(6)) { LineJoin = LineJoin.Round }) g.DrawPath(dark, path);
                using (var white = new Pen(Color.White, S(4)) { LineJoin = LineJoin.Round }) g.DrawPath(white, path);
                using (var fill = new SolidBrush(stale ? Color.FromArgb(130, 135, 142) : Color.FromArgb(40, 110, 255))) g.FillPath(fill, path);
                g.Restore(st);
            }
        }

        void DrawOwnHeading(Graphics g, PointF p, double course, float start, float end)
        {
            double a = course * Math.PI / 180;
            float x = (float)Math.Sin(a), y = -(float)Math.Cos(a);
            var from = new PointF(p.X + x * start, p.Y + y * start); var to = new PointF(p.X + x * end, p.Y + y * end);
            using (var dark = new Pen(Color.FromArgb(20, 20, 20), S(5)) { EndCap = LineCap.Round }) g.DrawLine(dark, from, to);
            using (var white = new Pen(Color.White, S(3))) g.DrawLine(white, from, to);
        }

        /// <summary>A diagonal line through the marker, and how old the position is under it.</summary>
        void DrawLostGps(Graphics g, PointF p, double course)
        {
            // Whichever diagonal cuts across the arrow instead of running along its side.
            float d = S(13), up = course % 180 < 90 ? -1 : 1;
            var from = new PointF(p.X - d, p.Y + d * up); var to = new PointF(p.X + d, p.Y - d * up);
            using (var halo = new Pen(Color.White, S(4.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(halo, from, to);
            using (var line = new Pen(Color.FromArgb(20, 20, 20), S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(line, from, to);
            using (var f = new Font("Segoe UI", S(11), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            {
                var sz = g.MeasureString(OwnAgeText, f);
                var r = new RectangleF(p.X - sz.Width / 2 - S(4), p.Y + S(18), sz.Width + S(8), S(16));
                if (ScreenMode) _blocked.Add(r);
                using (var path = RoundRect(r, S(4))) using (var b = new SolidBrush(Color.FromArgb(215, 12, 24, 30))) g.FillPath(b, path);
                g.DrawString(OwnAgeText, f, Brushes.White, r, mid);
            }
        }

        /// <summary>Without GPS nothing else may ask for a repaint: the marker still turns grey and its age still counts.</summary>
        void RepaintForAge(double age)
        {
            if (_ageTimer == null)
            {
                _ageTimer = new System.Windows.Forms.Timer();
                _ageTimer.Tick += (o, a) => { _ageTimer.Stop(); Invalidate(); };
            }
            _ageTimer.Stop();
            _ageTimer.Interval = age > LostGpsAfter ? 1000 : Math.Max(100, (int)((LostGpsAfter - age) * 1000) + 100);
            _ageTimer.Start();
        }
    }
}
