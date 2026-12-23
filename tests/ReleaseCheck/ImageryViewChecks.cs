using System;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>Picking other imagery keeps the place, the zoom and following yourself; only a new terrain moves the map.</summary>
static partial class Program
{
    static void ImageryViewChecks()
    {
        const string area = "imagery view";
        const double lat = 39.8500, lon = 25.2050, awayLat = 39.8620, awayLon = 25.2310, zoom = 15.3;
        string dir = Path.Combine(Settings.UserDir, "mapsources"), cache = Path.Combine(Settings.UserDir, "tilecache");
        var files = new System.Collections.Generic.List<string>(); var caches = new System.Collections.Generic.List<string>();
        var world = typeof(TrackStore).GetProperty("World");
        string worldWas = Store.World, terrainWas = Live.Terrain, imageryWas = Live.Imagery, pinWas = Live.MapPin, pinTerrainWas = Live.MapPinTerrain;
        bool mapsWas = Live.TerrainMaps;

        // An online map with one tile in its cache, as after looking at it once: that tile is all TABTAK knows of its extent.
        string Source(string file, string name, int z, int x, int y, int maxZoom = 16)
        {
            string p = Path.Combine(dir, file);
            Directory.CreateDirectory(dir);
            File.WriteAllText(p, Xml(name, "http://127.0.0.1:9/{$z}/{$x}/{$y}.png").Replace("<maxZoom>16<", "<maxZoom>" + maxZoom + "<"));
            string c = Path.Combine(cache, CustomMapSource.Load(p).CacheKey);
            Directory.CreateDirectory(Path.Combine(c, z.ToString(), x.ToString()));
            File.Copy(Path.Combine(Repo, "tests", "data", "tiles", "13", "4668", "3105.png"), Path.Combine(c, z.ToString(), x.ToString(), y + ".png"), true);
            files.Add(p); caches.Add(c);
            return p;
        }
        bool Up(string path) => Live.Imagery == path && Map.Layers.Any(l => !(l is ReliefLayer) && l.Bounds != null);
        bool Kept(double la, double lo) => Math.Abs(Map.View.CenterLat - la) < 1e-9 && Math.Abs(Map.View.CenterLon - lo) < 1e-9 && Map.View.Zoom == zoom;
        void Away() { Map.FollowSelf = false; Map.CenterOn(awayLat, awayLon); Map.View.Zoom = zoom; Repaint(); }
        void Pick(string page, string name) { ShowPageNow(page); Tap(PanelButton("○ " + name).Rect); Pump(200); Repaint(); }

        try
        {
            Call(Form, "ClosePanel"); Pump(100);
            string here = Source("viewa_Sat.xml", "View A Satellite", 13, 4668, 3105), topo = Source("viewa_Topo.xml", "View A Topo", 13, 4669, 3106, 14);
            string far = Source("viewb_Sat.xml", "View B Satellite", 10, 100, 300);
            world.SetValue(Store, "viewa"); Live.Terrain = "viewa"; Live.TerrainMaps = true; Live.MapPin = Live.MapPinTerrain = "";
            WaitFor(() => Live.Imagery == here); Pump(500);   // TABTAK puts up the new terrain's map by itself first
            Call(Form, "TakeMapDown");

            Away(); Pick("basemap", "View A Satellite");
            Check(area, "a map picked on the Maps page goes up where you are looking, at the same zoom", () => Up(here) && Kept(awayLat, awayLon) && !Map.FollowSelf);
            Pick("basemap", "View A Topo");
            Check(area, "so does one that stops at a lower zoom", () => Up(topo) && Kept(awayLat, awayLon));
            Pick("mapsadvanced", "View B Satellite");
            Check(area, "and one from Advanced settings with nothing here", () => Up(far) && Kept(awayLat, awayLon));
            Pick("mapsterrain:viewa", "View A Satellite");
            Check(area, "and one under Maps for other terrains", () => Up(here) && Kept(awayLat, awayLon));

            Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat, lon, "Me"));
            WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lat - lat) < 1e-6 && Math.Abs(Store.Self.Event.Lon - lon) < 1e-6);
            world.SetValue(Store, "viewa");
            Map.View.Zoom = zoom; Map.FollowSelf = true; Repaint();
            Pick("basemap", "View A Topo");
            Check(area, "following yourself stays on, at the same zoom", () => Up(topo) && Map.FollowSelf && Kept(lat, lon));
            Pick("mapsterrain:viewb", "View B Satellite");
            Check(area, "also for a map of another terrain", () => Up(far) && Map.FollowSelf && Kept(lat, lon));

            // A map file from Advanced settings knows its extent: Zoom to imagery goes there.
            Away(); Call(Form, "TryLoadImagery", Path.Combine(Repo, "tests", "data", "img", "demo.png"), false); Repaint();
            Check(area, "a map file opened by hand keeps the view", () => Map.Imagery is GeoImageLayer && Kept(awayLat, awayLon));
            Map.ZoomToImagery(); Repaint();
            Check(area, "Zoom to imagery goes to it", () => !Kept(awayLat, awayLon) && Map.ImageryMissing() == null);

            Away(); Live.MapPin = Live.MapPinTerrain = "";
            world.SetValue(Store, "viewa"); Live.Terrain = "viewb"; Call(Form, "FollowTerrain", "viewa"); Pump(100);
            Check(area, "a new terrain in Arma still brings the map to it", () => Up(here) && !Kept(awayLat, awayLon));
        }
        finally
        {
            Call(Form, "ClosePanel");
            foreach (var f in files) File.Delete(f);
            world.SetValue(Store, worldWas); Live.Terrain = terrainWas; Live.TerrainMaps = mapsWas;
            Call(Form, "TakeMapDown");
            if (!string.IsNullOrEmpty(imageryWas) && (bool)Call(Form, "TryLoadImagery", imageryWas, true)) Live.Imagery = imageryWas;
            Live.MapPin = pinWas; Live.MapPinTerrain = pinTerrainWas; Live.Save();
            foreach (var c in caches) try { Directory.Delete(c, true); } catch (IOException) { }
            Map.FollowSelf = false; Pump(100);
        }
    }
}
