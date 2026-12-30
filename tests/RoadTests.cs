using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ArmaTakMap;

/// <summary>Road files, the way along the roads, and routes laid on them.</summary>
static partial class T
{
    /// <summary>A road file in memory: each piece a class and its points as (metres north, metres east) of 32.45 N 36.6 E.</summary>
    static byte[] RoadFile(params (int Class, (double N, double E)[] Points)[] pieces)
    {
        double mLat = 1 / 111320.0, mLon = 1 / (111320.0 * Math.Cos(32.45 * Math.PI / 180));
        var sb = new StringBuilder("TABTAKROADS 1\nsalkhad\n32.400000 36.550000 32.500000 36.650000\n");
        foreach (var (cls, points) in pieces)
        {
            long lat0 = 0, lon0 = 0;
            sb.Append(cls);
            foreach (var (n, e) in points)
            {
                long lat = (long)Math.Round((32.45 + n * mLat) * 1e6), lon = (long)Math.Round((36.6 + e * mLon) * 1e6);
                sb.Append(' ').Append(lat - lat0).Append(' ').Append(lon - lon0);
                lat0 = lat; lon0 = lon;
            }
            sb.Append('\n');
        }
        var ms = new MemoryStream();
        using (var z = new GZipStream(ms, CompressionMode.Compress, true)) { var b = Encoding.UTF8.GetBytes(sb.ToString()); z.Write(b, 0, b.Length); }
        return ms.ToArray();
    }

    static GeoPoint At(double north, double east) => new GeoPoint(32.45 + north / 111320.0, 36.6 + east / (111320.0 * Math.Cos(32.45 * Math.PI / 180)));

    static void RoadTests()
    {
        // An L of road: east 1 km, then north 1 km. A side road stops 6 m short of the middle of the first leg.
        // A track cuts straight across the corner but is longer to drive by its weight, and an island road touches nothing.
        var g = RoadGraph.Load(new MemoryStream(RoadFile(
            (1, new[] { (0.0, 0.0), (0.0, 1000.0) }),
            (1, new[] { (0.0, 1000.0), (1000.0, 1000.0) }),
            (2, new[] { (-300.0, 500.0), (-6.0, 500.0) }),
            (1, new[] { (2000.0, 0.0), (2000.0, 300.0) }))));
        Check(g.World == "salkhad" && g.Covers(32.45, 36.6) && !g.Covers(33, 36.6), "roads: worldName and bounds read");

        var way = g.Route(At(5, 100), At(900, 1005));
        Check(way != null && Near(Routes.Length(way), 900 + 900, 5), "roads: along the roads round the corner, not across: " + (way == null ? "none" : Routes.Length(way).ToString("0")));
        way = g.Route(At(-300, 500), At(0, 900));
        Check(way != null && Near(Routes.Length(way), 700, 8), "roads: a side road that stops just short is joined to the road it meets");
        Check(g.Route(At(0, 100), At(2000, 100)) == null, "roads: no way to a road that joins nothing");
        Check(g.Route(At(0, 100), At(1000, 0)) == null && g.Snap(At(1000, 0).Lat, At(1000, 0).Lon) == null, "roads: a spot far from every road is on none");
        way = g.Route(At(0, 200), At(0, 700));
        Check(way != null && Near(Routes.Length(way), 500, 3), "roads: two spots on one road");

        var r = new CotEvent { Uid = "rr", Type = CotEvent.RouteType };
        int straight = Routes.Lay(r, new[] { At(20, 0), At(900, 1000), At(900, 400) }, null, g.Route);
        Check(straight == 1 && r.ByRoad && Routes.Waypoints(r).Count == 3 && r.Points.Count > 3, "road route: laid, the leg with no road straight");
        Check(Near(r.Points[0].Lat, At(0, 0).Lat, 1e-5), "road route: a tap near a road is put on it");
        var stops = Routes.Waypoints(r);
        Check(stops.Select(i => Routes.Label(r, i)).SequenceEqual(new[] { "SP", "CP1", "RP" }), "road route: only the tapped points are named");

        var back = CotParser.Parse(CotWriter.For(r))[0];
        Check(back.ByRoad && back.Points.Count == r.Points.Count && back.PointNames.SequenceEqual(r.PointNames), "road route: written and read again");

        var f = new RouteFollow { Uid = "rr" };
        Func<int, bool> via = i => Routes.IsVia(back, i);
        f.Join(back.Points, At(0, 0).Lat, At(0, 0).Lon);
        f.Step = 0;
        var at = At(0, 0);
        Check(f.Update(back.Points, at.Lat, at.Lon, 10, via) == RouteStep.Reached, "road follow: at the start");
        at = At(0, 600);
        Check(f.Update(back.Points, at.Lat, at.Lon, 10, via) == RouteStep.None && !via(f.Index(f.NextStop(back.Points.Count, via), back.Points.Count))
              && Routes.Label(back, f.NextStop(back.Points.Count, via)) == "CP1", "road follow: along the road, CP1 is still next");
        Check(Near(f.Remaining(back.Points, at.Lat, at.Lon), Routes.Length(back.Points) - 600, 40), "road follow: what is left is measured along the road");
        foreach (var (n, e) in new[] { (0.0, 990.0), (100.0, 1000.0), (500.0, 1000.0), (850.0, 1000.0) })
        { at = At(n, e); f.Update(back.Points, at.Lat, at.Lon, 15, via); }
        at = At(900, 1000);
        var step = f.Update(back.Points, at.Lat, at.Lon, 15, via);
        Check(step == RouteStep.Reached || Routes.Label(back, f.NextStop(back.Points.Count, via)) == "RP", "road follow: CP1 reached after driving there: " + step);

        var zig = Enumerable.Range(0, 5000).Select(i => At(i % 2 * 30, i * 5)).ToList();
        var big = new CotEvent { Uid = "TABTAK-rt-abcdef123456", Type = CotEvent.RouteType };
        Routes.Lay(big, new[] { zig[0], zig[zig.Count - 1] }, null, (a, b) => zig);
        Check(big.Points.Count <= Routes.MaxRoadPoints && CotWriter.For(big).Length < 65000, "road route: thinned to fit ArmaTAK and one packet: " + big.Points.Count);

        Check(Near(Routes.DriveSeconds(10000, 40), 900, 0.1) && Routes.FormatTime(900) == "15 min" && Routes.FormatTime(5400) == "1 h 30 min", "road route: driving time");
    }
}
