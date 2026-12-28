using System;
using System.Linq;
using ArmaTakMap;

/// <summary>Routes: what is read from and written to CoT, the point names, and following one.</summary>
static partial class T
{
    static void RouteTests()
    {
        // As ATAK and ArmaTAK send one: the route's own point is 0,0, and control points carry no name.
        string xml = "<event version=\"2.0\" uid=\"r1\" type=\"b-m-r\" how=\"h-e\" time=\"2026-02-01T10:00:00Z\" start=\"2026-02-01T10:00:00Z\" stale=\"2027-02-01T10:00:00Z\">"
            + "<point lat=\"0.0\" lon=\"0.0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail>"
            + "<link uid=\"a\" callsign=\"SP\" type=\"b-m-p-w\" point=\"32.4500,36.6000,900\" relation=\"c\"/>"
            + "<link uid=\"b\" callsign=\"\" type=\"b-m-p-c\" point=\"32.4600,36.6000,900\" relation=\"c\"/>"
            + "<link uid=\"c\" callsign=\"VDO\" type=\"b-m-p-w\" point=\"32.4600,36.6100,900\" relation=\"c\"/>"
            + "<contact callsign=\"Route Blue\"/><strokeColor value=\"-16776961\"/></detail></event>";
        var r = CotParser.Parse(xml)[0];
        Check(r.IsRoute && r.IsDrawing && !r.IsLive && r.Points.Count == 3 && r.PointNames.Count == 3, "route: read with its points and names");
        Check(Near(r.Lat, 32.45, 1e-9) && Near(r.Lon, 36.6, 1e-9), "route: sits at its first point, not at 0,0");
        Check(Routes.Label(r, 0) == "SP" && Routes.Label(r, 1) == "Point 2" && Routes.Label(r, 2) == "VDO", "route: labels " + Routes.Label(r, 1));

        var back = CotParser.Parse(CotWriter.For(r))[0];
        Check(back.IsRoute && back.Points.Count == 3 && back.Callsign == "Route Blue" && back.StrokeArgb == -16776961
              && back.PointNames.SequenceEqual(new[] { "SP", "Point 2", "VDO" }), "route: written and read again: " + string.Join("/", back.PointNames));
        string sent = CotWriter.For(r);
        Check(Count(sent, "type=\"b-m-p-w\"") == 3 && sent.Contains("<link_attr ") && sent.Contains("<__routeinfo>"), "route: written as ATAK writes one");

        var made = new ShapeNames();
        made.Ev.PointNames.AddRange(new[] { "SP", "CP1", "Ford", "RP" });
        for (int i = 0; i < 5; i++) made.Ev.Points.Add(new GeoPoint(32.45 + i * 0.01, 36.6));
        Routes.Renumber(made.Ev);
        Check(made.Ev.PointNames.SequenceEqual(new[] { "SP", "CP1", "Ford", "CP2", "RP" }), "route: points added at the end are renumbered, typed names stay: " + string.Join("/", made.Ev.PointNames));

        // Following: north 1.11 km, then east.
        var f = new RouteFollow { Uid = "r1" };
        f.Join(r.Points, 32.4400, 36.6000);
        Check(f.Step == 0, "route follow: away from it, starts at the first point");
        f.Join(r.Points, 32.4550, 36.6001);
        Check(f.Step == 1, "route follow: joins part way at the end of the leg you are on");
        f.Join(r.Points, 32.4600, 36.6050);
        Check(f.Step == 2, "route follow: joins the second leg");
        f.Step = 0;
        Check(f.Update(r.Points, 32.4495, 36.6000, 0) == RouteStep.None && f.Step == 0, "route follow: 55 m short is not reached standing");
        Check(f.Update(r.Points, 32.4499, 36.6000, 0) == RouteStep.Reached && f.Step == 1, "route follow: reached within 25 m");
        Check(f.Update(r.Points, 32.4603, 36.6004, 0) == RouteStep.Reached && f.Step == 2, "route follow: gone past the end of the leg counts as reached");
        Check(f.Update(r.Points, 32.4600, 36.6095, 20) == RouteStep.Arrived, "route follow: arrives, with a wider reach at speed");
        Check(RouteFollow.Reach(double.NaN) == 25 && RouteFollow.Reach(10) == 40 && RouteFollow.Reach(200) == 150, "route follow: reach grows with speed, up to 150 m");
        var b = new RouteFollow { Backwards = true };
        Check(b.Index(0, 3) == 2 && b.Index(2, 3) == 0 && b.Ordered(r.Points)[0].Lon > 36.605, "route follow: backwards starts at the last point");
        double whole = Routes.Length(r.Points);
        f.Step = 1;
        Check(Near(f.Remaining(r.Points, 32.4500, 36.6000), whole, 1), "route follow: what is left is to the next point and along the rest");
    }

    class ShapeNames { public readonly CotEvent Ev = new CotEvent { Uid = "x", Type = CotEvent.RouteType }; }
}
