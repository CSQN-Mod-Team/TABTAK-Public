using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// Routes: draw one with taps, send it to everyone (ATAK and WinTAK show it as a route) and follow it, or one
    /// somebody else sent, point by point.
    /// </summary>
    public partial class MainForm
    {
        readonly ShapeTool _route = new ShapeTool { Kind = ShapeTool.RouteKind, Argb = unchecked((int)0xFF0060FF) };
        /// <summary>The route having points added to it, or null while a new one is drawn.</summary>
        CotEvent _extending;

        bool Routing => _map.Drawing == _route;

        void StartRoute(CotEvent extend = null)
        {
            _shapes.Reset(); _measure.Reset();
            _map.PlaceAt = null;
            _extending = extend;
            _route.SetKind(ShapeTool.RouteKind);
            if (extend != null)
            {
                _route.Pts.AddRange(Routes.Waypoints(extend).Select(i => extend.Points[i]));
                _route.Argb = extend.StrokeArgb ?? _route.Argb;
            }
            UseRoads(extend == null ? _settings.RouteByRoad : extend.ByRoad);
            _route.Changed = () => { if (_page == "routes") ShowPageNow("routes"); _map.Invalidate(); };
            _route.Finished = RouteFinished;
            _map.Drawing = _route;
            _map.DrawingEnded = EndRoute;
            ShowPage("routes");
            _map.Invalidate();
        }

        void EndRoute()
        {
            if (Routing) _map.Drawing = null;
            _extending = null;
            _route.Reset();
            if (_page == "routes") ShowPage("routes");
            _map.Invalidate();
        }

        void RouteFinished(CotEvent ev)
        {
            var old = _extending;
            _extending = null;
            _map.Drawing = null;
            if (old != null)
            {
                old.Points.Clear(); old.Points.AddRange(ev.Points);
                if (ev.ByRoad) { old.PointNames.Clear(); old.PointNames.AddRange(ev.PointNames); }
                old.ByRoad = ev.ByRoad;
                SendRoute(old);
                _map.Select(old.Uid);
                return;
            }
            int n = 1;
            while (MyMarkers.Any(m => m.Callsign == "Route " + n)) n++;
            ev.Uid = "TABTAK-rt-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            ev.Callsign = "Route " + n;
            ev.Remarks = PlacedByRemark;
            PublishMarker(ev);
            _map.Select(ev.Uid);
        }

        void SendRoute(CotEvent ev)
        {
            Routes.Renumber(ev);
            PublishMarker(ev);
        }

        void BuildRoutesPage()
        {
            Side.Title = "Routes";
            if (Routing)
            {
                Side.Text(_route.Hint, Color.Gainsboro, 14);
                AddRoadChoice();
                if (_route.CanFinish) Side.Button(_extending == null ? "Finish and send" : "Save and send", () => _route.Finish(), true);
                if (_route.Pts.Count > 0) Side.Button("Undo last point", () => _route.Undo(), half: true);
                Side.Button("Cancel", EndRoute, half: true);
                Side.Heading("Colour");
                foreach (var (cname, argb) in MarkerColours)
                {
                    int a = argb;
                    Side.Colour(cname, Color.FromArgb(a), _route.Argb == a, () => { _route.Argb = a; ShowPageNow("routes"); _map.Invalidate(); });
                }
                return;
            }
            Side.Button("New route", () => StartRoute(), true);
            if (_follow != null) AddFollowControls(true);
            var all = _store.Snapshot().Where(t => t.Event.IsRoute).Select(t => t.Event).OrderBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
            Side.Heading("On the map");
            if (all.Count == 0) Side.Text("No routes yet.", Color.Gainsboro, 14);
            foreach (var r in all)
            {
                string uid = r.Uid;
                double metres = Routes.Length(r.Points);
                Side.Button($"{r.DisplayName}  ·  {GeoMath.FormatDistance(metres)}  ·  {Routes.FormatTime(Routes.DriveSeconds(metres, _settings.RouteSpeed))}", () =>
                {
                    var now = Find(uid);
                    if (now == null) return;
                    _map.FollowSelf = false; _map.CenterOn(now.Lat, now.Lon);
                    _map.Select(uid);
                });
            }
            Side.Text("Draw a route with taps: one for each point, then the last point again, or Finish. It goes to everyone, as the routes ATAK and WinTAK use."
                + " Tap a route to follow it, forwards or backwards.", Color.Gray, 12);
        }

        // ---------- on a route's own page ----------

        int _routePoint = -1;
        string _routePointOf;

        void AddRouteDetails(Track t)
        {
            var ev = t.Event;
            string uid = ev.Uid;
            bool mine = t.Package == MinePackage;
            if (_routePointOf != uid) { _routePointOf = uid; _routePoint = -1; }
            if (_follow?.Uid == uid) AddFollowControls(false);   // Stop following is the button at the top
            else Side.Button("Follow backwards", () => StartFollow(uid, true));
            var stops = Routes.Waypoints(ev);
            Side.Heading($"{stops.Count} points  ·  {GeoMath.FormatDistance(Routes.Length(ev.Points))}{(ev.ByRoad ? " by road" : "")}");
            AddDriveTime(ev);
            for (int w = 0; w < stops.Count && w < 100; w++)
            {
                int at = stops[w], before = w == 0 ? 0 : stops[w - 1];
                // By road a leg is measured along it; a straight one has its bearing too.
                string leg = w == 0 ? "" : "  ·  " + (at - before > 1 ? GeoMath.FormatDistance(Routes.Between(ev.Points, before, at)) : MapView.RbText(
                    GeoMath.Distance(ev.Points[before].Lat, ev.Points[before].Lon, ev.Points[at].Lat, ev.Points[at].Lon),
                    GeoMath.Bearing(ev.Points[before].Lat, ev.Points[before].Lon, ev.Points[at].Lat, ev.Points[at].Lon),
                    ev.Points[before].Lat, ev.Points[before].Lon));
                Side.Button(Routes.Label(ev, at) + leg, () =>
                {
                    _routePoint = _routePoint == at ? -1 : at;
                    if (_routePoint == at) { _map.FollowSelf = false; _map.CenterOn(ev.Points[at].Lat, ev.Points[at].Lon); }
                    ShowPageNow("details");
                }, _routePoint == at);
                if (_routePoint != at) continue;
                Side.Button("Go to this point next", () => StartFollow(uid, false, at), half: mine);
                if (!mine) continue;
                Side.Button("Move point…", () =>
                {
                    _map.PlaceHint = "Tap the map where " + Routes.Label(ev, at) + " should go.";
                    _map.PlaceAt = (lat, lon) =>
                    {
                        if (at >= ev.Points.Count) return;
                        if (ev.ByRoad) { if (!Relay(ev, at, new GeoPoint(lat, lon))) return; }
                        else ev.Points[at] = new GeoPoint(lat, lon);
                        _routePoint = -1;
                        SendRoute(ev); _map.Select(uid);
                    };
                    _map.Invalidate();
                }, half: true);
                var name = Side.Add(new FieldItem { Value = Routes.Label(ev, at), FreeText = true });
                Action rename = () =>
                {
                    var v = name.Value.Trim();
                    if (at >= ev.Points.Count) return;
                    while (ev.PointNames.Count < ev.Points.Count) ev.PointNames.Add("");
                    ev.PointNames[at] = v.Length > Routes.MaxName ? v.Substring(0, Routes.MaxName) : v;
                    SendRoute(ev); ShowPageNow("details");
                };
                name.OnEnter = rename;
                Side.Button("Name point", rename, half: true);
                if (stops.Count > 2) Side.Button("Remove point", () =>
                {
                    if (at >= ev.Points.Count || Routes.Waypoints(ev).Count <= 2) return;
                    if (ev.ByRoad) { if (!Relay(ev, at, null)) return; }
                    else
                    {
                        ev.Points.RemoveAt(at);
                        if (at < ev.PointNames.Count) ev.PointNames.RemoveAt(at);
                    }
                    _routePoint = -1;
                    SendRoute(ev); ShowPageNow("details");
                }, half: true);
            }
            if (mine) Side.Button("Add points at the end…", () => StartRoute(ev));
        }

        // ---------- following ----------

        RouteFollow _follow;
        NavTarget _followTarget;
        /// <summary>The ETA line on the page that is open.</summary>
        TextItem _followEta;
        /// <summary>The "Next: ..." line on the page that is open, kept up to date as points are reached.</summary>
        TextItem _followNext;

        (string Label, Action Run) RouteNavItem(CotEvent ev)
        {
            string uid = ev.Uid;
            if (_follow?.Uid == uid) return ("Stop following", StopFollow);
            return ("Follow route", () => StartFollow(uid, false));
        }

        /// <summary>Follows a route, from the point given (counted on the route) or from where you are on it.</summary>
        void StartFollow(string uid, bool backwards, int point = -1)
        {
            var r = Find(uid);
            if (r == null || !r.IsRoute) return;
            StopFollow();
            _follow = new RouteFollow { Uid = uid, Backwards = backwards };
            if (point >= 0) _follow.Step = _follow.Index(Math.Min(point, r.Points.Count - 1), r.Points.Count);
            else if (_store.Self?.Event is CotEvent me) _follow.Join(r.Points, me.Lat, me.Lon);
            var p = r.Points[_follow.Index(_follow.NextStop(r.Points.Count, i => Routes.IsVia(r, i)), r.Points.Count)];
            _map.StartNav(null, p.Lat, p.Lon, r.DisplayName);
            _followTarget = _map.Nav[_map.Nav.Count - 1];
            _map.FollowedRoute = uid;
            FollowTick();
            if (_page == "details" || _page == "routes") ShowPageNow(_page);
        }

        void StopFollow()
        {
            if (_follow == null) return;
            var target = _followTarget;
            _follow = null; _followTarget = null; _followEta = null;
            _map.FollowedRoute = null; _map.FollowedLeg = null;
            if (target != null) _map.StopNav(target);
            if (_page == "details" || _page == "routes") ShowPage(_page);
            _map.Invalidate();
        }

        /// <summary>Called on the timer: moves on to the next point as each is reached.</summary>
        void FollowTick()
        {
            if (_follow == null) return;
            // Its pill's × (or Stop all) ends following too.
            if (!_map.Nav.Contains(_followTarget)) { StopFollow(); return; }
            var r = Find(_follow.Uid);
            if (r == null || !r.IsRoute) { Toast("The route you were following was deleted."); StopFollow(); return; }
            var me = _store.Self?.Event;
            int count = r.Points.Count;
            _follow.Step = Math.Max(0, Math.Min(_follow.Step, count - 1));
            Func<int, bool> via = x => Routes.IsVia(r, x);
            if (me != null)
            {
                string reached = Routes.Label(r, _follow.Index(_follow.NextStop(count, via), count));
                var step = _follow.Update(r.Points, me.Lat, me.Lon, me.Speed, via);
                if (step == RouteStep.Arrived) { Toast($"{r.DisplayName}: {reached} reached. End of route."); StopFollow(); return; }
                if (step == RouteStep.Reached) Toast($"{reached} reached. Next: {Routes.Label(r, _follow.Index(_follow.NextStop(count, via), count))}");
            }
            int stop = _follow.NextStop(count, via);
            int i = _follow.Index(stop, count), end = _follow.Index(count - 1, count);
            var next = r.Points[i];
            string extra = me == null || i == end ? "" : GeoMath.FormatDistance(_follow.Remaining(r.Points, me.Lat, me.Lon)) + " to " + Routes.Label(r, end);
            double left = me == null ? Routes.Length(r.Points) : _follow.Remaining(r.Points, me.Lat, me.Lon);
            double secs = Routes.DriveSeconds(left, _settings.RouteSpeed);
            string eta = $"ETA {DateTime.Now.AddSeconds(secs):HH:mm} ({Routes.FormatTime(secs)})";
            extra = extra.Length > 0 ? eta + " · " + extra : eta;
            if (_followEta != null) _followEta.Text = eta + " at " + _settings.RouteSpeed + " km/h";
            _followTarget.Lat = next.Lat; _followTarget.Lon = next.Lon;
            _followTarget.Name = Routes.Label(r, i) + " · " + r.DisplayName;
            _followTarget.Extra = extra;
            // The whole way to the next point, along the road where there is one.
            int prior = _follow.PreviousStop(count, via);
            _map.FollowedLeg = stop > 0 ? Enumerable.Range(prior, stop - prior + 1).Select(k => r.Points[_follow.Index(k, count)]).ToArray() : null;
            if (_followNext != null) _followNext.Text = "Next: " + Routes.Label(r, i);
        }

        void SkipPoint(int by)
        {
            var r = _follow == null ? null : Find(_follow.Uid);
            if (r == null) return;
            Func<int, bool> via = x => Routes.IsVia(r, x);
            int count = r.Points.Count;
            if (by > 0) { _follow.Step = Math.Min(_follow.NextStop(count, via) + 1, count - 1); _follow.Step = _follow.NextStop(count, via); }
            else _follow.Step = _follow.PreviousStop(count, via);
            FollowTick();
            _map.Invalidate();
            if (_page == "details" || _page == "routes") ShowPageNow(_page);
        }

        void AddFollowControls(bool stop)
        {
            var r = Find(_follow.Uid);
            if (r == null) return;
            Side.Heading("Following " + r.DisplayName + (_follow.Backwards ? " (backwards)" : ""));
            _followNext = Side.Text("Next: " + Routes.Label(r, _follow.Index(_follow.NextStop(r.Points.Count, x => Routes.IsVia(r, x)), r.Points.Count)), MapView.NavColor, 14);
            _followEta = Side.Text("", MapView.NavColor, 14);
            Side.Button("Previous point", () => SkipPoint(-1), half: true);
            Side.Button("Next point", () => SkipPoint(1), half: true);
            if (stop) Side.Button("Stop following", StopFollow);
        }
    }
}
