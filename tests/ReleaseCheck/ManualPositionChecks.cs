using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>Manual position: the button at the bottom right for a user with no GPS.</summary>
static partial class Program
{
    static bool ToastSays(string part) => (Map.Toast ?? "").Contains(part);

    static void ManualPositionChecks()
    {
        const string area = "manual pos";
        const double lat = 39.8500, lon = 25.2050;
        Call(Form, "ClosePanel"); Pump(100);
        Map.ShowRangeBearing = false; Map.ShowMgrsGrid = false; Map.GotoMark = null; Map.Toast = null; Map.PlaceAt = null;
        var realWas = MapView.RealCursor; var gameWas = MapView.GameHasFocus;
        MapView.GameHasFocus = () => false; MapView.RealCursor = () => Map.PointToScreen(_lastInput); Map.HidePointer();

        // With GPS there is no button.
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat, lon, "Me")); WaitFor(() => Store.GpsLive);
        Check(area, "while GPS is arriving there is no manual position button", () => !Buttons().ContainsKey("manualpos") && Map.ManualRect.IsEmpty);

        // GPS lost (the last position is older than 10 s): the button appears over the NO GPS box.
        Store.Self.ReceivedUtc = DateTime.UtcNow.AddSeconds(-11);
        Check(area, "10 seconds without GPS: NO GPS and a Set my position button, bottom right", () =>
        {
            var b = Buttons();
            return Map.SelfBoxText(Store.Self)[0] == "NO GPS" && b.ContainsKey("manualpos") && b["manualpos"].Right > Map.Width - 40 && b["manualpos"].Top > Map.Height / 2 && b["manualpos"].Bottom < Map.Height;
        });
        // Never had GPS at all.
        Store.Clear(); Repaint();
        Check(area, "with no position ever received the button is there too", () => Store.Self == null && Buttons().ContainsKey("manualpos"));
        Map.FollowSelf = false; Map.CenterOn(lat, lon); Map.View.Zoom = 15; Repaint();
        Capture("manual-none").Dispose();

        // By tapping the map.
        TapButton("manualpos"); Pump(200);
        Check(area, "it opens the My position page", () => Page == "manualpos" && Map.Side.Title == "My position");
        CheckPageRender("manualpos");
        Shot("manual-position-page");
        Tap(PanelButton("Tap the map where I am").Rect);
        Check(area, "Tap the map where I am waits for a tap", () => Map.PlaceAt != null && Map.PlaceHint == "Tap the map where you are.");
        TapAt(lat, lon); Pump(200);
        Check(area, "a tap on the map sets it: own position there, following it, page closed", () => Store.ManualActive && GeoMath.Distance(Store.Self.Event.Lat, Store.Self.Event.Lon, lat, lon) < 8 && Map.FollowSelf && Page == null && Map.PlaceAt == null);
        Check(area, "the box says MANUAL POSITION, not NO GPS (" + string.Join(" | ", Map.SelfBoxText(Store.Self)) + ")", () => Map.SelfBoxText(Store.Self)[0] == "MANUAL POSITION" && !Map.SelfBoxText(Store.Self).Contains("NO GPS"));
        Check(area, "the message says when it ends", () => ToastSays("ends when GPS arrives or TABTAK closes"));
        Check(area, "it doesn't count as being in an Arma mission", () => !(bool)Form.GetType().GetProperty("InArma", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(Form));
        // Someone else who set theirs by hand, next to someone with GPS: the HQ symbol, its staff below the frame.
        const string other = "OTHER-MANUAL", gpsUser = "OTHER-GPS";
        CotEvent User(string uid, double dLat, bool hand) => CotParser.Parse(TakFraming.SelfReport(new CotEvent { Uid = uid, Type = "a-f-G-U-C", Lat = lat + dLat, Lon = lon + 0.004, GroupName = "Cyan", ManualFix = hand }, hand ? "Alpha 6" : "Alpha 1", "0.9.50")).Single();
        Store.Apply(User(other, 0.002, true), FeedRole.Team); Store.Apply(User(gpsUser, -0.002, false), FeedRole.Team); Map.Toast = null; Repaint();
        int Staff(double dLat, double dLon)
        {   // the staff's white edge under the frame's left side, on this dark map
            var at = Map.View.ToScreen(lat + dLat, lon + dLon); int n = 0;
            using (var bmp = Capture("manual-hq"))
                for (int y = (int)at.Y + 14; y < at.Y + 26; y++)
                    if (Enumerable.Range((int)at.X - 24, 12).Any(x => { var c = bmp.GetPixel(x, y); return c.R > 170 && c.G > 170 && c.B > 170; })) n++;
            return n;
        }
        int hq = Staff(0.002, 0.004), plain = Staff(-0.002, 0.004), mine = Staff(0, 0);
        Check(area, $"others with a manual position get the HQ symbol, users with GPS don't, and so do we ({hq}, {plain}, {mine} staff rows)", () => hq >= 8 && plain == 0 && mine >= 8);
        Check(area, "they are under the players switch on Layers, like any user", () => LayerFilter.KindOf(Store.Snapshot().First(t => t.Event.Uid == other), null) == "players");
        Map.Toast = null; Shot("manual-position");
        Store.Remove(other); Store.Remove(gpsUser);
        Store.Self.ReceivedUtc = DateTime.UtcNow.AddMinutes(-30); Store.Expire();
        Check(area, "half an hour later it is still there", () => Store.ManualActive && Map.SelfBoxText(Store.Self)[0] == "MANUAL POSITION" && Buttons().ContainsKey("manualpos"));

        // Narrow window: the button and the Navigate to pill don't cover each other.
        var size = Form.ClientSize;
        Form.ClientSize = new Size(640, 480); Pump(300);
        Map.StartNav(null, lat + 0.01, lon, "Target"); Repaint();
        Check(area, "in a small window the Navigate to pill stays clear of the button", () => Map.NavPills.Count == 1 && !Map.NavPills[0].Item2.IntersectsWith(Map.ManualRect) && Map.ManualRect.Top > 60 && Map.ManualRect.Left > 0);
        Capture("manual-small").Dispose();
        Map.StopAllNav(); Form.ClientSize = size; Pump(300);

        // By typing a grid.
        TapButton("manualpos"); Pump(200);
        Check(area, "the page shows the position, with Cancel", () => PanelButton("Cancel manual position") != null && Map.Side.Items.OfType<TextItem>().Any(t => t.Text.StartsWith("Entered by hand")));
        Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("nowhere"); Tap(PanelButton("Set it").Rect); Pump(200);
        Check(area, "something that isn't a place changes nothing and says so", () => Page == "manualpos" && Store.ManualActive && Math.Abs(Store.Self.Event.Lat - lat) < 0.001 && Map.Side.Items.OfType<TextItem>().Any(t => t.Text == GoToParser.NotAPlace));
        Call(Form, "ClosePanel"); Form.GetType().GetField("_manualText", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(Form, "");
        TapButton("manualpos"); Pump(200);
        Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("39.8600, 25.2150"); Tap(PanelButton("Set it").Rect); Pump(200);
        Check(area, "a typed lat/lon moves it", () => Store.ManualActive && Math.Abs(Store.Self.Event.Lat - 39.86) < 1e-6 && Math.Abs(Store.Self.Event.Lon - 25.215) < 1e-6 && Page == null);

        // Restart: nothing of it is saved, and a new TABTAK starts without it.
        Cfg.Save();
        string saved = File.ReadAllText(Cfg.Path);
        Check(area, "it is not in the saved settings", () => saved.IndexOf("manual", StringComparison.OrdinalIgnoreCase) < 0);
        using (var again = new MainForm(Settings.LoadFrom(Cfg.Path)))
        {
            var st = (TrackStore)Field(again, "_store");
            Check(area, "a restarted TABTAK has no manual position", () => !st.ManualActive && st.Self == null);
        }

        // Cancel by hand.
        TapButton("manualpos"); Pump(200); Tap(PanelButton("Cancel manual position").Rect); Pump(200);
        Check(area, "Cancel takes it off the map", () => !Store.ManualActive && Store.Self == null && ToastSays("cancelled") && Buttons().ContainsKey("manualpos"));

        // GPS arrives.
        TapButton("manualpos"); Pump(200); Tap(PanelButton("Tap the map where I am").Rect); TapAt(lat, lon); Pump(200);
        bool set = Store.ManualActive;
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.8533, 25.21, "Me"));
        Check(area, "GPS over the network takes over at once, says so, and the button goes", () => set && WaitFor(() => !Store.ManualActive && ToastSays("GPS is back")) && Math.Abs(Store.Self.Event.Lat - 39.8533) < 1e-5 && Store.SelfUid == "SELF-1" && !Buttons().ContainsKey("manualpos"));
        Map.Toast = null; Map.FollowSelf = false;
        MapView.RealCursor = realWas; MapView.GameHasFocus = gameWas;
        Repaint();
    }
}
