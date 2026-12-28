using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.46, "Navigate and measure":
    ///
    /// Measure: TAK's pinned range and bearing objects, made with two taps each and shared like a shape: a line
    /// (u-rb-a), range rings (u-r-b-c-c) and a bullseye (u-r-b-bullseye). The ones others send are drawn too.
    ///
    /// Navigate to: a line from your position to a contact, a marker or a point, with bearing, range and the time
    /// to get there at the bottom of the map, and an arrow at the map's edge while the target is off it. A contact
    /// is followed as it moves. Nothing is sent: it is on this map only.
    ///
    /// Digital pointer: "look here". One tap puts a pointer on everyone's map (TAK's sensor point of interest, tied
    /// to you); it is sent again every few seconds while it is up and taken down by tapping the tool again.
    /// </summary>
    public partial class MainForm
    {
        // ---------- measure ----------

        readonly ShapeTool _measure = new ShapeTool { Kind = "rbline", Argb = ShapeTool.MeasureArgb };
        bool _measureFromSelf;

        static readonly (string name, int argb)[] MeasureColours =
        {
            ("Amber", ShapeTool.MeasureArgb), ("Red", unchecked((int)0xFFFF0000)), ("Green", unchecked((int)0xFF00C000)),
            ("Blue", unchecked((int)0xFF0060FF)), ("White", unchecked((int)0xFFFFFFFF)), ("Black", unchecked((int)0xFF000000)),
        };

        bool Measuring => _map.Drawing == _measure;

        void ToggleMeasure()
        {
            if (Measuring) { EndMeasure(); return; }
            StartMeasure(_measure.Kind);
            ShowPage("measure");
        }

        void StartMeasure(string kind)
        {
            if (_map.Drawing == _shapes) _shapes.Reset();
            _map.PlaceAt = null;
            _measure.SetKind(kind);
            _measure.Changed = () => { if (_page == "measure") ShowPageNow("measure"); _map.Invalidate(); };
            _measure.Finished = MeasureFinished;
            _map.Drawing = _measure;
            _map.DrawingEnded = EndMeasure;
            // From my position: the first tap is made for you, so one tap finishes it.
            if (_measureFromSelf && _store.Self?.Event is CotEvent me) _measure.Tap(me.Lat, me.Lon, false, false);
            _map.Invalidate();
        }

        void EndMeasure()
        {
            if (Measuring) _map.Drawing = null;
            _measure.Reset();
            if (_page == "measure") ClosePanel();
            _map.Invalidate();
        }

        void MeasureFinished(CotEvent ev)
        {
            string baseName = ShapeTool.Names[_measure.Kind];
            int n = 1;
            while (MyMarkers.Any(m => m.Callsign == baseName + " " + n)) n++;
            ev.Uid = "TABTAK-rb-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            ev.Callsign = baseName + " " + n;
            ev.Remarks = PlacedByRemark;
            if (ev.Bullseye != null) ev.Bullseye.Title = ev.Callsign;
            PublishMarker(ev);
            // Like a shape: it opens on its own page, to name it, colour it, move it or delete it.
            _map.Drawing = null;
            _map.Select(ev.Uid);
        }

        void BuildMeasurePage()
        {
            Side.Title = "Measure";
            Side.Heading("Pin on the map");
            foreach (var k in ShapeTool.MeasureKinds)
            {
                string kind = k;
                bool on = Measuring && _measure.Kind == kind;
                Side.Button((on ? "● " : "○ ") + ShapeTool.Names[kind], () => { StartMeasure(kind); ShowPageNow("measure"); }, on);
            }
            Side.Text(Measuring ? _measure.Hint : "Pick what to pin, then tap the map.", Color.Gainsboro, 13);
            if (Measuring && _measure.Pts.Count > 0) Side.Button("Undo first tap", () => _measure.Undo());
            Side.Heading("Options");
            Side.Button((_measureFromSelf ? "☑ " : "☐ ") + "Start at my position", () =>
            {
                _measureFromSelf = !_measureFromSelf;
                if (Measuring) StartMeasure(_measure.Kind);
                ShowPageNow("measure");
            }, _measureFromSelf);
            Side.Button("Rings: " + _measure.RingCount + "  (tap to change)", () =>
            {
                _measure.RingCount = _measure.RingCount % 5 + 1;
                ShowPageNow("measure"); _map.Invalidate();
            });
            Side.Heading("Colour");
            foreach (var (cname, argb) in MeasureColours)
            {
                int a = argb;
                Side.Colour(cname, Color.FromArgb(a), _measure.Argb == a, () => { _measure.Argb = a; ShowPageNow("measure"); _map.Invalidate(); });
            }
            if (Measuring) Side.Button("Stop", EndMeasure);
            Side.Text("Two taps each: where it starts, then how far it reaches. The line shows its bearing and length, the rings their distances (rounded to even steps), the bullseye the bearings around its centre"
                + " (" + (Bearings.UseMagnetic ? "magnetic" : "true") + ", as set under Settings). They stay on the map and go to everyone like a shape, as the range and bearing objects ATAK and WinTAK use."
                + " For a quick reading that follows the pointer, use Range & bearing instead.", Color.Gray, 12);
        }

        // ---------- navigate to ----------

        void InitNavigate()
        {
            _map.NavChanged += () =>
            {
                _dirty = true;
                if (_page == "navigate" || _page == "details") ShowPage(_page);
            };
            _map.MapContextItems = (lat, lon) => NavMapContextItems(lat, lon).Concat(PluginMapContextItems(lat, lon)).ToList();
            _map.HoldToPoint = _settings.HoldToPoint;
            _map.HoldPoint = HoldPoint;
            _map.PointerTool = StartPointer;
            _map.HoldPointEnd = () => { if (_dpHeld) { _dpHeld = false; StopPointer(); } };
        }

        int _navPoint;

        void NavigateToPoint(double lat, double lon)
        {
            _navPoint++;
            _map.StartNav(null, lat, lon, "Point " + _navPoint);
        }

        void NavigateTo(CotEvent ev)
        {
            if (ev == null) return;
            // A range and bearing line leads to its far end; everything else to where it sits.
            if (ev.IsRbLine) _map.StartNav(null, ev.Points[1].Lat, ev.Points[1].Lon, ev.DisplayName);
            else _map.StartNav(ev.Uid, ev.Lat, ev.Lon, ev.DisplayName);
        }

        /// <summary>"Navigate to" or "Stop navigating" for an item: on its page and in its long-press menu.</summary>
        (string Label, Action Run)? NavItem(CotEvent ev)
        {
            if (ev == null || ev.Uid == _store.SelfUid || !MapView.Drawable(ev)) return null;
            if (ev.IsRoute) return RouteNavItem(ev);
            string uid = ev.Uid;
            if (_map.IsNavTarget(uid)) return ("Stop navigating", () => _map.StopNav(uid));
            return ("Navigate to", () => NavigateTo(Find(uid) ?? ev));
        }

        /// <summary>The long-press menu of an item, with Navigate to after what it had, and Details when nothing else leads there.</summary>
        List<(string Label, Action Run)> WithNavItem(CotEvent ev, List<(string Label, Action Run)> items)
        {
            var nav = NavItem(ev);
            if (nav == null) return items;
            string uid = ev.Uid;
            items.Add(nav.Value);
            if (!items.Any(x => x.Label == "Details" || x.Label == "Show 9-line")) items.Add(("Details", () => _map.Select(uid)));
            return items;
        }

        List<(string Label, Action Run)> NavMapContextItems(double lat, double lon)
            => new List<(string Label, Action Run)>
            {
                ("Navigate to here", () => NavigateToPoint(lat, lon)),
                ("Point here", () => StartPointer(lat, lon)),
            };

        void BuildNavigatePage()
        {
            Side.Title = "Navigate to";
            var me = _store.Self?.Event;
            var texts = new List<(NavTarget target, TextItem item)>();
            if (_map.Nav.Count == 0) Side.Text("Not navigating to anything.", Color.Gainsboro, 14);
            foreach (var t in _map.Nav.ToList())
            {
                var target = t;
                texts.Add((target, Side.Text(MapView.NavText(target, me), MapView.NavColor, 14)));
                Side.Button("Centre on it", () => { _map.FollowSelf = false; _map.CenterOn(target.Lat, target.Lon); _dirty = true; }, half: true);
                Side.Button("Stop", () => _map.StopNav(target), half: true);
            }
            Side.Heading("New target");
            Side.Button("Pick a point on the map…", () =>
            {
                _map.Drawing = null;
                _map.PlaceHint = "Tap the map where you want to go.";
                _map.PlaceAt = NavigateToPoint;
                _map.Invalidate();
            }, true);
            if (_map.GotoMark != null)
            {
                var mark = _map.GotoMark;
                Side.Button("The Go to mark", () => _map.StartNav(null, mark.Lat, mark.Lon, "Go to mark"));
            }
            if (_map.Nav.Count > 1) Side.Button("Stop all", () => _map.StopAllNav());
            Side.Text("To navigate to a contact or a marker, open its page (tap it) and press Navigate to, or hold a finger on it (right-click with a mouse). Holding on an empty spot offers Navigate to here."
                + " A contact is followed as it moves. While the target is off the map, an arrow at the edge points the way. The time shown is at your speed towards it."
                + " Up to " + MapView.MaxNav + " targets at once; it is on your map only, nothing is sent.", Color.Gray, 12);
            _refreshPage = () =>
            {
                var now = _store.Self?.Event;
                foreach (var (target, item) in texts) item.Text = MapView.NavText(target, now);
            };
        }

        // ---------- digital pointer ----------

        bool _dpOn;
        double _dpLat, _dpLon;
        DateTime _dpSince, _dpSentAt;
        /// <summary>A pointer nobody takes down goes after this long.</summary>
        public static int PointerMinutes = 10;

        string PointerUid => SosSelfUid + CotWriter.PointerUidSuffix;

        void TogglePointer()
        {
            if (_dpOn) { StopPointer(); return; }
            if (_map.PlaceAt != null) { _map.PlaceAt = null; _map.Invalidate(); return; }
            _map.Drawing = null;
            _map.PlaceHint = "Tap the map to point at a spot for everyone. Tap the pointer tool again to cancel.";
            _map.PlaceAt = StartPointer;
            _map.Invalidate();
        }

        string PointerCot()
        {
            var self = _store.Self?.Event;
            double hae = double.NaN;
            if (_map.Elevation != null)
            {
                double msl = _map.Elevation.Sample(_dpLat, _dpLon);
                if (!double.IsNaN(msl)) hae = msl + Geoid.Undulation(_dpLat, _dpLon);
            }
            return CotWriter.Pointer(SosSelfUid, self?.Type, MyName, _dpLat, _dpLon, hae);
        }

        /// <summary>True while the pointer is up only because a finger is held on the map (Settings > Map screen > Hold to point).</summary>
        bool _dpHeld;
        /// <summary>How often a held pointer that is being moved is sent, at most.</summary>
        public static double HeldPointerSendSeconds = 0.25;

        /// <summary>Hold to point: the pointer goes up where the finger is, follows it, and comes down on release.
        /// A pointer put up with the tool is moved the same way and then also comes down on release.</summary>
        void HoldPoint(double lat, double lon)
        {
            bool first = !_dpHeld;
            _dpHeld = true;
            if (!_dpOn) { _dpSince = DateTime.UtcNow; AppLog.Info($"Digital pointer held at {Mgrs.FromLatLon(lat, lon)} (uid {AppLog.Uid(PointerUid)})"); }
            _dpOn = true; _dpLat = lat; _dpLon = lon;
            if (first || (DateTime.UtcNow - _dpSentAt).TotalSeconds >= HeldPointerSendSeconds) SendPointer(first);
            else
            {
                // Between sends it still moves on this map.
                foreach (var ev in CotParser.Parse(PointerCot())) _store.Apply(ev, FeedRole.Team);
                _dirty = true;
            }
        }

        /// <summary>Puts the pointer up (or moves it): on this map at once, and out to everyone.</summary>
        void StartPointer(double lat, double lon)
        {
            _dpOn = true; _dpLat = lat; _dpLon = lon; _dpSince = DateTime.UtcNow;
            SendPointer(true);
            AppLog.Info($"Digital pointer up at {Mgrs.FromLatLon(lat, lon)} (uid {AppLog.Uid(PointerUid)})");
            Toast("Pointing here for everyone. Tap the pointer tool to take it down.");
        }

        void SendPointer(bool report)
        {
            _dpSentAt = DateTime.UtcNow;
            string xml = PointerCot();
            string err = SendOut(xml);
            // Shown here straight away: our own pointer does not come back to us.
            foreach (var ev in CotParser.Parse(xml)) _store.Apply(ev, FeedRole.Team);
            if (err != null && report) Notify("The pointer is on this map but could not be sent: " + err, "Digital pointer");
            _dirty = true;
        }

        void StopPointer()
        {
            if (!_dpOn) return;
            _dpOn = false;
            string del = CotWriter.Delete(PointerUid, "b-m-p-s-p-i");
            SendOut(del); SendOut(del);   // twice: a lost delete would leave it up elsewhere until it went stale
            _store.Remove(PointerUid);
            AppLog.Info($"Digital pointer taken down (uid {AppLog.Uid(PointerUid)})");
            _dirty = true;
        }

        /// <summary>On the 250 ms timer: send the pointer again while it is up, and take down one that was forgotten.</summary>
        void PointerTick()
        {
            if (!_dpOn) return;
            if ((DateTime.UtcNow - _dpSince).TotalMinutes >= PointerMinutes) { StopPointer(); Toast("The digital pointer was taken down after " + PointerMinutes + " minutes."); return; }
            if ((DateTime.UtcNow - _dpSentAt).TotalSeconds >= CotWriter.PointerRepeatSeconds) SendPointer(false);
        }
    }
}
