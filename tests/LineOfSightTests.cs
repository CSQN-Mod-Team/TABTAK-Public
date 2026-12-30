using System;
using ArmaTakMap;

/// <summary>Line of sight over terrain heights: what is seen, what is in the way, and what can't be told.</summary>
static class LineOfSightTests
{
    const double Lat = 32.45, Lon = 36.6;

    public static void Run(Action<bool, string> check)
    {
        GeoMath.Destination(Lat, Lon, 90, 2000, out double lat2, out double lon2);
        // Ground described by the distance east of the observer, in metres.
        Func<double, double, double> Ground(Func<double, double> at) => (la, lo) => at(GeoMath.Distance(la, Lon, la, lo) * Math.Sign(lo - Lon));
        LosResult Run(Func<double, double> at, double eye = 2, double target = 2, double fromAlt = double.NaN, double toAlt = double.NaN)
            => LineOfSight.Compute(Ground(at), new LosPoint(Lat, Lon, eye, fromAlt), new LosPoint(lat2, lon2, target, toAlt));

        var flat = Run(d => 100);
        check(flat.Verdict == LosVerdict.Visible && Math.Abs(flat.Distance - 2000) < 1 && flat.FromEye == 102 && flat.ToEye == 102, "line of sight: flat ground is seen across");
        check(flat.Seen.Length == flat.Ground.Length && Array.TrueForAll(flat.Seen, s => s), "line of sight: all of flat ground is seen");

        var hill = Run(d => d > 900 && d < 1100 ? 150 : 100);
        check(hill.Verdict == LosVerdict.Blocked && hill.BlockDistance > 890 && hill.BlockDistance < 920 && hill.BlockHeight == 150, "line of sight: a hill in the way blocks, at its near side: " + hill.BlockDistance);
        check(!hill.Seen[hill.Seen.Length * 3 / 4] && hill.Seen[hill.Seen.Length / 4], "line of sight: ground behind the hill is hidden, ground before it is seen");
        // From 2 m above 100 over a crest of 150 at about 905 m: at 2000 m the sight line is about 102 + 48/905*2000 = 208.
        check(hill.Needed > 100 && hill.Needed < 112, "line of sight: how much higher the far end must be: " + hill.Needed);
        var raised = Run(d => d > 900 && d < 1100 ? 150 : 100, target: 2 + hill.Needed + 0.5);
        check(raised.Verdict == LosVerdict.Visible, "line of sight: that much higher and it is seen");

        check(Run(d => d > 900 && d < 1100 ? 150 : 100, eye: 200).Verdict == LosVerdict.Visible, "line of sight: from high enough the hill is looked over");
        check(Run(d => d > 900 && d < 1100 ? 150 : 100, fromAlt: 400).FromEye == 402, "line of sight: an end that is in the air uses its own altitude");
        check(Run(d => 100, fromAlt: 101).FromEye == 102, "line of sight: an altitude about at ground level is taken as standing on it");
        check(Run(d => d < 1000 ? 200 - d / 10 : 100).Verdict == LosVerdict.Visible, "line of sight: looking down a slope");

        var gap = Run(d => d > 900 && d < 1100 ? double.NaN : 100);
        check(gap.Verdict == LosVerdict.Unknown, "line of sight: a gap in the heights is never called visible");
        check(Run(d => d > 400 && d < 500 ? 150 : d > 900 && d < 1100 ? double.NaN : 100).Verdict == LosVerdict.Blocked, "line of sight: a known hill blocks whatever the gap holds");
        check(Run(d => d > 1900 ? double.NaN : 100).Verdict == LosVerdict.Unknown && double.IsNaN(Run(d => d > 1900 ? double.NaN : 100).ToEye), "line of sight: no height at an end, no answer");

        var near = LineOfSight.Compute((a, b) => 100, new LosPoint(Lat, Lon, 2), new LosPoint(Lat, Lon, 2));
        check(near.Verdict == LosVerdict.Visible && near.Distance == 0, "line of sight: both ends on one spot");
        check(LineOfSight.Samples(50000) <= 4001 && LineOfSight.Samples(2000) >= 200 && LineOfSight.Samples(0) >= 2, "line of sight: enough samples, never too many");
    }
}
