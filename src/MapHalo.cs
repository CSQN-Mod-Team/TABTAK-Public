using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>What the map draws of a jump.</summary>
    public class HaloView
    {
        public GeoPoint Lz;
        public List<GeoPoint> Turns = new List<GeoPoint>();
        public HaloPlan Plan;
        /// <summary>The line of guidance shown while being guided, or null.</summary>
        public string Guide;
        /// <summary>Where the guidance leads just now.</summary>
        public GeoPoint? Target;
        public bool Short;
        /// <summary>No line of text: the plan, and the line to the target.</summary>
        public bool Quiet;
        /// <summary>How far the run-in line is drawn back from the release point, metres; 0 for not at all.</summary>
        public double ApproachFrom;

        /// <summary>Changes when the picture would.</summary>
        public string Signature => FormattableString.Invariant($"{Lz.Lat:0.00000} {Lz.Lon:0.00000} {Plan?.Release.Lat:0.00000} {Plan?.Release.Lon:0.00000} {Turns.Count} {Plan?.Problem} {Guide} {Target?.Lat:0.00000} {Short} {Quiet} {ApproachFrom:0}");
    }

    public partial class MapView
    {
        public static readonly Color HaloColor = Color.FromArgb(0, 176, 255);

        public HaloView Halo;

        /// <summary>What the last paint wrote for the jump (for the release check).</summary>
        public string HaloLabel { get; private set; } = "";

        void DrawHalo(Graphics g, Track me)
        {
            HaloLabel = "";
            var h = Halo;
            if (h == null) return;
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var lz = View.ToScreen(h.Lz.Lat, h.Lz.Lon);
            void Line(PointF a, PointF b, Color c, bool dashed)
            {
                using (var back = new Pen(Color.FromArgb(180, 0, 0, 0), S(5))) g.DrawLine(back, a, b);
                using (var pen = new Pen(c, S(2.4f))) { if (dashed) pen.DashPattern = new[] { 4f, 2.5f }; ViewClip.DrawDashed(g, pen, new[] { a, b }); }
            }
            if (h.Plan != null && h.Plan.Problem == null)
            {
                if (h.ApproachFrom > 0)
                {
                    GeoMath.Destination(h.Plan.Release.Lat, h.Plan.Release.Lon, (h.Plan.RunIn + 180) % 360, h.ApproachFrom, out double fromLat, out double fromLon);
                    Line(View.ToScreen(fromLat, fromLon), View.ToScreen(h.Plan.Release.Lat, h.Plan.Release.Lon), HaloColor, true);
                }
                foreach (var leg in h.Plan.Legs)
                    Line(View.ToScreen(leg.From.Lat, leg.From.Lon), View.ToScreen(leg.To.Lat, leg.To.Lon), HaloColor, false);
                var r = View.ToScreen(h.Plan.Release.Lat, h.Plan.Release.Lon);
                float s = S(9);
                var diamond = new[] { new PointF(r.X, r.Y - s), new PointF(r.X + s, r.Y), new PointF(r.X, r.Y + s), new PointF(r.X - s, r.Y) };
                using (var fill = new SolidBrush(HaloColor)) g.FillPolygon(fill, diamond);
                using (var pen = new Pen(Color.Black, S(1.5f))) g.DrawPolygon(pen, diamond);
                if (ScreenMode) _blocked.Add(new RectangleF(r.X - s, r.Y - s, s * 2, s * 2));   // no name over it
                DrawLabel(g, "Release", r.X + S(12), r.Y - S(8), 255, 2);
            }
            if ((h.Guide != null || h.Quiet) && h.Target != null && me != null)
                Line(View.ToScreen(me.Event.Lat, me.Event.Lon), View.ToScreen(h.Target.Value.Lat, h.Target.Value.Lon), h.Short ? Color.Orange : Color.White, true);
            for (int i = 0; i < h.Turns.Count; i++)
            {
                var p = View.ToScreen(h.Turns[i].Lat, h.Turns[i].Lon);
                using (var fill = new SolidBrush(Color.White)) g.FillEllipse(fill, p.X - S(5), p.Y - S(5), S(10), S(10));
                using (var pen = new Pen(Color.Black, S(1.5f))) g.DrawEllipse(pen, p.X - S(5), p.Y - S(5), S(10), S(10));
                DrawLabel(g, "Turn " + (i + 1), p.X + S(8), p.Y - S(8), 255, 2);
            }
            float rad = S(11);
            using (var back = new Pen(Color.Black, S(4.5f))) { g.DrawEllipse(back, lz.X - rad, lz.Y - rad, rad * 2, rad * 2); g.DrawLine(back, lz.X - rad, lz.Y, lz.X + rad, lz.Y); g.DrawLine(back, lz.X, lz.Y - rad, lz.X, lz.Y + rad); }
            using (var pen = new Pen(HaloColor, S(2.2f))) { g.DrawEllipse(pen, lz.X - rad, lz.Y - rad, rad * 2, rad * 2); g.DrawLine(pen, lz.X - rad, lz.Y, lz.X + rad, lz.Y); g.DrawLine(pen, lz.X, lz.Y - rad, lz.X, lz.Y + rad); }
            if (ScreenMode) _blocked.Add(new RectangleF(lz.X - rad, lz.Y - rad, rad * 2, rad * 2));
            DrawLabel(g, "LZ", lz.X + S(12), lz.Y + S(4), 255, 2);
            if (h.Guide != null && !h.Quiet) DrawHaloGuide(g, h);
            g.Restore(st);
        }

        /// <summary>The guidance along the top of the map, clear of the top bar; wraps when the map is narrow.</summary>
        void DrawHaloGuide(Graphics g, HaloView h)
        {
            HaloLabel = h.Guide;
            using (var f = new Font("Segoe UI", S(15), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                float most = Math.Max(S(160), VW - S(150));
                var size = g.MeasureString(h.Guide, f, (int)most);
                var box = new RectangleF((VW - size.Width - S(20)) / 2, S(ScreenMode ? 112 : 70), size.Width + S(20), size.Height + S(10));
                if (ScreenMode) _blocked.Add(box);
                var colour = h.Short ? Color.Orange : HaloColor;
                using (var path = RoundRect(box, S(6)))
                using (var bg = new SolidBrush(Color.FromArgb(225, 12, 24, 30)))
                using (var pen = new Pen(colour, S(1.5f)))
                { g.FillPath(bg, path); g.DrawPath(pen, path); }
                using (var text = new SolidBrush(colour)) g.DrawString(h.Guide, f, text, RectangleF.FromLTRB(box.X + S(10), box.Y + S(5), box.Right - S(6), box.Bottom));
            }
        }
    }
}
