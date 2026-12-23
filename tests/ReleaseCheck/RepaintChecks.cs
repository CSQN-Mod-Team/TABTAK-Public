using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using ArmaTakMap;

/// <summary>A drawing error must never leave the map as Windows Forms' white area with a red X (a tester's report,
/// 2026-12-23: "Bitmap region is already locked" when the tablet changed size).</summary>
static partial class Program
{
    /// <summary>Holds a tile locked while it draws, as scaling does, and runs something in the middle.</summary>
    sealed class InterruptedLayer : IMapLayer
    {
        readonly Bitmap _tile = new Bitmap(64, 64, PixelFormat.Format32bppPArgb);
        public Action During;
        public string Name => "interrupted"; public bool Visible { get; set; } = true; public double[] Bounds => null;
        public void Draw(Graphics g, Viewport vp)
        {
            var data = _tile.LockBits(new Rectangle(0, 0, 64, 64), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { var d = During; During = null; d?.Invoke(); }
            finally { _tile.UnlockBits(data); }
            g.FillRectangle(Brushes.Olive, 0, 0, vp.Width, vp.Height);
        }
        public void Dispose() => _tile.Dispose();
    }

    static void RepaintChecks()
    {
        var size = Form.ClientSize;
        var kept = Map.Layers.ToList(); bool world = Map.ShowWorld;
        var layer = new InterruptedLayer();
        Map.Layers.Clear(); Map.Layers.Add(layer);
        int errors = Map.PaintErrors;
        Exception escaped = null;
        void Paint(int w, int h)
        {
            try { using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb)) Bench.PaintInto(Map, bmp); }
            catch (Exception ex) { escaped = escaped ?? ex; }
        }
        // Something to do in the middle of the next drawing, and a reason to draw the basemap afresh.
        void Arm(Action during) { layer.During = during; Map.ShowWorld = !Map.ShowWorld; }
        bool Imagery()
        {
            using (var bmp = Capture("repaint"))
                return Fraction(bmp, new Rectangle(bmp.Width / 3, bmp.Height / 3, 60, 40), c => Same(c, Color.Olive)) > 0.5;
        }
        try
        {
            // The tablet changes size while a tile is being scaled, and the map is asked to paint again there and then.
            int put = Map.PaintsPutOff;
            bool inTheMiddle = false;
            Form.ClientSize = new Size(1000, 600); Pump(300);
            Arm(() => { inTheMiddle = true; Form.ClientSize = new Size(800, 560); Paint(800, 560); });
            Paint(1000, 600); Pump(300);
            Check("repaint", "a size change and paint in the middle of drawing raise no error", () => inTheMiddle && escaped == null && Map.PaintErrors == errors);
            Check("repaint", "that paint is done after the first one", () => Map.PaintsPutOff > put && Map.View.Width == Map.Width);
            Check("repaint", "and the map shows its imagery at the new size", Imagery);

            // One drawing that fails: nothing escapes to Windows Forms (which would show the red X), and the next one is right.
            escaped = null; errors = Map.PaintErrors;
            Arm(() => throw new InvalidOperationException("release check: one failed drawing"));
            Paint(800, 560); Pump(400);
            Check("repaint", "a failed drawing is caught and counted", () => escaped == null && Map.PaintErrors == errors + 1);
            Check("repaint", "and the map draws itself again without help", Imagery);
            Check("repaint", "one failure shows no error notice", () => Map.Toast == null || !Map.Toast.Contains("hit an error"));
        }
        finally
        {
            layer.During = null; Map.Layers.Clear(); Map.Layers.AddRange(kept); Map.ShowWorld = world;
            Form.ClientSize = size; Pump(300); Repaint(); layer.Dispose();
        }
    }
}
