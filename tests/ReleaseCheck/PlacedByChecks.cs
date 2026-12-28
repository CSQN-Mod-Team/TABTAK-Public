using System.Linq;
using ArmaTakMap;

/// <summary>Something placed in TABTAK says who placed it (their callsign), not "From TABTAK".</summary>
static partial class Program
{
    static void PlacedByChecks()
    {
        string before = Cfg.ChatName;
        Cfg.ChatName = "Raider 1-1";
        double lat = Map.View.CenterLat, lon = Map.View.CenterLon;
        bool Said(string name, out CotEvent ev)
        {
            ev = Store.Snapshot().FirstOrDefault(t => t.Package == Store.OwnPackage && t.Event.Callsign == name)?.Event;
            return ev != null && ev.Remarks == "From Raider 1-1";
        }
        string[] Own() => Store.Snapshot().Where(t => t.Package == Store.OwnPackage).Select(t => t.Event.Uid).ToArray();
        var had = Own();
        CotEvent Added() => Store.Snapshot().FirstOrDefault(t => t.Package == Store.OwnPackage && !had.Contains(t.Event.Uid))?.Event;

        Call(Form, "DropMarker", lat, lon, 0.0); Pump(200);
        var marker = Added();
        Check("placed by", "a dropped marker's remarks name the callsign: " + marker?.Remarks, () => marker != null && Said(marker.Callsign, out _));

        foreach (var (what, method) in new[] { ("shape", "ShapeFinished"), ("measurement", "MeasureFinished") })
        {
            had = Own();
            var line = new CotEvent { Type = "u-d-f", Lat = lat, Lon = lon, Remarks = "From TABTAK" };
            line.Points.Add(new GeoPoint(lat, lon)); line.Points.Add(new GeoPoint(lat + 0.001, lon + 0.001));
            Call(Form, method, line); Pump(200);
            var made = Added();
            Check("placed by", $"a finished {what}'s remarks name the callsign: {made?.Remarks}", () => made != null && made.Remarks == "From Raider 1-1");
        }

        foreach (var uid in Own().Where(u => u.StartsWith("TABTAK-"))) { var t = Get(uid); if (t != null) Call(Form, "DeleteMarker", t.Event); }
        Call(Form, "ClosePanel");
        Cfg.ChatName = before;
        Pump(200);
    }
}
