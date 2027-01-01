using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ArmaTakMap.Plugins;

namespace ArmaTakMap
{
    /// <summary>The CoT between a plugin and ArmaTAK.</summary>
    public static class PluginArmaProtocol
    {
        public const string CommandType = "y-a-p-c", DataType = "y-a-p-s";

        public static bool IsName(string s) => !string.IsNullOrEmpty(s) && s.Length <= 64 && s.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-'));

        public static string Command(string plugin, string cmd, int seq, IEnumerable<string> args, DateTime now)
        {
            var b = new StringBuilder();
            string t = now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string stale = now.AddSeconds(30).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            b.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>")
             .Append($"<event version=\"2.0\" type=\"{CommandType}\" uid=\"TABTAK.plugin.{seq}\" how=\"h-e\" time=\"{t}\" start=\"{t}\" stale=\"{stale}\">")
             .Append("<point lat=\"0\" lon=\"0\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/>")
             .Append($"<detail><__tabtak_plugin_cmd plugin=\"{X(plugin)}\" cmd=\"{X(cmd)}\" seq=\"{seq}\">");
            foreach (var a in args) b.Append("<a v=\"").Append(X(a)).Append("\"/>");
            b.Append("</__tabtak_plugin_cmd></detail></event>");
            return b.ToString();
        }

        /// <summary>Control characters are left out: XML can't hold them, and no order needs one.</summary>
        static string X(string s) => System.Security.SecurityElement.Escape(new string((s ?? "").Where(c => c >= ' ').ToArray()));

        public static bool Read(CotEvent ev, out string plugin, out string name, out object data)
        {
            plugin = name = null; data = null;
            var e = ev?.Type == DataType ? ev.Detail?.Element("__tabtak_plugin_data") : null;
            if (e == null) return false;
            plugin = (string)e.Attribute("plugin"); name = (string)e.Attribute("name");
            if (!IsName(plugin) || !IsName(name)) return false;
            try { data = Json.Parse(e.Value); } catch (Exception) { return false; }
            return true;
        }
    }
}
