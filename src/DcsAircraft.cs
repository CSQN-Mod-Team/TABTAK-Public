using System;
using System.Collections.Generic;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.51: aircraft flown by people in DCS World. One jet can reach TABTAK twice under one uid ("DCS-&lt;unit&gt;"):
    /// its own report, through the TAK Server, and the stand-in aircraft ArmaTAK flies for it in the Arma mission. This
    /// keeps the last of each and says which one the map shows, so that the jet is there once and stays when one of
    /// the two stops.
    /// </summary>
    class DcsReports
    {
        /// <summary>The jet's own report comes every second. Past this it has stopped, and the stand-in takes over.</summary>
        public static readonly TimeSpan OwnFresh = TimeSpan.FromSeconds(6);

        public class Report
        {
            public CotEvent Event;
            public DateTime At, Expires;
            public bool FromServer;
        }

        public Report Own, StandIn;

        public void Add(CotEvent ev, DateTime now, TimeSpan life, bool fromServer)
        {
            var r = new Report { Event = ev, At = now, Expires = now + life, FromServer = fromServer };
            if (ev.FromDcs) Own = r; else StandIn = r;
        }

        /// <summary>A delete ends only what came the same way: a jet's TAK Server link closing doesn't take away its stand-in.</summary>
        public void Drop(bool fromServer)
        {
            if (Own?.FromServer == fromServer) Own = null;
            if (StandIn?.FromServer == fromServer) StandIn = null;
        }

        /// <summary>
        /// The report to show, or null when both are gone. The jet's own is the newer and finer one, so it wins while
        /// it keeps coming. Not when the two are far apart: then ArmaTAK has put the jet somewhere else on purpose
        /// (another map in Arma than in DCS), and the place in the mission is the one that counts.
        /// </summary>
        public Report Choose(DateTime now)
        {
            var own = Own != null && Own.Expires >= now ? Own : null;
            var standIn = StandIn != null && StandIn.Expires >= now ? StandIn : null;
            if (own == null || standIn == null) return own ?? standIn;
            return now - own.At <= OwnFresh && Near(own.Event, standIn.Event) ? own : standIn;
        }

        static bool Near(CotEvent a, CotEvent b)
        {
            double speed = double.IsNaN(a.Speed) ? 0 : Math.Min(Math.Abs(a.Speed), 1000);
            return GeoMath.Distance(a.Lat, a.Lon, b.Lat, b.Lon) <= 2000 + speed * 10;   // the stand-in runs some seconds behind
        }

        /// <summary>The chosen event, with the chat address and video of the other one when it has none itself.</summary>
        public CotEvent Merged(Report chosen)
        {
            var ev = chosen.Event;
            var other = (chosen == Own ? StandIn : Own)?.Event;
            bool endpoint = string.IsNullOrEmpty(ev.Endpoint) && !string.IsNullOrEmpty(other?.Endpoint), video = other?.Video != null && (ev.Video == null || (ev.Video.Login.Length == 0 && other.Video.Login.Length > 0 && ev.Video.Url == other.Video.Url));
            if (!endpoint && !video) return ev;
            ev = ev.Copy();
            if (endpoint) ev.Endpoint = other.Endpoint;
            if (video) ev.Video = other.Video;
            return ev;
        }
    }

    /// <summary>
    /// v0.9.51: moves DCS aircraft on the map between their reports. A jet covers 250 m in the second between two
    /// reports and most of a kilometre between two of its stand-in's, so without this it jumps. Between reports it
    /// flies on along its course and speed, for 5 seconds at most; a new report is steered to over a second, not
    /// jumped to. Only what the map draws: the store, the details and what is sent keep the reported position.
    /// </summary>
    public class DcsMotion
    {
        public const double MaxAhead = 5, BlendSeconds = 1;
        /// <summary>Further off than this (metres) the jet did not fly there: it was moved, so it is drawn there at once.</summary>
        public const double MaxBlend = 3000;

        class State
        {
            public double Lat, Lon, Course, Speed;   // the last report
            public DateTime PosAt;                   // when that position first arrived
            public double ErrLat, ErrLon;            // where it was drawn, less where that report puts it
            public DateTime ErrAt;
        }

        readonly Dictionary<string, State> _jets = new Dictionary<string, State>();

        /// <summary>The snapshot with each DCS aircraft where it is about now. Everything else is passed on as it is.</summary>
        public List<Track> Place(List<Track> tracks, DateTime now)
        {
            HashSet<string> seen = null;
            foreach (var t in tracks)
            {
                if (!t.Event.IsDcsAircraft || (t.Event.Lat == 0 && t.Event.Lon == 0)) continue;   // 0,0: no position
                (seen ?? (seen = new HashSet<string>())).Add(t.Event.Uid);
                var p = Where(t, now);
                var e = t.Event.Copy();
                e.Lat = p.Lat; e.Lon = p.Lon;
                t.Event = e;   // the snapshot's own copy of the track
                if (t.Trail.Count > 0) t.Trail.Add(p);
            }
            if (_jets.Count > (seen?.Count ?? 0))
                foreach (var k in _jets.Keys.Where(k => seen == null || !seen.Contains(k)).ToList()) _jets.Remove(k);
            return tracks;
        }

        GeoPoint Where(Track t, DateTime now)
        {
            var e = t.Event;
            if (!_jets.TryGetValue(e.Uid, out var s))
                _jets[e.Uid] = s = new State { Lat = e.Lat, Lon = e.Lon, Course = e.Course, Speed = e.Speed, PosAt = t.ReceivedUtc, ErrAt = DateTime.MinValue };
            else if (s.Lat != e.Lat || s.Lon != e.Lon || !s.Course.Equals(e.Course) || !s.Speed.Equals(e.Speed))
            {
                var was = At(s, now);
                // A report that repeats the position is not a new fix: the clock runs on from the first one.
                if (s.Lat != e.Lat || s.Lon != e.Lon) s.PosAt = t.ReceivedUtc;
                s.Lat = e.Lat; s.Lon = e.Lon; s.Course = e.Course; s.Speed = e.Speed;
                s.ErrAt = DateTime.MinValue;
                var put = At(s, now);
                if (GeoMath.Distance(was.Lat, was.Lon, put.Lat, put.Lon) <= MaxBlend)
                {
                    s.ErrLat = was.Lat - put.Lat; s.ErrLon = was.Lon - put.Lon; s.ErrAt = now;
                }
            }
            return At(s, now);
        }

        static GeoPoint At(State s, DateTime now)
        {
            double lat = s.Lat, lon = s.Lon;
            if (s.Speed > 1 && s.Speed < 2000 && !double.IsNaN(s.Course))
            {
                double m = s.Speed * Math.Max(0, Math.Min(MaxAhead, (now - s.PosAt).TotalSeconds)), c = s.Course * Math.PI / 180;
                double la = lat + m * Math.Cos(c) / 111320, lo = lon + m * Math.Sin(c) / (111320 * Math.Max(0.01, Math.Cos(lat * Math.PI / 180)));
                if (CotParser.OnEarth(la, lo)) { lat = la; lon = lo; }
            }
            double left = s.ErrAt == DateTime.MinValue ? 0 : 1 - (now - s.ErrAt).TotalSeconds / BlendSeconds;
            if (left > 0) { left = Math.Min(1, left); lat += s.ErrLat * left; lon += s.ErrLon * left; }
            return new GeoPoint(lat, lon);
        }
    }
}
