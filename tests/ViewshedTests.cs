using System;
using ArmaTakMap;

/// <summary>Viewshed over made-up ground: what is shaded, what is left dark, and what can't be told.</summary>
static class ViewshedTests
{
    const double Lat = 32.45, Lon = 36.6;

    public static void Run(Action<bool, string> check)
    {
        // Ground described by the distance east of the observer, in metres.
        Func<double, double, double> Ground(Func<double, double> at) => (la, lo) => at(GeoMath.Distance(la, Lon, la, lo) * Math.Sign(lo - Lon));
        ViewshedResult Run(Func<double, double> at, double eye = 2, double target = 2, double range = 1000, double alt = double.NaN)
            => Viewshed.Compute(Ground(at), new LosPoint(Lat, Lon, eye, alt), target, range);
        byte Look(ViewshedResult r, double metres, double bearing)
        {
            GeoMath.Destination(Lat, Lon, bearing, metres, out double la, out double lo);
            return r.Sample(la, lo);
        }

        var flat = Run(d => 100);
        check(flat.SeenShare == 1 && flat.Eye == 102 && flat.Size % 2 == 1, "viewshed: flat ground is all seen");
        check(Look(flat, 990, 0) == ViewshedResult.Seen && Look(flat, 990, 225) == ViewshedResult.Seen, "viewshed: out to the range in every direction");
        check(Look(flat, 1100, 90) == ViewshedResult.Outside && flat.At(0, 0) == ViewshedResult.Outside, "viewshed: nothing past the range, and it is a circle");
        int holes = 0;
        for (int row = 0; row < flat.Size; row++)
            for (int c = 0; c < flat.Size; c++)
                if (flat.At(c, row) == ViewshedResult.Outside
                    && Math.Sqrt(Math.Pow(c - flat.Size / 2, 2) + Math.Pow(row - flat.Size / 2, 2)) * flat.CellMetres < flat.Range - flat.CellMetres) holes++;
        check(holes == 0, "viewshed: no cell inside the range is missed by the rays: " + holes);

        // A wall of ground 50 m high, 400 to 450 m east.
        var wall = Run(d => d > 400 && d < 450 ? 150 : 100);
        check(Look(wall, 300, 90) == ViewshedResult.Seen && Look(wall, 404, 90) == ViewshedResult.Seen, "viewshed: ground before a ridge and its near face are seen");
        check(Look(wall, 700, 90) == ViewshedResult.Hidden && Look(wall, 990, 80) == ViewshedResult.Hidden, "viewshed: ground behind the ridge is hidden");
        check(Look(wall, 700, 270) == ViewshedResult.Seen && Look(wall, 700, 0) == ViewshedResult.Seen, "viewshed: the other ways are not affected");
        check(Look(Run(d => d > 400 && d < 450 ? 150 : 100, eye: 300), 900, 90) == ViewshedResult.Seen, "viewshed: from high enough the ridge is looked over");
        check(Look(Run(d => d > 400 && d < 450 ? 150 : 100, alt: 500), 900, 90) == ViewshedResult.Seen, "viewshed: something in the air looks from its own altitude");
        check(Look(Run(d => d > 400 && d < 450 ? 150 : 100, target: 200), 700, 90) == ViewshedResult.Seen, "viewshed: something tall enough shows over the ridge");

        var gap = Run(d => d > 400 && d < 450 ? double.NaN : 100);
        check(Look(gap, 300, 90) == ViewshedResult.Seen && Look(gap, 420, 90) == ViewshedResult.Unknown && Look(gap, 700, 90) == ViewshedResult.Unknown,
            "viewshed: a gap in the heights, and what is behind it, is not called seen");
        var nothing = Run(d => double.NaN);
        check(double.IsNaN(nothing.Eye) && Look(nothing, 500, 90) == ViewshedResult.Unknown && nothing.SeenShare == 0, "viewshed: no heights, no answer");

        var far = Run(d => 100, range: 20000);
        check(far.Size == Viewshed.MaxHalf * 2 + 1 && far.CellMetres == 50 && far.SeenShare == 1, "viewshed: a long range has bigger cells, never more of them");
    }
}
