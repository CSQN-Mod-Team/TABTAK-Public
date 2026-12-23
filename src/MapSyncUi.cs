using System;
using System.Drawing;
using System.IO;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>v0.9.38: the map server sync on screen (Maps page) and on its timer. See MapSync.cs.</summary>
    public partial class MainForm
    {
        bool _syncing;
        DateTime _syncNext = DateTime.UtcNow.AddSeconds(3);
        MapSync.Result _syncLast;
        string _syncErr;
        int _syncFails;

        /// <summary>From the 250 ms tick: 3 s after start, then every MapSyncHours; after a failure 5, 10, 20… minutes.</summary>
        void MapSyncTick()
        {
            if (!_settings.MapSync || _syncing || DateTime.UtcNow < _syncNext) return;
            SyncMaps(false);
        }

        TimeSpan SyncRetry => TimeSpan.FromMinutes(Math.Min(_settings.MapSyncHours * 60.0, 5 * Math.Pow(2, Math.Max(0, _syncFails - 1))));

        void SyncMaps(bool manual)
        {
            if (_syncing) return;
            var urls = Terrain.CatalogUrls(_settings.TerrainCatalog);
            if (urls.Count == 0) { _syncNext = DateTime.UtcNow.AddHours(_settings.MapSyncHours); return; }
            _syncing = true;
            string dir = Path.Combine(Settings.UserDir, "mapsources");
            new System.Threading.Thread(() =>
            {
                MapSync.Result res = null; string err = null;
                try { res = MapSync.Run(urls, dir); }
                catch (Exception ex) { err = ex.Message; }
                try { BeginInvoke((Action)(() => SyncDone(res, err, manual))); }
                catch (InvalidOperationException) { _syncing = false; }
            }) { IsBackground = true }.Start();
        }

        void SyncDone(MapSync.Result res, string err, bool manual)
        {
            _syncing = false;
            if (res == null)
            {
                _syncErr = err; _syncFails++;
                _syncNext = DateTime.UtcNow + SyncRetry;
                AppLog.Add("Map server sync: could not reach the map list (" + err + "). Next try in " + (int)SyncRetry.TotalMinutes + " min.");
                if (manual) Toast("Could not reach the map server: " + err);
            }
            else
            {
                _syncLast = res; _syncErr = null;
                if (res.Errors.Count > 0) { _syncFails++; _syncNext = DateTime.UtcNow + SyncRetry; }
                else { _syncFails = 0; _syncNext = DateTime.UtcNow.AddHours(_settings.MapSyncHours); }
                _catalog = res.Catalog; _catalogErr = null;
                AppLog.Add($"Map server sync: {res.Terrains} terrains, {res.Sources} map sources ({res.Added} new, {res.Updated} changed, {res.Removed} removed)"
                    + (res.Errors.Count > 0 ? "; " + res.Errors.Count + " problem(s): " + string.Join("; ", res.Errors.Take(5)) : "") + ".");
                ApplySync(res);
                if (manual) Toast(SyncSummary(res));
                else if (res.Added > 0) Toast("Map server: " + res.Added + " new map" + (res.Added == 1 ? "" : "s") + ". See Maps.");
            }
            _dirty = true;
            if (_page == "basemap" || _page == "mapsterrains" || (_page ?? "").StartsWith("mapsterrain:", StringComparison.Ordinal)) ShowPageNow(_page);
        }

        /// <summary>After a sync: reload the map that is up if its source changed, and put up a map for the terrain if it had none.</summary>
        void ApplySync(MapSync.Result res)
        {
            var all = AllMaps();
            var cur = all.FirstOrDefault(IsCurrent);
            bool hadMap = _settings.Imagery.Length > 0;
            if (_settings.Imagery.Length > 0 && cur == null && !File.Exists(_settings.Imagery) && !Directory.Exists(_settings.Imagery))
            {
                // The map that was up is gone from the server: take it down (its terrain's best map goes up below).
                TakeMapDown();
            }
            else if (cur != null && res.Changed.Contains(Path.GetFileName(cur.Path), StringComparer.OrdinalIgnoreCase))
                TryLoadImagery(cur.Path, true);
            string world = CurrentWorld;
            if (world == null || !_settings.TerrainMaps || _settings.MapPin.Length > 0) return;
            cur = all.FirstOrDefault(IsCurrent);
            if (cur != null && Terrain.IsFor(cur, world)) return;
            var best = Terrain.Best(all, world);
            if (best != null) { if (hadMap) UseMap(best, false); else UseTerrainMap(best); _terrainNote = null; }
        }

        static string SyncSummary(MapSync.Result r)
        {
            string s = r.Added + r.Updated + r.Removed == 0
                ? $"Maps are up to date with the map server: {r.Sources} map sources for {r.Terrains} terrains."
                : $"Map server: {r.Added} new, {r.Updated} changed, {r.Removed} removed ({r.Sources} map sources for {r.Terrains} terrains).";
            return r.Errors.Count > 0 ? s + " " + r.Errors.Count + " could not be fetched." : s;
        }

        string SyncStatus()
        {
            if (!_settings.MapSync && _syncLast == null) return "Off. Maps for a terrain are fetched only when this PC has none for it.";
            if (_syncing) return "Checking the map server…";
            string last = _syncLast == null ? "Not checked yet." : SyncSummary(_syncLast) + " Checked " + _syncLast.At.ToLocalTime().ToString("HH:mm") + ".";
            if (_syncErr != null) last = "Could not reach the map server (" + _syncErr + "). " + (_syncLast == null ? "" : "Last good check: " + _syncLast.At.ToLocalTime().ToString("HH:mm") + ". ")
                + (_settings.MapSync ? "Trying again at " + _syncNext.ToLocalTime().ToString("HH:mm") + "." : "");
            return last;
        }

        /// <summary>v0.9.50: there is a map server to ask only while a plugin (or TerrainCatalog=) names one.</summary>
        bool HasMapList => Terrain.CatalogUrls(_settings.TerrainCatalog).Count > 0;

        const string MapsFromPlugins = "Maps come with a plugin (Settings > Plugins), or add your own under Advanced settings.";

        /// <summary>At start, once the plugins are on: maps whose map list is no longer in use go.</summary>
        void DropUnusedMaps()
        {
            int n = MapSync.ForgetUnused(Path.Combine(Settings.UserDir, "mapsources"), Terrain.CatalogUrls(_settings.TerrainCatalog));
            if (n == 0) return;
            AppLog.Info("Maps: removed " + n + " map sources whose map list is not in use.");
            string up = _settings.Imagery;
            if (up.Length > 0 && !File.Exists(up) && !Directory.Exists(up)) { _settings.Imagery = ""; _settings.MapPin = ""; _settings.MapPinTerrain = ""; _settings.Save(); }
            if (!HasMapList && string.IsNullOrEmpty(StartupNote)) StartupNote = "Maps now come with a plugin. Turn yours on under Settings > Plugins, or add your own maps under Maps.";
        }

        void BuildMapSyncSection()
        {
            Side.Heading("Map server");
            if (!HasMapList) { Side.Text("No map server. A plugin can bring one.", Color.Gray, 12); return; }
            Side.Button((_settings.MapSync ? "● " : "○ ") + "Keep every map from the map server", () =>
            {
                _settings.MapSync = !_settings.MapSync; _settings.Save();
                if (_settings.MapSync) _syncNext = DateTime.UtcNow;
                ShowPage("basemap");
            }, _settings.MapSync);
            Side.Text(SyncStatus(), _syncErr != null ? Color.Orange : Color.Gray, 12);
            Side.Button(_syncing ? "Checking…" : "Check the map server now", () => { SyncMaps(true); ShowPageNow("basemap"); });
        }
    }
}
