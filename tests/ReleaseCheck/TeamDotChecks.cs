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
        const double lat = 39.86, lon = 25.21;
        Map.CenterOn(lat, lon); Map.View.Zoom = 16;
        Map.Store.Apply(new CotEvent { Uid = "DOT-1", Type = "a-f-G-U-C-I", Callsign = "Dot One", GroupName = "DarkGreen", GroupRole = "Team Member", Lat = lat, Lon = lon, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Team);
        // A pixel inside the dot, above where its letters would be.
        Func<Color> At = () =>
        {
            Repaint();
            using (var shot = Capture("team-dot"))
            {
                var p = Map.View.ToScreen(lat, lon);
                return shot.GetPixel((int)Math.Round(p.X), (int)Math.Round(p.Y - 7 * Map.DeviceDpi / 96f));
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
        Tap(PanelButton("○ Magenta").Rect); Pump(200);
        Tap(PanelButton("○ Medic (+)").Rect); Pump(200);
        Check(area, "your colour and role are picked and saved", () => Settings.LoadFrom(Cfg.Path) is Settings s && s.MyTeam == "Magenta" && s.MyRole == "Medic");
        Tap(PanelButton("○ Show my own 2525C symbol").Rect); Pump(200);
        Check(area, "Show my own 2525C symbol is saved", () => Map.ShowOwnSymbol && Settings.LoadFrom(Cfg.Path).OwnSymbol);
        Capture("team-dot-page").Dispose();

        // Back to how the rest of the check expects it.
        Tap(PanelButton("● Show my own 2525C symbol").Rect); Pump(200);
        Call(Form, "SetMyIcon", "", ""); Pump(100);
        Tap(PanelButton("○ 2525C symbols").Rect); Pump(200);
        Call(Form, "ClosePanel"); Pump(100);
        Map.Store.Apply(new CotEvent { Uid = "DOT-X", Type = "t-x-d-d", DeleteTarget = "DOT-1" }, FeedRole.Team);
        Map.View.Zoom = 15; Repaint();
    }
}
