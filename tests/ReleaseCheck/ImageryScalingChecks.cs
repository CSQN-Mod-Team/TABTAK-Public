using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>Settings > Map imagery scaling: which zoom level of a tile map is drawn.</summary>
static partial class Program
{
    static void ImageryScalingChecks()
    {
        const string area = "map scaling";
        const double lat = 36.4200, lon = 19.3100;   // open sea, clear of what earlier checks left
        string root = Path.Combine(Out, "scaling-tiles"), was = Live.ImageryScaling;
        var cam = (Map.View.CenterLat, Map.View.CenterLon, Map.View.Zoom, Map.FollowSelf);
        var hidden = Map.Layers.Where(l => l.Visible).ToList();
        // A tile map with one plain colour for each zoom level: the colour in the middle tells which level is drawn.
        Func<int, Color> colour = z => Color.FromArgb(20 * (z - 9), 255 - 20 * (z - 9), z % 2 == 0 ? 200 : 40);
        for (int z = 11; z <= 17; z++)
        {
            WebMercator.ToPixel(lat, lon, z, out double px, out double py);
            using (var b = new Bitmap(256, 256))
            {
                using (var g = Graphics.FromImage(b)) g.Clear(colour(z));
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                {
                    string d = Path.Combine(root, z.ToString(), ((int)(px / 256) + dx).ToString());
                    Directory.CreateDirectory(d); b.Save(Path.Combine(d, ((int)(py / 256) + dy) + ".png"), ImageFormat.Png);
                }
            }
        }
        var layer = new TileFolderLayer(root, false);
        Func<double, int> drawn = zoom =>
        {
            Map.View.Zoom = zoom; Pump(400); Repaint();
            using (var shot = Capture("imagery-scaling"))
            {
                // Most of the area round the middle, so that a grid line or a cross there does not matter.
                var p = Map.View.ToScreen(lat, lon); var mid = new Rectangle((int)p.X - 40, (int)p.Y - 40, 80, 80);
                return Enumerable.Range(11, 7).FirstOrDefault(z => Fraction(shot, mid, c => Same(c, colour(z))) > 0.5);
            }
        };
        Action<string> pick = c => { ShowPageNow("imageryscaling"); Tap(PanelButton("○ " + c + "x").Rect); Pump(100); Call(Form, "ClosePanel"); Pump(100); };
        try
        {
            Call(Form, "ClosePanel"); Pump(100);
            Check(area, "1x unless you change it, also with a value nobody knows", () => new Settings().ImageryScaling == "1" && ImageryScaling.Current == "1" && ImageryScaling.Known("7") == "1" && ImageryScaling.Known("2x") == "2");
            foreach (var l in hidden) l.Visible = false;
            Map.Layers.Add(layer); Map.FollowSelf = false; Map.CenterOn(lat, lon);
            int a = drawn(13), b = drawn(13.5), c13 = drawn(13.9);
            Check(area, $"at 1x a tile is never drawn smaller than it was made: zoom 13, 13.5 and 13.9 draw level {a}, {b} and {c13}", () => a == 13 && b == 13 && c13 == 13);

            ShowPageNow("settings");
            Check(area, "Settings shows it", () => PanelButton("Map imagery scaling: 1x") != null);
            Tap(PanelButton("Map imagery scaling: 1x").Rect); Pump(200);
            Check(area, "and opens its page with the five sizes", () => Page == "imageryscaling" && ImageryScaling.Choices.All(c => Map.Side.Items.OfType<ButtonItem>().Any(i => i.Text.Contains(" " + c + "x"))));
            CheckPageRender("imageryscaling");

            foreach (var (choice, level) in new[] { ("2", 13), ("4", 12), ("1/2", 15), ("1/4", 16) })
            {
                pick(choice); int got = drawn(14);
                Check(area, $"{choice}x is saved, and zoom 14 draws level {got}", () => got == level && Settings.LoadFrom(Cfg.Path).ImageryScaling == choice);
            }
            pick("4"); int low = drawn(11.5); pick("1/4"); int high = drawn(17);
            Check(area, $"it stays within the map's own zoom levels ({low} to {high})", () => low == 11 && high == 17);

            var big = new Viewport { CenterLat = lat, CenterLon = lon, Zoom = 14, Width = 3840 + 922, Height = 2160 + 922 };
            int lv = ImageryScaling.Level(big, 5, 19), max = ImageryScaling.MaxTiles; big.Width = 1920 + 460; big.Height = 1080 + 460; int hd = ImageryScaling.Level(big, 5, 19);
            Check(area, $"at 1/4x a full HD window goes two levels further in ({hd}), a 4K one as far as memory allows ({lv})", () => hd == 16 && lv == 15 && max >= 1000);
            pick("1"); int back = drawn(14);
            Check(area, "back to 1x at once", () => back == 14 && Settings.LoadFrom(Cfg.Path).ImageryScaling == "1");
        }
        finally
        {
            Call(Form, "ClosePanel");
            Live.ImageryScaling = ImageryScaling.Current = was; Live.Save();
            Map.Layers.Remove(layer); layer.Dispose(); foreach (var l in hidden) l.Visible = true;
            (Map.View.CenterLat, Map.View.CenterLon, Map.View.Zoom, Map.FollowSelf) = cam;
            Directory.Delete(root, true); Pump(100);
        }
    }
}
