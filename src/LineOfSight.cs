using System;

namespace ArmaTakMap
{
    /// <summary>One end of a line of sight: a spot, how far above the ground it looks from (or is looked at), and the
    /// altitude reported for it, if any (metres above mean sea level).</summary>
    public struct LosPoint
    {
        public readonly double Lat, Lon, Above, Altitude;
        public LosPoint(double lat, double lon, double above, double altitude = double.NaN) { Lat = lat; Lon = lon; Above = above; Altitude = altitude; }
    }

    /// <summary>Unknown: the heights needed to say are not all there.</summary>
    public enum LosVerdict { Visible, Blocked, Unknown }

    /// <summary>What one look found. Heights are metres above mean sea level, distances metres from the first end.</summary>
    public class LosResult
    {
        public LosVerdict Verdict;
        public double Distance;
        /// <summary>Ground height at even steps from the first end to the second, NaN where not known.</summary>
        public double[] Ground;
        /// <summary>For each step, whether the ground there can be seen from the first end.</summary>
        public bool[] Seen;
        public double FromEye = double.NaN, ToEye = double.NaN;
        /// <summary>The first place the ground rises above the straight line between the ends, when blocked.</summary>
        public double BlockDistance = double.NaN, BlockHeight = double.NaN;
        /// <summary>How much higher the second end must be to be seen, when blocked.</summary>
        public double Needed = double.NaN;

        public double DistanceAt(int step) => Distance * step / (Ground.Length - 1);
    }

    /// <summary>
    /// Whether one spot can see another over the bare ground of the terrain heights. Buildings and trees are not in
    /// them. The earth is taken as flat, as it is in Arma.
    /// </summary>
    public static class LineOfSight
    {
        /// <summary>A reported altitude this far above the ground is believed (aircraft, a rooftop); nearer than that it
        /// is the ground itself, read a little differently.</summary>
        public const double AirborneMetres = 5;
        /// <summary>Longer lines than this are not worked out.</summary>
        public const double MaxMetres = 100000;

        /// <summary>How many heights to read along a line: one every 5 m, 4001 at most.</summary>
        public static int Samples(double metres) => (int)Math.Max(1, Math.Min(4000, Math.Ceiling(metres / 5))) + 1;

        public static LosResult Compute(Func<double, double, double> ground, LosPoint from, LosPoint to)
        {
            double distance = GeoMath.Distance(from.Lat, from.Lon, to.Lat, to.Lon);
            double bearing = GeoMath.Bearing(from.Lat, from.Lon, to.Lat, to.Lon);
            int n = Samples(distance);
            var r = new LosResult { Distance = distance, Ground = new double[n], Seen = new bool[n] };
            for (int i = 0; i < n; i++)
            {
                double lat = from.Lat, lon = from.Lon;
                if (i == n - 1) { lat = to.Lat; lon = to.Lon; }
                else if (i > 0) GeoMath.Destination(from.Lat, from.Lon, bearing, r.DistanceAt(i), out lat, out lon);
                r.Ground[i] = ground(lat, lon);
            }
            r.FromEye = Eye(from, r.Ground[0]);
            r.ToEye = Eye(to, r.Ground[n - 1]);

            bool gap = false;
            double steepest = double.NegativeInfinity;   // the highest look along the line so far
            r.Seen[0] = !double.IsNaN(r.Ground[0]);
            for (int i = 1; i < n && distance > 0; i++)
            {
                double g = r.Ground[i], d = r.DistanceAt(i);
                if (double.IsNaN(g)) { gap = true; continue; }
                double slope = (g - r.FromEye) / d;
                if (double.IsNaN(slope)) continue;
                r.Seen[i] = slope >= steepest - 1e-9;
                if (i == n - 1) break;
                if (slope > steepest) steepest = slope;
                if (double.IsNaN(r.BlockDistance) && g > r.FromEye + (r.ToEye - r.FromEye) * d / distance)
                { r.BlockDistance = d; r.BlockHeight = g; }
            }

            if (double.IsNaN(r.FromEye) || double.IsNaN(r.ToEye)) r.Verdict = LosVerdict.Unknown;
            else if (!double.IsNaN(r.BlockDistance))
            {
                r.Verdict = LosVerdict.Blocked;
                r.Needed = r.FromEye + steepest * distance - r.ToEye;
            }
            else r.Verdict = gap ? LosVerdict.Unknown : LosVerdict.Visible;
            return r;
        }

        /// <summary>The altitude looked from (or at): its own when it is in the air, else the ground plus its height.</summary>
        internal static double Eye(LosPoint p, double ground)
            => !double.IsNaN(p.Altitude) && !(p.Altitude <= ground + AirborneMetres) ? p.Altitude + p.Above : ground + p.Above;
    }
}
