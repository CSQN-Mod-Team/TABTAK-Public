using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmaTakMap.Plugins
{
    /// <summary>
    /// v0.9.39: what a plugin gives TABTAK ("provides" in plugin.json): a TAK Server account, a client certificate for
    /// named map servers, map sources, map lists and elevation. TABTAK reads these files itself once the player turns
    /// the plugin on; nothing goes the other way (a plugin still never gets TABTAK's own login or certificates). A
    /// plugin that only provides things needs no program ("run" is left out) and nothing of it is started.
    /// </summary>
    public class PluginProvides
    {
        // tak_account
        public string TakP12, TakCa, TakPassword = "", TakHost, TakRole = "west";
        public int TakStreamPort = 8089, TakMissionPort = 8443, TakEnrollPort = 8446;
        // client_cert
        public string CertP12, CertPassword = "";
        public string[] CertHosts = new string[0];
        // folders in the plugin
        public string MapSources, Elevation;
        public string[] MapLists = new string[0];
        /// <summary>v0.9.50: the map TABTAK opens on (a file in map_sources), and the Arma terrains it covers.</summary>
        public string DefaultMap;
        public string[] DefaultMapTerrains = new string[0];

        public bool HasAccount => TakP12 != null;
        public bool HasCert => CertP12 != null;

        static readonly string[] Keys = { "tak_account", "client_cert", "map_sources", "map_lists", "elevation" };
        static readonly string[] Roles = { "west", "east", "guer", "civ" };
        static readonly Regex HostRx = new Regex(@"^[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?$", RegexOptions.CultureInvariant);
        const int MaxKeyFile = 256 * 1024;

        /// <summary>Reads and checks "provides". Throws FormatException with the reason when something is wrong.</summary>
        public static PluginProvides Read(Dictionary<string, object> d, string folder)
        {
            var r = new PluginProvides();
            var unknown = d.Keys.FirstOrDefault(k => !Keys.Contains(k));
            if (unknown != null) throw new FormatException("unknown \"provides\" entry \"" + unknown + "\" (it may need a newer TABTAK)");
            if (d.ContainsKey("tak_account"))
            {
                var t = d["tak_account"] as Dictionary<string, object> ?? throw new FormatException("tak_account must be an object");
                r.TakP12 = KeyFile(folder, t.S("p12"), "tak_account p12");
                if (t.S("ca") != null) r.TakCa = KeyFile(folder, t.S("ca"), "tak_account ca");
                r.TakPassword = t.S("password") ?? "";
                r.TakHost = (t.S("host") ?? "").Trim();
                if (!HostRx.IsMatch(r.TakHost)) throw new FormatException("tak_account needs a host");
                r.TakRole = (t.S("role") ?? "west").Trim().ToLowerInvariant();
                if (!Roles.Contains(r.TakRole)) throw new FormatException("tak_account role must be west, east, guer or civ");
                r.TakStreamPort = Port(t, "stream_port", 8089); r.TakMissionPort = Port(t, "mission_port", 8443); r.TakEnrollPort = Port(t, "enroll_port", 8446);
            }
            if (d.ContainsKey("client_cert"))
            {
                var c = d["client_cert"] as Dictionary<string, object> ?? throw new FormatException("client_cert must be an object");
                r.CertP12 = KeyFile(folder, c.S("p12"), "client_cert p12");
                r.CertPassword = c.S("password") ?? "";
                r.CertHosts = (c.L("hosts") ?? new List<object>()).OfType<string>().Select(h => h.Trim()).ToArray();
                if (r.CertHosts.Length == 0 || r.CertHosts.Any(h => !HostRx.IsMatch(h))) throw new FormatException("client_cert needs \"hosts\": the map servers that get it");
            }
            if (d.ContainsKey("map_sources")) r.MapSources = SubFolder(folder, d.S("map_sources"), "map_sources");
            if (d.ContainsKey("elevation")) r.Elevation = SubFolder(folder, d.S("elevation"), "elevation");
            if (d.ContainsKey("map_lists"))
            {
                r.MapLists = (d.L("map_lists") ?? new List<object>()).OfType<string>().Select(u => u.Trim()).ToArray();
                if (r.MapLists.Length == 0 || r.MapLists.Any(u => u.Contains('|') || !Uri.TryCreate(u, UriKind.Absolute, out var x) || !(x.Scheme == "https" || (x.Scheme == "http" && x.IsLoopback))))
                    throw new FormatException("map_lists must be https addresses");
            }
            if (d.Count == 0) throw new FormatException("\"provides\" is empty");
            return r;
        }

        /// <summary>
        /// v0.9.50: "default_map". It stands beside "provides", not in it: older TABTAKs refuse a plugin with a
        /// "provides" entry they don't know, and ignore this.
        /// </summary>
        public void ReadDefaultMap(object o)
        {
            var d = o as Dictionary<string, object> ?? throw new FormatException("default_map must be an object");
            string file = (d.S("file") ?? "").Trim();
            if (MapSources == null) throw new FormatException("default_map needs map_sources");
            if (file.Length == 0 || file.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || !Terrain.All(new[] { MapSources }, new string[0]).Any(t => string.Equals(Path.GetFileName(t.Path), file, StringComparison.OrdinalIgnoreCase)))
                throw new FormatException("default_map file must be a map in map_sources");
            DefaultMap = file;
            DefaultMapTerrains = (d.L("terrains") ?? new List<object>()).OfType<string>().Select(w => w.Trim().ToLowerInvariant()).Where(w => w.Length > 0).Distinct().ToArray();
        }

        static int Port(Dictionary<string, object> d, string key, int def)
        {
            double v = d.D(key, def);
            if (!(v >= 1 && v <= 65535)) throw new FormatException("tak_account " + key + " is not a port");
            return (int)v;
        }

        static string Inside(string folder, string rel, string what)
        {
            rel = (rel ?? "").Trim();
            if (rel.Length == 0) throw new FormatException(what + " is missing");
            if (Path.IsPathRooted(rel) || rel.Contains(':') || rel.Split('/', '\\').Contains("..")) throw new FormatException(what + " must be inside the plugin folder");
            return Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
        }

        static string KeyFile(string folder, string rel, string what)
        {
            string p = Inside(folder, rel, what);
            if (!File.Exists(p)) throw new FormatException(what + ": " + rel + " is not in the folder");
            if (new FileInfo(p).Length > MaxKeyFile) throw new FormatException(what + ": " + rel + " is too large");
            return p;
        }

        static string SubFolder(string folder, string rel, string what)
        {
            string p = Inside(folder, rel, what);
            if (!Directory.Exists(p)) throw new FormatException(what + ": there is no folder " + rel);
            return p;
        }

        /// <summary>What the plugin's page says it brings, one line each.</summary>
        public List<string> Describe()
        {
            var l = new List<string>();
            if (HasAccount) l.Add($"A TAK Server account ({new TakServerProfile { Role = TakRole }.RoleLabel}) on {TakHost}. While TABTAK is connected with it, your position, markers, drawings and chat go to that server");
            if (HasCert) l.Add("A certificate that opens the maps on " + string.Join(", ", CertHosts));
            if (MapSources != null)
            {
                int n = Terrain.All(new[] { MapSources }, new string[0]).Count;
                l.Add(n + (n == 1 ? " map" : " maps"));
            }
            if (DefaultMap != null) l.Add("TABTAK opens on its map " + Terrain.All(new[] { MapSources }, new string[0]).First(t => string.Equals(Path.GetFileName(t.Path), DefaultMap, StringComparison.OrdinalIgnoreCase)).Name);
            foreach (var u in MapLists) l.Add("Every map on " + u);
            if (Elevation != null) l.Add("Elevation for " + string.Join(", ", TerrainElevation.Index(Elevation).Select(e => e.Name).DefaultIfEmpty("no terrain (none found)")));
            return l;
        }

        /// <summary>The account's settings in the form BuiltInTak reads (the same as tabtak-tak.txt).</summary>
        public byte[] TakInfo() => Encoding.UTF8.GetBytes($"host = {TakHost}\nstream_port = {TakStreamPort}\nmission_port = {TakMissionPort}\nenroll_port = {TakEnrollPort}\nrole = {TakRole}\n");
    }

    /// <summary>What the plugins that are on provide, for the parts of TABTAK that use it.</summary>
    public static class PluginPacks
    {
        static string _key = "";
        static volatile string[] _mapDirs = new string[0], _mapLists = new string[0], _elevation = new string[0];
        public static string[] MapDirs => _mapDirs;
        public static string[] MapLists => _mapLists;
        public static string[] ElevationRoots => _elevation;
        static volatile PluginProvides _default;
        /// <summary>v0.9.50: the plugin content whose default map TABTAK opens on (the first by folder name), or null.</summary>
        public static PluginProvides DefaultMap => _default;

        /// <summary>
        /// Takes on what these plugins provide, instead of what was provided before. Returns false when nothing
        /// changed. Where two plugins bring an account, the first (by folder name) is used.
        /// </summary>
        /// <param name="reread">Read the files again even when the same plugins are on (Reload plugins).</param>
        public static bool Apply(IEnumerable<Plugin> on, bool reread = false)
        {
            var list = on.Where(p => p.Manifest.Provides != null).ToList();
            string key = string.Join("|", list.Select(p => p.Id + " " + p.Fingerprint + " " + p.Manifest.Folder));
            if (key == _key && (!reread || list.Count == 0)) return false;
            _key = key;

            var acc = list.FirstOrDefault(p => p.Manifest.Provides.HasAccount);
            try
            {
                if (acc == null) BuiltInTak.SetPlugin(null, null, null, null, null);
                else
                {
                    var v = acc.Manifest.Provides;
                    BuiltInTak.SetPlugin(acc.Manifest.Name, File.ReadAllBytes(v.TakP12), v.TakInfo(), v.TakCa == null ? null : File.ReadAllBytes(v.TakCa), v.TakPassword);
                    if (BuiltInTak.Get() == null) Problem(acc, "its TAK Server account can't be used: " + BuiltInTak.Source);
                }
            }
            catch (Exception ex) { BuiltInTak.SetPlugin(null, null, null, null, null); Problem(acc, "its TAK Server account can't be read: " + ex.Message); }

            var certs = new List<ClientCert.PluginCert>();
            foreach (var p in list.Where(p => p.Manifest.Provides.HasCert))
            {
                var v = p.Manifest.Provides;
                try { certs.Add(new ClientCert.PluginCert { Name = p.Manifest.Name, Hosts = v.CertHosts, Cert = new X509Certificate2(File.ReadAllBytes(v.CertP12), v.CertPassword, X509KeyStorageFlags.UserKeySet) }); }
                catch (Exception ex) { Problem(p, "its map certificate can't be read: " + ex.Message); }
            }
            ClientCert.SetPlugins(certs);

            _mapDirs = list.Select(p => p.Manifest.Provides.MapSources).Where(d => d != null).ToArray();
            _default = list.Select(p => p.Manifest.Provides).FirstOrDefault(v => v.DefaultMap != null);
            _mapLists = list.SelectMany(p => p.Manifest.Provides.MapLists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _elevation = list.Select(p => p.Manifest.Provides.Elevation).Where(d => d != null).ToArray();
            if (list.Count > 0) AppLog.Info("Provided by plugins: " + string.Join("; ", list.Select(p => p.Id + " " + p.Manifest.Version)));
            return true;
        }

        static void Problem(Plugin p, string text)
        {
            p.LastError = text; p.Note(text);
            AppLog.Warn("Plugin " + p.Id + ": " + text);
        }
    }
}
