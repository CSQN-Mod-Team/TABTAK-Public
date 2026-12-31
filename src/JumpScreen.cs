using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>What the game says the player is doing (the view field of the screen memory).</summary>
    public static class JumpState
    {
        public const int Map = 0, NotOut = 1, Falling = 2, Canopy = 3;
    }

    /// <summary>The colour of the status block.</summary>
    public enum JumpTone { Neutral, Wait, Go, Bad }

    /// <summary>What the jumpmaster screen says just now.</summary>
    public partial class JumpView
    {
        /// <summary>A short word or two, the largest thing on the screen.</summary>
        public string Status = "";
        public JumpTone Tone;
        /// <summary>The large figures, or null.</summary>
        public string Big1, Big2;
        /// <summary>Smaller lines, at most three.</summary>
        public readonly List<string> Lines = new List<string>();
        /// <summary>What the map draws of the jump: none without a landing point.</summary>
        public GeoPoint? Lz;
        public List<GeoPoint> Turns = new List<GeoPoint>();
        public HaloPlan Plan;
        public GeoPoint? Target;
        public bool Short;
        /// <summary>How far the run-in line is drawn back from the release point, metres; 0 once out.</summary>
        public double ApproachFrom;
        /// <summary>What the map must show besides yourself.</summary>
        public readonly List<GeoPoint> Fit = new List<GeoPoint>();

        /// <summary>Changes when the picture would (your own movement aside).</summary>
        public string Signature
        {
            get
            {
                var s = new StringBuilder();
                s.Append(Status).Append('|').Append(Tone).Append('|').Append(Big1).Append('|').Append(Big2).Append('|').Append(string.Join("/", Lines));
                s.Append(FormattableString.Invariant($"|{Short}|{ApproachFrom:0}|{Turns.Count}"));
                foreach (var p in new[] { Lz, Plan?.Release, Target }.Concat(Fit.Cast<GeoPoint?>()))
                    if (p != null) s.Append(FormattableString.Invariant($"|{p.Value.Lat:0.00000} {p.Value.Lon:0.00000}"));
                return s.ToString();
            }
        }
    }

    /// <summary>The jumpmaster's arithmetic and words: from the plan and where you are to what the screen says.</summary>
    public static class JumpMaster
    {
        /// <summary>Faster than this over the ground and you are in an aircraft, m/s.</summary>
        const double Flying = 15;
        /// <summary>A track this close to the run-in is on the run, degrees.</summary>
        const double RunningIn = 45;
        const double StandBySeconds = 30;
        /// <summary>How far short GO still allows, metres of height: at the release point there is none in hand.</summary>
        const double ShortAllowed = 30;
        const double OnLine = 50, Approach = 20000, TurnReached = 100, Landing = 60, OpenMargin = 60;
        const double KnotsPerMs = 1.94384;

        /// <param name="input">The planned jump, or null when there is none.</param>
        /// <param name="me">Your own position, or null when there is none to be had.</param>
        /// <param name="above">Metres above the landing point; NaN when not known.</param>
        /// <param name="next">The turn point to fly to next, kept by the caller.</param>
        public static JumpView Make(HaloInput input, HaloPlan plan, CotEvent me, double above, int state, ref int next)
        {
            var v = new JumpView();
            if (input == null || plan == null)
            {
                v.Status = "NO JUMP PLANNED";
                v.Lines.Add("Plan it in HALO/HAHO");
                return v;
            }
            var lz = new GeoPoint(input.LzLat, input.LzLon);
            var points = input.Turns.Concat(new[] { lz }).ToList();
            next = Math.Max(0, Math.Min(next, points.Count - 1));
            v.Lz = lz; v.Turns = input.Turns; v.Plan = plan;
            if (me == null)
            {
                v.Status = "NO GPS"; v.Tone = JumpTone.Wait;
                if (plan.Problem == null) v.Fit.Add(plan.Release);
                v.Fit.Add(lz);
                return v;
            }
            // Once out, a fault in the plan no longer matters: you still want to reach the landing point.
            if (state == JumpState.NotOut)
            {
                if (plan.Problem != null)
                {
                    v.Status = "NO PLAN"; v.Tone = JumpTone.Bad;
                    v.Lines.Add(plan.Problem);
                    v.Fit.Add(lz);
                    return v;
                }
                NotOut(v, input, plan, me, above);
            }
            else if (state == JumpState.Falling) Falling(v, input, points, above, next);
            else Canopy(v, input, points, me, above, ref next);
            return v;
        }

        static void NotOut(JumpView v, HaloInput input, HaloPlan plan, CotEvent me, double above)
        {
            var release = plan.Release;
            v.ApproachFrom = Approach;
            v.Fit.Add(release);
            v.Fit.AddRange(input.Turns);
            v.Fit.Add(new GeoPoint(input.LzLat, input.LzLon));

            double distance = GeoMath.Distance(me.Lat, me.Lon, release.Lat, release.Lon);
            double bearing = GeoMath.Bearing(me.Lat, me.Lon, release.Lat, release.Lon);
            string Brg(double b) => Bearings.Format(b, me.Lat, me.Lon);
            void ToRelease(string status)
            {
                v.Status = status;
                v.Big1 = Km(distance);
                v.Big2 = Brg(bearing);
                v.Target = release;
            }

            double speed = double.IsNaN(me.Speed) ? 0 : me.Speed;
            if (speed < Flying)
            {
                // A helicopter hovering or creeping: high enough to open, with the landing point in reach from here.
                // Unknown height compares false, so nobody is told GO without it.
                if (above >= input.OpenAbove)
                {
                    var hover = Halo.Guide(input, me.Lat, me.Lon, input.OpenAbove, 0);
                    if (hover.CanHold && hover.Spare >= 0)
                    {
                        v.Status = "GO"; v.Tone = JumpTone.Go;
                        v.Lines.Add("In reach");
                        v.Lines.Add("Hold " + Brg(hover.Heading) + " under canopy");
                        return;
                    }
                }
                ToRelease("READY");
                v.Lines.Add("Exit " + Units.Ft(input.ExitAbove));
                v.Lines.Add("Run in " + Brg(plan.RunIn));
                return;
            }

            double off = double.IsNaN(me.Course) ? 180 : Math.Abs(Turn(me.Course - plan.RunIn));
            double closing = double.IsNaN(me.Course) ? 0 : speed * Math.Cos(off * Math.PI / 180);
            // Along the run-in: still to go to the release point, and how far the line is to the side.
            double angle = Turn(bearing - plan.RunIn) * Math.PI / 180;
            double along = distance * Math.Cos(angle), across = distance * Math.Sin(angle);
            bool running = off <= RunningIn;

            // From here, leaving now: the canopy open at the planned height, or lower if you are lower than that.
            double open = double.IsNaN(above) ? input.OpenAbove : Math.Min(above, input.OpenAbove);
            var guide = Halo.Guide(input, me.Lat, me.Lon, open, 0);
            // Half a second early counts. Flying away from the run-in, only a landing point truly in reach does.
            bool there = along <= 0.5 * Math.Max(0, closing);
            bool reach = guide.CanHold && guide.Spare >= (off > 90 ? 0 : -ShortAllowed);
            if (there && reach)
            {
                v.Status = "GO"; v.Tone = JumpTone.Go;
                v.Lines.Add(along > -20 ? "At the release point" : "Past by " + GeoMath.FormatDistance(-along));
                v.Lines.Add("Hold " + Brg(guide.Heading) + " under canopy");
            }
            else if (running && along <= 0)
            {
                v.Status = "NO GO"; v.Tone = JumpTone.Bad;
                v.Lines.Add("Go round");
                v.Lines.Add("Past by " + GeoMath.FormatDistance(-along));
            }
            else if (running)
            {
                int seconds = (int)Math.Round(along / closing);
                bool soon = along / closing <= StandBySeconds;
                v.Status = soon ? "STAND BY" : "RUN IN";
                v.Tone = soon ? JumpTone.Wait : JumpTone.Neutral;
                v.Big1 = Km(along);
                v.Big2 = seconds < 100 ? seconds + " s" : (seconds / 60) + ":" + (seconds % 60).ToString("00");
                v.Lines.Add(Math.Abs(across) <= OnLine ? "On line" : "Line " + GeoMath.FormatDistance(Math.Abs(across)) + (across > 0 ? " right" : " left"));
                v.Lines.Add("Track " + Bare(Brg(me.Course)) + ", want " + Bare(Brg(plan.RunIn)));
                if (!double.IsNaN(above)) v.Lines.Add(Heights(above, input.ExitAbove));
            }
            else
            {
                ToRelease("TO RELEASE");
                v.Lines.Add("Run in " + Brg(plan.RunIn));
                if (!double.IsNaN(above)) v.Lines.Add(Heights(above, input.ExitAbove));
            }
        }

        static void Falling(JumpView v, HaloInput input, List<GeoPoint> points, double above, int next)
        {
            Lead(v, points, next);
            bool open = above <= input.OpenAbove + OpenMargin;   // false when the height is unknown
            v.Status = open ? "OPEN NOW" : "FREEFALL";
            v.Tone = open ? JumpTone.Go : JumpTone.Neutral;
            if (double.IsNaN(above)) v.Lines.Add("Height unknown");
            else v.Big1 = Units.Ft(above);
            v.Lines.Add("Open at " + Units.Ft(input.OpenAbove));
        }

        static void Canopy(JumpView v, HaloInput input, List<GeoPoint> points, CotEvent me, double above, ref int next)
        {
            while (next < points.Count - 1 && GeoMath.Distance(me.Lat, me.Lon, points[next].Lat, points[next].Lon) < TurnReached) next++;
            Lead(v, points, next);
            var guide = Halo.Guide(input, me.Lat, me.Lon, above, next);
            bool last = next == points.Count - 1, known = !double.IsNaN(above);
            string Brg(double b) => Bearings.Format(b, me.Lat, me.Lon);
            string to = last ? "To LZ" : "To turn " + (next + 1);   // as the map labels them; short enough for one line
            string wind = input.WindSpeed * KnotsPerMs < 0.5 ? "No wind" : "Wind from " + Brg(input.WindFrom) + " "
                + (input.WindSpeed * KnotsPerMs).ToString("0", CultureInfo.InvariantCulture) + " kt";

            if (last && guide.Distance < Landing)
            {
                v.Status = "LAND INTO WIND"; v.Tone = JumpTone.Wait;
                if (wind != "No wind") v.Big1 = Brg(input.WindFrom);
                v.Lines.Add(wind);
                v.Lines.Add(known ? to + " \u00b7 " + Units.Ft(above) : "Height unknown");
                return;
            }
            v.Big1 = Km(guide.Distance);
            if (!guide.CanHold)
            {
                v.Status = "WIND TOO STRONG"; v.Tone = JumpTone.Bad; v.Short = true;
                v.Lines.Add(to);
                v.Lines.Add(wind);
                return;
            }
            v.Status = "HOLD " + Brg(guide.Heading);
            if (!known)
            {
                v.Lines.Add("Height unknown");
                v.Lines.Add(to);
            }
            else
            {
                v.Short = guide.Spare < 0;
                v.Tone = v.Short ? JumpTone.Bad : JumpTone.Go;
                double feet = Math.Round(Units.Feet(guide.Spare));
                v.Big2 = feet.ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture) + " ft";
                v.Lines.Add(v.Short ? "SHORT by " + Units.Ft(-guide.Spare) : "Makes it");
                v.Lines.Add(to + " \u00b7 " + Units.Ft(above));
            }
            v.Lines.Add(wind);
        }

        /// <summary>The map leads to the next point, with the landing point in view.</summary>
        static void Lead(JumpView v, List<GeoPoint> points, int next)
        {
            v.Target = points[next];
            v.Fit.Add(points[next]);
            if (next < points.Count - 1) v.Fit.Add(points[points.Count - 1]);
        }

        /// <summary>A distance to a point of the jump, in kilometres however short (offsets from the line stay in metres).</summary>
        static string Km(double metres) => (metres / 1000).ToString(metres < 9995 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + " km";

        static string Heights(double above, double exit) => Units.Feet(above).ToString("#,0", CultureInfo.InvariantCulture) + " / " + Units.Ft(exit);

        /// <summary>A shown bearing without its T or M, for a line that holds two.</summary>
        static string Bare(string bearing) => bearing.Replace(" mils T", "").Replace(" mils M", "").TrimEnd('T', 'M');

        /// <summary>An angle as -180..180.</summary>
        static double Turn(double degrees) => ((degrees % 360) + 540) % 360 - 180;
    }
}
