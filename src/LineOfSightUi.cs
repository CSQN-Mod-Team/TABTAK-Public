using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace ArmaTakMap
{
    /// <summary>
    /// Line of sight: can one spot see another over the ground? The first end is your own position unless another is
    /// picked; an end on a contact or marker follows it. Worked out from the terrain heights, on this map only.
    /// </summary>
    public partial class MainForm
    {
        class LosEnd
        {
            public string Uid;   // the item followed; null for a fixed spot
            public double Lat, Lon, Altitude = double.NaN;
            public string Name = "";
        }

        /// <summary>How high above the ground each end is, in feet.</summary>
        static readonly (string Name, double Feet)[] LosHeights = { ("Prone", 1), ("Standing", 6), ("Vehicle", 10), ("Rooftop", 30), ("Mast or tower", 100) };

        LosEnd _losFrom, _losTo;
        /// <summary>The first end is "my position" until something else is picked.</summary>
        bool _losFromMe = true;
        int _losFromHeight = 1, _losToHeight = 1;
        string _losAsked;
        bool _losBusy;

        void InitLineOfSight()
        {
            var was = _map.MapContextItems;
            _map.MapContextItems = (lat, lon) => was(lat, lon).Concat(new (string Label, Action Run)[] { ("Line of sight to here", () => LosTo(LosSpot(lat, lon))) }).ToList();
        }

        /// <summary>"Line of sight to here" in an item's long-press menu.</summary>
        List<(string Label, Action Run)> WithLosItem(CotEvent ev, List<(string Label, Action Run)> items)
        {
            if (ev != null && ev.Uid != _store.SelfUid && MapView.Drawable(ev)) items.Add(("Line of sight to here", () => LosTo(LosItem(ev))));
            return items;
        }

        static LosEnd LosSpot(double lat, double lon) => new LosEnd { Lat = lat, Lon = lon, Name = Mgrs.FromLatLon(lat, lon) };

        static LosEnd LosItem(CotEvent ev)
        {
            var end = new LosEnd { Uid = ev.Uid, Name = ev.DisplayName };
            LosMoved(end, ev);
            return end;
        }

        static void LosMoved(LosEnd end, CotEvent ev)
        {
            end.Lat = ev.Lat; end.Lon = ev.Lon;
            end.Altitude = double.IsNaN(ev.Hae) ? double.NaN : Geoid.MslFromHae(ev.Hae, ev.Lat, ev.Lon);
        }

        /// <summary>What a tap picks: the item under it, else the spot.</summary>
        LosEnd LosTapped(double lat, double lon)
        {
            var near = _map.ItemNear(lat, lon);
            if (near == null) return LosSpot(lat, lon);
            if (near.Uid == _store.SelfUid) { var me = LosItem(near); me.Name = "My position"; return me; }
            return LosItem(near);
        }

        void LosTo(LosEnd end)
        {
            _losTo = end;
            LosTick();
            ShowPage("los");
        }

        void LosFromPicked(LosEnd end)
        {
            _losFrom = end;
            _losFromMe = end.Uid != null && end.Uid == _store.SelfUid;
            LosTick();
            if (_losTo == null) LosPick(false);
            ShowPage("los");
        }

        /// <summary>The next tap on the map picks an end.</summary>
        void LosPick(bool first)
        {
            _map.Drawing = null;
            _map.PlaceHint = first ? "Line of sight: tap the spot you are looking FROM." : "Line of sight: tap the spot you want to see.";
            _map.PlaceAt = (lat, lon) => { if (first) LosFromPicked(LosTapped(lat, lon)); else LosTo(LosTapped(lat, lon)); };
            _map.Invalidate();
        }

        void ToggleLos()
        {
            if (_page == "los") { _map.PlaceAt = null; ClosePanel(); return; }
            ShowPage("los");
            LosTick();
            // Ready for one tap: from where I am to where I tap.
            if (_losTo == null) LosPick(_losFromMe && _store.Self == null);
        }

        void ClearLos()
        {
            _losFrom = _losTo = null;
            _losFromMe = true;
            _losAsked = null;
            _map.LosFrom = _map.LosTo = null;
            _map.Los = null;
            _map.PlaceAt = null;
            ClosePanel();
        }

        /// <summary>On the 250 ms timer and after every change: follow the ends, and look again when anything moved.</summary>
        void LosTick()
        {
            if (_losFrom == null && _losTo == null && !(_page == "los" && _losFromMe)) return;
            var tracks = _store.Snapshot();
            if (_losFromMe && _losTo != null && _store.Self?.Event is CotEvent me)
            {
                if (_losFrom == null) _losFrom = new LosEnd();
                _losFrom.Uid = me.Uid; _losFrom.Name = "My position";
            }
            foreach (var end in new[] { _losFrom, _losTo })
                if (end?.Uid != null && tracks.FirstOrDefault(t => t.Event.Uid == end.Uid)?.Event is CotEvent ev) LosMoved(end, ev);
            _map.LosFrom = _losFrom == null ? (GeoPoint?)null : new GeoPoint(_losFrom.Lat, _losFrom.Lon);
            _map.LosTo = _losTo == null ? (GeoPoint?)null : new GeoPoint(_losTo.Lat, _losTo.Lon);
            if (_losFrom == null || _losTo == null) { _map.Los = null; _losAsked = null; return; }

            var heights = _map.Elevation;
            var from = new LosPoint(_losFrom.Lat, _losFrom.Lon, LosHeights[_losFromHeight].Feet / Units.FeetPerMetre, _losFrom.Altitude);
            var to = new LosPoint(_losTo.Lat, _losTo.Lon, LosHeights[_losToHeight].Feet / Units.FeetPerMetre, _losTo.Altitude);
            string asked = FormattableString.Invariant($"{from.Lat:0.00005} {from.Lon:0.00005} {from.Above} {from.Altitude:0} {to.Lat:0.00005} {to.Lon:0.00005} {to.Above} {to.Altitude:0} {RuntimeHelpers.GetHashCode(heights)}");
            if (asked == _losAsked || _losBusy) return;
            if (GeoMath.Distance(from.Lat, from.Lon, to.Lat, to.Lon) > LineOfSight.MaxMetres)
            {
                _losAsked = asked; _map.Los = null;
                Toast("Line of sight works up to " + GeoMath.FormatDistance(LineOfSight.MaxMetres) + ".");
                return;
            }
            _losAsked = asked;
            _losBusy = true;
            // Off the window's thread: a height may have to be read from disk first.
            Task.Run(() =>
            {
                LosResult result = null;
                try { result = LineOfSight.Compute((la, lo) => heights?.Sample(la, lo) ?? double.NaN, from, to); }
                catch (Exception ex) { AppLog.Info("Line of sight not worked out: " + ex.Message); }
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() =>
                {
                    _losBusy = false;
                    if (asked != _losAsked || _losFrom == null || _losTo == null) return;   // cleared meanwhile
                    _map.Los = result;
                    if (_page == "los") ShowPageNow("los");
                    _map.Invalidate();
                }));
            });
        }

        void BuildLosPage()
        {
            Side.Title = "Line of sight";
            var r = _map.Los;
            string fromName = _losFromMe ? (_store.Self != null ? "My position" : "not picked") : _losFrom?.Name ?? "not picked";
            if (r != null && _losFrom != null && _losTo != null)
            {
                Side.Text(MapView.LosVerdictWord(r), r.Verdict == LosVerdict.Visible ? MapView.LosSeen : r.Verdict == LosVerdict.Blocked ? MapView.LosHidden : System.Drawing.Color.Orange, 20);
                if (r.Verdict == LosVerdict.Blocked)
                    Side.Text($"The ground is in the way {GeoMath.FormatDistance(r.BlockDistance)} out, at {Units.FtMsl(r.BlockHeight)}. To be seen, the far end would have to be {Units.Ft(r.Needed)} higher.");
                else if (r.Verdict == LosVerdict.Unknown)
                    Side.Text(_map.Elevation == null ? "No terrain heights are loaded (Tools > Elevation)." : "There are no heights for part of this line.");
                Side.Add(new LosProfileItem { Result = r });
                Side.Text($"Bearing {Bearings.Format(GeoMath.Bearing(_losFrom.Lat, _losFrom.Lon, _losTo.Lat, _losTo.Lon), _losFrom.Lat, _losFrom.Lon)}, {GeoMath.FormatDistance(r.Distance)}\n"
                    + $"Looking from {Units.FtMsl(r.FromEye)}\nLooking at {Units.FtMsl(r.ToEye)}", System.Drawing.Color.Gainsboro);
            }
            else Side.Text(_losTo == null ? "Tap the map where you want to see." : _losFrom == null ? "Pick where you are looking from." : "Looking…", System.Drawing.Color.Gainsboro, 14);

            Side.Heading("From: " + fromName);
            Side.Button("Height: " + LosHeightText(_losFromHeight), () => { _losFromHeight = (_losFromHeight + 1) % LosHeights.Length; LosTick(); ShowPageNow("los"); });
            Side.Button("Pick on the map…", () => LosPick(true), half: true);
            Side.Button("My position", () => { _losFromMe = true; _losFrom = null; LosTick(); ShowPageNow("los"); }, _losFromMe, half: true);
            Side.Heading("To: " + (_losTo?.Name ?? "not picked"));
            Side.Button("Height: " + LosHeightText(_losToHeight), () => { _losToHeight = (_losToHeight + 1) % LosHeights.Length; LosTick(); ShowPageNow("los"); });
            Side.Button("Pick on the map…", () => LosPick(false), _losTo == null);
            if (_losFrom != null && _losTo != null)
                Side.Button("Swap ends", () =>
                {
                    (_losFrom, _losTo) = (_losTo, _losFrom);
                    (_losFromHeight, _losToHeight) = (_losToHeight, _losFromHeight);
                    _losFromMe = _losFrom.Uid != null && _losFrom.Uid == _store.SelfUid;
                    LosTick(); ShowPageNow("los");
                });
            Side.Button("Clear", ClearLos);
            Side.Text("Green on the map is ground that can be seen from the first end, red is ground that can't. Buildings and trees are not in the terrain heights. It is on your map only, nothing is sent.", System.Drawing.Color.Gray, 12);
        }

        static string LosHeightText(int i) => $"{LosHeights[i].Name}, {LosHeights[i].Feet:0} ft above ground";
    }
}
