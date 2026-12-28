using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>Routes in the window: drawn with taps, sent, received, selected, edited and followed.</summary>
static partial class Program
{
    static void RouteChecks()
    {
        const double lat0 = 39.8300, lon0 = 25.2600;   // clear of what the earlier checks left on the map
        double mLon = 1 / (111320.0 * Math.Cos(lat0 * Math.PI / 180)), mLat = 1 / 111320.0;
        Call(Form, "ClosePanel"); Call(Form, "StopFollow"); Map.StopAllNav(); Pump(100);
        Map.ShowRangeBearing = false; Map.ShowMgrsGrid = false; Map.GotoMark = null; Map.Toast = null; Map.ShowLabels = true;
        LayerFilter.Hidden.Clear();
        Map.FollowSelf = false; Map.CenterOn(lat0, lon0); Map.View.Zoom = 15; Repaint();
        var realWas = MapView.RealCursor; var gameWas = MapView.GameHasFocus;
        MapView.GameHasFocus = () => false; MapView.RealCursor = () => Map.PointToScreen(_lastInput); Map.HidePointer();
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        void Me(double north, double east)
        {
            Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0 + north * mLat, lon0 + east * mLon, "Me"));
            WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lat - (lat0 + north * mLat)) < 2e-6 && Math.Abs(Store.Self.Event.Lon - (lon0 + east * mLon)) < 2e-6);
            Pump(700);   // the follower looks on the timer
        }
        Me(-200, -400);

        OpenTile("Routes");
        Check("routes", "Routes is in the Tools menu and opens its page", () => Page == "routes" && PanelButton("New route") != null);
        Tap(PanelButton("New route").Rect);
        lock (Sent) Sent.Clear();
        TapAt(lat0, lon0 - 400 * mLon); TapAt(lat0 + 300 * mLat, lon0 - 100 * mLon); TapAt(lat0 + 300 * mLat, lon0 + 200 * mLon);
        Check("routes", "three taps: nothing is sent until it is finished", () => SentCount("b-m-r") == 0 && Page == "routes");
        TapAt(lat0 + 300 * mLat, lon0 + 200 * mLon);
        WaitFor(() => SentCount("b-m-r") > 0);
        var made = Store.Snapshot().FirstOrDefault(t => t.Event.Uid.StartsWith("TABTAK-rt-"))?.Event;
        string uid = made?.Uid;
        Check("routes", "the last point tapped again sends it, named SP, CP1, RP, and opens its page",
            () => made != null && made.PointNames.SequenceEqual(new[] { "SP", "CP1", "RP" }) && Page == "details" && Map.SelectedUid == uid
                  && LastSent("b-m-r").Contains("callsign=\"CP1\""));
        var shot = Capture("route-made");
        Check("routes", "it is drawn, with its ends named", () => Map.RouteLabels.Contains("SP") && Map.RouteLabels.Contains("RP"));
        shot.Dispose();
        Shot("route");
        Keep("marker-route", LastSent("b-m-r"));   // ArmaTAK's own parser must take it

        // --- follow ---
        Me(0, -700);
        Call(Form, "ShowPageNow", "details"); Pump(100);
        Tap(PanelButton("Follow route").Rect);
        Check("routes", "Follow route heads for the start, on a pill at the bottom", () => Map.FollowedRoute == uid && Map.Nav.Count == 1 && Map.Nav[0].Name.StartsWith("SP"));
        Me(0, -400);
        Check("routes", "at SP, the next point is CP1", () => Map.Nav.Count == 1 && Map.Nav[0].Name.StartsWith("CP1") && Map.Nav[0].Extra.EndsWith(" to RP") && Map.FollowedLeg != null);
        Check("routes", "the open page says which point is next", () => Map.Side.Items.OfType<TextItem>().Any(x => x.Text == "Next: CP1"));
        Capture("route-following").Dispose();
        Me(300, -100);
        Check("routes", "at CP1, the next point is RP", () => Map.Nav.Count == 1 && Map.Nav[0].Name.StartsWith("RP"));
        Me(300, 200);
        Check("routes", "at RP it says so and stops", () => Map.Nav.Count == 0 && Map.FollowedRoute == null && (Map.Toast ?? "").Contains("End of route"));

        // --- its pill's × ends following ---
        Me(-200, -400);
        Call(Form, "StartFollow", uid, false, -1); Pump(100); Repaint();
        Tap(Map.NavPills[0].Stop); Pump(700);
        Check("routes", "the × on the pill ends following", () => Map.Nav.Count == 0 && Map.FollowedRoute == null);

        // --- edit ---
        Call(Form, "ShowPageNow", "details"); Map.Select(uid); Pump(200);
        Tap(PanelButton("CP1").Rect);
        lock (Sent) Sent.Clear();
        Tap(PanelButton("Remove point").Rect);
        WaitFor(() => SentCount("b-m-r") > 0);
        Check("routes", "removing a point sends the route again with the rest", () => Get(uid).Event.Points.Count == 2 && LinkCount(LastSent("b-m-r")) == 2);
        Tap(PanelButton("Add points at the end").Rect);
        TapAt(lat0, lon0 + 400 * mLon);
        Tap(PanelButton("Save and send").Rect);
        WaitFor(() => Get(uid).Event.Points.Count == 3);
        Check("routes", "added points are renumbered, and it keeps its name and uid",
            () => Get(uid).Event.PointNames.SequenceEqual(new[] { "SP", "CP1", "RP" }) && Get(uid).Event.Callsign == made.Callsign);

        // --- one somebody else sent, as ArmaTAK writes it (own point 0,0) ---
        string link(string n, double north, double east) => $"<link uid=\"{n}{north}\" callsign=\"{n}\" type=\"b-m-p-w\" point=\"{lat0 + north * mLat:0.000000},{lon0 + east * mLon:0.000000},0\" relation=\"c\"/>";
        var now = DateTime.UtcNow;
        Send(Cfg.TeamPort, $"<event version=\"2.0\" uid=\"ROUTE-IN\" type=\"b-m-r\" how=\"h-e\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddHours(1))}\"><point lat=\"0.0\" lon=\"0.0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail>"
            + link("Alpha", -300, -300) + link("", -300, 0) + link("Bravo", -300, 300) + "<contact callsign=\"Route In\"/><strokeColor value=\"-65536\"/></detail></event>");
        WaitFor(() => Get("ROUTE-IN") != null);
        Call(Form, "ClosePanel"); Pump(100);
        TapAt(lat0 - 300 * mLat, lon0 + 150 * mLon); Pump(100);
        Check("routes", "a tap on the line of a received route opens it", () => Map.SelectedUid == "ROUTE-IN" && Page == "details");
        Check("routes", "a received route has Follow route and no editing", () => PanelButton("Follow route") != null && !Map.Side.Items.OfType<ButtonItem>().Any(x => x.Text.StartsWith("Add points")));
        Me(400, 600);   // well away from it, so it starts at an end
        Call(Form, "ShowPageNow", "details"); Pump(100);
        Tap(PanelButton("Follow backwards").Rect);
        Check("routes", "backwards heads for its last point first", () => Map.Nav.Count == 1 && Map.Nav[0].Name.StartsWith("Bravo"));
        Send(Cfg.TeamPort, Ev("DEL-ROUTE", "t-x-d-d", 0, 0, "", "<link uid=\"ROUTE-IN\" relation=\"p-p\" type=\"b-m-r\"/>"));
        WaitFor(() => Get("ROUTE-IN") == null); Pump(700);
        Check("routes", "a route deleted by its sender ends following", () => Map.Nav.Count == 0 && Map.FollowedRoute == null);

        Call(Form, "DeleteMarker", Get(uid).Event);
        Call(Form, "ClosePanel"); Pump(100);
        MapView.RealCursor = realWas; MapView.GameHasFocus = gameWas;
    }

    static int LinkCount(string xml) => (xml ?? "").Split(new[] { "<link uid=" }, StringSplitOptions.None).Length - 1;
}
