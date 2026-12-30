using System;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>Line of sight: the tool in the real window, over made-up ground with one ridge in it.</summary>
static partial class Program
{
    /// <summary>Flat at 100 m, with a ridge 150 m high between two longitudes.</summary>
    class Ridge : IElevationSource
    {
        public double West, East;
        public double Sample(double lat, double lon) => lon > West && lon < East ? 150 : 100;
    }

    static void LineOfSightChecks()
    {
        const double lat0 = 39.7000, lon0 = 25.3000;   // clear of what the other checks left on the map
        double mLon = 1 / (111320.0 * Math.Cos(lat0 * Math.PI / 180)), mLat = 1 / 111320.0;
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        Call(Form, "ClearLos"); Pump(100);
        Map.ShowRangeBearing = false; Map.ShowMgrsGrid = false; Map.GotoMark = null; Map.Toast = null; Map.ShowLabels = true;
        LayerFilter.Hidden.Clear();
        var heightsWere = Map.Elevation;
        Map.Elevation = new Ridge { West = lon0 + 150 * mLon, East = lon0 + 250 * mLon };
        Map.FollowSelf = false; Map.CenterOn(lat0, lon0 + 100 * mLon); Map.View.Zoom = 16; Repaint();
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0, lon0 - 200 * mLon, "Me"));
        WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lon - (lon0 - 200 * mLon)) < 1e-5);

        OpenMenu();
        Check("line of sight", "the tool is in the Tools menu", () => Map.Side.Items.OfType<TilesItem>().First().Tiles.Any(t => t.Name == "Line of sight"));
        Tap(TileNamed("Line of sight").Rect); Pump(300);
        Check("line of sight", "it opens ready for one tap, from my position", () => Page == "los" && Map.PlaceAt != null && Map.PlaceHint.Contains("you want to see"));

        TapAt(lat0, lon0 + 50 * mLon);
        WaitFor(() => Map.Los != null); Pump(200);
        Check("line of sight", "open ground in between: Visible", () => Map.Los != null && Map.Los.Verdict == LosVerdict.Visible && Math.Abs(Map.Los.Distance - 250) < 3);

        Call(Form, "LosPick", false); Pump(100);
        TapAt(lat0, lon0 + 400 * mLon);
        WaitFor(() => Map.Los != null && Map.Los.Distance > 500); Pump(200);
        Check("line of sight", $"a ridge in between: Hidden, {Map.Los?.BlockDistance:0} m out", () => Map.Los.Verdict == LosVerdict.Blocked && Math.Abs(Map.Los.BlockDistance - 350) < 8);
        var shot = Capture("line-of-sight");
        Check("line of sight", "the line is green up to the ridge and red behind it",
            () => Painted(shot, Map.View.ToScreen(lat0, lon0), MapView.LosSeen) && Painted(shot, Map.View.ToScreen(lat0, lon0 + 330 * mLon), MapView.LosHidden) && Map.LosLabel == "Hidden");
        shot.Dispose();
        Check("line of sight", "the page gives the verdict, the height needed and both heights in ft MSL, with the profile", () =>
        {
            var txt = string.Join("\n", Map.Side.Items.OfType<TextItem>().Select(t => t.Text));
            return txt.Contains("Hidden") && txt.Contains("ft higher") && txt.Contains("Looking from " + Units.FtMsl(100 + 6 / Units.FeetPerMetre)) && Map.Side.Items.OfType<LosProfileItem>().Any();
        });
        Shot("line-of-sight");

        // A higher standpoint looks over the ridge.
        for (int i = 0; i < 3; i++) { Tap(PanelButton("Height: ").Rect); Pump(150); }
        WaitFor(() => Map.Los != null && Math.Abs(Map.Los.FromEye - (100 + 100 / Units.FeetPerMetre)) < 0.1);
        Check("line of sight", "the From height steps up and is used", () => PanelButton("Height: Mast or tower, 100 ft") != null && Math.Abs(Map.Los.FromEye - (100 + 100 / Units.FeetPerMetre)) < 0.1);
        for (int i = 0; i < 2; i++) { Tap(PanelButton("Height: ").Rect); Pump(150); }

        // Walking past the ridge: the answer follows.
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0, lon0 + 300 * mLon, "Me"));
        Check("line of sight", "my end follows me", () => WaitFor(() => Map.Los != null && Map.Los.Verdict == LosVerdict.Visible && Map.Los.Distance < 150));

        Tap(PanelButton("Clear").Rect); Pump(200);
        Check("line of sight", "Clear takes it off the map and closes the page", () => Page == null && Map.Los == null && Map.LosTo == null && Map.PlaceAt == null);

        Send(Cfg.TeamPort, Ev("LOS-C", "a-f-G-U-C", lat0, lon0 + 450 * mLon, "Over there"));
        WaitFor(() => Get("LOS-C") != null); Repaint();
        Check("line of sight", "holding a contact offers Line of sight to here", () =>
        {
            var menu = Map.ContextItems(Get("LOS-C").Event);
            var item = menu.FirstOrDefault(m => m.Label == "Line of sight to here");
            if (item.Run == null) return false;
            item.Run(); Pump(200);
            return WaitFor(() => Map.Los != null) && Page == "los" && Map.Side.Items.OfType<HeadingItem>().Any(h => h.Text == "To: Over there");
        });
        Call(Form, "ClearLos"); Pump(100);
        Map.Elevation = heightsWere;
    }
}
