using System;
using System.Drawing;
using System.Linq;
using ArmaTakMap;

/// <summary>Symbols for people on foot: by callsign from ArmaTAK, or picked in Settings > Player symbols.</summary>
static partial class Program
{
    static void UnitSymbolChecks()
    {
        const string area = "unit symbols";
        Check(area, "every choice has a built-in 2525C symbol", () => UnitSymbol.Choices.All(c => Symbols.For(UnitSymbol.Type(c.Value)) != null));
        Check(area, "TACP and SOF have their own symbols, not a parent's", () =>
            Symbols.ResolvedKey("a-f-G-U-C-V-U-T-P") == "f|S-G-UCVUTP" && Symbols.ResolvedKey("a-f-F-G") == "f|S-F-G-----");
        Check(area, "the words of a symbol are read from a position report", () => CotParser.Parse(
            "<event version=\"2.0\" uid=\"W-1\" type=\"a-f-G-U-C-R\" how=\"m-g\" time=\"2026-01-01T00:00:00Z\" start=\"2026-01-01T00:00:00Z\" stale=\"2030-01-01T00:00:00Z\">" +
            "<point lat=\"1\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail><__tabtak_symbol text=\"SOF HQ\"/></detail></event>").Single().SymbolWords == "SOF HQ");

        Func<string, string, CotEvent> own = (type, words) => CotParser.Parse(
            "<event version=\"2.0\" uid=\"W-2\" type=\"" + type + "\" how=\"m-g\" time=\"2026-01-01T00:00:00Z\" start=\"2026-01-01T00:00:00Z\" stale=\"2030-01-01T00:00:00Z\">" +
            "<point lat=\"1\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail><__tabtak_symbol text=\"" + words + "\"/></detail></event>").Single();
        Check(area, "in a vehicle, ArmaTAK's marks are read and not drawn", () =>
            own("a-f-A-M-H", "VEHICLE") is CotEvent v && v.InVehicle && !v.Aboard && v.SymbolWords == "" &&
            own("a-f-G-U-C-I", "ABOARD") is CotEvent a && a.Aboard && !a.InVehicle && a.SymbolWords == "");
        Check(area, "a symbol's dot colour is read apart from its words", () =>
            own("a-f-F-G", "HQ DOT:White") is CotEvent d && d.SymbolWords == "HQ" && d.DotColour == "White" && d.TeamOrDot == "White" && d.GroupName == "" &&
            own("a-f-F-G", "DOT:DarkBlue").DotColour == "Dark Blue" && own("a-f-F-G", "DOT:Nonsense").DotColour == "");
        Check(area, "and goes on to a TAK Server without becoming the team colour", () =>
            TakFraming.SelfReport(own("a-f-F-G", "DOT:Red"), "Me", "1") is string x && x.Contains("<__tabtak_symbol text=\"DOT:Red\"/>") && !x.Contains("__group"));
        Check(area, "aboard, the report to a TAK Server is a contact with no position", () =>
            CotParser.Parse(TakFraming.SelfReport(own("a-f-G-U-C-I", "ABOARD"), "Me", "1")).Single() is CotEvent r && r.NoPosition && r.Callsign == "Me" && !MapView.Drawable(r));

        // A passenger: walks, boards (sent at 0, 0, here with no delete first), rides, gets out 2 km on and walks.
        var trails = new TrackStore();
        void At(double la, double lo) => trails.Apply(new CotEvent { Uid = "PAX", Type = "a-f-G-U-C-I", Lat = la, Lon = lo, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Team);
        System.Collections.Generic.List<GeoPoint> Trail() => trails.Snapshot().Single().Trail;
        At(38.360, 24.110); At(38.361, 24.110);
        At(0, 0);
        Check(area, "no trail runs to a contact with no position", () => Trail().Count == 0);
        At(38.380, 24.110);
        Check(area, "getting out, the trail starts again there", () => Trail().Count == 1 && Trail()[0].Lat == 38.380);
        At(38.381, 24.110);
        Check(area, "and follows from there only", () => Trail().Count == 2 && Trail().All(p => p.Lat >= 38.380));

        if (Map.Side.Open) { Call(Form, "ClosePanel"); Pump(200); }
        Map.FollowSelf = false;
        Map.Store.Clear();
        const double lat = 38.36, lon = 24.11;
        Map.CenterOn(lat, lon); Map.View.Zoom = 16;
        int n = 0;
        foreach (var c in UnitSymbol.Choices.Take(7))
        {
            double la = lat + (n < 4 ? 0.0006 : -0.0006), lo = lon - 0.003 + 0.002 * (n++ % 4);
            Map.Store.Apply(new CotEvent { Uid = "SYM-" + n, Type = UnitSymbol.Type(c.Value), SymbolWords = UnitSymbol.Words(c.Value), Callsign = c.Name, Lat = la, Lon = lo, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Team);
        }
        Repaint();
        Capture("unit-symbols").Dispose();

        Call(Form, "ShowPage", "symbols"); Pump(200);
        Tap(PanelButton("○ SOF recce HQ").Rect); Pump(200);
        Check(area, "a picked symbol is saved", () => Settings.LoadFrom(Cfg.Path).MySymbol == "a-f-G-U-C-R|SOF HQ");
        Map.Store.Apply(new CotEvent { Uid = "SYM-ME", Type = "a-f-G-U-C-I", GroupName = "Cyan", Callsign = "Me", Lat = lat - 0.0015, Lon = lon, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Self);
        Check(area, "it goes on our own position, without the team colour", () =>
            Map.Store.Self.Event is CotEvent me && me.Type == "a-f-G-U-C-R" && me.SymbolWords == "SOF HQ" && me.GroupName == "");
        Check(area, "and on the report to a TAK Server", () => TakFraming.SelfReport(Map.Store.Self.Event, "Me", "1").Contains("<__tabtak_symbol text=\"SOF HQ\"/>"));
        Check(area, "ArmaTAK is told", () => CotWriter.MyIcon("", "", "a-f-F-G").Contains("symbol=\"a-f-F-G\""));
        Tap(PanelButton("○ Automatic").Rect); Pump(200);
        Call(Form, "ClosePanel"); Pump(100);
        Map.Store.Clear();
    }
}
