using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ArmaTakMap
{
    /// <summary>The viewshed on the map: green over the ground that can be seen, grey where it can't be told, the rest
    /// left as it is, and a ring at the range.</summary>
    public partial class MapView
    {
        public static readonly Color ViewshedSeen = Color.FromArgb(105, 40, 220, 90), ViewshedUnsure = Color.FromArgb(105, 150, 150, 150);

        /// <summary>Where it looks from (null = none) and what was found (null = still working it out).</summary>
        public GeoPoint? ViewshedFrom;
        public ViewshedResult Viewshed
        {
            get => _viewshed;
            set { if (_viewshed == value) return; _viewshed = value; _viewshedImage?.Dispose(); _viewshedImage = null; }
        }
        ViewshedResult _viewshed;
        Bitmap _viewshedImage;

        static Bitmap ViewshedImage(ViewshedResult r)
        {
            var image = new Bitmap(r.Size, r.Size, PixelFormat.Format32bppArgb);
            var pixels = new int[r.Size * r.Size];
            for (int i = 0; i < pixels.Length; i++)
                if (r.Cells[i] == ViewshedResult.Seen) pixels[i] = ViewshedSeen.ToArgb();
                else if (r.Cells[i] == ViewshedResult.Unknown) pixels[i] = ViewshedUnsure.ToArgb();
            var bits = image.LockBits(new Rectangle(0, 0, r.Size, r.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int row = 0; row < r.Size; row++) Marshal.Copy(pixels, row * r.Size, bits.Scan0 + row * bits.Stride, r.Size);
            }
            finally { image.UnlockBits(bits); }
            return image;
        }

        void DrawViewshed(Graphics g)
        {
            if (ViewshedFrom == null) return;
            var st = g.Save();
            var r = Viewshed;
            if (r != null)
            {
                if (_viewshedImage == null) _viewshedImage = ViewshedImage(r);
                var nw = View.ToScreen(r.North, r.West);
                var se = View.ToScreen(r.South, r.East);
                float cellX = (se.X - nw.X) / r.Size, cellY = (se.Y - nw.Y) / r.Size;
                if (cellX > 0 && cellY > 0)
                {
                    // Only the cells on screen: zoomed well in, the whole picture would be many screens across.
                    int c0 = Math.Max(0, (int)Math.Floor(-nw.X / cellX)), c1 = Math.Min(r.Size, (int)Math.Ceiling((VW - nw.X) / cellX));
                    int r0 = Math.Max(0, (int)Math.Floor(-nw.Y / cellY)), r1 = Math.Min(r.Size, (int)Math.Ceiling((Height - nw.Y) / cellY));
                    if (c1 > c0 && r1 > r0)
                    {
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(_viewshedImage, new RectangleF(nw.X + c0 * cellX, nw.Y + r0 * cellY, (c1 - c0) * cellX, (r1 - r0) * cellY),
                            new RectangleF(c0, r0, c1 - c0, r1 - r0), GraphicsUnit.Pixel);
                        g.PixelOffsetMode = PixelOffsetMode.Default;
                    }
                }
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var p = View.ToScreen(ViewshedFrom.Value.Lat, ViewshedFrom.Value.Lon);
            if (r != null)
            {
                float radius = (float)(r.Range / WebMercator.MetersPerPixel(ViewshedFrom.Value.Lat, View.Zoom));
                if (radius > 0 && radius < 100000)
                {
                    using (var halo = new Pen(Color.FromArgb(150, 0, 0, 0), S(3.5f))) g.DrawEllipse(halo, p.X - radius, p.Y - radius, radius * 2, radius * 2);
                    using (var pen = new Pen(Color.White, S(1.5f))) g.DrawEllipse(pen, p.X - radius, p.Y - radius, radius * 2, radius * 2);
                }
            }
            float dot = S(6);
            using (var fill = new SolidBrush(Color.White)) g.FillEllipse(fill, p.X - dot, p.Y - dot, dot * 2, dot * 2);
            using (var pen = new Pen(Color.Black, S(2))) g.DrawEllipse(pen, p.X - dot, p.Y - dot, dot * 2, dot * 2);
            g.Restore(st);
        }
    }
}
