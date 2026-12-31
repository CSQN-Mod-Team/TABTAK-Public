using System;
using System.Linq;
using ArmaTakMap;

/// <summary>The jumpmaster screen's arithmetic: the run-in, GO and NO GO, freefall and the way down under canopy.</summary>
static class JumpScreenTests
{
    public static void Run(Action<bool, string> check)
    {
        const double lzLat = 39.7, lzLon = 25.3;
        // Wind from the west: the run-in is 090, the release point west of the landing point.
        HaloInput Input(bool haho = false) => new HaloInput { LzLat = lzLat, LzLon = lzLon, ExitAbove = 6096, OpenAbove = haho ? 5898 : 914, WindSpeed = 3, WindFrom = 270 };
        var input = Input();
        var plan = Halo.Plan(input);

        // So many metres before the release point along the run-in (negative past it), and left of its line.
        CotEvent At(double before, double left, double course = 90, double speed = 80, HaloInput i = null)
        {
            var release = Halo.Plan(i ?? input).Release;
            GeoMath.Destination(release.Lat, release.Lon, 270, before, out double lat, out double lon);
            GeoMath.Destination(lat, lon, 0, left, out lat, out lon);
            return new CotEvent { Lat = lat, Lon = lon, Course = course, Speed = speed };
        }
        CotEvent Near(double bearing, double metres, double course = double.NaN, double speed = 0)
        {
            GeoMath.Destination(lzLat, lzLon, bearing, metres, out double lat, out double lon);
            return new CotEvent { Lat = lat, Lon = lon, Course = course, Speed = speed };
        }
        int next = 0;
        JumpView Make(CotEvent me, int state = JumpState.NotOut, double above = 6096, HaloInput i = null)
            => JumpMaster.Make(i ?? input, Halo.Plan(i ?? input), me, above, state, ref next);
        string Text(JumpView v) => v.Status + " | " + v.Big1 + " | " + v.Big2 + " | " + string.Join(" / ", v.Lines);

        // The sideways distance, give or take what a great circle makes of the test's way of placing the aircraft.
        bool Aside(string line, double metres, string side)
        {
            var w = line.Split(' ');
            return w.Length == 4 && w[0] == "Line" && w[2] == "m" && w[3] == side && Math.Abs(double.Parse(w[1]) - metres) < 15;
        }

        var v0 = JumpMaster.Make(null, null, null, double.NaN, JumpState.NotOut, ref next);
        check(v0.Status == "NO JUMP PLANNED" && v0.Lines.Single() == "Plan it in HALO/HAHO" && v0.Lz == null, "jump: without a plan");
        check(Make(null).Status == "NO GPS", "jump: without a position");
        var bad = Input(); bad.OpenAbove = 100;
        var v = Make(Near(180, 3000), i: bad);
        check(v.Status == "NO PLAN" && v.Tone == JumpTone.Bad && v.Lines.Single() == Halo.Plan(bad).Problem, "jump: a plan with a problem says it");
        check(Make(Near(270, 1000), JumpState.Canopy, 600, bad).Status.StartsWith("HOLD"), "jump: under canopy a faulty plan still leads");

        v = Make(Near(180, 5000, 0, 0), above: 0);
        check(v.Status == "READY" && v.Big1.EndsWith("km") && v.Big2.EndsWith("°T") && v.Lines.SequenceEqual(new[] { "Exit 20,000 ft", "Run in 090°T" }), "jump: on the ground: " + Text(v));

        v = Make(At(-300, 0, speed: 0));
        check(v.Status == "GO" && v.Tone == JumpTone.Go && v.Lines.SequenceEqual(new[] { "In reach", "Hold 090°T under canopy" }) && v.Big1 == null, "jump: a helicopter hovering high, with the landing point in reach, is GO: " + Text(v));
        check(Make(At(-300, 0, speed: 0), above: 0).Status == "READY", "jump: on the ground in the same place is not");
        check(Make(At(-300, 0, speed: 0), above: double.NaN).Status == "READY", "jump: nor with the height unknown");
        check(Make(At(-4000, 0, speed: 0)).Status == "READY", "jump: nor hovering out of reach");

        v = Make(At(8000, 120));
        check(v.Status == "RUN IN" && v.Tone == JumpTone.Neutral && v.Big1 == "8.00 km" && v.Big2 == "1:40", "jump: run in, distance and countdown: " + Text(v));
        check(Aside(v.Lines[0], 120, "right") && v.Lines.Skip(1).SequenceEqual(new[] { "Track 090°, want 090°", "20,000 / 20,000 ft" }), "jump: the line is to the right: " + Text(v));
        check(Make(At(15000, 0)).Big1 == "15.0 km", "jump: one decimal from 10 km up");
        v = Make(At(4000, -200));
        check(v.Big2 == "50 s" && Aside(v.Lines[0], 200, "left"), "jump: seconds under 100, the line to the left: " + Text(v));
        v = Make(At(2000, 30));
        check(v.Status == "STAND BY" && v.Tone == JumpTone.Wait && v.Big2 == "25 s" && v.Lines[0] == "On line", "jump: stand by at 30 s: " + Text(v));

        foreach (bool haho in new[] { false, true })
            foreach (double off in new[] { 100.0, -100.0, 0 })
            {
                var i = Input(haho);
                v = Make(At(0, off, i: i), i: i);
                check(v.Status == "GO" && v.Tone == JumpTone.Go, $"jump: {(haho ? "HAHO" : "HALO")}, {off} m off the line at the release point is GO: " + Text(v));
            }
        v = Make(At(30, 0));
        check(v.Status == "GO" && v.Lines[0] == "At the release point" && v.Big1 == null && v.Big2 == null, "jump: half a second early is GO: " + Text(v));
        check(Make(At(100, 0)).Status == "STAND BY", "jump: more than that is not");
        v = Make(At(-300, 0));
        check(v.Status == "GO" && v.Lines[0] == "Past by 300 m" && v.Lines[1] == "Hold 090°T under canopy", "jump: past it and still in reach: " + Text(v));
        v = Make(At(-4000, 0));
        check(v.Status == "NO GO" && v.Tone == JumpTone.Bad && v.Lines[0] == "Go round" && v.Lines[1] == "Past by 4.00 km", "jump: past it and out of reach: " + Text(v));
        check(Make(At(0, 0), above: 500).Status != "GO", "jump: no GO far below the planned height");
        v = Make(At(8000, 0, 270));
        check(v.Status == "TO RELEASE" && v.Big1 == "8.00 km" && v.Big2 == "090°T", "jump: flying away from it: " + Text(v));
        check(Make(At(-4000, 0, 270)).Status == "TO RELEASE", "jump: the wrong way and out of reach is neither GO nor NO GO");
        check(Make(At(-500, 0, 270)).Status == "GO", "jump: the wrong way but truly in reach is GO");
        check(Make(At(0, 0, 270)).Status == "TO RELEASE", "jump: the wrong way at the release point, with nothing in hand, is not");
        check(Make(At(3000, 0, 140)).Status == "TO RELEASE", "jump: across the run-in there is no countdown");

        v = Make(Near(270, 1000), JumpState.Falling, 2000);
        check(v.Status == "FREEFALL" && v.Big1 == "6,562 ft" && v.Big2 == null && v.Lines.Single() == "Open at 2,999 ft" && v.Target?.Lat == lzLat, "jump: falling: " + Text(v));
        check(Make(Near(270, 1000), JumpState.Falling, 970).Status == "OPEN NOW" && Make(Near(270, 1000), JumpState.Falling, 1000).Status == "FREEFALL", "jump: OPEN NOW just above the opening height");
        check(Make(Near(270, 1000), JumpState.Falling, double.NaN).Status == "FREEFALL", "jump: falling, height unknown");

        v = Make(Near(270, 900), JumpState.Canopy, 600);
        check(v.Status == "HOLD 090°T" && v.Tone == JumpTone.Go && v.Big1 == "0.90 km" && v.Big2 == "+369 ft", "jump: under canopy: " + Text(v));
        check(v.Lines.SequenceEqual(new[] { "Makes it", "To LZ · 1,969 ft", "Wind from 270°T 6 kt" }), "jump: and its lines: " + Text(v));
        v = Make(Near(90, 800), JumpState.Canopy, 600);
        check(v.Tone == JumpTone.Bad && v.Big2.StartsWith("-") && v.Lines[0].StartsWith("SHORT by ") && v.Short, "jump: short: " + Text(v));
        v = Make(Near(90, 800), JumpState.Canopy, double.NaN);
        check(v.Status == "HOLD 270°T" && v.Big1 == "0.80 km" && v.Big2 == null && v.Lines[0] == "Height unknown", "jump: height unknown: " + Text(v));
        var windy = Input(); windy.WindSpeed = 8;
        v = Make(Near(90, 800), JumpState.Canopy, 600, windy);
        check(v.Status == "WIND TOO STRONG" && v.Tone == JumpTone.Bad, "jump: wind too strong: " + Text(v));
        v = Make(Near(90, 30), JumpState.Canopy, 80);
        check(v.Status == "LAND INTO WIND" && v.Big1 == "270°T", "jump: at the landing point: " + Text(v));

        var turned = Input();
        GeoMath.Destination(lzLat, lzLon, 270, 800, out double tLat, out double tLon);
        turned.Turns.Add(new GeoPoint(tLat, tLon));
        next = 0;
        v = Make(Near(270, 1500), JumpState.Canopy, 900, turned);
        check(next == 0 && v.Lines[1].StartsWith("To turn 1 ·") && v.Fit.Count == 2, "jump: leads to the turn point first: " + Text(v));
        v = Make(Near(270, 850), JumpState.Canopy, 700, turned);
        check(next == 1 && v.Lines[1].StartsWith("To LZ") && v.Target?.Lat == lzLat, "jump: within 100 m of it, on to the next: " + Text(v));

        Bearings.UseMils = true;
        try
        {
            next = 0;
            v = Make(Near(270, 900), JumpState.Canopy, 600);
            check(v.Status == "HOLD 1600 mils T" && Make(At(8000, 0)).Lines[1] == "Track 1600, want 1600", "jump: in mils: " + Text(v));
        }
        finally { Bearings.UseMils = false; }
    }
}
