using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;

namespace ArmaTakMap
{
    // Labels and symbols are kept as finished pictures. The map repaints several times a second, and on Windows most of
    // a repaint went into drawing the outline of every label and scaling every symbol again (100 contacts: 33 of 43 ms).
    // A picture that already has the right size is only copied, onto whole pixels.
    public partial class MapView
    {
        /// <summary>A label or symbol the way it is drawn on the map.</summary>
        sealed class Picture
        {
            public Bitmap Image;     // a label gets it when it is first shown
            public Point Corner;     // its top left, from the place the label or symbol is drawn at
            public RectangleF Box;   // of the letters
            public int UsedIn;       // the last paint that needed it
        }

        const int PicturesToKeep = 1000;   // of labels, and of symbols
        readonly Dictionary<(string Text, int Alpha, float Dpi), Picture> _labels = new Dictionary<(string, int, float), Picture>();
        readonly Dictionary<(Image Image, float Width, float Height, int Alpha), Picture> _icons = new Dictionary<(Image, float, float, int), Picture>();
        int _paint;

        /// <summary>Pictures of labels and symbols drawn since start (for the release check).</summary>
        public int PicturesMade { get; private set; }
        /// <summary>Pictures kept at the moment.</summary>
        public int PicturesKept => _labels.Count + _icons.Count;

        Picture LabelPicture(string text, int alpha)
        {
            var key = (text, alpha, _dpi);
            if (!_labels.TryGetValue(key, out var label))
                using (var path = LabelPath(text)) _labels[key] = label = new Picture { Box = path.GetBounds() };
            label.UsedIn = _paint;
            return label;
        }

        static readonly FontFamily SemiBold = FindSemiBold();

        static FontFamily FindSemiBold()
        {
            try { var f = new FontFamily("Segoe UI Semibold"); return f.Name == "Segoe UI Semibold" ? f : null; }
            catch (ArgumentException) { return null; }
        }

        GraphicsPath LabelPath(string text)
        {
            var path = new GraphicsPath();
            if (ScreenMode) path.AddString(text, ScreenNameFont, (int)FontStyle.Bold, S(14), new PointF(0, 0), StringFormat.GenericDefault);
            else path.AddString(text, SemiBold ?? FontFamily.GenericSansSerif, (int)(SemiBold != null ? FontStyle.Regular : FontStyle.Bold), S(13), new PointF(0, 0), StringFormat.GenericDefault);
            return path;
        }

        static RectangleF Shifted(RectangleF r, float dx, float dy) { r.Offset(dx, dy); return r; }

        /// <summary>White letters with a dark edge.</summary>
        void InkLabel(Graphics g, GraphicsPath path, float x, float y, int alpha)
        {
            using (var m = new Matrix()) { m.Translate(x, y); path.Transform(m); }
            using (var halo = new Pen(Color.FromArgb(alpha * 200 / 255, 0, 0, 0), S(ScreenMode ? 3 : 2.4f)) { LineJoin = LineJoin.Round })
                g.DrawPath(halo, path);
            using (var br = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                g.FillPath(br, path);
        }

        void ShowLabel(Graphics g, Picture label, string text, float x, float y, int alpha)
        {
            if (label.Image == null)
                using (var path = LabelPath(text))
                {
                    if (label.Box.Width > S(600) || label.Box.Height > S(200)) { InkLabel(g, path, x, y, alpha); return; }   // too big to keep
                    int edge = (int)Math.Ceiling(S(1.5f)) + 1;   // half the width of the dark edge, and a pixel for its soft side
                    // On a screen inside the game a name sits on a dark pill, to be read over imagery.
                    var box = ScreenMode ? RectangleF.Union(Pill(label.Box), label.Box) : label.Box;
                    var r = Rectangle.FromLTRB((int)Math.Floor(box.Left) - edge, (int)Math.Floor(box.Top) - edge, (int)Math.Ceiling(box.Right) + edge, (int)Math.Ceiling(box.Bottom) + edge);
                    var image = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb);
                    using (var ig = Graphics.FromImage(image))
                    {
                        ig.SmoothingMode = SmoothingMode.AntiAlias;
                        if (ScreenMode)
                            using (var pill = RoundRect(Shifted(Pill(label.Box), -r.X, -r.Y), S(5)))
                            using (var back = new SolidBrush(Color.FromArgb(alpha * 185 / 255, 0, 0, 0))) ig.FillPath(back, pill);
                        InkLabel(ig, path, -r.X, -r.Y, alpha);
                    }
                    label.Image = image; label.Corner = r.Location; PicturesMade++;
                }
            CopyPicture(g, label, x, y);
        }

        /// <summary>Draws a symbol or marker icon in this rectangle, moved to whole pixels; returns where it is then.</summary>
        RectangleF DrawIcon(Graphics g, Image image, RectangleF dest, int alpha)
        {
            var key = (image, dest.Width, dest.Height, alpha);
            if (!_icons.TryGetValue(key, out var icon))
            {
                const int edge = 1;   // for the soft side
                var scaled = new Bitmap((int)Math.Ceiling(dest.Width) + 2 * edge, (int)Math.Ceiling(dest.Height) + 2 * edge, PixelFormat.Format32bppPArgb);
                using (var ig = Graphics.FromImage(scaled)) ScaleIcon(ig, image, new RectangleF(edge, edge, dest.Width, dest.Height), alpha);
                _icons[key] = icon = new Picture { Image = scaled, Corner = new Point(-edge, -edge) };
                PicturesMade++;
            }
            icon.UsedIn = _paint;
            return _lastIcon = new RectangleF(CopyPicture(g, icon, dest.X, dest.Y), dest.Size);
        }

        static void ScaleIcon(Graphics g, Image image, RectangleF dest, int alpha)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (alpha >= 255) { g.DrawImage(image, dest); return; }
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
                g.DrawImage(image, Rectangle.Round(dest), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, ia);
            }
        }

        /// <summary>Copies a picture to the whole pixel nearest to a place, and returns that pixel.</summary>
        static Point CopyPicture(Graphics g, Picture p, float x, float y)
        {
            var at = new Point((int)Math.Round(x), (int)Math.Round(y));
            var im = g.InterpolationMode; var po = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.None;
            g.DrawImage(p.Image, new Rectangle(at.X + p.Corner.X, at.Y + p.Corner.Y, p.Image.Width, p.Image.Height), 0, 0, p.Image.Width, p.Image.Height, GraphicsUnit.Pixel);
            g.InterpolationMode = im; g.PixelOffsetMode = po;
            return at;
        }

        /// <summary>After the last label and symbol of a paint: when many pictures are kept, those not needed for longest go.
        /// A label that changes all the time (a distance while you move) leaves a new one at every paint.</summary>
        void LetOldPicturesGo()
        {
            LetGo(_labels, PicturesToKeep); LetGo(_icons, PicturesToKeep);
            _paint++;
        }

        void LetGo<T>(Dictionary<T, Picture> kept, int most)
        {
            if (kept.Count <= most) return;
            foreach (var old in kept.Where(p => p.Value.UsedIn != _paint).OrderBy(p => p.Value.UsedIn).Take(kept.Count - most * 3 / 4).ToList())
            {
                old.Value.Image?.Dispose();
                kept.Remove(old.Key);
            }
        }

        void LetAllPicturesGo() { _paint++; LetGo(_labels, 0); LetGo(_icons, 0); }
    }
}
