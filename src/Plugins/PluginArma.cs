using System;
using System.Collections.Generic;
using System.Globalization;
using ArmaTakMap.Plugins;

namespace ArmaTakMap
{
    /// <summary>
    /// Plugins and ArmaTAK. A plugin with the "arma" permission sends ArmaTAK orders (y-a-p-c on ArmaTAK's chat input
    /// port, like the radio commands) and receives what ArmaTAK sends for it (y-a-p-s). TABTAK only carries them: the
    /// plugin's id is put on by TABTAK, so one plugin can't speak or listen as another. Also map.pick: the plugin asks
    /// the player to tap a spot on the map.
    /// </summary>
    public partial class MainForm
    {
        int _armaSeq;
        Action<double, double> _pluginPick;

        string PluginArmaSend(Plugin p, Dictionary<string, object> m)
        {
            if (!p.Has(Perm.Arma)) return "needs the \"arma\" permission";
            string cmd = m.S("cmd");
            if (!PluginArmaProtocol.IsName(cmd)) return "arma.send needs a \"cmd\" of letters, digits, '.', '_' or '-'";
            var args = new List<string>();
            foreach (var a in m.L("args") ?? new List<object>())
            {
                string s = a is double d ? d.ToString("R", CultureInfo.InvariantCulture) : a is bool b ? (b ? "true" : "false") : a as string ?? "";
                if (s.Length > 128) return "an argument of arma.send is over 128 characters";
                args.Add(s);
            }
            if (args.Count > 200) return "arma.send takes at most 200 arguments";
            string error = CotWriter.Send(_settings.ChatHost, _settings.ChatPort, PluginArmaProtocol.Command(p.Id, cmd, ++_armaSeq, args, DateTime.UtcNow));
            if (error != null) return error;
            _plugins.Send(p, new Dictionary<string, object> { ["type"] = "arma.sent", ["seq"] = _armaSeq.ToString(CultureInfo.InvariantCulture), ["req"] = m.ContainsKey("req") ? m["req"] : null });
            return null;
        }

        /// <summary>What ArmaTAK on this player's feed sent for a plugin. UI thread.</summary>
        void PluginArmaData(CotEvent ev)
        {
            if (_plugins == null || !PluginArmaProtocol.Read(ev, out string id, out string name, out object data)) return;
            _plugins.Broadcast(p => p.Id == id && p.Has(Perm.Arma), new Dictionary<string, object> { ["type"] = "arma", ["name"] = name, ["data"] = data });
        }

        string PluginMapPick(Plugin p, Dictionary<string, object> m)
        {
            if (!p.Has(Perm.Map)) return "needs the \"map\" permission";
            string id = m.S("id");
            if (string.IsNullOrEmpty(id) || id.Length > 64) return "map.pick needs an id";
            string text = Clip(m.S("text") ?? "Tap the map", 80);
            CancelPluginPick();
            var plugin = p;
            bool done = false;
            Action<double, double> pick = null;
            pick = (lat, lon) =>
            {
                done = true; _pluginPick = null;
                _map.Toast = null;
                _plugins?.Send(plugin, new Dictionary<string, object> { ["type"] = "map.picked", ["id"] = id, ["lat"] = lat, ["lon"] = lon });
            };
            _pluginPick = pick;
            _map.PlaceAt = pick;
            _map.Toast = p.Manifest.Name + ": " + text + " (tap here to cancel)";
            _map.ToastUntil = DateTime.UtcNow.AddSeconds(60);
            _map.ToastClicked = () =>
            {
                if (done) return;
                if (_map.PlaceAt == pick) _map.PlaceAt = null;
                _pluginPick = null;
                _plugins?.Send(plugin, new Dictionary<string, object> { ["type"] = "map.picked", ["id"] = id, ["cancelled"] = true });
            };
            _dirty = true; _map.Invalidate();
            return null;
        }

        /// <summary>A newer pick takes the place of one still waiting.</summary>
        void CancelPluginPick()
        {
            if (_pluginPick == null) return;
            if (_map.PlaceAt == _pluginPick) _map.PlaceAt = null;
            _pluginPick = null;
        }
    }
}
