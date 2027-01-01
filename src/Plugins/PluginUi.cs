using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using ArmaTakMap.Plugins;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.28: what plugins add to TABTAK, drawn by TABTAK itself (menu tiles, panel pages, map layers, right-click
    /// entries, details-page buttons, banners), the Settings > Plugins pages, and the events sent to plugins.
    /// The host and protocol are in Plugins/PluginHost.cs.
    /// </summary>
    public partial class MainForm
    {
        PluginHost _plugins;
        public PluginHost PluginHostForChecks => _plugins;
        /// <summary>The picture each plugin page display shows now, with the text it was made from.</summary>
        readonly Dictionary<string, (string Data, Bitmap Picture)> _pagePictures = new Dictionary<string, (string, Bitmap)>();
        readonly Dictionary<string, Bitmap> _pluginIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        class Bridge : IPluginUi
        {
            readonly MainForm _f;
            public Bridge(MainForm f) { _f = f; }
            public void Post(Action a)
            {
                if (_f.IsDisposed) return;
                if (_f.IsHandleCreated) { try { _f.BeginInvoke(a); } catch (InvalidOperationException) { } }
                else a();
            }
            public string Handle(Plugin p, string type, Dictionary<string, object> msg) => _f.HandlePlugin(p, type, msg);
            public void Changed() => _f.PluginsChanged();
            public void ProvidesChanged() => _f.PluginProvidesChanged();
            public Dictionary<string, object> Welcome(Plugin p) => _f.PluginWelcome(p);
        }

        void StartPlugins()
        {
            _plugins = new PluginHost(new Bridge(this))
            {
                ApprovedOnly = _settings.PluginsApprovedOnly, DevMode = _settings.PluginDevMode, Python = _settings.PluginPython,
            };
            _map.PluginOverlay = PaintPluginLayers;
            _map.HiddenElsewhere = () => _plugins == null || LayerFilter.Hidden.Count == 0 ? 0
                : _plugins.Plugins.Where(p => p.Connected).Sum(p => p.Layers.Values.Where(l => l.Visible && LayerFilter.IsHidden(PluginLayerKey(p.Manifest.Id, l.Id))).Sum(l => l.Items.Count));
            _map.PluginTap = PluginTapAt;
            // (v0.9.46: the empty-map menu is put together by InitNavigate, plugins' entries after TABTAK's own.)
            _store.Chat.Received += m =>
            {
                if (m.Outgoing || m.Notice) return;
                new Bridge(this).Post(() => _plugins?.Broadcast(p => p.Has(Perm.ChatRead), new Dictionary<string, object>
                {
                    ["type"] = "chat", ["conversation"] = m.Conversation, ["from"] = m.From, ["text"] = m.Text,
                    ["time"] = m.Time.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                }));
            };
            _store.PluginData += ev => new Bridge(this).Post(() => PluginArmaData(ev));
            _plugins.Load(PluginHost.DefaultFolder(_settings));
            if (_settings.PluginDevMode) AppLog.Warn("Plugin developer mode is on: plugins stay on when their files change.");
        }

        void StopPlugins() { _plugins?.Dispose(); }

        void PluginsChanged()
        {
            _dirty = true;
            _map.Invalidate();
            if (_page != null && (_page == "menu" || _page == "plugins" || _page.StartsWith("plugin:", StringComparison.Ordinal))) ShowPage(_page);
            else if (_page == "radios" || (_page == "harris" || _page == "harris-ch") && HarrisStandIn(out _) != null) ShowPage("radios");
            else if (_page != null && _page.StartsWith("pp:", StringComparison.Ordinal) && !PluginPageExists(_page)) ClosePanel();
        }

        Dictionary<string, object> PluginWelcome(Plugin p)
        {
            var d = new Dictionary<string, object>
            {
                ["tabtak"] = Settings.AppVersion, ["api"] = PluginManifest.ApiVersion, ["permissions"] = p.Manifest.Permissions.ToList(),
                ["data_dir"] = PluginHost.DataDir(p.Id), ["callsign"] = MyName,
            };
            if (p.Has(Perm.Position)) { d["self_uid"] = _store.SelfUid; d["world"] = _store.World; }
            // A plugin that connects late still gets the current position and view: send them again on the next tick.
            _pluginSelfSent = _pluginViewSent = null; _pluginTickAt = DateTime.MinValue;
            return d;
        }

        // ---------- events to plugins (on the timer) ----------

        DateTime _pluginTickAt;
        string _pluginSelfSent, _pluginViewSent;
        readonly Dictionary<string, CotEvent> _pluginSeen = new Dictionary<string, CotEvent>();

        void PluginTick()
        {
            if (_plugins == null || !_plugins.Plugins.Any(p => p.Connected)) return;
            if (DateTime.UtcNow - _pluginTickAt < TimeSpan.FromSeconds(1)) return;
            _pluginTickAt = DateTime.UtcNow;
            var me = _store.Self?.Event;
            if (me != null)
            {
                var self = new Dictionary<string, object>
                {
                    ["type"] = "self", ["uid"] = me.Uid, ["callsign"] = me.Callsign, ["lat"] = me.Lat, ["lon"] = me.Lon,
                    ["hae"] = double.IsNaN(me.Hae) ? null : (object)me.Hae, ["course"] = double.IsNaN(me.Course) ? null : (object)me.Course,
                    ["speed"] = double.IsNaN(me.Speed) ? null : (object)me.Speed, ["world"] = _store.World,
                };
                string key = Json.Write(self);
                if (key != _pluginSelfSent) { _pluginSelfSent = key; _plugins.Broadcast(p => p.Has(Perm.Position), self); }
            }
            var view = new Dictionary<string, object> { ["type"] = "view", ["lat"] = Math.Round(_map.View.CenterLat, 6), ["lon"] = Math.Round(_map.View.CenterLon, 6), ["zoom"] = Math.Round(_map.View.Zoom, 2) };
            string vkey = Json.Write(view);
            if (vkey != _pluginViewSent) { _pluginViewSent = vkey; _plugins.Broadcast(p => true, view); }

            if (!_plugins.Plugins.Any(p => p.Connected && p.WantsContacts && p.Has(Perm.Contacts))) { _pluginSeen.Clear(); return; }
            var now = _store.Snapshot();
            var live = new HashSet<string>();
            foreach (var t in now)
            {
                var ev = t.Event;
                live.Add(ev.Uid);
                if (_pluginSeen.TryGetValue(ev.Uid, out var was) && ReferenceEquals(was, ev)) continue;
                _pluginSeen[ev.Uid] = ev;
                var msg = ContactJson(ev, t);
                bool self = ev.Uid == _store.SelfUid;
                _plugins.Broadcast(p => WantsContact(p, ev) && (!self || p.Has(Perm.Position)), msg);
            }
            foreach (var gone in _pluginSeen.Keys.Where(k => !live.Contains(k)).ToList())
            {
                var ev = _pluginSeen[gone];
                _pluginSeen.Remove(gone);
                _plugins.Broadcast(p => WantsContact(p, ev), new Dictionary<string, object> { ["type"] = "contact.removed", ["uid"] = gone });
            }
        }

        static bool WantsContact(Plugin p, CotEvent ev) =>
            p.Connected && p.WantsContacts && p.Has(Perm.Contacts) && (p.ContactTypes.Length == 0 || p.ContactTypes.Any(t => ev.Type.StartsWith(t, StringComparison.Ordinal)));

        Dictionary<string, object> ContactJson(CotEvent ev, Track t)
        {
            var d = new Dictionary<string, object>
            {
                ["type"] = "contact", ["uid"] = ev.Uid, ["cot_type"] = ev.Type, ["how"] = ev.How, ["callsign"] = ev.Callsign,
                ["lat"] = ev.Lat, ["lon"] = ev.Lon, ["hae"] = double.IsNaN(ev.Hae) ? null : (object)ev.Hae,
                ["course"] = double.IsNaN(ev.Course) ? null : (object)ev.Course, ["speed"] = double.IsNaN(ev.Speed) ? null : (object)ev.Speed,
                ["remarks"] = ev.Remarks, ["sidc"] = ev.Sidc, ["group"] = ev.GroupName, ["role"] = ev.GroupRole,
                ["drawing"] = ev.IsDrawing, ["live"] = ev.IsLive, ["mine"] = t?.Package == MinePackage, ["self"] = ev.Uid == _store.SelfUid,
            };
            if (ev.Points.Count > 0) d["points"] = ev.Points.Select(q => (object)new List<object> { q.Lat, q.Lon }).ToList();
            if (ev.HasEllipse) { d["ellipse"] = new Dictionary<string, object> { ["major"] = ev.EllipseMajor, ["minor"] = ev.EllipseMinor, ["angle"] = ev.EllipseAngle }; }
            if (ev.StrokeArgb.HasValue) d["color"] = HexColor(Color.FromArgb(ev.StrokeArgb.Value));
            return d;
        }

        static string HexColor(Color c) => "#" + c.A.ToString("x2") + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");

        static Color ParseColor(string s, Color def)
        {
            s = (s ?? "").Trim().TrimStart('#');
            if (s.Length != 6 && s.Length != 8) return def;
            if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return def;
            return s.Length == 6 ? Color.FromArgb(255, Color.FromArgb((int)v)) : Color.FromArgb((int)v);
        }

        void SendPluginEvent(Plugin p, string type, Dictionary<string, object> fields)
        {
            fields["type"] = type;
            _plugins?.Send(p, fields);
        }

        // ---------- requests from plugins ----------

        string HandlePlugin(Plugin p, string type, Dictionary<string, object> m)
        {
            switch (type)
            {
                case "log":
                    { string text = m.S("text") ?? ""; p.Note("log: " + (text.Length > 16384 ? text.Substring(0, 16384) + "…" : text)); }
                    return null;
                case "subscribe":
                    if (!p.Has(Perm.Contacts)) return "needs the \"contacts\" permission";
                    p.WantsContacts = m.B("contacts", true);
                    p.ContactTypes = (m.L("types") ?? new List<object>()).OfType<string>().Take(50).ToArray();
                    _pluginSeen.Clear(); _pluginTickAt = DateTime.MinValue; // a new subscriber gets everything already on the map
                    if (p.WantsContacts)
                        foreach (var t in _store.Snapshot())
                            if (WantsContact(p, t.Event) && (t.Event.Uid != _store.SelfUid || p.Has(Perm.Position))) _plugins.Send(p, ContactJson(t.Event, t));
                    return null;
                case "tile.add":
                {
                    string id = Id(m); if (id == null) return "tile needs an id";
                    if (p.Tiles.Count >= 4 && !p.Tiles.Any(t => t.Id == id)) return "at most 4 menu tiles per plugin";
                    p.Tiles.RemoveAll(t => t.Id == id);
                    p.Tiles.Add(new PluginTile { Id = id, Name = Clip(m.S("name") ?? p.Manifest.Name, 24), Glyph = m.S("glyph") ?? "puzzle", Icon = m.S("icon"), Replaces = m.S("replaces") });
                    PluginsChanged();
                    return null;
                }
                case "tile.remove": p.Tiles.RemoveAll(t => t.Id == m.S("id")); PluginsChanged(); return null;
                case "page.set":
                {
                    string id = m.S("page"); if (string.IsNullOrEmpty(id) || id.Length > 64) return "page needs a \"page\" name";
                    if (p.Pages.Count >= 32 && !p.Pages.ContainsKey(id)) return "at most 32 pages per plugin";
                    var items = (m.L("items") ?? new List<object>()).OfType<Dictionary<string, object>>().Take(300).ToList();
                    p.Pages[id] = new PluginPage { Id = id, Title = Clip(m.S("title") ?? p.Manifest.Name, 60), Items = items };
                    if (_page == "pp:" + p.Id + ":" + id) ShowPage(_page);
                    return null;
                }
                case "page.open":
                {
                    string id = m.S("page");
                    if (id == null || !p.Pages.ContainsKey(id)) return "no page \"" + id + "\" (send page.set first)";
                    ShowPage("pp:" + p.Id + ":" + id);
                    return null;
                }
                case "page.close":
                    if (_page != null && _page.StartsWith("pp:" + p.Id + ":")) ClosePanel();
                    return null;
                case "layer.set":
                case "layer.update":
                {
                    string id = m.S("layer"); if (string.IsNullOrEmpty(id) || id.Length > 64) return "layer needs a \"layer\" name";
                    if (!p.Layers.TryGetValue(id, out var layer))
                    {
                        if (p.Layers.Count >= 16) return "at most 16 layers per plugin";
                        p.Layers[id] = layer = new PluginLayer { Id = id, Name = p.Manifest.Name, Order = p.Layers.Count };
                    }
                    if (m.S("name") != null) layer.Name = Clip(m.S("name"), 40);
                    if (m.ContainsKey("visible")) layer.Visible = m.B("visible", true);
                    if (type == "layer.set") layer.Items.Clear();
                    foreach (var rid in (m.L("remove") ?? new List<object>()).OfType<string>()) layer.Items.Remove(rid);
                    int total = p.Layers.Values.Sum(l => l.Items.Count);
                    foreach (var o in (m.L("items") ?? new List<object>()).OfType<Dictionary<string, object>>())
                    {
                        var it = ParseMapItem(o, out string err);
                        if (it == null) return err;
                        if (!layer.Items.ContainsKey(it.Id) && ++total > PluginHost.MaxItems) return "at most " + PluginHost.MaxItems + " map items per plugin";
                        layer.Items[it.Id] = it;
                    }
                    _dirty = true; _map.Invalidate();
                    return null;
                }
                case "layer.remove": p.Layers.Remove(m.S("layer") ?? ""); _dirty = true; _map.Invalidate(); return null;
                case "context.add":
                case "details.add":
                {
                    string id = Id(m); if (id == null) return "needs an id";
                    var list = type == "context.add" ? p.ContextActions : p.DetailActions;
                    if (list.Count >= 8 && !list.Any(a => a.Id == id)) return "at most 8 per plugin";
                    list.RemoveAll(a => a.Id == id);
                    string target = (m.S("target") ?? "contact").ToLowerInvariant();
                    if (!new[] { "contact", "map", "any" }.Contains(target)) return "target must be contact, map or any";
                    list.Add(new PluginAction { Id = id, Label = Clip(m.S("label") ?? id, 40), Target = target, Types = m.S("types") ?? "" });
                    if (_page == "details") ShowPage("details");
                    return null;
                }
                case "context.remove": p.ContextActions.RemoveAll(a => a.Id == m.S("id")); return null;
                case "details.remove": p.DetailActions.RemoveAll(a => a.Id == m.S("id")); if (_page == "details") ShowPage("details"); return null;
                case "banner":
                {
                    string text = Clip(m.S("text") ?? "", 200);
                    if (text.Length == 0) return "banner needs text";
                    _map.Toast = p.Manifest.Name + ": " + text;
                    _map.ToastUntil = DateTime.UtcNow.AddSeconds(Math.Max(2, Math.Min(30, m.D("seconds", 6))));
                    _map.ToastClicked = p.Pages.Count > 0 ? (Action)(() => ShowPage("pp:" + p.Id + ":" + p.Pages.Keys.First())) : null;
                    _dirty = true; _map.Invalidate();
                    return null;
                }
                case "map.goto":
                {
                    if (!p.Has(Perm.Map)) return "needs the \"map\" permission";
                    double lat = m.D("lat"), lon = m.D("lon");
                    if (double.IsNaN(lat) || double.IsNaN(lon) || Math.Abs(lat) > 85 || Math.Abs(lon) > 180) return "map.goto needs lat and lon";
                    _map.FollowSelf = false;
                    double z = m.D("zoom");
                    if (!double.IsNaN(z)) _map.View.Zoom = Math.Max(1, Math.Min(22, z));
                    _map.CenterOn(lat, lon);
                    return null;
                }
                case "chat.send":
                {
                    if (!p.Has(Perm.ChatSend)) return "needs the \"chat.send\" permission";
                    string to = m.S("to") ?? CotWriter.AllChatRooms;
                    string text = Clip(m.S("text") ?? "", 1000);
                    AppLog.Info($"Plugin {p.Id} sends chat to {AppLog.Name(to)}");
                    return SendChat(to, text);
                }
                case "cot.send": return PluginSendCot(p, m);
                case "arma.send": return PluginArmaSend(p, m);
                case "map.pick": return PluginMapPick(p, m);
                case "cot.delete":
                {
                    if (!p.Has(Perm.CotSend)) return "needs the \"cot.send\" permission";
                    string uid = m.S("uid");
                    if (uid == null || !p.SentUids.Contains(uid)) return "a plugin can only delete what it sent";
                    var ev = Find(uid);
                    string err = SendOut(CotWriter.Delete(uid, ev?.Type ?? "b-m-p-s-m"));
                    _store.Remove(uid); p.SentUids.Remove(uid); _dirty = true;
                    return err;
                }
                default: return "unknown message type \"" + type + "\"";
            }
        }

        static string Id(Dictionary<string, object> m)
        {
            string id = m.S("id");
            return string.IsNullOrEmpty(id) || id.Length > 64 ? null : id;
        }

        static string Clip(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n);

        static PluginMapItem ParseMapItem(Dictionary<string, object> o, out string err)
        {
            err = null;
            var it = new PluginMapItem
            {
                Id = o.S("id") ?? "", Kind = (o.S("kind") ?? "point").ToLowerInvariant(), Label = Clip(o.S("label") ?? "", 60),
                Sidc = o.S("sidc"), Icon = o.S("icon"), Glyph = o.S("glyph"),
                Lat = o.D("lat"), Lon = o.D("lon"), RadiusM = o.D("radius", 0),
                Color = ParseColor(o.S("color"), Color.White), Fill = ParseColor(o.S("fill"), Color.Empty),
                Width = (float)Math.Max(0.5, Math.Min(12, o.D("width", 2))), Size = (float)Math.Max(6, Math.Min(96, o.D("size", 24))),
                Dashed = o.B("dashed"),
            };
            if (it.Id.Length == 0 || it.Id.Length > 64) { err = "every map item needs an id"; return null; }
            if (!new[] { "point", "line", "area", "circle", "text" }.Contains(it.Kind)) { err = "kind must be point, line, area, circle or text"; return null; }
            foreach (var q in (o.L("points") ?? new List<object>()).OfType<List<object>>().Take(2000))
                if (q.Count >= 2 && q[0] is double a && q[1] is double b && Math.Abs(a) <= 90 && Math.Abs(b) <= 180) it.Points.Add(new GeoPoint(a, b));
            bool needsPoint = it.Kind == "point" || it.Kind == "circle" || it.Kind == "text";
            if (needsPoint && (double.IsNaN(it.Lat) || double.IsNaN(it.Lon) || Math.Abs(it.Lat) > 90 || Math.Abs(it.Lon) > 180)) { err = it.Kind + " " + it.Id + " needs lat and lon"; return null; }
            if ((it.Kind == "line" || it.Kind == "area") && it.Points.Count < 2) { err = it.Kind + " " + it.Id + " needs at least 2 points"; return null; }
            if (it.Kind == "circle" && !(it.RadiusM > 0 && it.RadiusM < 2e7)) { err = "circle " + it.Id + " needs a radius in metres"; return null; }
            if (it.Kind == "area" || it.Kind == "line") { it.Lat = it.Points.Average(q => q.Lat); it.Lon = it.Points.Average(q => q.Lon); }
            return it;
        }

        static readonly string[] PluginBlockedTypes = { "y-", "t-x-", "b-t-f" };

        string PluginSendCot(Plugin p, Dictionary<string, object> m)
        {
            if (!p.Has(Perm.CotSend)) return "needs the \"cot.send\" permission";
            CotEvent ev;
            string xml;
            if (m.O("marker") is Dictionary<string, object> mk)
            {
                ev = new CotEvent
                {
                    Uid = mk.S("uid") ?? ("plugin." + p.Id + "." + Guid.NewGuid().ToString("N").Substring(0, 12)),
                    Type = mk.S("type") ?? "b-m-p-s-m", Lat = mk.D("lat"), Lon = mk.D("lon"),
                    Callsign = Clip(mk.S("callsign") ?? "", 60), Remarks = Clip(mk.S("remarks") ?? "", 2000), How = "h-g-i-g-o",
                    Time = DateTime.UtcNow, Stale = DateTime.UtcNow + CotWriter.MarkLife,
                };
                if (mk.S("color") != null) ev.StrokeArgb = ParseColor(mk.S("color"), Color.Red).ToArgb();
                if (double.IsNaN(ev.Lat) || double.IsNaN(ev.Lon) || Math.Abs(ev.Lat) > 90 || Math.Abs(ev.Lon) > 180) return "marker needs lat and lon";
                xml = CotWriter.Marker(ev);
            }
            else
            {
                xml = m.S("xml");
                if (string.IsNullOrEmpty(xml) || xml.Length > 64 * 1024) return "cot.send needs \"marker\" or \"xml\" (at most 64 KB)";
                var evs = CotParser.Parse(xml);
                if (evs.Count != 1) return "xml must hold exactly one <event>";
                ev = evs[0];
                // Send what was checked, not the text as given: anything after the one event is dropped.
                if (ev.Source != null) xml = ev.Source.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
            }
            if (PluginBlockedTypes.Any(b => ev.Type.StartsWith(b, StringComparison.Ordinal))) return "type " + ev.Type + " can't be sent by a plugin (use chat.send or cot.delete)";
            if (ev.Uid == _store.SelfUid || ev.Uid == MyUid) return "a plugin can't send as your own position";
            if (!p.SentUids.Contains(ev.Uid) && _store.Snapshot().Any(t => t.Event.Uid == ev.Uid)) return "uid " + ev.Uid + " belongs to something already on the map";
            if (p.SentUids.Count >= 2000 && !p.SentUids.Contains(ev.Uid)) return "at most 2000 items sent per plugin";
            string err = SendOut(xml);
            if (err != null) return err;
            AppLog.Info($"Plugin {p.Id} sent {ev.Type} uid {AppLog.Uid(ev.Uid)}");
            p.SentUids.Add(ev.Uid);
            _store.Apply(ev, FeedRole.Team);   // shown here too
            _plugins.Send(p, new Dictionary<string, object> { ["type"] = "sent", ["uid"] = ev.Uid, ["req"] = m.S("req") });
            return null;
        }

        // ---------- menu tiles and pages ----------

        /// <summary>
        /// The running plugin whose tile takes the place of Radios > Harris ("replaces": "harris"), or null. The first
        /// one wins; a second keeps its tile in the menu. The built-in page comes back when the plugin stops.
        /// </summary>
        Plugin HarrisStandIn(out PluginTile tile)
        {
            tile = null;
            if (_plugins == null) return null;
            foreach (var p in _plugins.Plugins.Where(x => x.Connected))
                if ((tile = p.Tiles.ToList().FirstOrDefault(t => t.Replaces == "harris")) != null) return p;
            return null;
        }

        /// <summary>A page of the plugin that stands in for Radios > Harris: it belongs to the Radios tool.</summary>
        bool OnHarrisStandIn => _page != null && HarrisStandIn(out _) is Plugin p && _page.StartsWith("pp:" + p.Id + ":");

        static string PluginTileKey(Plugin p, string tileId) => "plugin:" + Uri.EscapeDataString(p.Id) + "/" + Uri.EscapeDataString(tileId);

        void AddPluginTiles(TilesItem grid)
        {
            if (_plugins == null) return;
            var hidden = Hidden;
            HarrisStandIn(out var harris);
            foreach (var p in _plugins.Plugins.Where(x => x.Connected))
                foreach (var t in p.Tiles.ToList())
                {
                    if (t == harris) continue;   // it is under Radios
                    var plugin = p; string id = t.Id;
                    string key = PluginTileKey(p, id);
                    bool isHidden = hidden.Contains(key);
                    // A plugin's tile can't go on the top bar: Edit top bar shows it only to hide it or bring it back.
                    if (_editToolbar ? !_hideTools && !isHidden : isHidden) continue;
                    grid.Tiles.Add(new Tile
                    {
                        Name = t.Name, Glyph = t.Glyph, Image = PluginIcon(p, t.Icon, 64),
                        On = _page != null && _page.StartsWith("pp:" + p.Id + ":"),
                        Dimmed = isHidden,
                        OnClick = () =>
                        {
                            if (_editToolbar) { ToggleHidden(key); ShowPage("menu"); return; }
                            SendPluginEvent(plugin, "tile", new Dictionary<string, object> { ["id"] = id });
                        },
                    });
                }
        }

        /// <summary>A PNG from the plugin's folder (at most 1 MB, drawn at most 256 px), or null.</summary>
        Bitmap PluginIcon(Plugin p, string rel, int max)
        {
            if (string.IsNullOrEmpty(rel) || Path.IsPathRooted(rel) || rel.Split('/', '\\').Contains("..")) return null;
            string path = Path.Combine(p.Manifest.Folder, rel);
            string key = path + "|" + max;
            if (_pluginIcons.TryGetValue(key, out var b)) return b;
            Bitmap bmp = null;
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length < (1 << 20))
                    using (var src = new Bitmap(path))
                    {
                        float k = Math.Min(1f, (float)max / Math.Max(src.Width, src.Height));
                        bmp = new Bitmap(src, Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k)));
                    }
            }
            catch { bmp = null; }
            _pluginIcons[key] = bmp;
            return bmp;
        }

        const int MaxPictureBytes = 512 * 1024, MaxPictureSide = 1024;

        /// <summary>The picture of a plugin page's display: a base64 PNG, at most 512 KB and 1024 px a side. Null when there
        /// is none or it can't be used, so the display shows its lines. Kept until the plugin sends another for that place.</summary>
        Bitmap PagePicture(string place, string data)
        {
            if (_pagePictures.TryGetValue(place, out var had))
            {
                if (had.Data == data) return had.Picture;
                _pagePictures.Remove(place);
                had.Picture?.Dispose();
            }
            if (string.IsNullOrEmpty(data)) return null;
            var picture = DecodePicture(data);
            _pagePictures[place] = (data, picture);
            return picture;
        }

        internal static Bitmap DecodePicture(string data)
        {
            try
            {
                if (data.Length > MaxPictureBytes / 3 * 4 + 8) return null;
                var png = Convert.FromBase64String(data);
                // The size is read from the PNG's header first, so a small file can't ask for a huge picture.
                byte[] start = { 137, 80, 78, 71, 13, 10, 26, 10 };
                if (png.Length < 33 || !png.Take(8).SequenceEqual(start)) return null;
                int Size(int at) => png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
                int w = Size(16), h = Size(20);
                if (w < 1 || h < 1 || w > MaxPictureSide || h > MaxPictureSide || h > 2 * w) return null;
                using (var ms = new MemoryStream(png)) using (var src = new Bitmap(ms)) return new Bitmap(src);
            }
            catch { return null; }
        }

        Plugin PluginById(string id) => _plugins?.Plugins.FirstOrDefault(p => p.Id == id);

        bool PluginPageExists(string page)
        {
            var parts = page.Split(new[] { ':' }, 3);
            return parts.Length == 3 && PluginById(parts[1]) is Plugin p && p.Connected && p.Pages.ContainsKey(parts[2]);
        }

        bool BuildPluginPages(string page)
        {
            if (page == "plugins") { BuildPluginsPage(); return true; }
            if (page.StartsWith("plugin:", StringComparison.Ordinal)) { BuildPluginInfoPage(page.Substring(7)); return true; }
            if (page.StartsWith("pp:", StringComparison.Ordinal)) { BuildPluginPage(page); return true; }
            return false;
        }

        void BuildPluginPage(string page)
        {
            var parts = page.Split(new[] { ':' }, 3);
            var p = parts.Length == 3 ? PluginById(parts[1]) : null;
            if (p == null || !p.Connected || !p.Pages.TryGetValue(parts[2], out var pg)) { Side.Title = "Plugin"; Side.Text("This plugin page is gone (the plugin stopped).", Color.Gray); return; }
            Side.Title = pg.Title;
            string pid = pg.Id;
            void Ev(string type, Dictionary<string, object> f) { f["page"] = pid; SendPluginEvent(p, type, f); }
            foreach (var it in pg.Items)
            {
                string kind = it.S("type") ?? "text", id = it.S("id") ?? "";
                switch (kind)
                {
                    case "heading": Side.Heading(Clip(it.S("text"), 80)); break;
                    case "text": Side.Text(Clip(it.S("text"), 2000), ParseColor(it.S("color"), Color.Silver), (float)Math.Max(9, Math.Min(22, it.D("size", 13)))); break;
                    case "button":
                        Side.Button(Clip(it.S("text"), 60), () => Ev("click", new Dictionary<string, object> { ["id"] = id }), it.B("accent"), it.B("half"));
                        break;
                    case "check":
                    {
                        var c = Side.Add(new PluginCheckItem { Text = Clip(it.S("text"), 120), Value = it.B("value") });
                        c.Toggled = v => Ev("check", new Dictionary<string, object> { ["id"] = id, ["value"] = v });
                        break;
                    }
                    case "field":
                    {
                        if (it.S("label") is string label) Side.Text(Clip(label, 120), Color.Silver, 12);
                        var f = Side.Add(new FieldItem { Value = Clip(it.S("value") ?? "", 240), Numeric = it.B("numeric"), FreeText = !it.B("numeric"), Password = it.B("password"), MaxLength = 240 });
                        f.Changed = () => Ev("field", new Dictionary<string, object> { ["id"] = id, ["value"] = f.Value, ["enter"] = false });
                        f.OnEnter = () => { Side.Focused = null; Ev("field", new Dictionary<string, object> { ["id"] = id, ["value"] = f.Value, ["enter"] = true }); _map.Invalidate(); };
                        break;
                    }
                    case "keys":
                    {
                        var grid = Side.Add(new PickerGridItem { Columns = (int)Math.Max(1, Math.Min(6, it.D("columns", 3))), KeyHeight = (float)Math.Max(28, Math.Min(80, it.D("height", 40))) });
                        // A "slider" stands in place of the keys, which are what a TABTAK without one shows.
                        if (it.O("slider") is Dictionary<string, object> sl)
                        {
                            string sid = sl.S("id") ?? "";
                            double min = sl.D("min", 0), max = Math.Max(min, sl.D("max", 100)), step = Math.Max(0.01, sl.D("step", 1));
                            grid.Slider = new PanelSlider { Id = p.Id + "/" + pid + ":" + sid, Min = min, Max = max, Step = step, Value = Math.Max(min, Math.Min(max, sl.D("value", min))),
                                Set = v => Ev("click", new Dictionary<string, object> { ["id"] = sid + v.ToString("0.##", CultureInfo.InvariantCulture) }) };
                            break;
                        }
                        GridKey Make(Dictionary<string, object> k, GridKey key)
                        {
                            string kid = k.S("id") ?? "";
                            key.Text = Clip(k.S("text") ?? "", 20); key.Sub = k.S("sub"); key.On = k.B("on"); key.Dim = k.B("dim");
                            if (kid.Length > 0) key.OnClick = () => Ev("click", new Dictionary<string, object> { ["id"] = kid });
                            return key;
                        }
                        foreach (var k in (it.L("keys") ?? new List<object>()).OfType<Dictionary<string, object>>().Take(60))
                        {
                            // A key with "options" opens them as a list; a tap on one is its click.
                            if (k.L("options") is List<object> options)
                                grid.Keys.Add(Make(k, new PickerKey { ListId = p.Id + "/" + pid + ":" + (k.S("id") ?? ""), Options = options.OfType<Dictionary<string, object>>().Take(100).Select(o => Make(o, new GridKey())).ToList() }));
                            else grid.Keys.Add(Make(k, new GridKey()));
                        }
                        break;
                    }
                    case "table":
                    {
                        var cols = (it.L("columns") ?? new List<object>()).Select(o => Clip(Convert.ToString(o, CultureInfo.InvariantCulture), 40)).Take(8).ToArray();
                        if (cols.Length == 0) break;
                        var w = (it.L("weights") ?? new List<object>()).OfType<double>().Select(x => (float)Math.Max(0.1, x)).ToList();
                        while (w.Count < cols.Length) w.Add(1);
                        var tbl = Side.Add(new TableItem { Columns = cols, Weights = w.Take(cols.Length).ToArray(), Empty = Clip(it.S("empty") ?? "Nothing yet.", 80) });
                        foreach (var r in (it.L("rows") ?? new List<object>()).OfType<Dictionary<string, object>>().Take(500))
                        {
                            string rid = r.S("id");
                            tbl.Rows.Add(new TableRow
                            {
                                Cells = (r.L("cells") ?? new List<object>()).Select(o => Clip(Convert.ToString(o, CultureInfo.InvariantCulture), 80)).ToArray(),
                                Color = ParseColor(r.S("color"), Color.White),
                                OnClick = rid == null ? null : (Action)(() => Ev("row", new Dictionary<string, object> { ["id"] = id, ["row"] = rid })),
                            });
                        }
                        break;
                    }
                    case "display":
                        Side.Add(new KduDisplayItem { Lines = (it.L("lines") ?? new List<object>()).Select(o => Clip(Convert.ToString(o, CultureInfo.InvariantCulture), 40)).Take(12).ToArray(), Transmitting = it.B("tx"),
                            Picture = PagePicture(page + ":" + pg.Items.IndexOf(it), it.S("image")) });
                        break;
                }
            }
            Side.Text(p.Manifest.Name + " " + p.Manifest.Version + " (plugin)", Color.Gray, 11);
        }

        /// <summary>A plugin page's tick box: tells the plugin when it is ticked or cleared.</summary>
        class PluginCheckItem : CheckItem
        {
            public Action<bool> Toggled;
            public override Action Click(Point pt, SidePanel p) => () => { Value = !Value; Toggled?.Invoke(Value); };
        }

        string PluginsSummary()
        {
            if (_plugins == null || _plugins.Plugins.Count == 0) return "none";
            int on = _plugins.Plugins.Count(p => p.On);
            return on + " on of " + _plugins.Plugins.Count;
        }

        // ---------- installing by drag and drop (v0.9.50) ----------

        /// <summary>What the last install said about a plugin, shown on its page until it is turned on.</summary>
        readonly Dictionary<string, string> _pluginNews = new Dictionary<string, string>();
        string _pluginInstallErrors;

        /// <summary>Installs the plugins among these files and folders, and returns the rest.</summary>
        List<string> InstallPlugins(IEnumerable<string> files)
        {
            var rest = new List<string>();
            var found = new List<PluginInstall.Source>();
            foreach (var f in files)
            {
                var s = PluginInstall.Find(f);
                if (s.Count == 0) rest.Add(f); else found.AddRange(s);
            }
            if (found.Count == 0 || _plugins == null) return rest;
            _pluginNews.Clear();
            string folder = _plugins.Folder;
            Toast(found.Count == 1 ? "Installing " + found[0].Label + "…" : "Installing " + found.Count + " plugins…");
            // Copying can take a while, and Explorer waits for the drop to be over.
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var ready = found.Select(s => PluginInstall.Prepare(s, folder)).ToList();
                new Bridge(this).Post(() => PluginsInstalled(PluginInstall.Finish(_plugins, ready), rest.Count > 0));
            });
            return rest;
        }

        void PluginsInstalled(List<PluginInstall.Done> done, bool importing)
        {
            var good = done.Where(d => !d.Failed).ToList();
            _pluginInstallErrors = string.Join("\n", done.Where(d => d.Failed).Select(d => d.Text));
            foreach (var d in good)
                _pluginNews[d.Id] = d.Text + (PluginById(d.Id) is Plugin p && !p.Enabled && p.Manifest.Error == null && !(_plugins.ApprovedOnly && !p.OnUnitList) ? " Press Turn on to use it." : "");
            Toast(done.Count == 1 ? good.Count == 1 ? _pluginNews[good[0].Id] : done[0].Text
                : good.Count + " of " + done.Count + " plugins installed. Turn them on in Settings > Plugins.");
            if (importing) return;   // the import question is on the panel
            ShowPage(done.Count == 1 && good.Count == 1 ? "plugin:" + good[0].Id : "plugins");
        }

        void BuildPluginsPage()
        {
            Side.Title = "Plugins";
            var list = _plugins?.Plugins ?? new List<Plugin>();
            Side.Text("Plugins are made by other people and add tools, maps or accounts to TABTAK. Only turn on a plugin from someone you trust: its program runs on this PC.", Color.Silver, 12);
            if (_settings.PluginDevMode) Side.Text("Developer mode is on: a plugin that is on stays on when its files change (PluginDevMode in settings.ini).", Color.Orange, 12);
            if (_settings.PluginsApprovedOnly) Side.Text("Only plugins on the unit's approved list (plugins-approved.txt) can be turned on.", Color.Silver, 12);
            if (!string.IsNullOrEmpty(_pluginInstallErrors)) Side.Text(_pluginInstallErrors, Color.Orange, 13);
            Side.Heading(list.Count == 0 ? "None installed" : "Installed");
            foreach (var p in list)
            {
                string id = p.Id;
                Side.Button((p.On ? "● " : "○ ") + p.Manifest.Name + (p.Manifest.Version.Length > 0 ? "  " + p.Manifest.Version : "") + "  ›", () => ShowPage("plugin:" + id), p.On);
                Side.Text(p.Status, p.Manifest.Error != null || p.LastError != null ? Color.Orange : Color.Gray, 12);
            }
            string folder = _plugins?.Folder ?? PluginHost.DefaultFolder(_settings);
            Side.Text("To install or update a plugin, drag its zip or folder onto TABTAK.", Color.Gray, 12);
            Side.Button("Reload plugins", () => { _pluginInstallErrors = null; _plugins.Load(PluginHost.DefaultFolder(_settings)); ShowPageNow("plugins"); }, half: true);
            Side.Button("Open the plugins folder", () =>
            {
                try { Directory.CreateDirectory(folder); System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\""); }
                catch (Exception ex) { Notify("Can't open " + folder + ": " + ex.Message, "Plugins"); }
            }, half: true);
            Side.Text(folder, Color.Gray, 11);
        }

        void BuildPluginInfoPage(string id)
        {
            var p = PluginById(id);
            if (p == null) { ShowPage("plugins"); return; }
            var m = p.Manifest;
            Side.Title = m.Name;
            Side.Text((m.Version.Length > 0 ? "Version " + m.Version : "") + (m.Author.Length > 0 ? "  ·  by " + m.Author : ""), Color.Silver, 13);
            if (_pluginNews.TryGetValue(id, out var news)) Side.Text(news, SidePanel.Accent, 13);
            if (m.Description.Length > 0) Side.Text(m.Description, Color.Gainsboro, 13);
            Side.Text(p.Status, m.Error != null || p.LastError != null ? Color.Orange : p.On ? SidePanel.Accent : Color.Gray, 13);
            if (m.Provides != null)
            {
                Side.Heading("It provides");
                foreach (var line in m.Provides.Describe()) Side.Text("• " + line, Color.Gainsboro, 13);
                Side.Text("TABTAK uses these only while the plugin is on.", Color.Gray, 12);
            }
            if (m.HasProgram) {
            Side.Heading("It asks to");
            Side.Text("Add menu tiles, pages, map layers and buttons to TABTAK", Color.Gainsboro, 13);
            foreach (var perm in m.Permissions) Side.Text("• " + Perm.Describe(perm), Color.Gainsboro, 13);
            if (m.Permissions.Count == 0) Side.Text("Nothing else: it can't see your position, contacts or chat, and can't send anything.", Color.Gray, 12);
            Side.Text("It never gets TABTAK's TAK Server login, certificates or settings.", Color.Gray, 12);
            }
            else if (m.Provides != null) Side.Text("It has no program: nothing of it runs on this PC.", Color.Gray, 12);
            if (m.Error == null)
            {
                if (p.Approved == null || p.Approved != p.Fingerprint)
                {
                    bool blocked = _plugins.ApprovedOnly && !p.OnUnitList && !_plugins.DevMode;
                    if (!blocked) Side.Button(p.Approved == null ? "Turn on" : "Turn on again (files changed)", () => { _pluginNews.Remove(id); _plugins.Enable(p); ShowPageNow("plugin:" + id); }, true);
                }
                if (p.Approved != null)
                {
                    Side.Button("Turn off", () => { _plugins.Disable(p); ShowPageNow("plugin:" + id); }, half: true);
                    if (m.HasProgram) Side.Button("Restart", () => { _plugins.Restart(p); ShowPageNow("plugin:" + id); }, half: true);
                }
                foreach (var pg in p.Pages.Keys.Take(1))
                {
                    string page = "pp:" + p.Id + ":" + pg;
                    Side.Button("Open " + m.Name + "  ›", () => ShowPage(page));
                }
            }
            Side.Heading("Files");
            Side.Text(m.Folder, Color.Gray, 11);
            Side.Text("Fingerprint (SHA-256): " + p.Fingerprint + (p.OnUnitList ? "  (on the unit's approved list)" : ""), Color.Gray, 11);
            List<string> log; lock (p.Log) log = p.Log.ToList();
            if (log.Count > 0)
            {
                Side.Heading("Recent messages");
                Side.Text(string.Join("\n", log.Skip(Math.Max(0, log.Count - 12))), Color.Gray, 11);
            }
        }

        // ---------- on the map ----------

        IEnumerable<(Plugin p, PluginLayer l)> VisibleLayers() =>
            _plugins == null ? Enumerable.Empty<(Plugin, PluginLayer)>()
            : _plugins.Plugins.Where(p => p.Connected).SelectMany(p => p.Layers.Values
                .Where(l => l.Visible && !LayerFilter.IsHidden(PluginLayerKey(p.Manifest.Id, l.Id)))   // v0.9.31 layer filter
                .OrderBy(l => l.Order).Select(l => (p, l)));

        /// <summary>v0.9.31: every layer a running plugin has, for the layer filter page: (key, "Plugin: layer (n)").</summary>
        IEnumerable<(string Key, string Name)> PluginLayersForFilter() =>
            _plugins == null ? Enumerable.Empty<(string, string)>()
            : _plugins.Plugins.Where(p => p.Connected).SelectMany(p => p.Layers.Values.Where(l => l.Visible).OrderBy(l => l.Order)
                .Select(l => (PluginLayerKey(p.Manifest.Id, l.Id),
                              p.Manifest.Name + (string.Equals(l.Name, p.Manifest.Name, StringComparison.OrdinalIgnoreCase) ? "" : ": " + l.Name)
                              + (l.Items.Count > 0 ? "  (" + l.Items.Count + ")" : ""))));

        void PaintPluginLayers(Graphics g, Viewport vp, float dpi)
        {
            foreach (var (p, l) in VisibleLayers())
                foreach (var it in l.Items.Values)
                {
                    try { PaintItem(g, vp, dpi, p, it); } catch { /* one bad item must not stop the map */ }
                }
        }

        void PaintItem(Graphics g, Viewport vp, float dpi, Plugin p, PluginMapItem it)
        {
            float S(float v) => v * dpi;
            var pen = new Pen(it.Color, S(it.Width)) { LineJoin = LineJoin.Round };
            if (it.Dashed) pen.DashStyle = DashStyle.Dash;
            using (pen)
            {
                PointF c = vp.ToScreen(it.Lat, it.Lon);
                switch (it.Kind)
                {
                    case "line":
                    case "area":
                    {
                        var pts = it.Points.Select(q => vp.ToScreen(q.Lat, q.Lon)).ToArray();
                        if (it.Kind == "area")
                        {
                            if (it.Fill != Color.Empty) using (var b = new SolidBrush(it.Fill)) g.FillPolygon(b, pts);
                            g.DrawPolygon(pen, pts);
                        }
                        else g.DrawLines(pen, pts);
                        break;
                    }
                    case "circle":
                    {
                        float r = (float)(it.RadiusM / WebMercator.MetersPerPixel(it.Lat, vp.Zoom));
                        if (r > 50000) break;
                        if (it.Fill != Color.Empty) using (var b = new SolidBrush(it.Fill)) g.FillEllipse(b, c.X - r, c.Y - r, 2 * r, 2 * r);
                        g.DrawEllipse(pen, c.X - r, c.Y - r, 2 * r, 2 * r);
                        break;
                    }
                    case "point":
                    {
                        float sz = S(it.Size);
                        var sym = it.Sidc != null ? Symbols.ForSidc(it.Sidc) : null;
                        var img = sym == null ? PluginIcon(p, it.Icon, 128) : null;
                        if (sym != null)
                        {
                            float k = sz / Math.Max(sym.Image.Width, sym.Image.Height) * 1.4f;
                            g.DrawImage(sym.Image, c.X - sym.Anchor.X * k, c.Y - sym.Anchor.Y * k, sym.Image.Width * k, sym.Image.Height * k);
                        }
                        else if (img != null)
                        {
                            float k = sz / Math.Max(img.Width, img.Height);
                            g.DrawImage(img, c.X - img.Width * k / 2, c.Y - img.Height * k / 2, img.Width * k, img.Height * k);
                        }
                        else if (it.Glyph != null) Icons.Draw(g, it.Glyph, new RectangleF(c.X - sz / 2, c.Y - sz / 2, sz, sz), it.Color, Math.Max(1.5f, sz / 12));
                        else
                        {
                            using (var b = new SolidBrush(it.Fill != Color.Empty ? it.Fill : it.Color)) g.FillEllipse(b, c.X - sz / 4, c.Y - sz / 4, sz / 2, sz / 2);
                            using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), S(1.5f))) g.DrawEllipse(halo, c.X - sz / 4, c.Y - sz / 4, sz / 2, sz / 2);
                        }
                        break;
                    }
                }
                if (it.Label.Length > 0)
                    using (var f = new Font("Segoe UI", S(it.Kind == "text" ? Math.Max(10, it.Size * 0.6f) : 11), FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var path = new GraphicsPath())
                    {
                        var sz = g.MeasureString(it.Label, f);
                        float x = it.Kind == "text" ? c.X - sz.Width / 2 : c.X + S(it.Size) / 2 + S(2);
                        float y = it.Kind == "text" ? c.Y - sz.Height / 2 : c.Y - sz.Height / 2;
                        path.AddString(it.Label, f.FontFamily, (int)f.Style, f.Size, new PointF(x, y), StringFormat.GenericDefault);
                        using (var halo = new Pen(Color.FromArgb(200, 0, 0, 0), S(3)) { LineJoin = LineJoin.Round }) g.DrawPath(halo, path);
                        using (var b = new SolidBrush(it.Kind == "text" ? it.Color : Color.White)) g.FillPath(b, path);
                    }
            }
        }

        /// <summary>A tap on a plugin's point or text item: tells the plugin. True when one was hit.</summary>
        bool PluginTapAt(Point at, Viewport vp, float dpi)
        {
            foreach (var (p, l) in VisibleLayers().Reverse())
                foreach (var it in l.Items.Values.Reverse())
                {
                    if (it.Kind != "point" && it.Kind != "text" && it.Kind != "circle") continue;
                    var c = vp.ToScreen(it.Lat, it.Lon);
                    float reach = Math.Max(dpi * 14, dpi * it.Size / 2);
                    if (Math.Abs(c.X - at.X) <= reach && Math.Abs(c.Y - at.Y) <= reach)
                    {
                        SendPluginEvent(p, "item", new Dictionary<string, object> { ["layer"] = l.Id, ["id"] = it.Id });
                        return true;
                    }
                }
            return false;
        }

        /// <summary>Plugins' right-click entries for a contact or marker (added to the built-in ones).</summary>
        List<(string Label, Action Run)> PluginContactItems(CotEvent ev)
        {
            var items = new List<(string Label, Action Run)>();
            if (_plugins == null || ev == null) return items;
            foreach (var p in _plugins.Plugins.Where(x => x.Connected))
                foreach (var a in p.ContextActions.Where(a => (a.Target == "contact" || a.Target == "any") && TypeMatch(a.Types, ev.Type)))
                {
                    var plugin = p; string id = a.Id, uid = ev.Uid; double lat = ev.Lat, lon = ev.Lon;
                    string cs = ev.Callsign;
                    items.Add((a.Label, () => SendPluginEvent(plugin, "context", new Dictionary<string, object> { ["id"] = id, ["uid"] = uid, ["lat"] = lat, ["lon"] = lon, ["callsign"] = cs })));
                }
            return items;
        }

        /// <summary>Plugins' right-click entries for an empty spot on the map.</summary>
        List<(string Label, Action Run)> PluginMapContextItems(double lat, double lon)
        {
            var items = new List<(string Label, Action Run)>();
            if (_plugins == null) return items;
            foreach (var p in _plugins.Plugins.Where(x => x.Connected))
                foreach (var a in p.ContextActions.Where(a => a.Target == "map" || a.Target == "any"))
                {
                    var plugin = p; string id = a.Id;
                    items.Add((a.Label, () => SendPluginEvent(plugin, "context", new Dictionary<string, object> { ["id"] = id, ["lat"] = lat, ["lon"] = lon })));
                }
            return items;
        }

        static bool TypeMatch(string types, string type) =>
            string.IsNullOrWhiteSpace(types) || types.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Any(t => type.StartsWith(t, StringComparison.Ordinal));

        /// <summary>Plugins' buttons on a contact's or marker's details page.</summary>
        void AddPluginDetailButtons(CotEvent ev)
        {
            if (_plugins == null || ev == null) return;
            foreach (var p in _plugins.Plugins.Where(x => x.Connected))
                foreach (var a in p.DetailActions.Where(a => TypeMatch(a.Types, ev.Type)))
                {
                    var plugin = p; string id = a.Id, uid = ev.Uid;
                    Side.Button(a.Label, () =>
                    {
                        // The player chose this contact for the plugin, so its spot and name go with the tap.
                        var now = Find(uid) ?? ev;
                        SendPluginEvent(plugin, "details", new Dictionary<string, object> { ["id"] = id, ["uid"] = uid, ["lat"] = now.Lat, ["lon"] = now.Lon, ["callsign"] = now.Callsign });
                    });
                }
        }
    }
}
