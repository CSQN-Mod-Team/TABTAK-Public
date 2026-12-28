using System;
using System.Linq;
using ArmaTakMap;

/// <summary>Helicopter and ground vehicle types from ArmaTAK: each its own symbol, with a short type label under it.</summary>
static partial class Program
{
    static void VehicleSymbolChecks()
    {
        const string area = "vehicles";
        // ArmaTAK's table (docs/unit-symbols.md there).
        var types = new (string Label, string Type)[]
        {
            ("MH47", "a-f-A-M-H-M"), ("MH60", "a-f-A-M-H-M"), ("DAP", "a-f-A-M-H-A"), ("AH6", "a-f-A-M-H-A"),
            ("MH6", "a-f-A-M-H-M"), ("HH60", "a-f-A-M-H-H"), ("CV22", "a-f-A-M-F-L"), ("UH60", "a-f-A-M-H-U-M"),
            ("MED60", "a-f-A-M-H-O"), ("CH47", "a-f-A-M-H-C-H"), ("CH53", "a-f-A-M-H-C-H"), ("AH64", "a-f-A-M-H-A"),
            ("AH1Z", "a-f-A-M-H-A"), ("UH1Y", "a-f-A-M-H-U-M"), ("UH80", "a-f-A-M-H-U-M"), ("AH99", "a-f-A-M-H-A"),
            ("UH1H", "a-f-A-M-H-U-L"), ("B412", "a-f-A-M-H-U-L"), ("CH49", "a-f-A-M-H-C-M"), ("PO30", "a-f-A-M-H-U-L"),
            ("MI8", "a-f-A-M-H-C-M"), ("MI24", "a-f-A-M-H-A"),
        };

        // One ground vehicle for each symbol ArmaTAK sends, and the 2S6 with its sign of its own.
        var ground = new (string Label, string Type)[]
        {
            ("M1A2", "a-f-G-E-V-A-T"), ("M2", "a-f-G-E-V-A-I"), ("STRYKR", "a-f-G-E-V-A-A"), ("MATV", "a-f-G-E-V-A"),
            ("HMMWV", "a-f-G-E-V-U"), ("HEMTT", "a-f-G-E-V-U-X"), ("M113", "a-f-G-E-V-A-S"), ("LAVC2", "a-f-G-E-V-A-C"),
            ("HEMTT", "a-f-G-E-V-U-A"), ("M113", "a-f-G-E-V-U-A-A"), ("MTVR", "a-f-G-E-V-U-T"), ("M109", "a-f-G-E-W-H-M-S"),
            ("HIMARS", "a-f-G-E-W-X"), ("TECH", "a-f-G-E-W-X-L"), ("TECH", "a-f-G-E-W-O-L"), ("ZSU23", "a-f-G-E-W-A"),
            ("M6", "a-f-G-E-W-M-A"), ("SCUD", "a-f-G-E-W-M-S"), ("2S6", "a-f-G-E-W-M-A"),
        };

        Func<string, string, CotEvent> read = (type, words) => CotParser.Parse(
            "<event version=\"2.0\" uid=\"H-1\" type=\"" + type + "\" how=\"m-g\" time=\"2026-01-01T00:00:00Z\" start=\"2026-01-01T00:00:00Z\" stale=\"2030-01-01T00:00:00Z\">" +
            "<point lat=\"1\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail><__tabtak_symbol text=\"" + words + "\"/></detail></event>").Single();

        Check(area, "a label alone is read, and is no symbol word", () =>
            read("a-f-A-M-H-M", "#MH47") is CotEvent e && e.VehicleLabel == "MH47" && e.SymbolWords == "" && !e.InVehicle && !e.Aboard);
        Check(area, "a label with VEHICLE", () =>
            read("a-f-A-M-H-M", "VEHICLE #MH47") is CotEvent e && e.InVehicle && e.VehicleLabel == "MH47" && e.SymbolWords == "");
        Check(area, "the other words stay the symbol's", () =>
            read("a-f-F-G", "SOF HQ") is CotEvent a && a.SymbolWords == "SOF HQ" && a.VehicleLabel == "" &&
            read("a-f-F-G", "SOF HQ VEHICLE #DAP") is CotEvent b && b.SymbolWords == "SOF HQ" && b.VehicleLabel == "DAP" && b.InVehicle &&
            read("a-f-G-U-C-I", "ABOARD") is CotEvent c && c.Aboard && c.SymbolWords == "");
        Check(area, "a label may start with a digit", () => read("a-f-G-E-W-M-A", "VEHICLE #2S6") is CotEvent e && e.VehicleLabel == "2S6" && e.InVehicle);
        Check(area, "a label that is too long or has other letters is dropped", () =>
            new[] { "#", "#TOOLONG", "#mh47", "#MH-47", "#<b>" }.All(w =>
                read("a-f-A-M-H", w.Replace("<", "&lt;").Replace(">", "&gt;")) is CotEvent e && e.VehicleLabel == "" && e.SymbolWords == ""));

        foreach (var t in types.Concat(ground).Select(t => t.Type).Distinct())
            Check(area, t + " has its own 2525C symbol, not a parent's", () =>
                Symbols.ResolvedKey(t) == Symbols.Key(t) && Symbols.For(t) != null);

        foreach (var t in new[] { ("a-f-G-E-W-X", "HIMARS"), ("a-f-G-E-W-X-L", "TECH"), ("a-f-G-E-W-O-L", "TECH"), ("a-f-G-E-W-M-A", "2S6") })
            Check(area, t.Item2 + " " + t.Item1 + " has TABTAK's own sign, in every affiliation", () => "fhnu".All(a =>
            {
                string type = "a-" + a + t.Item1.Substring(3);
                var sign = Symbols.ForVehicle(type, t.Item2);
                return sign != null && sign != Symbols.For(type);
            }));
        foreach (var label in new[] { "MH6", "MH60", "MH47" })
            Check(area, label + " has the special operations sign with its weight, in every affiliation", () => "fhnu".All(a =>
            {
                string type = "a-" + a + "-A-M-H-M", weight = label == "MH6" ? "L" : label == "MH60" ? "M" : "H";
                var sign = Symbols.ForVehicle(type, label);
                return sign != null && sign != Symbols.For(type) && Symbols.VehicleSignKey(type, label).EndsWith("|X-A-MHM" + weight + "--");
            }));
        Check(area, "the DAP, and another helicopter type, keep the 2525C symbol", () =>
            Symbols.ForVehicle("a-f-A-M-H-A", "DAP") == null && Symbols.ForVehicle("a-f-A-M-H-M", "DAP") == null &&
            Symbols.ForVehicle("a-f-A-M-H-U-M", "MH60") == null);
        Check(area, "the own signs need a label, and the 2S6's needs its label", () =>
            Symbols.ForVehicle("a-f-G-E-W-X-L", "") == null && Symbols.ForVehicle("a-f-G-E-W-M-A", "M6") == null &&
            Symbols.ForVehicle("a-f-G-E-W-H-M-S", "M109") == null && Symbols.ForVehicle("a-f-A-M-H-A", "AH64") == null);

        Func<CotEvent, string> report = e => TakFraming.SelfReport(e, "Me", "1");
        Check(area, "our vehicle's label goes to the TAK Server, without VEHICLE", () =>
            report(read("a-f-A-M-H-M", "VEHICLE #MH47")) is string x && x.Contains("<__tabtak_symbol text=\"#MH47\"/>") && !x.Contains("VEHICLE"));
        Check(area, "and reads back there", () =>
            CotParser.Parse(report(read("a-f-A-M-H-M", "VEHICLE #MH47"))).Single() is CotEvent r && r.VehicleLabel == "MH47" && r.SymbolWords == "" && !r.InVehicle);
        Check(area, "a vehicle with no label sends no words", () => !report(read("a-f-G-E-V", "VEHICLE")).Contains("__tabtak_symbol"));

        if (Map.Side.Open) { Call(Form, "ClosePanel"); Pump(200); }
        Map.FollowSelf = false;
        Map.Store.Clear();
        const double lat = 38.36, lon = 24.11;
        Map.CenterOn(lat, lon); Map.View.Zoom = 16;

        // Our own position: a picked symbol stays off the vehicle, and the label goes when we get out.
        Action<string, string> self = (type, words) =>
        {
            var e = read(type, words);
            e.Uid = "HELI-ME"; e.Callsign = "Me"; e.Lat = lat; e.Lon = lon; e.Time = DateTime.UtcNow; e.Stale = DateTime.UtcNow.AddMinutes(5);
            Map.Store.Apply(e, FeedRole.Self);
        };
        Map.Store.SetMyIcon("", "", "a-f-F-G|HQ");
        self("a-f-A-M-H-M", "VEHICLE #MH47");
        Check(area, "a picked symbol does not combine with the vehicle's label", () =>
            Map.Store.Self.Event is CotEvent me && me.Type == "a-f-A-M-H-M" && me.VehicleLabel == "MH47" && me.SymbolWords == "" &&
            report(me).Contains("<__tabtak_symbol text=\"#MH47\"/>"));
        self("a-f-G-U-C-I", "");
        Check(area, "getting out, the label clears", () =>
            Map.Store.Self.Event is CotEvent me && me.VehicleLabel == "" && me.SymbolWords == "HQ" && !report(me).Contains("#MH47"));
        Map.Store.SetMyIcon("", "", "");
        Map.Store.Clear();

        Action<string, string, string, double, double> put = (uid, label, type, la, lo) => Map.Store.Apply(new CotEvent
        {
            Uid = uid, Type = type, VehicleLabel = label, Callsign = label + " crew", Lat = la, Lon = lo,
            Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5),
        }, FeedRole.Team);

        put("HELI-1", "MED60", "a-f-A-M-H-O", lat, lon);
        Repaint();
        Check(area, "the type label does not cover the callsign", () =>
            Map.LabelBoxes.Count > 0 && Map.LastVehicleLabelBox.Width > 0 && !Map.LabelBoxes.Any(b => b.IntersectsWith(Map.LastVehicleLabelBox)));

        Map.Store.Clear();
        for (int i = 0; i < types.Length; i++)
            put("HELI-" + i, types[i].Label, types[i].Type, lat + 0.0022 - 0.0009 * (i / 4), lon - 0.0039 + 0.0026 * (i % 4));
        Map.View.Zoom = 16;
        Repaint();
        Capture("helicopter-symbols").Dispose();
        Map.Store.Clear();

        for (int i = 0; i < ground.Length; i++)
            put("VEH-" + i, ground[i].Label, ground[i].Type, lat + 0.0022 - 0.0009 * (i / 4), lon - 0.0039 + 0.0026 * (i % 4));
        Repaint();
        Capture("vehicle-symbols").Dispose();
        Map.Store.Clear();
    }
}
