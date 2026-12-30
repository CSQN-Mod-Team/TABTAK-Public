using System;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>Viewshed: the tool in the real window, over the made-up ridge of the line of sight checks.</summary>
static partial class Program
{
    static void ViewshedChecks()
    {
        const double lat0 = 39.7300, lon0 = 25.3300;   // clear of what the other checks left on the map
        double mLon = 1 / (111320.0 * Math.Cos(lat0 * Math.PI / 180)), mLat = 1 / 111320.0;
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        Call(Form, "ClearViewshed"); Call(Form, "ClearLos"); Pump(100);
        Map.ShowRangeBearing = false; Map.ShowMgrsGrid = false; Map.GotoMark = null; Map.Toast = null;
        LayerFilter.Hidden.Clear();
        var heightsWere = Map.Elevation;
        Map.Elevation = new Ridge { West = lon0 + 150 * mLon, East = lon0 + 250 * mLon };
        Map.FollowSelf = false; Map.CenterOn(lat0, lon0); Map.View.Zoom = 16; Repaint();
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0, lon0, "Me"));
        WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lon - lon0) < 1e-5 && Math.Abs(Store.Self.Event.Lat - lat0) < 1e-5);

        Color Pixel(Bitmap b, PointF p) => b.GetPixel((int)p.X, (int)p.Y);

        OpenMenu();
        Check("viewshed", "the tool is in the Tools menu", () => Map.Side.Items.OfType<TilesItem>().First().Tiles.Any(t => t.Name == "Viewshed"));
        Tap(TileNamed("Viewshed").Rect); Pump(300);
        Check("viewshed", "it opens shading from my position", () => Page == "viewshed" && WaitFor(() => Map.Viewshed != null) && Map.PlaceAt == null);
        Pump(200); Repaint();
        Check("viewshed", "open ground is seen, ground behind the ridge is not", () =>
            Map.Viewshed.Sample(lat0 + 100 * mLat, lon0 - 100 * mLon) == ViewshedResult.Seen
            && Map.Viewshed.Sample(lat0, lon0 + 350 * mLon) == ViewshedResult.Hidden);
        // A spot that is seen and one that is not, both clear of the panel, which now covers the right of the window.
        var open = Map.View.ToScreen(lat0 + 100 * mLat, lon0 - 100 * mLon);
        var behind = Map.View.ToScreen(lat0 + 100 * mLat, lon0 + 350 * mLon);
        var shot = Capture("viewshed");
        Check("viewshed", "seen ground is shaded green on the map and hidden ground is left as it was", () =>
        {
            Color a = Pixel(shot, open), b = Pixel(shot, behind);
            return a.G > b.G + 40 && a.G > a.R + 40;
        });
        shot.Dispose();
        Check("viewshed", "the page gives the share seen, the range and the height looked from", () =>
        {
            var txt = string.Join("\n", Map.Side.Items.OfType<TextItem>().Select(t => t.Text));
            return txt.Contains("% of the ground can be seen") && txt.Contains(Units.FtMsl(100 + 6 / Units.FeetPerMetre));
        });
        Shot("viewshed");

        Tap(PanelButton("Range: ").Rect); Pump(150);
        Check("viewshed", "the range steps up and is used", () => WaitFor(() => Map.Viewshed != null && Map.Viewshed.Range == 5000));

        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0, lon0 + 300 * mLon, "Me"));
        Check("viewshed", "it follows me", () => WaitFor(() => Map.Viewshed != null && Map.Viewshed.Sample(lat0, lon0 + 350 * mLon) == ViewshedResult.Seen));

        Call(Form, "ViewshedPick"); Pump(100);
        TapAt(lat0 + 50 * mLat, lon0 - 100 * mLon);
        Check("viewshed", "a picked spot takes over from my position", () =>
            WaitFor(() => Map.Viewshed != null && Map.Viewshed.Sample(lat0, lon0 + 350 * mLon) == ViewshedResult.Hidden)
            && Map.ViewshedFrom != null && Math.Abs(Map.ViewshedFrom.Value.Lon - (lon0 - 100 * mLon)) < 1e-4);

        Tap(PanelButton("Clear").Rect); Pump(200);
        Check("viewshed", "Clear takes it off the map and closes the page", () => Page == null && Map.Viewshed == null && Map.ViewshedFrom == null);

        Send(Cfg.TeamPort, Ev("VS-C", "a-f-G-U-C", lat0, lon0 + 100 * mLon, "Over there"));
        WaitFor(() => Get("VS-C") != null); Repaint();
        Check("viewshed", "holding a contact offers Viewshed from here", () =>
        {
            var item = Map.ContextItems(Get("VS-C").Event).FirstOrDefault(m => m.Label == "Viewshed from here");
            if (item.Run == null) return false;
            item.Run(); Pump(200);
            return WaitFor(() => Map.Viewshed != null) && Page == "viewshed" && Map.Side.Items.OfType<HeadingItem>().Any(h => h.Text == "From: Over there");
        });
        Call(Form, "ClearViewshed"); Pump(100);
        Map.Elevation = heightsWere;
    }
}
