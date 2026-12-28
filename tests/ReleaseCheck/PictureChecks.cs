using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using ArmaTakMap;

/// <summary>Names and symbols are drawn once and copied after that, and look the way they did when every repaint drew
/// them. Trails are plain lines. On a map of their own, drawn in memory.</summary>
static partial class Program
{
    /// <summary>One flat colour, so that what is drawn over it can be measured.</summary>
    sealed class FlatLayer : IMapLayer
    {
        public static readonly Color Colour = Color.FromArgb(96, 104, 72);
        public string Name => "flat"; public bool Visible { get; set; } = true; public double[] Bounds => null;
        public void Draw(Graphics g, Viewport vp) => g.Clear(Colour);
        public void Dispose() { }
    }

    /// <summary>A name drawn straight onto the map: its outline, then its letters.</summary>
    static void DrawName(Graphics g, string text, float x, float y, int alpha, float dpi)
    {
        using (var path = new GraphicsPath()) using (var m = new Matrix())
        using (var halo = new Pen(Color.FromArgb(alpha * 204 / 255, 0, 0, 0), 2.4f * dpi) { LineJoin = LineJoin.Round })
        using (var white = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
        {
            var semi = FontFamily.Families.FirstOrDefault(f => f.Name == "Segoe UI Semibold");
            path.AddString(text, semi ?? FontFamily.GenericSansSerif, (int)(semi != null ? FontStyle.Regular : FontStyle.Bold), 13 * dpi, new PointF(0, 0), StringFormat.GenericDefault);
            m.Translate(x, y); path.Transform(m);
            g.DrawPath(halo, path); g.FillPath(white, path);
        }
    }

    /// <summary>A symbol or marker icon scaled straight onto the map; faded when alpha is less than 255.</summary>
    static void DrawIcon(Graphics g, Image image, RectangleF at, int alpha)
    {
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (alpha >= 255) { g.DrawImage(image, at); return; }
        using (var fade = new ImageAttributes())
        {
            fade.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
            g.DrawImage(image, Rectangle.Round(at), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, fade);
        }
    }

    /// <summary>The largest difference of any colour between two pictures, and how many pixels of the second are not flat.</summary>
    static (int worst, int ink) Compare(Bitmap a, Bitmap b, Rectangle r)
    {
        int worst = 0, ink = 0;
        for (int y = r.Top; y < r.Bottom; y++)
            for (int x = r.Left; x < r.Right; x++)
            {
                var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                worst = Math.Max(worst, Math.Max(Math.Abs(p.R - q.R), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B))));
                if (q.ToArgb() != FlatLayer.Colour.ToArgb()) ink++;
            }
        return (worst, ink);
    }

    static void PictureChecks()
    {
        var store = new TrackStore();
        var m = new MapView { Store = store, Size = new Size(1000, 700), ShowWorld = false, ShowImageryOutline = false, ShowPanPad = false };
        m.Layers.Add(new FlatLayer()); m.View.CenterLat = 39.85; m.View.CenterLon = 25.2; m.View.Zoom = 15;
        float dpi = m.DpiScale;
        var shot = new Bitmap(1000, 700, PixelFormat.Format32bppPArgb);
        var tracks = (Dictionary<string, Track>)Field(store, "_tracks");
        void Paint() => PaintInto(m, shot);
        // Puts something on the map so that it shows at this place on the screen.
        void Put(string uid, string type, float x, float y, string name, string detail = "")
        {
            m.View.FromScreen(x, y, out double lat, out double lon);
            foreach (var e in CotParser.Parse(Ev(uid, type, lat, lon, name, detail))) store.Apply(e, FeedRole.Team);
        }
        Paint();

        for (int i = 0; i < 40; i++) Put("P-" + i, i % 4 == 0 ? "a-h-G" : "a-f-G-U-C-I", 120 + i % 8 * 100, 150 + i / 8 * 90, "Unit " + i);
        Paint(); int first = m.PicturesMade;
        for (int i = 0; i < 5; i++) { m.View.CenterLon += 0.00013; m.ZoomBy(0.1); Paint(); }
        Check("pictures", $"names and symbols are drawn once ({first} pictures for 40 contacts), then copied while the map moves and zooms ({m.PicturesMade - first} more)",
            () => first == 42 && m.PicturesMade == first && m.LabelBoxes.Count > 30);

        // One thing alone on the map, against the same drawn straight onto it at the nearest whole pixel.
        void LooksRight(string what, Image image, Func<PointF, RectangleF> place, float nameX, int alpha)
        {
            tracks.Values.Single().ReceivedUtc = DateTime.UtcNow.AddSeconds(alpha < 255 ? -90 : 0);
            Paint();
            var e = tracks.Values.Single().Event; var p = m.View.ToScreen(e.Lat, e.Lon);
            var at = place(p); at.X = (float)Math.Round(at.X); at.Y = (float)Math.Round(at.Y);
            using (var want = new Bitmap(1000, 700, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(want))
                {
                    g.Clear(FlatLayer.Colour); g.SmoothingMode = SmoothingMode.AntiAlias;
                    DrawIcon(g, image, at, alpha);
                    DrawName(g, e.DisplayName, (float)Math.Round(p.X + nameX * dpi), (float)Math.Round(p.Y - 7 * dpi), alpha, dpi);
                }
                var d = Compare(shot, want, new Rectangle((int)p.X - 60, (int)p.Y - 60, 300, 120));
                Check("pictures", $"{what} looks the same as drawn straight onto the map ({d.ink} pixels, largest difference {d.worst} of 255)", () => d.ink > 400 && d.worst <= 4);
            }
        }
        RectangleF Unit(PointF p, Symbols.Symbol s) { float k = 0.68f * dpi; return new RectangleF(p.X - s.Anchor.X * k, p.Y - s.Anchor.Y * k, s.Image.Width * k, s.Image.Height * k); }

        tracks.Clear(); var inf = Symbols.For("a-f-G-U-C-I");
        Put("ONE", "a-f-G-U-C-I", 420.3f, 330.8f, "Alpha 1-1", "<track course=\"0\" speed=\"0\"/>");
        LooksRight("a contact", inf.Image, p => Unit(p, inf), 22, 255);
        LooksRight("a contact that went quiet (faded)", inf.Image, p => Unit(p, inf), 22, 130);
        LooksRight("a contact that is back", inf.Image, p => Unit(p, inf), 22, 255);
        tracks.Clear();
        Put("MARK", "b-m-p-s-m", 455.7f, 310.2f, "Objective Bravo", "<usericon iconsetpath=\"" + ArmaIcons.IconsetUid + "/Draw/mil_objective.png\"/><color argb=\"-65536\"/>");
        LooksRight("an Arma map marker", ArmaIcons.Image(ArmaIcons.ByClass("mil_objective"), Color.Red), p => new RectangleF(p.X - 13 * dpi, p.Y - 13 * dpi, 26 * dpi, 26 * dpi), 17.6f, 255);

        // What does not show costs nothing.
        tracks.Clear(); Paint(); int made = m.PicturesMade;
        for (int i = 0; i < 100; i++) Put("C-" + i, "a-f-G-U-C-I", 500, 350, "Crowd " + i);
        Paint();
        Check("pictures", $"names that find no room get no picture ({m.PicturesMade - made} pictures for 100 contacts in one place)", () => m.LabelBoxes.Count == 4 && m.PicturesMade - made == 4);
        tracks.Clear(); made = m.PicturesMade;
        m.View.FromScreen(4000, 3000, out double farLat, out double farLon); m.View.FromScreen(300, 300, out double nearLat, out double nearLon);
        Put("LINE", "u-d-f", 4000, 3000, "Phase line far away", string.Format(System.Globalization.CultureInfo.InvariantCulture, "<link point=\"{0},{1}\"/><link point=\"{2},{3}\"/>", farLat, farLon, nearLat, nearLon));
        Paint();
        Check("pictures", "and neither do names off the screen", () => m.LastLabels.Contains("Phase line far away") && m.PicturesMade == made);

        // Names that keep changing, as a distance does while you move.
        tracks.Clear(); int most = 0;
        for (int i = 0; i < 60; i++)
        {
            for (int k = 0; k < 40; k++) Put("N-" + k, "a-f-G-U-C-I", 120 + k % 8 * 100, 150 + k / 8 * 90, "Name " + i + "-" + k);
            Paint(); most = Math.Max(most, m.PicturesKept);
        }
        made = m.PicturesMade; Paint();
        Check("pictures", $"names that keep changing do not pile up (at most {most} pictures kept, of {60 * 40} names)", () => most > 400 && most <= 1100);
        Check("pictures", "and those on the map stay", () => m.PicturesMade == made && m.LabelBoxes.Count == 40);

        // A name of many thousand letters, by mistake or on purpose, is no picture to keep.
        tracks.Clear(); Put("LONG", "a-f-G-U-C-I", 500, 350, new string('M', 20000));
        int errors = m.PaintErrors; Paint();
        Check("pictures", "a name of 20,000 letters is drawn as far as the screen goes", () => m.PaintErrors == errors && Enumerable.Range(0, 23).All(i => Fraction(shot, new Rectangle(530 + i * 20, 345, 20, 8), c => c.R > 180) > 0));

        // Trails: a plain thin line. This one goes right, turns back sharply and ends at the contact.
        tracks.Clear();
        foreach (var at in new[] { new PointF(300, 400), new PointF(700, 400), new PointF(300, 484) }) Put("TRAIL", "a-f-G-U-C-I", at.X, at.Y, "Trail");
        Paint();
        int Tint(int x, int top, int bottom) => Enumerable.Range(top, bottom - top).Max(y => { var c = shot.GetPixel(x, y); return Math.Max(Math.Abs(c.R - FlatLayer.Colour.R), Math.Max(Math.Abs(c.G - FlatLayer.Colour.G), Math.Abs(c.B - FlatLayer.Colour.B))); });
        var line = Enumerable.Range(310, 360).Select(x => Tint(x, 396, 405)).ToList();
        Check("pictures", $"a trail is a plain line without gaps (it differs from the map by {line.Min()} to {line.Max()} of 255)", () => line.Min() >= 15 && line.Max() - line.Min() <= 5);
        Check("pictures", "and a sharp turn in it makes no spike", () => Enumerable.Range(704, 12).All(x => Tint(x, 390, 412) == 0));
        m.ShowTrails = false; Paint();
        Check("pictures", "Trails off draws none", () => Tint(500, 396, 405) == 0);
        m.ShowTrails = true;

        var view = new RectangleF(0, 0, 100, 80);
        PointF[] Trail(params float[] v) => ViewClip.Trail(Enumerable.Range(0, v.Length / 2).Select(i => new PointF(v[2 * i], v[2 * i + 1])), view, 2);
        Check("pictures", "a trail beside the view is not drawn, one that crosses it is", () => Trail(200, 10, 300, 40, 150, 70) == null && Trail(20, -30, 40, -10) == null && Trail(-50, 40, 150, 40).Length == 2);
        Check("pictures", "points of a trail too close to tell apart are left out, the contact's own place never", () =>
            Trail(10, 10, 10.5f, 10, 11, 10, 14, 10, 14.2f, 10).SequenceEqual(new[] { new PointF(10, 10), new PointF(14, 10), new PointF(14.2f, 10) })
            && Trail(10, 10, 10.1f, 10).SequenceEqual(new[] { new PointF(10, 10), new PointF(10.1f, 10) }));

        int kept = m.PicturesKept;
        m.Dispose(); shot.Dispose();
        Check("pictures", "closing the map lets all pictures go", () => kept > 0 && m.PicturesKept == 0);
    }
}
