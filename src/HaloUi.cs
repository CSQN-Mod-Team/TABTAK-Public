using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// The HALO/HAHO planner: pick the landing point, set the heights and the wind, and it shows the release point
    /// and the headings to hold. Guide me then follows your own position down. All on this map only, unless you send
    /// the plan as a route.
    /// </summary>
    public partial class MainForm
    {
        GeoPoint? _haloLz;
        readonly List<GeoPoint> _haloTurns = new List<GeoPoint>();
        bool _haloHaho = true;
        /// <summary>Feet above the landing point; the HAHO canopy opens just under the exit.</summary>
        double _haloExitFt = 20000, _haloOpenFt = 3000;
        const double HahoDropFt = 650;
        /// <summary>Glide 1.5 to 1, a little under the 1.66 measured in Arma (5 m/s forward, 3 sink), for height in hand.
        /// Sink is as measured, so the time under canopy and the wind drift stay right.</summary>
        double _haloSpeed = 4.5, _haloSink = 3;
        /// <summary>A wind typed in, or null to use the one ArmaTAK reports.</summary>
        double? _haloWindSpeed, _haloWindFrom;
        double? _haloRunIn;
        /// <summary>The landing point's height above sea level, typed in; null to read it from the terrain heights.</summary>
        double? _haloLzFt;
        bool _haloGuiding, _haloJumped;
        double _haloPeak;
        int _haloNext;
        HaloPlan _haloPlan;

        bool HaloHasAutoWind => _store.Self?.Event is CotEvent me && !double.IsNaN(me.WindSpeed) && !double.IsNaN(me.WindFrom);
        double HaloWindSpeed => _haloWindSpeed ?? (HaloHasAutoWind ? _store.Self.Event.WindSpeed : 0);
        double HaloWindFrom => _haloWindFrom ?? (HaloHasAutoWind ? _store.Self.Event.WindFrom : 0);

        double HaloExitM => _haloExitFt / Units.FeetPerMetre;
        double HaloOpenM => (_haloHaho ? _haloExitFt - HahoDropFt : _haloOpenFt) / Units.FeetPerMetre;

        /// <summary>The landing point's height above sea level in metres: typed in, else from the terrain heights, else NaN.</summary>
        double HaloLzHeight()
        {
            if (_haloLzFt != null) return _haloLzFt.Value / Units.FeetPerMetre;
            if (_haloLz == null) return double.NaN;
            return _map.Elevation?.Sample(_haloLz.Value.Lat, _haloLz.Value.Lon) ?? double.NaN;
        }

        HaloInput HaloNow() => new HaloInput
        {
            LzLat = _haloLz.Value.Lat, LzLon = _haloLz.Value.Lon,
            ExitAbove = HaloExitM, OpenAbove = HaloOpenM,
            Speed = _haloSpeed, Sink = _haloSink,
            WindSpeed = HaloWindSpeed, WindFrom = HaloWindFrom,
            RunIn = _haloRunIn,
            Turns = _haloTurns.ToList(),
        };

        void ToggleHalo()
        {
            if (_page == "halo") { _map.PlaceAt = null; ClosePanel(); return; }
            ShowPage("halo");
            HaloTick();
            if (_haloLz == null) HaloPickLz();
        }

        void HaloPick(string hint, Action<GeoPoint> picked)
        {
            _map.Drawing = null;
            _map.PlaceHint = hint;
            _map.PlaceAt = (lat, lon) => { picked(new GeoPoint(lat, lon)); HaloTick(); ShowPage("halo"); };
            _map.Invalidate();
        }

        void HaloPickLz() => HaloPick("HALO/HAHO: tap where you want to land.", p => { _haloLz = p; _haloLzFt = null; _haloNext = 0; });

        void ClearHalo()
        {
            _haloLz = null; _haloTurns.Clear(); _haloPlan = null; _haloGuiding = false; _haloRunIn = null; _haloLzFt = null;
            _map.PlaceAt = null;
            _map.Halo = null;
            ClosePanel();
        }

        void HaloGuideMe(bool on)
        {
            _haloGuiding = on;
            _haloJumped = false; _haloPeak = double.MinValue; _haloNext = 0;
        }

        /// <summary>On the 250 ms timer and after every change: plan again, and follow the jumper down.</summary>
        void HaloTick()
        {
            if (_haloLz == null) { _map.Halo = null; return; }
            var input = HaloNow();
            var plan = _haloPlan = Halo.Plan(input);
            var view = new HaloView { Lz = _haloLz.Value, Turns = input.Turns, Plan = plan };
            if (_haloGuiding) HaloFollow(input, plan, view);
            var was = _map.Halo;
            _map.Halo = view;
            if (was == null || was.Signature != view.Signature) _map.Invalidate();
        }

        void HaloFollow(HaloInput input, HaloPlan plan, HaloView view)
        {
            var me = _store.Self?.Event;
            double ground = HaloLzHeight();
            if (me == null) { view.Guide = "no own position"; return; }
            if (double.IsNaN(me.Hae) || double.IsNaN(ground)) { view.Guide = "height unknown: set the landing point's height"; return; }
            double above = Geoid.MslFromHae(me.Hae, me.Lat, me.Lon) - ground;
            _haloPeak = Math.Max(_haloPeak, above);
            if (_haloPeak - above > 60) _haloJumped = true;

            if (!_haloJumped)
            {
                if (plan.Problem != null) { view.Guide = plan.Problem; return; }
                double d = GeoMath.Distance(me.Lat, me.Lon, plan.Release.Lat, plan.Release.Lon);
                double b = GeoMath.Bearing(me.Lat, me.Lon, plan.Release.Lat, plan.Release.Lon);
                view.Guide = $"Release point {Bearings.Format(b, me.Lat, me.Lon)}  {GeoMath.FormatDistance(d)}  ·  you are at {Units.Ft(above)}, exit at {_haloExitFt:#,0} ft";
                view.Target = plan.Release;
                return;
            }
            if (above > input.OpenAbove + 60)
            {
                view.Guide = $"Freefall: open at {Units.Ft(input.OpenAbove)} above the landing point, now {Units.Ft(above)}";
                return;
            }
            var points = input.Turns.Concat(new[] { _haloLz.Value }).ToList();
            while (_haloNext < points.Count - 1 && GeoMath.Distance(me.Lat, me.Lon, points[_haloNext].Lat, points[_haloNext].Lon) < 100) _haloNext++;
            var guide = Halo.Guide(input, me.Lat, me.Lon, above, _haloNext);
            string to = _haloNext < points.Count - 1 ? "turn point " + (_haloNext + 1) : "landing point";
            view.Target = points[Math.Min(_haloNext, points.Count - 1)];
            if (guide.Distance < 60 && _haloNext == points.Count - 1) { view.Guide = $"Over the landing point at {Units.Ft(above)}: land into wind, {Bearings.Format(input.WindFrom, me.Lat, me.Lon)}"; return; }
            if (!guide.CanHold) { view.Guide = $"The wind is too strong to reach the {to}"; view.Short = true; return; }
            view.Short = guide.Spare < 0;
            view.Guide = $"Hold {Bearings.Format(guide.Heading, me.Lat, me.Lon)} to the {to}  ·  {GeoMath.FormatDistance(guide.Distance)}  ·  "
                + (guide.Spare < 0 ? $"SHORT by {Units.Ft(-guide.Spare)}" : $"{Units.Ft(guide.Spare)} to spare");
        }

        void HaloSendRoute()
        {
            if (_haloPlan == null || _haloPlan.Problem != null || _haloPlan.Legs.Count == 0) return;
            var shape = new ShapeTool { Kind = ShapeTool.RouteKind, Argb = unchecked((int)0xFF00B0FF) };
            shape.Pts.Add(_haloPlan.Release);
            foreach (var leg in _haloPlan.Legs) shape.Pts.Add(leg.To);
            var ev = shape.Build(null);
            if (ev == null) return;
            int n = 1;
            while (MyMarkers.Any(m => m.Callsign == "Jump " + n)) n++;
            ev.Uid = "TABTAK-rt-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            ev.Callsign = "Jump " + n;
            ev.Remarks = PlacedByRemark;
            ev.PointNames.Clear();
            ev.PointNames.Add("Release");
            for (int i = 0; i < _haloTurns.Count; i++) ev.PointNames.Add("Turn " + (i + 1));
            ev.PointNames.Add("LZ");
            PublishMarker(ev);
            Toast($"Sent {ev.Callsign} as a route.");
        }

        void BuildHaloPage()
        {
            Side.Title = "HALO/HAHO";
            void Redo() { HaloTick(); ShowPageNow("halo"); _map.Invalidate(); }
            var lz = _haloLz;
            var plan = _haloPlan;
            double atLat = lz?.Lat ?? 0, atLon = lz?.Lon ?? 0;
            string Brg(double b) => Bearings.Format(b, atLat, atLon);

            if (lz == null) Side.Text("Tap the map where you want to land.", Color.Gainsboro, 14);
            else if (plan?.Problem != null) Side.Text(plan.Problem, Color.Orange, 14);
            else if (plan != null)
            {
                var first = plan.Legs[0];
                double d = GeoMath.Distance(lz.Value.Lat, lz.Value.Lon, plan.Release.Lat, plan.Release.Lon);
                double b = GeoMath.Bearing(lz.Value.Lat, lz.Value.Lon, plan.Release.Lat, plan.Release.Lon);
                Side.Text($"Release point {Mgrs.FromLatLon(plan.Release.Lat, plan.Release.Lon)}", Color.White, 15);
                Side.Text($"{Brg(b)}, {GeoMath.FormatDistance(d)} from the landing point\nRun in {Brg(plan.RunIn)}{(_haloRunIn == null ? " (downwind)" : "")}, "
                    + $"then hold {Brg(first.Heading)} under canopy\n{plan.CanopySeconds / 60:0.0} min under canopy", Color.Gainsboro);
                for (int i = 1; i < plan.Legs.Count; i++)
                    Side.Text($"Turn {i}: hold {Brg(plan.Legs[i].Heading)} for {GeoMath.FormatDistance(plan.Legs[i].Distance)}", Color.Gainsboro);
                Side.Button("Show the release point", () => { _map.FollowSelf = false; _map.CenterOn(plan.Release.Lat, plan.Release.Lon); _map.Invalidate(); }, half: true);
                Side.Button("Send as a route", HaloSendRoute, half: true);
                Side.Button(_haloGuiding ? "Stop guiding" : "Guide me", () => { HaloGuideMe(!_haloGuiding); Redo(); }, !_haloGuiding);
            }

            Side.Heading("Landing point" + (lz == null ? "" : ": " + Mgrs.FromLatLon(lz.Value.Lat, lz.Value.Lon)));
            Side.Button("Pick on the map…", HaloPickLz, lz == null, half: true);
            Side.Button("My position", () =>
            {
                if (_store.Self?.Event is CotEvent me) { _haloLz = new GeoPoint(me.Lat, me.Lon); _haloLzFt = null; _haloNext = 0; }
                Redo();
            }, half: true);
            if (lz != null)
            {
                double ground = HaloLzHeight();
                Side.Text(double.IsNaN(ground) ? "No terrain height here: set it to be guided." : $"Its height: {Units.FtMsl(ground)}{(_haloLzFt == null ? " (terrain)" : "")}", Color.Silver, 12);
                double feet = double.IsNaN(ground) ? 0 : Math.Round(ground * Units.FeetPerMetre / 50) * 50;
                Side.Button("Height −", () => { _haloLzFt = feet - 50; Redo(); }, half: true);
                Side.Button("Height +", () => { _haloLzFt = feet + 50; Redo(); }, half: true);
            }

            Side.Heading("Jump");
            Side.Button("HAHO", () => { _haloHaho = true; Redo(); }, _haloHaho, half: true);
            Side.Button("HALO", () => { _haloHaho = false; Redo(); }, !_haloHaho, half: true);
            Side.Text($"Exit {_haloExitFt:#,0} ft above the landing point", Color.Gainsboro);
            Side.Button("Exit −", () => { _haloExitFt = Math.Max(3000, _haloExitFt - 1000); Redo(); }, half: true);
            Side.Button("Exit +", () => { _haloExitFt = Math.Min(40000, _haloExitFt + 1000); Redo(); }, half: true);
            if (_haloHaho) Side.Text($"Canopy open at {_haloExitFt - HahoDropFt:#,0} ft", Color.Gainsboro);
            else
            {
                Side.Text($"Canopy open at {_haloOpenFt:#,0} ft above the landing point", Color.Gainsboro);
                Side.Button("Open −", () => { _haloOpenFt = Math.Max(1000, _haloOpenFt - 500); Redo(); }, half: true);
                Side.Button("Open +", () => { _haloOpenFt = Math.Min(10000, _haloOpenFt + 500); Redo(); }, half: true);
            }

            Side.Heading("Wind");
            double speed = HaloWindSpeed, from = HaloWindFrom;
            string source = _haloWindSpeed != null || _haloWindFrom != null ? "typed in" : HaloHasAutoWind ? "from ArmaTAK" : "not known: type it in";
            Side.Text($"From {Brg(from)} at {speed:0.#} m/s ({speed * 1.94384:0} kt), {source}", Color.Gainsboro);
            Side.Button("Speed −", () => { _haloWindFrom = from; _haloWindSpeed = Math.Max(0, Math.Round(speed) - 1); Redo(); }, half: true);
            Side.Button("Speed +", () => { _haloWindFrom = from; _haloWindSpeed = Math.Min(40, Math.Round(speed) + 1); Redo(); }, half: true);
            Side.Button("From −10°", () => { _haloWindSpeed = speed; _haloWindFrom = (Math.Round(from / 10) * 10 + 350) % 360; Redo(); }, half: true);
            Side.Button("From +10°", () => { _haloWindSpeed = speed; _haloWindFrom = (Math.Round(from / 10) * 10 + 10) % 360; Redo(); }, half: true);
            if (_haloWindSpeed != null || _haloWindFrom != null)
                Side.Button("Use ArmaTAK's wind", () => { _haloWindSpeed = _haloWindFrom = null; Redo(); });

            Side.Heading("Run-in (the aircraft's track)");
            double run = plan?.RunIn ?? (from + 180) % 360;
            Side.Button("−10°", () => { _haloRunIn = (Math.Round(run / 10) * 10 + 350) % 360; Redo(); }, half: true);
            Side.Button("+10°", () => { _haloRunIn = (Math.Round(run / 10) * 10 + 10) % 360; Redo(); }, half: true);
            Side.Button("Downwind", () => { _haloRunIn = null; Redo(); }, _haloRunIn == null, half: true);
            Side.Button("My heading", () =>
            {
                if (_store.Self?.Event is CotEvent me && !double.IsNaN(me.Course)) _haloRunIn = me.Course;
                Redo();
            }, half: true);

            Side.Heading(_haloTurns.Count == 0 ? "Turn points (optional)" : $"Turn points: {_haloTurns.Count}");
            Side.Button("Add on the map…", () => HaloPick("HALO/HAHO: tap the next turn point, in the order you will fly them.", p => { _haloTurns.Add(p); _haloNext = 0; }), half: true);
            if (_haloTurns.Count > 0) Side.Button("Remove last", () => { _haloTurns.RemoveAt(_haloTurns.Count - 1); _haloNext = 0; Redo(); }, half: true);

            Side.Heading("Canopy");
            Side.Text($"Forward {_haloSpeed:0.#} m/s, sink {_haloSink:0.#} m/s: glide {_haloSpeed / _haloSink:0.0} to 1", Color.Gainsboro);
            Side.Button("Forward −", () => { _haloSpeed = Math.Max(1, _haloSpeed - 0.5); Redo(); }, half: true);
            Side.Button("Forward +", () => { _haloSpeed = Math.Min(30, _haloSpeed + 0.5); Redo(); }, half: true);
            Side.Button("Sink −", () => { _haloSink = Math.Max(0.5, _haloSink - 0.5); Redo(); }, half: true);
            Side.Button("Sink +", () => { _haloSink = Math.Min(15, _haloSink + 0.5); Redo(); }, half: true);

            Side.Button("Clear", ClearHalo);
            Side.Text("Freefall is counted as straight down. The canopy figures start at a glide of 1.5 to 1, a little under what Arma's parachute flies, for height in hand. Nothing is sent unless you send it as a route.", Color.Gray, 12);
        }
    }
}
