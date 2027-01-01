using System;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>HALO/HAHO planner: the tool in the real window, with ArmaTAK's wind and a jumper coming down.</summary>
static partial class Program
{
    class FlatGround : IElevationSource { public double Sample(double lat, double lon) => 100; }

    static string HaloText() => string.Join("\n", Map.Side.Items.OfType<TextItem>().Select(t => t.Text));

    static void HaloChecks()
    {
        const double lat0 = 39.7600, lon0 = 25.3600;   // clear of what the other checks left on the map
        double mLon = 1 / (111320.0 * Math.Cos(lat0 * Math.PI / 180));
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        Call(Form, "ClearHalo"); Pump(100);
        Map.ShowRangeBearing = false; Map.ShowMgrsGrid = false; Map.GotoMark = null; Map.Toast = null;
        var heightsWere = Map.Elevation;
        Map.Elevation = new FlatGround();
        Map.FollowSelf = false; Map.CenterOn(lat0, lon0); Map.View.Zoom = 13; Repaint();
        string Me(double lon, double above, string wind = "<environment windSpeed=\"3\" windDirection=\"270\"/>")
        {
            double hae = 100 + above + Geoid.Undulation(lat0, lon);
            return Ev("SELF-1", "a-f-G-U-C", lat0, lon, "Me", wind).Replace("hae=\"100\"", FormattableString.Invariant($"hae=\"{hae:0.0}\""));
        }
        Send(Cfg.SelfPort, Me(lon0 - 3000 * mLon, 6096));
        WaitFor(() => Store.Self?.Event.WindSpeed == 3);
        Check("halo", "ArmaTAK's wind is read from the own position", () => Store.Self.Event.WindSpeed == 3 && Store.Self.Event.WindFrom == 270);

        OpenMenu();
        Check("halo", "the tool is in the Tools menu", () => Map.Side.Items.OfType<TilesItem>().First().Tiles.Any(t => t.Name == "HALO/HAHO"));
        Tap(TileNamed("HALO/HAHO").Rect); Pump(300);
        Check("halo", "it opens ready for a tap on the landing point", () => Page == "halo" && Map.PlaceAt != null && Map.PlaceHint.Contains("want to land"));
        TapAt(lat0, lon0); Pump(600);
        Check("halo", "a release point upwind of the landing point, from the wind ArmaTAK sent",
            () => Map.Halo?.Plan?.Problem == null && Map.Halo.Plan.Release.Lon < Map.Halo.Lz.Lon && HaloText().Contains("Release point ") && HaloText().Contains("from ArmaTAK"));
        Check("halo", "the canopy is planned at a glide of 1.5 to 1", () => HaloText().Contains("glide 1.5 to 1"));
        var shot = Capture("halo");
        Check("halo", "landing point and run-in are drawn", () => Painted(shot, Map.View.ToScreen(lat0, Map.Halo.Lz.Lon - 1500 * mLon), MapView.HaloColor, 3));
        shot.Dispose();
        Shot("halo");

        Tap(PanelButton("HALO").Rect); Pump(300);
        double haloD = Map.Halo.Plan.Legs[0].Distance;
        Check("halo", "HALO opens low, so the release point is much closer", () => HaloText().Contains("Canopy open at 3,000 ft") && haloD < 2500);
        Tap(PanelButton("Speed +").Rect); Pump(300);
        Check("halo", "a typed wind takes over", () => HaloText().Contains("typed in") && HaloText().Contains("at 4 m/s") && Map.Halo.Plan.Legs[0].Distance > haloD);
        Tap(PanelButton("Use ArmaTAK's wind").Rect); Pump(300);
        Check("halo", "and ArmaTAK's can be taken back", () => HaloText().Contains("from ArmaTAK"));

        Tap(PanelButton("Guide me").Rect); Pump(600);
        Check("halo", "before the jump it leads to the release point", () => Map.HaloLabel.StartsWith("Release point") && PanelButton("Stop guiding") != null);
        Send(Cfg.SelfPort, Me(lon0 - 1000 * mLon, 1800));
        WaitFor(() => Map.HaloLabel.StartsWith("Freefall")); Pump(200);
        Check("halo", "falling, it gives the opening height", () => Map.HaloLabel.StartsWith("Freefall"));
        Send(Cfg.SelfPort, Me(lon0 - 1000 * mLon, 600));
        WaitFor(() => Map.HaloLabel.StartsWith("Hold")); Pump(200);
        Check("halo", "under canopy: the heading to hold, the distance and the height in hand", () => Map.HaloLabel.Contains("landing point") && Map.HaloLabel.Contains("to spare"));
        Shot("halo-guide");
        Send(Cfg.SelfPort, Me(lon0 - 2500 * mLon, 500));
        WaitFor(() => Map.HaloLabel.Contains("SHORT")); Pump(200);
        Check("halo", "too far for the height says so", () => Map.HaloLabel.Contains("SHORT by"));

        int before = Store.Snapshot().Count(t => t.Event.IsRoute);
        Tap(PanelButton("Send as a route").Rect); Pump(400);
        Check("halo", "the plan goes out as a route from release point to landing point", () =>
            Store.Snapshot().Where(t => t.Event.IsRoute).Select(t => t.Event).Any(r => r.DisplayName == "Jump 1" && r.PointNames.First() == "Release" && r.PointNames.Last() == "LZ")
            && Store.Snapshot().Count(t => t.Event.IsRoute) == before + 1);

        // The route would otherwise be taken for their own by the route checks after this.
        foreach (var t in Store.Snapshot().Where(t => t.Event.IsRoute && t.Event.DisplayName == "Jump 1").ToList()) Store.Remove(t.Event.Uid);
        Call(Form, "ClearHalo"); Pump(300);
        Check("halo", "Clear takes it off the map", () => Page == null && Map.Halo == null && Map.HaloLabel == "");
        Map.Elevation = heightsWere;
    }
}
