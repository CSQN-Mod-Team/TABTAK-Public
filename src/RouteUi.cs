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
                _route.Pts.AddRange(extend.Points);
                _route.Argb = extend.StrokeArgb ?? _route.Argb;
            }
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
                Side.Button($"{r.DisplayName}  ·  {GeoMath.FormatDistance(Routes.Length(r.Points))}", () =>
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
            Side.Heading($"{ev.Points.Count} points  ·  {GeoMath.FormatDistance(Routes.Length(ev.Points))}");
            for (int i = 0; i < ev.Points.Count && i < 100; i++)
            {
                int at = i;
                string leg = i == 0 ? "" : "  ·  " + MapView.RbText(
                    GeoMath.Distance(ev.Points[i - 1].Lat, ev.Points[i - 1].Lon, ev.Points[i].Lat, ev.Points[i].Lon),
                    GeoMath.Bearing(ev.Points[i - 1].Lat, ev.Points[i - 1].Lon, ev.Points[i].Lat, ev.Points[i].Lon),
                    ev.Points[i - 1].Lat, ev.Points[i - 1].Lon);
                Side.Button(Routes.Label(ev, i) + leg, () =>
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
                        ev.Points[at] = new GeoPoint(lat, lon);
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
                if (ev.Points.Count > 2) Side.Button("Remove point", () =>
                {
                    if (at >= ev.Points.Count || ev.Points.Count <= 2) return;
                    ev.Points.RemoveAt(at);
                    if (at < ev.PointNames.Count) ev.PointNames.RemoveAt(at);
                    _routePoint = -1;
                    SendRoute(ev); ShowPageNow("details");
                }, half: true);
            }
            if (mine) Side.Button("Add points at the end…", () => StartRoute(ev));
        }

        // ---------- following ----------

        RouteFollow _follow;
        NavTarget _followTarget;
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
            if (point >= 0) _follow.Step = Math.Min(point, r.Points.Count - 1);
            else if (_store.Self?.Event is CotEvent me) _follow.Join(r.Points, me.Lat, me.Lon);
            var p = r.Points[_follow.Index(_follow.Step, r.Points.Count)];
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
            _follow = null; _followTarget = null;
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
            if (me != null)
            {
                string reached = Routes.Label(r, _follow.Index(_follow.Step, count));
                var step = _follow.Update(r.Points, me.Lat, me.Lon, me.Speed);
                if (step == RouteStep.Arrived) { Toast($"{r.DisplayName}: {reached} reached. End of route."); StopFollow(); return; }
                if (step == RouteStep.Reached) Toast($"{reached} reached. Next: {Routes.Label(r, _follow.Index(_follow.Step, count))}");
            }
            int i = _follow.Index(_follow.Step, count), end = _follow.Index(count - 1, count);
            var next = r.Points[i];
            string extra = me == null || i == end ? "" : GeoMath.FormatDistance(_follow.Remaining(r.Points, me.Lat, me.Lon)) + " to " + Routes.Label(r, end);
            var from = _follow.Step > 0 ? r.Points[_follow.Index(_follow.Step - 1, count)] : next;
            _followTarget.Lat = next.Lat; _followTarget.Lon = next.Lon;
            _followTarget.Name = Routes.Label(r, i) + " · " + r.DisplayName;
            _followTarget.Extra = extra;
            _map.FollowedLeg = _follow.Step > 0 ? new[] { from, next } : null;
            if (_followNext != null) _followNext.Text = "Next: " + Routes.Label(r, i);
        }

        void SkipPoint(int by)
        {
            var r = _follow == null ? null : Find(_follow.Uid);
            if (r == null) return;
            _follow.Step = Math.Max(0, Math.Min(_follow.Step + by, r.Points.Count - 1));
            FollowTick();
            _map.Invalidate();
            if (_page == "details" || _page == "routes") ShowPageNow(_page);
        }

        void AddFollowControls(bool stop)
        {
            var r = Find(_follow.Uid);
            if (r == null) return;
            Side.Heading("Following " + r.DisplayName + (_follow.Backwards ? " (backwards)" : ""));
            _followNext = Side.Text("Next: " + Routes.Label(r, _follow.Index(Math.Min(_follow.Step, r.Points.Count - 1), r.Points.Count)), MapView.NavColor, 14);
            Side.Button("Previous point", () => SkipPoint(-1), half: true);
            Side.Button("Next point", () => SkipPoint(1), half: true);
            if (stop) Side.Button("Stop following", StopFollow);
        }
    }
}
