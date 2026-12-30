using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace ArmaTakMap
{
    /// <summary>
    /// Viewshed: the ground that can be seen from a spot, shaded on the map. The spot is your own position unless
    /// another is picked; on a contact or marker it follows it. Worked out from the terrain heights, on this map only.
    /// </summary>
    public partial class MainForm
    {
        static readonly double[] ViewshedRanges = { 500, 1000, 2000, 5000, 10000, 20000 };

        LosEnd _viewFrom;
        /// <summary>It looks from "my position" until something else is picked.</summary>
        bool _viewFromMe = true;
        bool _viewOn;
        int _viewHeight = 1, _viewTarget = 1, _viewRange = 2;
        string _viewAsked;
        bool _viewBusy;

        void InitViewshed()
        {
            var was = _map.MapContextItems;
            _map.MapContextItems = (lat, lon) => was(lat, lon).Concat(new (string Label, Action Run)[] { ("Viewshed from here", () => ViewshedAt(LosSpot(lat, lon))) }).ToList();
        }

        /// <summary>"Viewshed from here" in an item's long-press menu.</summary>
        List<(string Label, Action Run)> WithViewshedItem(CotEvent ev, List<(string Label, Action Run)> items)
        {
            if (ev != null && ev.Uid != _store.SelfUid && MapView.Drawable(ev)) items.Add(("Viewshed from here", () => ViewshedAt(LosItem(ev))));
            return items;
        }

        void ViewshedAt(LosEnd end)
        {
            _viewFrom = end;
            _viewFromMe = end.Uid != null && end.Uid == _store.SelfUid;
            _viewOn = true;
            _map.PlaceAt = null;
            ViewshedTick();
            ShowPage("viewshed");
        }

        /// <summary>The next tap on the map is where it looks from.</summary>
        void ViewshedPick()
        {
            _map.Drawing = null;
            _map.PlaceHint = "Viewshed: tap the spot you are looking from.";
            _map.PlaceAt = (lat, lon) => ViewshedAt(LosTapped(lat, lon));
            _map.Invalidate();
        }

        void ToggleViewshed()
        {
            if (_page == "viewshed") { _map.PlaceAt = null; ClosePanel(); return; }
            _viewOn = true;
            ShowPage("viewshed");
            ViewshedTick();
            // With no position of my own there is nothing to show until a spot is picked.
            if (_viewFrom == null) ViewshedPick();
        }

        void ClearViewshed()
        {
            _viewFrom = null;
            _viewFromMe = true;
            _viewOn = false;
            _viewAsked = null;
            _map.ViewshedFrom = null;
            _map.Viewshed = null;
            _map.PlaceAt = null;
            ClosePanel();
        }

        /// <summary>On the 250 ms timer and after every change: follow the spot, and look again when anything moved.</summary>
        void ViewshedTick()
        {
            if (!_viewOn) return;
            if (_viewFromMe && _store.Self?.Event is CotEvent me)
            {
                if (_viewFrom == null) _viewFrom = new LosEnd();
                _viewFrom.Uid = me.Uid; _viewFrom.Name = "My position";
            }
            if (_viewFrom?.Uid != null && _store.Snapshot().FirstOrDefault(t => t.Event.Uid == _viewFrom.Uid)?.Event is CotEvent ev) LosMoved(_viewFrom, ev);
            _map.ViewshedFrom = _viewFrom == null ? (GeoPoint?)null : new GeoPoint(_viewFrom.Lat, _viewFrom.Lon);
            if (_viewFrom == null) { _map.Viewshed = null; _viewAsked = null; return; }
            if (_viewBusy) return;

            var heights = _map.Elevation;
            var from = new LosPoint(_viewFrom.Lat, _viewFrom.Lon, LosHeights[_viewHeight].Feet / Units.FeetPerMetre, _viewFrom.Altitude);
            double target = LosHeights[_viewTarget].Feet / Units.FeetPerMetre, range = ViewshedRanges[_viewRange];
            // Small moves are not worth another look: about 10 m on the ground, 5 m up or down.
            string asked = FormattableString.Invariant($"{Math.Round(from.Lat * 10000)} {Math.Round(from.Lon * 10000)} {Math.Round(from.Altitude / 5)} {from.Above} {target} {range} {RuntimeHelpers.GetHashCode(heights)}");
            if (asked == _viewAsked) return;
            _viewAsked = asked;
            _viewBusy = true;
            // Off the window's thread: many heights are read, some of them perhaps from disk.
            Task.Run(() =>
            {
                ViewshedResult result = null;
                try { result = Viewshed.Compute((la, lo) => heights?.Sample(la, lo) ?? double.NaN, from, target, range); }
                catch (Exception ex) { AppLog.Info("Viewshed not worked out: " + ex.Message); }
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() =>
                {
                    _viewBusy = false;
                    if (!_viewOn || _viewFrom == null) return;   // cleared meanwhile
                    _map.Viewshed = result;
                    if (_page == "viewshed") ShowPageNow("viewshed");
                    _map.Invalidate();
                }));
            });
        }

        void BuildViewshedPage()
        {
            Side.Title = "Viewshed";
            var r = _map.Viewshed;
            string fromName = _viewFromMe ? (_store.Self != null ? "My position" : "not picked") : _viewFrom?.Name ?? "not picked";
            if (_viewFrom == null) Side.Text("Tap the map where you are looking from.", System.Drawing.Color.Gainsboro, 14);
            else if (r == null) Side.Text("Looking…", System.Drawing.Color.Gainsboro, 14);
            else if (double.IsNaN(r.Eye))
                Side.Text(_map.Elevation == null ? "No terrain heights are loaded (Tools > Elevation)." : "There is no height for this spot.", System.Drawing.Color.Orange, 14);
            else
            {
                Side.Text($"{r.SeenShare * 100:0}% of the ground can be seen", MapView.LosSeen, 16);
                Side.Text($"Within {GeoMath.FormatDistance(r.Range)}, looking from {Units.FtMsl(r.Eye)}, in cells of {r.CellMetres:0} m.", System.Drawing.Color.Gainsboro);
            }

            Side.Heading("From: " + fromName);
            Side.Button("Height: " + LosHeightText(_viewHeight), () => { _viewHeight = (_viewHeight + 1) % LosHeights.Length; ViewshedTick(); ShowPageNow("viewshed"); });
            Side.Button("Pick on the map…", ViewshedPick, _viewFrom == null, half: true);
            Side.Button("My position", () => { _viewFromMe = true; _viewFrom = null; _viewOn = true; ViewshedTick(); ShowPageNow("viewshed"); }, _viewFromMe, half: true);
            Side.Heading("Looking for");
            Side.Button("Height: " + LosHeightText(_viewTarget), () => { _viewTarget = (_viewTarget + 1) % LosHeights.Length; ViewshedTick(); ShowPageNow("viewshed"); });
            Side.Button("Range: " + GeoMath.FormatDistance(ViewshedRanges[_viewRange]), () => { _viewRange = (_viewRange + 1) % ViewshedRanges.Length; ViewshedTick(); ShowPageNow("viewshed"); });
            Side.Button("Clear", ClearViewshed);
            Side.Text("Green is ground where something of that height can be seen, grey is where there are no heights to tell. Buildings and trees are not in the terrain heights. It is on your map only, nothing is sent.", System.Drawing.Color.Gray, 12);
        }
    }
}
