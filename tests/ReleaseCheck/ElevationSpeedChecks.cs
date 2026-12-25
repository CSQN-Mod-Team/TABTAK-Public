using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using ArmaTakMap;

static partial class Program
{
    /// <summary>A cell of the combined database has 13 million posts: reading or shading one must not hold the window up.</summary>
    static void ElevationSpeedChecks()
    {
        const string area = "elevation speed";
        string root = Path.Combine(Out, "elevation-speed");
        string At(string cell, string ext) => Path.Combine(root, "combined", "DTED", cell.Replace('/', Path.DirectorySeparatorChar) + ext);
        // Our own cell and a few others are small; two are as large as the real ones.
        WriteDted(At("e010/n10", ".dt0"), 10, 10, (la, lo) => 100);
        WriteDted(At("e012/n10", ".dt0"), 12, 10, (la, lo) => 300);
        WriteDted(At("e012/n11", ".dt0"), 12, 11, (la, lo) => 400);
        WriteDted(At("e010/n11", ".dt2"), 10, 11, (la, lo) => 500 + (int)((la - 11) * 900), 3601);
        WriteDted(At("e011/n11", ".dt2"), 11, 11, (la, lo) => 600 + (int)((lo - 11) * 900), 3601);
        Directory.CreateDirectory(Path.GetDirectoryName(At("e013/n10", ".dt2")));
        File.WriteAllText(At("e013/n10", ".dt2"), "UHL1 but nothing more");

        var db = CombinedElevation.Find(root);
        bool Told(ManualResetEvent e) => e.WaitOne(30000);
        ManualResetEvent first = new ManualResetEvent(false), stop = new ManualResetEvent(false), broken = new ManualResetEvent(false);
        Check(area, "a height in a cell that is not in memory: nothing yet, then word that it is there", () =>
            double.IsNaN(db.SampleSoon(10.5, 10.5, () => first.Set())) && Told(first) && db.SampleSoon(10.5, 10.5, null) == 100);
        db.SampleSoon(11.5, 10.5, null); Thread.Sleep(100);   // a large one is being read
        db.SampleSoon(10.5, 12.5, null);                      // the mouse crosses this one
        db.SampleSoon(11.5, 12.5, () => stop.Set());          // and stops here
        Check(area, "a cell the mouse only crossed is not read", () => Told(stop) && db.SampleSoon(11.5, 12.5, null) == 400 && double.IsNaN(db.SampleSoon(10.5, 12.5, null)));
        int asked = 0;
        Check(area, "where the database has no cell there is nothing to wait for", () =>
            double.IsNaN(db.SampleSoon(50.5, 50.5, () => asked++)) && double.IsNaN(db.SampleSoon(double.NaN, 0, () => asked++)) && !WaitFor(() => asked > 0, 300));
        Check(area, "a cell that can't be read gives no height, and is not read again and again", () =>
            double.IsNaN(db.SampleSoon(10.5, 13.5, () => broken.Set())) && Told(broken) && double.IsNaN(db.SampleSoon(10.5, 13.5, () => asked++)) && !WaitFor(() => asked > 0, 300));
        var over = new LayeredElevation(new ElevationGrid { Width = 1, Height = 1, Data = new[] { 7f }, GeoRef = new GeoRef { OriginX = 10, OriginY = 11, PixelW = 1, PixelH = -1, Crs = Crs.Wgs84 } }, CombinedElevation.Find(root));
        Check(area, "under a terrain's own heights the database does not hold anything up either", () =>
            over.SampleSoon(10.5, 10.5, null) == 7 && double.IsNaN(over.SampleSoon(10.5, 12.5, null)) && WaitFor(() => over.SampleSoon(10.5, 12.5, null) == 300, 10000));

        // Shading: one picture, for the way it is drawn.
        var watch = Stopwatch.StartNew();
        var big = CombinedElevation.Find(root).Cell("e010/n11");
        double read = watch.Elapsed.TotalMilliseconds;
        int made = ReliefLayer.PicturesMade;
        watch.Restart();
        var relief = new ReliefLayer(big, "big", true);
        double shade = watch.Elapsed.TotalMilliseconds;
        Check(area, $"a large cell is shaded with one picture (read in {read:0} ms, shaded in {shade:0} ms)", () => ReliefLayer.PicturesMade == made + 1);
        using (var bmp = new Bitmap(300, 300)) using (var g = Graphics.FromImage(bmp))
        {
            var vp = new Viewport { Width = 300, Height = 300, CenterLat = 11.5, CenterLon = 10.5, Zoom = 8 };
            relief.OverImagery = true; relief.Draw(g, vp); relief.OverImagery = false; relief.Draw(g, vp); relief.Draw(g, vp); relief.OverImagery = true; relief.Draw(g, vp);
            Check(area, "the other picture is made when it is first drawn, and both are kept", () => ReliefLayer.PicturesMade == made + 2);
        }
        relief.Dispose();

        // In the window: the mouse goes to a large cell that nobody has read yet.
        string folder = Live.ElevationFolder, mode = Live.Elevation;
        Live.ElevationFolder = root; Call(Form, "UseElevation", TerrainElevation.Mode);
        Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 10.2, 10.2, "Me").Replace("<detail>", "<detail><__armatak world=\"nowhere\"/>"));
        Check(area, "the cell we are in is shaded", () => WaitFor(() => Map.Layers.OfType<ReliefLayer>().FirstOrDefault()?.Name == "Combined DTED e010/n10", 20000));
        Map.FollowSelf = false; Map.CenterOn(11, 11); Map.View.Zoom = 8; Repaint();
        var to = Map.View.ToScreen(11.5, 11.5);
        watch.Restart();
        typeof(Control).GetMethod("OnMouseMove", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .Invoke(Map, new object[] { new MouseEventArgs(MouseButtons.None, 0, (int)to.X, (int)to.Y, 0) });
        Map.Refresh();
        double paint = watch.Elapsed.TotalMilliseconds;
        Check(area, $"the window goes on drawing while the cell under the mouse is read ({paint:0} ms, the cell takes {read:0} ms)", () => paint < read / 2);
        Check(area, "its height then appears in the box by itself", () => WaitFor(() => Map.Readout.EndsWith(Units.FtMsl(((CombinedElevation)Field(Form, "_combined")).Sample(LatAt(to), LonAt(to)))), 20000));

        // Shading that was asked for before the view moved on.
        made = ReliefLayer.PicturesMade;
        Call(Form, "LoadCombinedRelief", CombinedElevation.Find(root), "e012/n11", "a cell we have left");
        Pump(1500);
        Check(area, "a cell we have left is not shaded any more", () => ReliefLayer.PicturesMade == made);

        Live.ElevationFolder = folder; Call(Form, "UseElevation", mode);
        Map.FollowSelf = true; Pump(100);
        Directory.Delete(root, true);
    }

    static double LatAt(PointF p) { Map.View.FromScreen((int)p.X, (int)p.Y, out double lat, out _); return lat; }
    static double LonAt(PointF p) { Map.View.FromScreen((int)p.X, (int)p.Y, out _, out double lon); return lon; }
}
