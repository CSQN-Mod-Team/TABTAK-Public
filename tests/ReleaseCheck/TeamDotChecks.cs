using System;
using System.Drawing;
using System.Linq;
using ArmaTakMap;

/// <summary>ATAK-style team dots, our own colour and role, and our own 2525C symbol (Settings > Player symbols).</summary>
static partial class Program
{
    static void TeamDotChecks()
    {
        const string area = "team dots";
        Check(area, "off by default: 2525C symbols, automatic colour and role", () => new Settings() is Settings d && !d.TeamDots && !d.OwnSymbol && d.MyTeam == "" && d.MyRole == "");
        if (Map.Side.Open) { Call(Form, "ClosePanel"); Pump(200); }
        Map.FollowSelf = false;
        Map.Store.Clear();
        const double lat = 38.36, lon = 24.11;   // open sea, clear of what earlier checks left
        Map.CenterOn(lat, lon); Map.View.Zoom = 16;
        Map.Store.Apply(new CotEvent { Uid = "DOT-1", Type = "a-f-G-U-C-I", Callsign = "Dot One", GroupName = "DarkGreen", GroupRole = "Team Member", Lat = lat, Lon = lon, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Team);
        // A pixel inside the dot, above where its letters would be.
        Func<Color> At = () =>
        {
            Repaint();
            using (var shot = Capture("team-dot"))
            {
                var p = Map.View.ToScreen(lat, lon);
                return shot.GetPixel((int)Math.Round(p.X), (int)Math.Round(p.Y - 7));
            }
        };
        Func<Color, bool> darkGreen = c => c.G > 100 && c.G < 160 && c.R < 30 && c.B < 30;
        var symbol = At();
        Call(Form, "ShowPage", "symbols"); Pump(200);
        Tap(PanelButton("○ Team dots, as in ATAK").Rect); Pump(200);
        Check(area, "Settings > Player symbols turns the dots on and saves it", () => Map.ShowTeamDots && Settings.LoadFrom(Cfg.Path).TeamDots);
        Call(Form, "ClosePanel"); Pump(100);
        var dot = At();
        Check(area, $"a player with a team colour is drawn as a dot of it (was {symbol.R},{symbol.G},{symbol.B}, now {dot.R},{dot.G},{dot.B})", () => darkGreen(dot) && !darkGreen(symbol));

        Call(Form, "ShowPage", "symbols"); Pump(200);
        Tap(PanelButton("Magenta").Rect); Pump(200);
        Tap(PanelButton("○ Medic (+)").Rect); Pump(200);
        Check(area, "your colour and role are picked and saved", () => Settings.LoadFrom(Cfg.Path) is Settings s && s.MyTeam == "Magenta" && s.MyRole == "Medic");
        Tap(PanelButton("Show my own 2525C symbol: off").Rect); Pump(200);
        Check(area, "Show my own 2525C symbol is saved", () => Map.ShowOwnSymbol && Settings.LoadFrom(Cfg.Path).OwnSymbol);
        Capture("team-dot-page").Dispose();

        Tap(PanelButton("Show my own 2525C symbol: on").Rect); Pump(200);
        // Our own position: our dot with the red ring, then our 2525C symbol with the red box. Both on one picture.
        int n = 0;
        foreach (var (colour, role) in new[] { ("Cyan", "Team Lead"), ("Yellow", "Medic"), ("Orange", "HQ"), ("Blue", "Forward Observer"), ("Red", "RTO") })
        {
            double la = lat + 0.0006 * (n % 2 == 0 ? 1 : -1), lo = lon - 0.004 + 0.0016 * n++;
            Map.Store.Apply(new CotEvent { Uid = "DOT-R" + n, Type = "a-f-G-U-C-I", Callsign = role, GroupName = colour, GroupRole = role, Lat = la, Lon = lo, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Team);
        }
        const double meLat = lat - 0.0015;
        Map.Store.Apply(new CotEvent { Uid = "DOT-ME", Type = "a-f-G-U-C-I", Callsign = "Me", Lat = meLat, Lon = lon, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Self);
        Call(Form, "ClosePanel"); Pump(100);
        Func<int, int, Color> Me = (dx, dy) =>
        {
            Repaint();
            using (var shot = Capture("team-dot-own"))
            {
                var p = Map.View.ToScreen(meLat, lon);
                return shot.GetPixel((int)Math.Round(p.X) + dx, (int)Math.Round(p.Y) + dy);
            }
        };
        var mine = Me(0, -5); var ring = Me(0, -12);
        // For the guide: the dots on the map, then the settings page beside them.
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(Out, "guide"));
        Shot("team-dots");
        Call(Form, "ShowPage", "symbols"); Pump(200);
        Shot("player-symbols");
        Call(Form, "ClosePanel"); Pump(100);
        Check(area, $"our own dot has our colour and a red ring ({mine.R},{mine.G},{mine.B} inside, {ring.R},{ring.G},{ring.B} ring)",
            () => mine.R > 200 && mine.B > 200 && mine.G < 60 && ring.R > 180 && ring.G < 90);
        Call(Form, "ShowPage", "symbols"); Pump(200);
        Tap(PanelButton("Show my own 2525C symbol: off").Rect); Pump(200);
        Call(Form, "ClosePanel"); Pump(100);
        var box = Me(-21, 8);
        Check(area, $"our own 2525C symbol has the red box ({box.R},{box.G},{box.B})", () => box.R > 180 && box.G < 90 && box.B < 90);
        Capture("team-dot-own-symbol").Dispose();
        Call(Form, "ShowPage", "symbols"); Pump(200);
        Tap(PanelButton("Show my own 2525C symbol: on").Rect); Pump(200);

        // Back to how the rest of the check expects it.
        Call(Form, "SetMyIcon", "", ""); Pump(100);
        Tap(PanelButton("○ 2525C symbols").Rect); Pump(200);
        Call(Form, "ClosePanel"); Pump(100);
        Map.Store.Apply(new CotEvent { Uid = "DOT-X", Type = "t-x-d-d", DeleteTarget = "DOT-1" }, FeedRole.Team);
        foreach (var uid in new[] { "DOT-R1", "DOT-R2", "DOT-R3", "DOT-R4", "DOT-R5", "DOT-ME" }) Map.Store.Apply(new CotEvent { Uid = "DOT-X", Type = "t-x-d-d", DeleteTarget = uid }, FeedRole.Team);
        Map.View.Zoom = 15; Repaint();
    }
}
