using System;
using ArmaTakMap;

/// <summary>HALO and HAHO arithmetic: the wind triangle, the release point, turn points and the guidance.</summary>
static class HaloTests
{
    public static void Run(Action<bool, string> check)
    {
        check(Halo.Triangle(0, 5, 0, 0, out double h, out double gs) && h == 0 && gs == 5, "halo: no wind, hold the track");
        check(Halo.Triangle(0, 5, 3, 180, out h, out gs) && Math.Abs(gs - 8) < 1e-9, "halo: a tail wind adds its speed");
        check(Halo.Triangle(0, 5, 3, 0, out h, out gs) && Math.Abs(gs - 2) < 1e-9, "halo: a head wind takes it away");
        check(Halo.Triangle(0, 5, 3, 90, out h, out gs) && Math.Abs(h - 36.87) < 0.01 && Math.Abs(gs - 4) < 0.001, "halo: a wind from the east is steered into: " + h);
        check(!Halo.Triangle(0, 5, 6, 90, out h, out gs) && !Halo.Triangle(0, 5, 5.2, 0, out h, out gs), "halo: a wind stronger than the canopy can't be held");

        // 1650 m opening, 150 m pattern, 3 m/s sink: 500 s. Downwind 5 + 3 m/s: 4 km back, upwind of the landing point.
        var input = new HaloInput { LzLat = 39.7, LzLon = 25.3, ExitAbove = 3000, OpenAbove = 1650, WindSpeed = 3, WindFrom = 270 };
        var plan = Halo.Plan(input);
        check(plan.Problem == null && Math.Abs(plan.CanopySeconds - 500) < 1e-9 && plan.RunIn == 90, "halo: canopy time from height and sink, downwind run-in");
        double d = GeoMath.Distance(39.7, 25.3, plan.Release.Lat, plan.Release.Lon), b = GeoMath.Bearing(39.7, 25.3, plan.Release.Lat, plan.Release.Lon);
        check(Math.Abs(d - 4000) < 1 && Math.Abs(b - 270) < 0.1, $"halo: release point {d:0} m at {b:0}");

        input.RunIn = 0;
        plan = Halo.Plan(input);
        check(plan.Problem == null && Math.Abs(plan.Legs[0].Distance - 2000) < 1 && Math.Abs(plan.Legs[0].Heading - 323.13) < 0.1, "halo: a run-in across the wind crabs into it");

        input.RunIn = null;
        GeoMath.Destination(39.7, 25.3, 270, 800, out double tLat, out double tLon);
        input.Turns.Add(new GeoPoint(tLat, tLon));
        plan = Halo.Plan(input);
        // The last leg downwind takes 100 s, which leaves 400 s on the first: 3200 m.
        check(plan.Problem == null && plan.Legs.Count == 2 && Math.Abs(plan.Legs[0].Distance - 3200) < 2 && Math.Abs(plan.Legs[1].Seconds - 100) < 1, "halo: a turn point's later leg comes out of the first");

        GeoMath.Destination(39.7, 25.3, 90, 6000, out tLat, out tLon);
        input.Turns[0] = new GeoPoint(tLat, tLon);
        check(Halo.Plan(input).Problem?.Contains("Too far") == true, "halo: a leg too long for the height is refused");
        input.Turns.Clear();
        input.WindSpeed = 8;
        input.RunIn = 270;
        check(Halo.Plan(input).Problem?.Contains("run-in") == true, "halo: a run-in into too much wind is refused");
        input.RunIn = null;
        check(Halo.Plan(input).Problem == null, "halo: downwind still works in a strong wind");
        check(Halo.Plan(new HaloInput { ExitAbove = 3000, OpenAbove = 100 }).Problem != null && Halo.Plan(new HaloInput { ExitAbove = 1000, OpenAbove = 2000 }).Problem != null, "halo: heights that make no sense are refused");

        // Guidance: 2 km west of the landing point, wind from the west 3 m/s: 250 s, 750 m of sink.
        input.WindSpeed = 3;
        GeoMath.Destination(39.7, 25.3, 270, 2000, out double lat, out double lon);
        var guide = Halo.Guide(input, lat, lon, 1000, 0);
        check(guide.CanHold && Math.Abs(guide.Track - 90) < 0.1 && Math.Abs(guide.Spare - 100) < 1, "halo: guidance says how much height is in hand: " + guide.Spare);
        check(Halo.Guide(input, lat, lon, 500, 0).Spare < -390, "halo: and how much it is short");
    }
}
