using System;
using System.Collections.Generic;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>What a jump is planned from. Heights are metres above the landing point, speeds m/s, bearings degrees true.</summary>
    public class HaloInput
    {
        public double LzLat, LzLon;
        public double ExitAbove, OpenAbove;
        /// <summary>The canopy's own forward speed and sink rate.</summary>
        public double Speed = 5, Sink = 3;
        /// <summary>The wind, and where it blows FROM.</summary>
        public double WindSpeed, WindFrom;
        /// <summary>The way the first leg goes over the ground, or null for straight downwind.</summary>
        public double? RunIn;
        /// <summary>Turn points between the release point and the landing point, in the order flown.</summary>
        public List<GeoPoint> Turns = new List<GeoPoint>();
        /// <summary>Height kept in hand to line up and land.</summary>
        public double Pattern = 150;
    }

    public class HaloLeg
    {
        public GeoPoint From, To;
        public double Track, Heading, GroundSpeed, Distance, Seconds;
    }

    public class HaloPlan
    {
        /// <summary>Why there is no plan, or null.</summary>
        public string Problem;
        public GeoPoint Release;
        public double RunIn, CanopySeconds;
        public readonly List<HaloLeg> Legs = new List<HaloLeg>();
    }

    /// <summary>Where to go and whether the height will do, from where the jumper is now.</summary>
    public class HaloGuide
    {
        /// <summary>The bearing over the ground to the next point, and the heading that holds it in this wind.</summary>
        public double Track, Heading, Distance;
        /// <summary>Height over what the rest of the way and the pattern need; negative when short.</summary>
        public double Spare;
        public bool CanHold;
    }

    /// <summary>
    /// HALO and HAHO arithmetic. Under canopy the jumper moves at the canopy's own speed plus the wind; freefall is
    /// taken as falling straight down. So the release point is the landing point, back by as far as the canopy and
    /// the wind carry you in the time the opening height gives.
    /// </summary>
    public static class Halo
    {
        const double MinGroundSpeed = 0.5;

        /// <summary>The heading to hold to go along a track, and the speed over the ground; false when the wind wins.</summary>
        public static bool Triangle(double track, double speed, double windSpeed, double windFrom, out double heading, out double groundSpeed)
        {
            double to = (windFrom + 180 - track) * Math.PI / 180;
            double along = windSpeed * Math.Cos(to), across = windSpeed * Math.Sin(to);
            heading = track; groundSpeed = 0;
            if (!(speed > 0) || Math.Abs(across) >= speed) return false;
            double correction = -Math.Asin(across / speed);
            heading = (track + correction * 180 / Math.PI + 360) % 360;
            groundSpeed = speed * Math.Cos(correction) + along;
            return groundSpeed > MinGroundSpeed;
        }

        static HaloLeg Leg(HaloInput i, GeoPoint from, GeoPoint to)
        {
            double track = GeoMath.Bearing(from.Lat, from.Lon, to.Lat, to.Lon), distance = GeoMath.Distance(from.Lat, from.Lon, to.Lat, to.Lon);
            if (!Triangle(track, i.Speed, i.WindSpeed, i.WindFrom, out double heading, out double gs)) return null;
            return new HaloLeg { From = from, To = to, Track = track, Heading = heading, GroundSpeed = gs, Distance = distance, Seconds = distance / gs };
        }

        public static HaloPlan Plan(HaloInput i)
        {
            var plan = new HaloPlan { RunIn = ((i.RunIn ?? i.WindFrom + 180) % 360 + 360) % 360 };
            if (i.OpenAbove > i.ExitAbove) { plan.Problem = "The canopy opens above the exit height."; return plan; }
            if (i.OpenAbove <= i.Pattern + 50) { plan.Problem = "Open higher: there is no height left to fly the canopy."; return plan; }
            if (!(i.Sink > 0) || !(i.Speed > 0)) { plan.Problem = "The canopy needs a forward speed and a sink rate."; return plan; }
            plan.CanopySeconds = (i.OpenAbove - i.Pattern) / i.Sink;

            var lz = new GeoPoint(i.LzLat, i.LzLon);
            var points = i.Turns.Concat(new[] { lz }).ToList();
            var later = new List<HaloLeg>();
            for (int n = 1; n < points.Count; n++)
            {
                var leg = Leg(i, points[n - 1], points[n]);
                if (leg == null) { plan.Problem = $"The wind is too strong for the leg after turn point {n}."; return plan; }
                later.Add(leg);
            }
            double left = plan.CanopySeconds - later.Sum(l => l.Seconds);
            if (left < 0) { plan.Problem = "Too far for this height: open higher or bring the turn points closer to the landing point."; return plan; }
            if (!Triangle(plan.RunIn, i.Speed, i.WindSpeed, i.WindFrom, out double first, out double speed))
            { plan.Problem = "The wind is too strong to fly the run-in direction."; return plan; }

            double metres = speed * left;
            GeoMath.Destination(points[0].Lat, points[0].Lon, (plan.RunIn + 180) % 360, metres, out double lat, out double lon);
            plan.Release = new GeoPoint(lat, lon);
            plan.Legs.Add(new HaloLeg { From = plan.Release, To = points[0], Track = plan.RunIn, Heading = first, GroundSpeed = speed, Distance = metres, Seconds = left });
            plan.Legs.AddRange(later);
            return plan;
        }

        /// <summary>From here and this high above the landing point, on to turn point number <paramref name="next"/> and then the rest.</summary>
        public static HaloGuide Guide(HaloInput i, double lat, double lon, double above, int next)
        {
            var points = i.Turns.Concat(new[] { new GeoPoint(i.LzLat, i.LzLon) }).ToList();
            next = Math.Max(0, Math.Min(next, points.Count - 1));
            var target = points[next];
            var guide = new HaloGuide
            {
                Track = GeoMath.Bearing(lat, lon, target.Lat, target.Lon),
                Distance = GeoMath.Distance(lat, lon, target.Lat, target.Lon),
            };
            guide.CanHold = Triangle(guide.Track, i.Speed, i.WindSpeed, i.WindFrom, out guide.Heading, out double gs);
            double seconds = guide.CanHold ? guide.Distance / gs : double.PositiveInfinity;
            for (int n = next + 1; n < points.Count; n++)
            {
                var leg = Leg(i, points[n - 1], points[n]);
                if (leg == null) { guide.CanHold = false; seconds = double.PositiveInfinity; break; }
                seconds += leg.Seconds;
            }
            guide.Spare = above - i.Pattern - seconds * i.Sink;
            return guide;
        }
    }
}
