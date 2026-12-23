using System;
using System.Drawing;

namespace ArmaTakMap
{
    /// <summary>
    /// Manual position, for a user who gets no GPS: the button on the own-position box (bottom right) opens a page to tap
    /// or type where you are. It counts as your own position (range and bearing, 9-line, emergencies, TAK Server) until
    /// GPS arrives, you cancel it or TABTAK closes. See TrackStore.SetManual.
    /// </summary>
    public partial class MainForm
    {
        string _manualText = "", _manualMsg;
        DateTime _manualHeightAt = DateTime.MinValue;

        void InitManualPosition()
        {
            _map.ManualClicked += () => { _manualMsg = null; ShowPage("manualpos"); };
            _store.ManualReplaced += () =>
            {
                Action done = () =>
                {
                    Toast("GPS is back: your manual position is cancelled.");
                    if (_page == "manualpos") ShowPage("manualpos");
                };
                if (IsHandleCreated && !IsDisposed) BeginInvoke(done);   // arrives on a feed's thread
            };
        }

        bool PlacingManual => _map.PlaceAt == (Action<double, double>)SetManualPosition;

        void SetManualPosition(double lat, double lon)
        {
            _manualHeightAt = DateTime.UtcNow;
            if (!_store.SetManual(lat, lon, GroundHae(lat, lon), "TABTAK-" + Environment.MachineName, MyName))
            {
                Toast("GPS is working, so your position comes from it.");
                return;
            }
            _takSelfSent = DateTime.MinValue;   // tell the TAK Server at once
            _manualText = ""; _manualMsg = null;
            _map.FollowSelf = true;
            _map.CenterOnSelf();
            if (_page == "manualpos") ClosePanel();
            Toast("Manual position set. It ends when GPS arrives or TABTAK closes.");
        }

        /// <summary>Ground height at a point as HAE, NaN without elevation there.</summary>
        double GroundHae(double lat, double lon)
        {
            double msl = _map.Elevation?.Sample(lat, lon) ?? double.NaN;
            return double.IsNaN(msl) ? double.NaN : msl + Geoid.Undulation(lat, lon);
        }

        void ManualPositionTick()
        {
            if (PlacingManual && _store.GpsLive) { _map.PlaceAt = null; _map.Invalidate(); }
            // The terrain's elevation can load after the position was set (it is chosen by position): fill in the height then.
            if (!_store.ManualActive || DateTime.UtcNow - _manualHeightAt < TimeSpan.FromSeconds(2)) return;
            _manualHeightAt = DateTime.UtcNow;
            if (!(_store.Self?.Event is CotEvent me) || !double.IsNaN(me.Hae)) return;
            double hae = GroundHae(me.Lat, me.Lon);
            if (!double.IsNaN(hae)) _store.SetManual(me.Lat, me.Lon, hae, me.Uid, me.Callsign);
        }

        void BuildManualPositionPage()
        {
            Side.Title = "My position";
            bool gps = _store.GpsLive, on = _store.ManualActive;
            _refreshPage = () => { if (_store.GpsLive != gps || _store.ManualActive != on) ShowPage("manualpos"); };
            if (gps) { Side.Text("GPS is working: your position comes from it.", Color.Gainsboro, 14); return; }
            if (on && _store.Self?.Event is CotEvent me)
            {
                Side.Text("Entered by hand:\n" + Mgrs.FromLatLon(me.Lat, me.Lon), Color.Orange, 14);
                Side.Button("Cancel manual position", () => { _store.CancelManual(); _map.PlaceAt = null; ClosePanel(); Toast("Manual position cancelled."); });
            }
            else Side.Text("No GPS. You can say where you are yourself.", Color.Gainsboro, 14);
            Side.Button(on ? "Tap a new place on the map…" : "Tap the map where I am…", () =>
            {
                _map.Drawing = null;
                _map.PlaceHint = "Tap the map where you are.";
                _map.PlaceAt = SetManualPosition;
                _map.Invalidate();
            }, true);
            Side.Heading("Or type a grid or a lat/lon");
            var field = Side.Add(new FieldItem { Value = _manualText, FreeText = true, MaxLength = 48 });
            Action go = () =>
            {
                _manualText = field.Value;
                var self = _store.Self?.Event;
                var place = GoToParser.Parse(_manualText, self?.Lat ?? _map.View.CenterLat, self?.Lon ?? _map.View.CenterLon, out string err);
                if (place != null) { _map.PlaceAt = null; SetManualPosition(place.Lat, place.Lon); return; }
                _manualMsg = string.IsNullOrWhiteSpace(_manualText) ? "Type a grid or a lat/lon." : err;
                ShowPage("manualpos");
            };
            field.Changed = () => _manualText = field.Value;
            field.OnEnter = go;
            Side.Button("Set it", go);
            if (!string.IsNullOrEmpty(_manualMsg)) Side.Text(_manualMsg, Color.Orange, 13);
            Side.Text("It counts as your own position until GPS arrives, you cancel it or TABTAK closes. It does not move with you."
                + " On a TAK Server others see it too, marked as entered by hand.", Color.Gray, 12);
        }
    }
}
