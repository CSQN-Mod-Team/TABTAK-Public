using System;
using System.Drawing;
using System.Linq;
using ArmaTakMap;

/// <summary>The buttons on the map screen: 10% smaller than up to 0.9.49, with tap areas as big as before.</summary>
static partial class Program
{
    static void ButtonChecks()
    {
        const string area = "buttons";
        Call(Form, "ClosePanel"); Pump(100);
        var sizeWas = Form.ClientSize;
        int toolsWide = 0;
        try
        {
            foreach (var size in new[] { new Size(1200, 760), new Size(1282, 575), new Size(700, 316) })   // window, tablet, docked tablet
            {
                Form.ClientSize = size; Pump(1200);
                var b = Buttons();
                string at = $"{size.Width}x{size.Height}";
                float k = Map.DpiScale;
                bool Big(string id, float want) => b[id].Width >= want * k - 1 && b[id].Height >= want * k - 1;
                Check(area, at + ": tap areas are as big as before", () => b.Keys.Where(i => i == "menu" || i.StartsWith("tool:")).All(i => Big(i, 46))
                    && new[] { "north", "self", "in", "out" }.All(i => Big(i, 48 * (i == "in" || i == "out" ? 0.9f : 1f))) && new[] { "up", "down", "left", "right" }.All(i => !b.ContainsKey(i) || Big(i, 36)));
                Check(area, at + ": every button is on the screen", () => b.Values.All(r => r.Left >= 0 && r.Top >= 0 && r.Right <= Map.Width && r.Bottom <= Map.Height));
                Check(area, at + ": no two buttons share a tap", () =>
                {
                    var r = b.Values.ToList();
                    return !r.Where((x, i) => r.Skip(i + 1).Any(y => { var o = Rectangle.Intersect(x, y); return o.Width > 1 && o.Height > 1; })).Any();
                });
                var xs = b.Where(x => x.Key == "menu" || x.Key.StartsWith("tool:")).Select(x => x.Value.X).OrderBy(x => x).ToList();
                Check(area, at + $": {xs.Count - 1} tools on the top bar, 50.4 px apart (56 before)", () => xs.Zip(xs.Skip(1), (p, q) => q - p).All(d => Math.Abs(d - 50.4f * k) <= 1));
                if (size.Width == 1200) toolsWide = xs.Count;
                double z = Map.View.Zoom;
                Tap(new Point(b["in"].Left + 1, b["in"].Top + b["in"].Height / 2));
                bool zoomedIn = Math.Abs(Map.View.Zoom - (z + 1)) < 0.01;
                Tap(new Point(b["out"].Right - 2, b["out"].Top + b["out"].Height / 2));
                Check(area, at + ": + and - work at the edge of their tap areas", () => zoomedIn && Math.Abs(Map.View.Zoom - z) < 0.01);
                Shot("buttons-" + at);
            }
            Check(area, "all pinned tools fit at 1200 wide", () => toolsWide == Cfg.Toolbar.Split(',').Length + 1);
        }
        finally { Form.ClientSize = sizeWas; Pump(1200); Repaint(); }
    }
}
