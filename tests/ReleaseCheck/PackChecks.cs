using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ArmaTakMap;
using ArmaTakMap.Plugins;

static partial class Program
{
    static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static void BuildChain(X509Certificate2 cert, X509Certificate2 ca)
    {
        using (var chain = new X509Chain())
        {
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.ExtraStore.Add(ca);
            chain.Build(cert);
        }
    }

    static HttpWebRequest Offered(string url) { var r = (HttpWebRequest)WebRequest.Create(url); ClientCert.Attach(r); return r; }

    /// <summary>
    /// v0.9.39: a plugin that provides things (plugin.json "provides"): TAK Server account, map certificate, maps, map
    /// lists, elevation. Runs on the test pack in tests/data/content-pack, or on the plugin folder named by
    /// TABTAK_GATE_PLUGIN (then its TAK Server account is read but never connected).
    /// </summary>
    static void PackChecks() => PackChecks("plugin pack", Environment.GetEnvironmentVariable("TABTAK_GATE_PLUGIN"), "plugin-provides");

    /// <summary>The same for the SDK's certificate example, with the throwaway keys tests/test_plugin_sdk.py made for this run.</summary>
    static void SdkExampleChecks()
    {
        if (string.IsNullOrEmpty(GateExample)) Results.Add("NOTE  SDK certs: not run (TABTAK_GATE_EXAMPLE names no plugin folder)");
        else PackChecks("SDK certs", GateExample, "certs-example");
    }

    /// <summary>v0.9.50: a plugin's default map: where TABTAK opens, and on the terrains it covers.</summary>
    static void DefaultMapChecks(string A, PluginHost host, string dir, string pack, string maps)
    {
        string json = Path.Combine(pack, "plugin.json"), plain = File.ReadAllText(json), src = File.ReadAllText(Path.Combine(maps, "TestIsland_Sat.xml"));
        string mission = Path.Combine(maps, "Mission_Sat.xml"), other = Path.Combine(maps, "OtherLand_Sat.xml"), island = Path.Combine(maps, "TestIsland_Sat.xml");
        File.WriteAllText(mission, src); File.WriteAllText(other, src);
        Func<string, string> with = d => plain.Replace("\"api\": 1,", "\"api\": 1, \"default_map\": " + d + ",");
        Func<Plugin> P = () => host.Plugins.First(x => x.Manifest.Folder == pack);
        Func<string, string> error = d => { File.WriteAllText(json, with(d)); return PluginManifest.Read(pack).Error ?? ""; };
        Check(A, "a default map that is not one of its maps is refused", () => error("{\"file\":\"Nope_Sat.xml\"}").Contains("default_map") && error("{\"file\":\"../maps/Mission_Sat.xml\"}").Contains("default_map") && error("\"x\"").Contains("default_map"));
        File.WriteAllText(json, with("{\"file\":\"Mission_Sat.xml\",\"terrains\":[\"TestIsland\"]}"));
        var world = Store.GetType().GetProperty("World"); object worldWas = world.GetValue(Store);
        string terrainWas = Live.Terrain, pinWas = Live.MapPin, pinTerrainWas = Live.MapPinTerrain; bool satWas = Live.StartOnSatellite, mapsWas = Live.TerrainMaps;
        Live.StartOnSatellite = true; Live.TerrainMaps = true; Live.MapPin = Live.MapPinTerrain = ""; Live.Imagery = island; Live.Terrain = "testisland";
        Action<string> report = w => { world.SetValue(Store, w); if (w != null) { Call(Form, "FollowTerrain", w); Pump(100); } };
        report(null);
        host.Load(dir); host.Enable(P()); Pump(300);
        Check(A, "turning the plugin on puts its default map up (" + P().Status + ")", () => P().On && Live.Imagery == mission);
        Check(A, "its page names the map TABTAK opens on", () => P().Manifest.Provides.Describe().Any(l => l.StartsWith("TABTAK opens on")));
        report("testisland");
        Check(A, "it stays up on a terrain it covers", () => Live.Imagery == mission);
        report("otherland");
        Check(A, "a terrain it does not cover gets its own map", () => Live.Imagery == other);
        report("testisland");
        Check(A, "back on a covered terrain it goes up again", () => Live.Imagery == mission);
        Call(Form, "UseMap", ((List<Tileset>)Call(Form, "AllMaps")).First(t => t.Path == island), true); report("testisland");
        Check(A, "another map picked by hand stays while the terrain does", () => Live.Imagery == island);
        Live.Terrain = "otherland"; Live.Imagery = other; report(null); Call(Form, "OpenOnSatellite");
        Check(A, "TABTAK opens on it, whatever terrain was last", () => Live.Imagery == mission);
        report("otherland");
        Check(A, "and leaves it when Arma turns out to be on a terrain it does not cover", () => Live.Imagery == other);
        Live.StartOnSatellite = false; report(null);
        Check(A, "with Open on satellite imagery off, the map used last is kept", () => !(bool)Call(Form, "OpenOnSatellite") && Live.Imagery == other);
        // Put the test pack back as it was, on.
        File.WriteAllText(json, plain); File.Delete(mission); File.Delete(other);
        world.SetValue(Store, worldWas); Live.Terrain = terrainWas; Live.MapPin = pinWas; Live.MapPinTerrain = pinTerrainWas; Live.StartOnSatellite = satWas; Live.TerrainMaps = mapsWas; Live.Imagery = island; Live.Save();
        host.Load(dir); host.Enable(P()); Pump(200);
    }

    static void PackChecks(string A, string real, string shot)
    {
        bool own = string.IsNullOrEmpty(real);
        var host = Form.PluginHostForChecks;
        string dir = Path.Combine(Path.GetTempPath(), "tabtak-pack-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string pack = Path.Combine(dir, "pack");
        CopyTree(own ? Path.Combine(Repo, "tests", "data", "content-pack") : real, pack);
        if (own)
        {
            // Elevation for "testisland", gzipped as a plugin would ship it.
            string cell = Path.Combine(pack, "elevation", "testisland", "DTED", "e010", "n10.dt0");
            WriteDted(cell, 10, 10, (la, lo) => 250);
            using (var i = File.OpenRead(cell)) using (var o = File.Create(cell + ".gz")) using (var z = new GZipStream(o, CompressionMode.Compress)) i.CopyTo(z);
            File.Delete(cell);
        }
        // Plugins that ask for what they may not.
        void Bad(string id, string provides, string extra = "")
        {
            Directory.CreateDirectory(Path.Combine(dir, id));
            File.WriteAllText(Path.Combine(dir, id, "plugin.json"), "{\"id\":\"" + id + "\",\"name\":\"" + id + "\"" + extra + ",\"provides\":" + provides + "}");
        }
        Bad("bad-path", "{\"map_sources\":\"../../secret\"}");
        Bad("bad-key", "{\"settings\":\"x\"}");
        File.Copy(Path.Combine(Repo, "tests", "data", "content-pack", "certs", "map.p12"), Path.Combine(dir, "map.p12"));
        Bad("bad-hosts", "{\"client_cert\":{\"p12\":\"map.p12\"}}");
        File.Move(Path.Combine(dir, "map.p12"), Path.Combine(dir, "bad-hosts", "map.p12"));
        Bad("bad-list", "{\"map_lists\":[\"http://maps.example.org/terrains.json\"]}");
        Bad("bad-perm", "{\"map_lists\":[\"https://maps.example.org/terrains.json\"]}", ",\"permissions\":[\"contacts\"]");

        string store = PluginHost.StoreFile;
        if (File.Exists(store)) File.Delete(store);
        string takMode = Live.TakBuiltIn, imagery = Live.Imagery, elevation = Live.Elevation, terrain = Live.Terrain, elevFolder = Live.ElevationFolder;
        bool startSat = Live.StartOnSatellite;
        // The TAK Server checks end on "no account for your slot", which rightly keeps any other account off: start without it.
        var armaField = typeof(MainForm).GetField("_armaAccount", BindingFlags.Instance | BindingFlags.NonPublic);
        var armaAccount = armaField.GetValue(Form); armaField.SetValue(Form, new MissionAccount());
        var me = Store.Self?.Event;
        Live.TakBuiltIn = own ? "always" : "off"; Live.PluginFolder = dir;
        Live.ElevationFolder = Path.Combine(dir, "none"); Live.Elevation = TerrainElevation.Mode; Live.Save();
        Call(Form, "ClosePanel"); Pump(100);
        host.Load(dir); Pump(200);
        Func<string, Plugin> P = id => host.Plugins.FirstOrDefault(x => x.Id == id);
        var p = host.Plugins.FirstOrDefault(x => x.Manifest.Folder == pack);
        var v = p?.Manifest.Provides;
        Check(A, "plugin.json with \"provides\" and no program is read (" + p?.Manifest.Error + ")", () => p != null && p.Manifest.Error == null && v != null && !p.Manifest.HasProgram);
        if (v == null) return;
        Check(A, "a folder outside the plugin, an unknown entry, a certificate with no map server, a plain http map list and permissions without a program are refused",
            () => P("bad-path").Manifest.Error.Contains("inside the plugin folder") && P("bad-key").Manifest.Error.Contains("unknown") && P("bad-hosts").Manifest.Error.Contains("hosts")
                  && P("bad-list").Manifest.Error.Contains("https") && P("bad-perm").Manifest.Error.Contains("program"));
        Func<List<Tileset>> maps = () => (List<Tileset>)Call(Form, "AllMaps");
        var names = v.MapSources == null ? new string[0] : Directory.GetFiles(v.MapSources).Select(Path.GetFileName).ToArray();
        Func<bool> nothing = () => BuiltInTak.Get()?.FromPlugin == null && PluginPacks.MapDirs.Length == 0 && PluginPacks.MapLists.Length == 0 && PluginPacks.ElevationRoots.Length == 0
            && !maps().Any(t => t.Path.StartsWith(dir)) && v.CertHosts.All(h => Offered("https://" + h + "/1/1/1.png").ConnectionGroupName == null);
        Check(A, "until it is turned on, nothing it provides is used", () => !p.On && nothing());

        ShowPageNow("plugin:" + p.Id);
        Check(A, "its page lists what it provides and says it has no program", () => Map.Side.Items.OfType<TextItem>().Count(t => t.Text.StartsWith("• ")) == v.Describe().Count
            && Map.Side.Items.OfType<TextItem>().Any(t => t.Text.StartsWith("It has no program")) && PanelButton("Turn on") != null);
        CheckPageRender(shot);
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        Shot(shot);

        PanelButton("Turn on").OnClick(); Pump(400);
        Check(A, "Turn on puts it on without starting anything (" + p.Status + ")", () => p.On && p.Status == "On" && p.Process == null);
        ShowPageNow("plugins");
        Check(A, "the Plugins page shows it as on", () => PanelButton("● " + p.Manifest.Name) != null);
        if (v.HasAccount)
        {
            var acc = BuiltInTak.Get();
            Check(A, $"its TAK Server account is ready: {acc?.Username} ({acc?.RoleLabel}), {BuiltInTak.Source}", () => acc != null && acc.FromPlugin == p.Manifest.Name && acc.Host == v.TakHost
                && acc.StreamPort == v.TakStreamPort && acc.Role == v.TakRole && acc.Cert.HasPrivateKey && acc.Ca != null && acc.Cert.NotAfter > DateTime.Now);
            // On Windows a certificate taken from an imported collection loses its key here, and TABTAK could not reconnect (0.9.46).
            Check(A, "its certificate keeps its key after a chain was built with it, as every TLS connection does", () =>
            {
                for (int i = 0; i < 3; i++)
                {
                    BuildChain(acc.Cert, acc.Ca);
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                }
                return acc.Cert.GetRSAPrivateKey().SignData(new byte[8], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).Length > 0;
            });
            ShowPageNow("takserver");
            Check(A, "the TAK Server page names the plugin the account is from", () => Map.Side.Items.OfType<TextItem>().Any(t => t.Text.StartsWith("Account " + acc.Username) && t.Text.Contains("(plugin " + p.Manifest.Name + ")")) && PanelButton("Use it:") != null);
            var link = (TakServerLink)Field(Form, "_tak");
            if (own) Check(A, "TABTAK connects with it", () => WaitFor(() => link.Profile?.FromPlugin == p.Manifest.Name));
        }
        if (v.HasCert)
        {
            Check(A, "its certificate goes to the map servers it names (" + string.Join(", ", v.CertHosts) + ")", () => v.CertHosts.All(h =>
            {
                var r = Offered("https://" + h + ":8448/1/1/1.png");
                return r.ClientCertificates.Count == 1 && r.ConnectionGroupName != null;
            }));
            Check(A, "and to no other server, and never over plain http", () => Offered("https://other.example.org/1/1/1.png").ConnectionGroupName == null
                && Offered("http://" + v.CertHosts[0] + "/1/1/1.png").ClientCertificates.Count == 0);
        }
        Check(A, $"its {names.Length} map(s) are listed", () => names.All(n => maps().Any(t => t.Path == Path.Combine(v.MapSources, n))));
        Check(A, "its map lists are checked with the map server's", () => v.MapLists.All(u => Terrain.CatalogUrls("").Contains(u)));
        var elev = v.Elevation == null ? new List<TerrainElevation.Entry>() : TerrainElevation.Index(v.Elevation);
        ReliefLayer Dem() => Map.Layers.OfType<ReliefLayer>().FirstOrDefault();
        foreach (var e in elev)
        {
            Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 10.2, 10.2, "Me").Replace("<detail>", "<detail><__armatak world=\"" + e.World + "\"/>"));
            Check(A, "its elevation is loaded for " + e.Name, () => WaitFor(() => Dem()?.Name == e.Name + " DTED", 15000) && !double.IsNaN(Dem().Grid.Max));
            if (Dem() != null) Results.Add($"NOTE  {A}: {e.Name} {Dem().Grid.Width} x {Dem().Grid.Height} posts, {Dem().Grid.Min:0} to {Dem().Grid.Max:0} m");
        }
        if (names.Length > 0)
        {
            var t = maps().First(x => x.Path == Path.Combine(v.MapSources, names[0]));
            Call(Form, "UseMap", t, true); Pump(200);
            Check(A, "one of its maps goes up", () => Live.Imagery == t.Path && Map.Layers.Any(l => !(l is ReliefLayer)));
        }

        // Approval survives a restart; a changed file ends it.
        host.Load(dir); p = host.Plugins.First(x => x.Manifest.Folder == pack);
        Check(A, "it is on again the next time TABTAK starts", () => p.On && PluginPacks.MapDirs.Length == (v.MapSources == null ? 0 : 1));

        if (own) DefaultMapChecks(A, host, dir, pack, v.MapSources);
        p = host.Plugins.First(x => x.Manifest.Folder == pack); v = p.Manifest.Provides;

        // A map list's files go with it.
        string ms = Path.Combine(dir, "ms"); Directory.CreateDirectory(ms);
        File.WriteAllText(Path.Combine(ms, "From_List.xml"), "x"); File.WriteAllText(Path.Combine(ms, "Other_List.xml"), "x"); File.WriteAllText(Path.Combine(ms, "Mine.xml"), "x");
        MapSync.Record(ms, new[] { new KeyValuePair<string, string>("From_List.xml", "https://a.example/terrains.json"), new KeyValuePair<string, string>("Other_List.xml", "https://b.example/terrains.json") });
        MapSync.Forget(ms, new[] { "https://a.example/terrains.json" });
        Check(A, "turning a map list off removes the files that came from it, and only those", () => !File.Exists(Path.Combine(ms, "From_List.xml")) && File.Exists(Path.Combine(ms, "Other_List.xml")) && File.Exists(Path.Combine(ms, "Mine.xml")));

        host.Disable(p); Pump(300);
        Check(A, "Turn off takes it all away: account, certificate, maps and elevation", () => !p.On && nothing() && WaitFor(() => Dem() == null));
        Check(A, "and its map comes down", () => !Live.Imagery.StartsWith(dir));

        host.Enable(p); Pump(200);
        File.AppendAllText(Path.Combine(pack, "plugin.json"), "\n");
        host.Load(dir); p = host.Plugins.First(x => x.Manifest.Folder == pack);
        Check(A, "after its files change it is off, and nothing it provides is used", () => !p.On && p.Status.StartsWith("Off: its files changed") && nothing());
        File.AppendAllText(Path.Combine(pack, "plugin.json"), "\n");
        host.Enable(p);
        Check(A, "files that changed since the page was opened can't be approved unseen", () => !p.On && p.Status.Contains("just changed") && nothing());

        if (File.Exists(store)) File.Delete(store);
        Live.PluginFolder = ""; Live.TakBuiltIn = takMode; Live.ElevationFolder = elevFolder; Live.Imagery = imagery; Live.Elevation = elevation; Live.Terrain = terrain; Live.Save();
        host.Load(PluginHost.DefaultFolder(Live));
        armaField.SetValue(Form, armaAccount);
        if (me != null)
        {
            Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", me.Lat, me.Lon, "Me"));
            Check(A, "own position is back for the checks that follow", () => WaitFor(() => Math.Abs(Store.Self.Event.Lat - me.Lat) < 0.001));
        }
        Call(Form, "ClosePanel"); Pump(100);
        try { Directory.Delete(dir, true); } catch { }
    }
}
