using System;
using System.Drawing;
using System.Threading;

namespace ArmaTakMap
{
    /// <summary>
    /// Map imagery scaling, as in ATAK: which zoom level of a tile map is drawn at a given view. At 2x it is one level
    /// further out, so names and details are twice as large and half as sharp; at 1/2x one level further in.
    /// </summary>
    public static class ImageryScaling
    {
        /// <summary>The choices, as saved in settings.ini. Each step is one zoom level.</summary>
        public static readonly string[] Choices = { "1/4", "1/2", "1", "2", "4" };
        const int Normal = 2;
        static int _index = Normal;

        /// <summary>Tiles drawn at once at most, unless the map has no zoom level further out. The tile layers keep at
        /// least this many in memory: with more, each redraw would load them all again. 1/2x and 1/4x need far more, up to
        /// about 300 MB of them, enough for 1/4x on a full HD screen.</summary>
        public static int MaxTiles => _index < Normal ? 1100 : 400;

        public static string Current
        {
            get => Choices[_index];
            set
            {
                int i = Array.IndexOf(Choices, Known(value));
                if (i == _index) return;
                _index = i;
                Interlocked.Increment(ref MapView.TileGeneration);   // the maps' cached basemap must be drawn again
            }
        }

        /// <summary>A saved value, or 1 when it is none of the choices.</summary>
        public static string Known(string value)
        {
            value = (value ?? "").Trim().TrimEnd('x', 'X');
            return Array.IndexOf(Choices, value) >= 0 ? value : Choices[Normal];
        }

        /// <summary>The zoom level to draw. At 1x that is the last whole level, so a tile is never drawn smaller than it was
        /// made and the names on it stay readable.</summary>
        public static int Level(Viewport vp, int minZoom, int maxZoom)
        {
            int z = (int)Math.Floor(vp.Zoom - (_index - Normal) + 1e-6);
            z = Math.Max(minZoom, Math.Min(maxZoom, z));
            while (z > minZoom && Tiles(vp, z) > MaxTiles) z--;
            return z;
        }

        /// <summary>How many tiles of a level the view touches, at most.</summary>
        static double Tiles(Viewport vp, int z)
        {
            double size = 256 * Math.Pow(2, vp.Zoom - z);
            return (Math.Floor(vp.Width / size) + 2) * (Math.Floor(vp.Height / size) + 2);
        }
    }

    public partial class MainForm
    {
        /// <summary>Settings > Map imagery scaling.</summary>
        void BuildImageryScalingPage()
        {
            Side.Title = "Map imagery scaling";
            Side.Heading("Size of the imagery's names and details");
            foreach (var c in ImageryScaling.Choices)
            {
                string choice = c;
                bool on = ImageryScaling.Current == choice;
                string what = choice == "1" ? " (standard)" : choice == "4" ? " (largest)" : choice == "1/4" ? " (sharpest)" : "";
                Side.Button((on ? "● " : "○ ") + choice + "x" + what, () =>
                {
                    ImageryScaling.Current = _settings.ImageryScaling = choice; _settings.Save();
                    AppLog.Info("Map imagery scaling " + choice + "x");
                    _map.Invalidate(); _dirty = true; ShowPageNow("imageryscaling");
                }, on);
            }
            Side.Text("2x and 4x show the imagery from one or two zoom levels further out: names on it are larger, the picture is less sharp and fewer tiles are loaded. 1/2x and 1/4x show it from further in: sharper, with smaller names.", Color.Gray, 12);
            Side.Text("1/2x and 1/4x load 4 and 16 times as many tiles, so they are slower and use more memory; on a screen larger than full HD, 1/4x may look like 1/2x. Works on maps made of tiles (online maps, MBTiles and tile folders), as far as the map has zoom levels.", Color.Gray, 12);
            Side.Button("< Back to Settings", () => ShowPage("settings"));
        }
    }
}
