using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace ArmaTakMap
{
    // The item you tapped stays findable when the panel takes part of the map.
    public partial class MapView
    {
        bool _bringIn;
        /// <summary>A text box had the focus when the press began.</summary>
        bool _pressedWhileTyping;

        /// <summary>The arrow at the map's edge towards a selected item that is off it, and its range.</summary>
        public RectangleF EdgeArrowRect { get; private set; }
        public string EdgeArrowText { get; private set; }

        /// <summary>The map stays where it is: locked on you (or on a video's target), or docked.</summary>
        bool ViewHeld => FollowSelf || FollowTarget || _smallButtons;

        /// <summary>Once the panel is open: the smallest pan that brings the selected item well inside the map.</summary>
        void BringSelectedIn(List<Track> tracks)
        {
            if (!_bringIn || !Side.Open) return;
            _bringIn = false;
            var t = tracks.FirstOrDefault(x => x.Event.Uid == SelectedUid);
            if (ViewHeld || t == null || t.Event.IsDrawing || !Drawable(t.Event)) return;
            var p = View.ToScreen(t.Event.Lat, t.Event.Lon);
            float mx = Math.Min(S(60), VW / 3f), my = Math.Min(S(60), Height / 3f);
            float dx = p.X < mx ? p.X - mx : p.X > VW - mx ? p.X - (VW - mx) : 0;
            float dy = p.Y < my ? p.Y - my : p.Y > Height - my ? p.Y - (Height - my) : 0;
            if (dx != 0 || dy != 0) Pan(dx, dy);
        }

        void DrawEdgeArrow(Graphics g, Track me, List<Track> tracks)
        {
            EdgeArrowRect = RectangleF.Empty; EdgeArrowText = null;
            if (SelectedUid == null || !Side.Open || !ViewHeld) return;
            var t = tracks.FirstOrDefault(x => x.Event.Uid == SelectedUid);
            if (t == null || t.Event.IsDrawing || !Drawable(t.Event)) return;
            var p = View.ToScreen(t.Event.Lat, t.Event.Lon);
            if (p.X >= 0 && p.X <= VW && p.Y >= 0 && p.Y <= Height) return;

            var mid = new PointF(VW / 2f, Height / 2f);
            double dx = p.X - mid.X, dy = p.Y - mid.Y;
            float inset = S(16);
            double k = Math.Min((mid.X - inset) / Math.Max(1e-6, Math.Abs(dx)), (mid.Y - inset) / Math.Max(1e-6, Math.Abs(dy)));
            var tip = new PointF((float)(mid.X + dx * k), (float)(mid.Y + dy * k));
            var st = g.Save();
            g.TranslateTransform(tip.X, tip.Y);
            g.RotateTransform((float)(Math.Atan2(dy, dx) * 180 / Math.PI));
            var head = new[] { new PointF(S(10), 0), new PointF(-S(8), -S(10)), new PointF(-S(3), 0), new PointF(-S(8), S(10)) };
            using (var pen = new Pen(Color.FromArgb(20, 20, 20), S(3)) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, head);
            g.FillPolygon(Brushes.Yellow, head);
            g.Restore(st);
            EdgeArrowRect = new RectangleF(tip.X - S(10), tip.Y - S(10), S(20), S(20));

            if (me == null) return;
            EdgeArrowText = GeoMath.FormatDistance(GeoMath.Distance(me.Event.Lat, me.Event.Lon, t.Event.Lat, t.Event.Lon));
            using (var f = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var sz = g.MeasureString(EdgeArrowText, f);
                double len = Math.Sqrt(dx * dx + dy * dy);
                float ux = (float)(dx / len), uy = (float)(dy / len), back = S(16) + Math.Abs(ux) * sz.Width / 2 + Math.Abs(uy) * sz.Height / 2;
                var r = new RectangleF(tip.X - ux * back - sz.Width / 2 - S(4), tip.Y - uy * back - sz.Height / 2 - S(1), sz.Width + S(8), sz.Height + S(2));
                r.X = Math.Max(S(2), Math.Min(VW - r.Width - S(2), r.X));
                r.Y = Math.Max(S(2), Math.Min(Height - r.Height - S(2), r.Y));
                using (var path = RoundRect(r, S(4))) using (var b = new SolidBrush(Color.FromArgb(215, 12, 24, 30))) g.FillPath(b, path);
                g.DrawString(EdgeArrowText, f, Brushes.Yellow, r.X + S(4), r.Y + S(1));
            }
        }
    }
}
