using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// Road files, and the driving option of the Routes tool. A terrain's roads come from its road file: in a folder
    /// Roads beside TABTAK.exe, or downloaded from a map list that names one ("roads" in terrains.json) and kept in
    /// the data folder, so routes follow roads offline too.
    /// </summary>
    public partial class MainForm
    {
        const int RoadFileCap = 32 << 20;
        /// <summary>A kept road file older than this is fetched again when its terrain is next used.</summary>
        static readonly TimeSpan RoadFileAge = TimeSpan.FromDays(7);

        readonly Dictionary<string, (DateTime Stamp, RoadGraph Head)> _roadHeads = new Dictionary<string, (DateTime, RoadGraph)>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, (DateTime Stamp, RoadGraph Graph)> _roadGraphs = new Dictionary<string, (DateTime, RoadGraph)>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _roadsBusy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _roadsAsked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Terrain.Catalog _roadList;
        bool _roadListLoading;
        /// <summary>Road legs already worked out while drawing, so the pointer only costs its own leg.</summary>
        readonly Dictionary<(RoadGraph, double, double, double, double), List<GeoPoint>> _roadLegs = new Dictionary<(RoadGraph, double, double, double, double), List<GeoPoint>>();

        static string RoadsDir => Path.Combine(Settings.UserDir, "roads");

        /// <summary>The road files on this PC: path and head (worldName, bounds).</summary>
        IEnumerable<(string Path, RoadGraph Head)> RoadFiles()
        {
            foreach (var dir in new[] { Path.Combine(Settings.ExeDir, "Roads"), RoadsDir })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var path in Directory.GetFiles(dir, "*" + RoadGraph.Ext))
                {
                    var stamp = File.GetLastWriteTimeUtc(path);
                    if (!_roadHeads.TryGetValue(path, out var had) || had.Stamp != stamp)
                    {
                        RoadGraph head = null;
                        try { head = RoadGraph.ReadHead(path); }
                        catch (Exception ex) { AppLog.Add("Road file " + Path.GetFileName(path) + ": " + ex.Message); }
                        _roadHeads[path] = had = (stamp, head);
                    }
                    if (had.Head != null) yield return (path, had.Head);
                }
            }
        }

        /// <summary>
        /// The roads at a spot, or null while there are none: then they are read or downloaded in the background and
        /// the route is redrawn when they arrive. Where terrains overlap, the one Arma is on wins, else the smallest.
        /// </summary>
        RoadGraph RoadsAt(double lat, double lon)
        {
            string world = CurrentWorld ?? "";
            var file = RoadFiles().Where(f => f.Head.Covers(lat, lon))
                .OrderByDescending(f => string.Equals(f.Head.World, world, StringComparison.OrdinalIgnoreCase))
                .ThenBy(f => f.Head.Area).FirstOrDefault();
            FetchRoads(lat, lon, file.Head?.World);
            if (file.Path == null) return null;
            var stamp = File.GetLastWriteTimeUtc(file.Path);
            if (_roadGraphs.TryGetValue(file.Path, out var had) && had.Stamp == stamp) return had.Graph;
            string path = file.Path;
            if (_roadsBusy.Add(path))
                InBackground(() =>
                {
                    RoadGraph g = null; string err = null;
                    try { g = RoadGraph.Load(path); }
                    catch (Exception ex) { err = ex.Message; }
                    return () =>
                    {
                        _roadsBusy.Remove(path);
                        if (err != null) AppLog.Add("Road file " + Path.GetFileName(path) + ": " + err);
                        _roadGraphs[path] = (stamp, g);
                        RoadsChanged();
                    };
                });
            return had.Graph;
        }

        /// <summary>Downloads the road file a map list has for this spot, when this PC lacks it or its copy is old.</summary>
        void FetchRoads(double lat, double lon, string have)
        {
            if (!HasMapList) return;
            if (_roadList == null)
            {
                if (_roadListLoading || !_roadsAsked.Add("list")) return;
                _roadListLoading = true;
                string url = _settings.TerrainCatalog;
                InBackground(() =>
                {
                    Terrain.Catalog cat = null; string err = null;
                    try { cat = Terrain.FetchCatalogs(Terrain.CatalogUrls(url)); }
                    catch (Exception ex) { err = ex.Message; }
                    return () =>
                    {
                        _roadListLoading = false;
                        _roadList = cat;
                        if (err != null) AppLog.Add("Map list (roads): " + err);
                        RoadsChanged();
                    };
                });
                return;
            }
            string world = CurrentWorld ?? "";
            bool Covers(double[] b) => lat >= b[0] && lat <= b[2] && lon >= b[1] && lon <= b[3];
            var want = _roadList.Terrains.Where(t => t.Roads != null && Covers(t.Roads.Bounds))
                .OrderByDescending(t => string.Equals(t.World, world, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => string.Equals(t.World, have, StringComparison.OrdinalIgnoreCase))
                .ThenBy(t => (t.Roads.Bounds[2] - t.Roads.Bounds[0]) * (t.Roads.Bounds[3] - t.Roads.Bounds[1])).FirstOrDefault();
            if (want == null) return;
            string dest = Terrain.Inside(RoadsDir, want.World.ToLowerInvariant() + RoadGraph.Ext);
            if (dest == null || (File.Exists(dest) && DateTime.UtcNow - File.GetLastWriteTimeUtc(dest) < RoadFileAge)) return;
            // The same rules as for map sources: https, and only from the map list's own server.
            var u = Terrain.SourceUri(new Terrain.CatalogSource { Xml = want.Roads.Url, Base = want.Roads.Base });
            if (u == null || !_roadsAsked.Add(dest)) return;
            _roadsBusy.Add(dest);
            InBackground(() =>
            {
                string err = null;
                try
                {
                    var bytes = Terrain.GetBytes(u.ToString(), RoadFileCap);
                    Directory.CreateDirectory(RoadsDir);
                    string tmp = dest + ".part";
                    File.WriteAllBytes(tmp, bytes);
                    try { RoadGraph.ReadHead(tmp); }
                    catch { File.Delete(tmp); throw; }
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(tmp, dest);
                }
                catch (Exception ex) { err = ex.Message; }
                return () =>
                {
                    _roadsBusy.Remove(dest);
                    AppLog.Add(err == null ? "Downloaded the roads for " + want.World + "." : "Roads for " + want.World + ": " + err);
                    RoadsChanged();
                };
            });
        }

        /// <summary>Runs work off the window's thread; what it returns is then run on it.</summary>
        void InBackground(Func<Action> work)
        {
            new System.Threading.Thread(() =>
            {
                var then = work();
                try { BeginInvoke(then); }
                catch (InvalidOperationException) { }
            }) { IsBackground = true }.Start();
        }

        void RoadsChanged()
        {
            _roadLegs.Clear();
            if (!Routing) return;
            if (_page == "routes") ShowPageNow("routes");
            _map.Invalidate();
        }

        List<GeoPoint> RoadLeg(RoadGraph g, GeoPoint a, GeoPoint b)
        {
            var key = (g, a.Lat, a.Lon, b.Lat, b.Lon);
            if (_roadLegs.TryGetValue(key, out var leg)) return leg;
            if (_roadLegs.Count > 200) _roadLegs.Clear();
            return _roadLegs[key] = g.Route(a, b);
        }

        /// <summary>Sets the drawing tool up for a route that follows roads, or not.</summary>
        void UseRoads(bool on)
        {
            _route.Snap = null; _route.Lay = null;
            _roadsAsked.Clear();   // a new try for anything that failed before
            _roadList = null;
            if (!on) return;
            var names = _extending == null ? null : Routes.Waypoints(_extending).Select(i => _extending.PointNames.ElementAtOrDefault(i) ?? "").ToList();
            // A new end of an extended route: its old last point is no longer the RP.
            if (names != null && names.Count > 0 && names[names.Count - 1] == "RP") names[names.Count - 1] = "";
            _route.Snap = p =>
            {
                var spot = RoadsAt(p.Lat, p.Lon)?.Snap(p.Lat, p.Lon);
                return spot != null && spot.Value.Off <= Routes.OnRoadWithin ? spot.Value.At : p;
            };
            _route.Lay = (ev, pts) =>
            {
                var g = RoadsAt(pts[0].Lat, pts[0].Lon);
                Routes.Lay(ev, pts, names, g == null ? (Func<GeoPoint, GeoPoint, List<GeoPoint>>)null : (a, b) => RoadLeg(g, a, b));
            };
        }

        /// <summary>On the drawing page: straight legs or along the roads, and why a leg is not on a road.</summary>
        void AddRoadChoice()
        {
            bool on = _route.Lay != null;
            // A route being added to keeps the way it was made.
            if (_extending == null)
                Side.Button("Follow roads (driving)", () =>
                {
                    _settings.RouteByRoad = !on;
                    _settings.Save();
                    UseRoads(!on);
                    ShowPageNow("routes"); _map.Invalidate();
                }, on);
            if (!on) return;
            var pts = _route.Pts;
            var at = pts.Count > 0 ? pts[0] : new GeoPoint(_map.View.CenterLat, _map.View.CenterLon);
            var g = RoadsAt(at.Lat, at.Lon);
            if (g == null)
            {
                Side.Text(_roadListLoading || _roadsBusy.Count > 0 ? "Getting the roads…" : "No road data for this area, so the legs are straight.", Color.Orange, 12);
                return;
            }
            var apart = Enumerable.Range(1, Math.Max(0, pts.Count - 1)).Where(i => RoadLeg(g, pts[i - 1], pts[i]) == null).Count();
            if (apart > 0) Side.Text(apart == 1 ? "One leg has no way by road, so it is straight." : apart + " legs have no way by road, so they are straight.", Color.Orange, 12);
            if (pts.Count >= 2)
            {
                var ev = _route.Build(null);
                if (ev != null) AddDriveTime(ev);
            }
        }

        /// <summary>A route's driving time and arrival at the set speed, with buttons to change the speed.</summary>
        void AddDriveTime(CotEvent ev)
        {
            double secs = Routes.DriveSeconds(Routes.Length(ev.Points), _settings.RouteSpeed);
            Side.Text($"{GeoMath.FormatDistance(Routes.Length(ev.Points))} at {_settings.RouteSpeed} km/h: {Routes.FormatTime(secs)}, ETA {DateTime.Now.AddSeconds(secs):HH:mm} if you leave now", Color.Gainsboro, 14);
            Side.Button("Slower", () => SetRouteSpeed(-5), half: true);
            Side.Button("Faster", () => SetRouteSpeed(5), half: true);
        }

        void SetRouteSpeed(int by)
        {
            _settings.RouteSpeed = Math.Max(5, Math.Min(200, _settings.RouteSpeed + by));
            _settings.Save();
            FollowTick();
            ShowPageNow(_page);
            _map.Invalidate();
        }

        /// <summary>
        /// Moves (to) or removes (null) a point of a road route and lays it again along the roads. False when the
        /// roads are not here yet, and nothing is changed.
        /// </summary>
        bool Relay(CotEvent ev, int point, GeoPoint? to)
        {
            var stops = Routes.Waypoints(ev);
            var pts = stops.Select(i => ev.Points[i]).ToList();
            var names = stops.Select(i => ev.PointNames.ElementAtOrDefault(i) ?? "").ToList();
            int w = stops.IndexOf(point);
            if (w < 0) return false;
            if (to.HasValue) pts[w] = to.Value;
            else { pts.RemoveAt(w); names.RemoveAt(w); }
            var g = RoadsAt(pts[0].Lat, pts[0].Lon);
            if (g == null) { Toast("The roads for this route are not on this PC yet. Try again in a moment."); return false; }
            Routes.Lay(ev, pts, names, (a, b) => RoadLeg(g, a, b));
            return true;
        }
    }
}
