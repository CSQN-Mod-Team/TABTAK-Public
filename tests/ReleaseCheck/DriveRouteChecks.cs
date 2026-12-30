using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ArmaTakMap;

/// <summary>Driving routes in the window: a road file, the choice while drawing, the way it lays, and following it.</summary>
static partial class Program
{
    static void DriveRouteChecks()
    {
        const double lat0 = 39.8000, lon0 = 25.2000;
        double mLat = 1 / 111320.0, mLon = 1 / (111320.0 * Math.Cos(lat0 * Math.PI / 180));
        // One road: east 600 m from the start, then north 400 m.
        string roads = Path.Combine(Settings.UserDir, "roads"), file = Path.Combine(roads, "gateworld" + RoadGraph.Ext);
        Directory.CreateDirectory(roads);
        long M(double v) => (long)Math.Round(v * 1e6);
        string text = "TABTAKROADS 1\ngateworld\n39.750000 25.150000 39.850000 25.250000\n"
                      + $"1 {M(lat0)} {M(lon0)} 0 {M(lon0 + 600 * mLon) - M(lon0)} {M(lat0 + 400 * mLat) - M(lat0)} 0\n";
        using (var z = new GZipStream(File.Create(file), CompressionMode.Compress)) { var b = Encoding.UTF8.GetBytes(text); z.Write(b, 0, b.Length); }

        Call(Form, "ClosePanel"); Call(Form, "StopFollow"); Map.StopAllNav(); Pump(100);
        Map.ShowRangeBearing = false; Map.ShowMgrsGrid = false; Map.GotoMark = null; Map.Toast = null; Map.ShowLabels = true;
        LayerFilter.Hidden.Clear();
        Map.FollowSelf = false; Map.CenterOn(lat0 + 200 * mLat, lon0 + 300 * mLon); Map.View.Zoom = 15; Repaint();
        var realWas = MapView.RealCursor; var gameWas = MapView.GameHasFocus;
        MapView.GameHasFocus = () => false; MapView.RealCursor = () => Map.PointToScreen(_lastInput); Map.HidePointer();
        var settingWas = Live.RouteByRoad; int speedWas = Live.RouteSpeed;
        Live.RouteByRoad = false; Live.RouteSpeed = 40;
        void Me(double north, double east)
        {
            Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0 + north * mLat, lon0 + east * mLon, "Me"));
            WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lat - (lat0 + north * mLat)) < 2e-6 && Math.Abs(Store.Self.Event.Lon - (lon0 + east * mLon)) < 2e-6);
            Pump(700);
        }
        bool Says(string part) => Map.Side.Items.OfType<TextItem>().Any(x => x.Text.Contains(part)) || Map.Side.Items.OfType<HeadingItem>().Any(x => x.Text.Contains(part));
        Me(-100, -100);

        OpenTile("Routes");
        Tap(PanelButton("New route").Rect);
        Check("driveroutes", "drawing a route offers Follow roads (driving), off to start with", () => PanelButton("Follow roads (driving)") != null);
        Tap(PanelButton("Follow roads (driving)").Rect);
        Check("driveroutes", "turning it on is remembered", () => Live.RouteByRoad);
        TapAt(lat0 + 30 * mLat, lon0 + 20 * mLon);
        Pump(500);
        TapAt(lat0 + 390 * mLat, lon0 + 630 * mLon);
        Check("driveroutes", "with two points it gives the distance, driving time and arrival", () => WaitFor(() => Says("at 40 km/h") && Says("ETA ")));
        Tap(PanelButton("Faster").Rect);
        Check("driveroutes", "Faster raises the speed by 5 km/h", () => Live.RouteSpeed == 45 && Says("at 45 km/h"));
        Capture("drive-drawing").Dispose();
        lock (Sent) Sent.Clear();
        TapAt(lat0 + 390 * mLat, lon0 + 630 * mLon);
        WaitFor(() => SentCount("b-m-r") > 0);
        var made = Store.Snapshot().FirstOrDefault(t => t.Event.Uid.StartsWith("TABTAK-rt-"))?.Event;
        string uid = made?.Uid;
        Check("driveroutes", "the route goes round the corner along the road, with only its ends as points",
            () => made != null && made.ByRoad && made.Points.Count == 3 && Routes.Waypoints(made).Count == 2
                  && Math.Abs(Routes.Length(made.Points) - 970) < 15 && LastSent("b-m-r").Contains("roads=\"true\""));
        Check("driveroutes", "its page says it goes by road and how long it takes", () => Page == "details" && Says("by road") && Says("at 45 km/h"));
        Shot("route-driving");
        Keep("marker-route-road", LastSent("b-m-r"));   // ArmaTAK's own parser must take it

        Me(0, 0);
        Tap(PanelButton("Follow route").Rect);
        Me(0, 0);
        Me(0, 300);
        Check("driveroutes", "following along the road, the pill counts down to the end with an arrival time",
            () => Map.Nav.Count == 1 && Map.Nav[0].Name.StartsWith("RP") && (Map.Nav[0].Extra ?? "").Contains("ETA "));
        Me(0, 600);
        Me(400, 600);
        Check("driveroutes", "at the end it says so and stops", () => Map.Nav.Count == 0 && Map.FollowedRoute == null);

        if (made != null) Call(Form, "DeleteMarker", Get(uid).Event);
        Call(Form, "ClosePanel"); Pump(100);
        Live.RouteByRoad = settingWas; Live.RouteSpeed = speedWas;
        File.Delete(file);
        MapView.RealCursor = realWas; MapView.GameHasFocus = gameWas;
    }
}
