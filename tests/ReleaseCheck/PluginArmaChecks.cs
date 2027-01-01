using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ArmaTakMap;
using ArmaTakMap.Plugins;

static partial class Program
{
    /// <summary>Plugins and ArmaTAK (arma.send, the "arma" event) and map.pick. Needs python3, like PluginChecks.</summary>
    static void PluginArmaChecks()
    {
        var host = Form.PluginHostForChecks;
        string dir = Path.Combine(Path.GetTempPath(), "tabtak-arma-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string folder = Path.Combine(dir, "armatest");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(Repo, "sdk", "python", "tabtak_plugin.py"), Path.Combine(folder, "tabtak_plugin.py"));
        File.WriteAllText(Path.Combine(folder, "plugin.json"), "{\"id\":\"armatest\",\"name\":\"Arma test\",\"run\":\"main.py\",\"permissions\":[\"arma\",\"map\"]}");
        File.WriteAllText(Path.Combine(folder, "main.py"), string.Join("\n", new[]
        {
            "import json, tabtak_plugin as tak",
            "p = tak.connect()",
            "@p.on('arma')",
            "def got(m): p.log('arma ' + m['name'] + ' ' + json.dumps(m['data'])); p.pick_spot('wp', 'Tap: waypoint') if m['name'] == 'list' else None",
            "@p.on('map.picked')",
            "def picked(m):",
            "    if m.get('cancelled'): p.log('cancelled')",
            "    else: p.send_arma('wp.add', 'd1', '%.6f' % m['lat'], '%.6f' % m['lon'])",
            "p.send_arma('sub', 'a \"b\" <c>', 5, True)",
            "p.run()",
        }));
        Cfg.ChatHost = "127.0.0.1"; Cfg.ChatPort = ArmaTakChatPort;
        string folderWas = Cfg.PluginFolder;
        Cfg.PluginFolder = dir; Cfg.Save();
        lock (Sent) Sent.Clear();
        Call(Form, "ClosePanel"); Pump(100);
        OpenTile("Settings");
        PanelButton("Plugins:").OnClick(); Pump(200);
        PanelButton("Reload plugins").OnClick(); Pump(400);
        var p = host.Plugins.FirstOrDefault(x => x.Id == "armatest");
        Check("plugin arma", "the \"arma\" permission is known and explained", () => p != null && p.Manifest.Error == null && Perm.Describe(Perm.Arma).Contains("ArmaTAK"));
        host.Enable(p);
        Check("plugin arma", "the test plugin connects", () => WaitFor(() => p.Connected, 8000));
        Func<string, bool> logged = s => { lock (p.Log) return p.Log.Any(l => l.Contains(s)); };
        string order = LastSent("y-a-p-c");
        Check("plugin arma", "arma.send reaches ArmaTAK's chat port as y-a-p-c under the plugin's own id",
            () => order != null && order.Contains("plugin=\"armatest\"") && order.Contains("cmd=\"sub\"") && order.Contains("v=\"a &quot;b&quot; &lt;c&gt;\"")
                  && order.Contains("v=\"5\"") && order.Contains("v=\"true\""));

        Func<string, string, string> data = (id, json) =>
            $"<event version=\"2.0\" uid=\"u.plugin.{id}.list\" type=\"y-a-p-s\" how=\"h-e\" time=\"{T(DateTime.UtcNow)}\" start=\"{T(DateTime.UtcNow)}\" stale=\"{T(DateTime.UtcNow.AddSeconds(15))}\"><point lat=\"0\" lon=\"0\" hae=\"0\" ce=\"0\" le=\"0\"/><detail><__tabtak_plugin_data plugin=\"{id}\" name=\"list\">{json}</__tabtak_plugin_data></detail></event>";
        Send(Cfg.TeamPort, data("other", "[1]"));
        Send(Cfg.TeamPort, data("armatest", "[true,\"Raven &lt;1&gt;\",[]]"));
        Check("plugin arma", "what ArmaTAK sends for the plugin reaches it as an \"arma\" event", () => WaitFor(() => logged("arma list [true, \"Raven <1>\", []]"), 4000));
        Check("plugin arma", "another plugin's data does not", () => !logged("arma list [1]"));

        Check("plugin arma", "map.pick asks for a tap", () => WaitFor(() => (Map.Toast ?? "").StartsWith("Arma test: Tap: waypoint"), 4000));
        Call(Form, "ClosePanel"); Pump(200); Repaint();
        lock (Sent) Sent.Clear();
        var spot = new System.Drawing.Point(Map.Width / 2 - 80, Map.Height / 2 + 60);
        Tap(new System.Drawing.Rectangle(spot.X - 2, spot.Y - 2, 4, 4));
        string added = LastSent("y-a-p-c");
        Check("plugin arma", "the tap comes back to the plugin as map.picked and its order goes out", () => added != null && added.Contains("cmd=\"wp.add\"") && added.Contains("v=\"d1\""));

        host.Disable(p);
        Cfg.PluginFolder = folderWas; Cfg.Save();
        OpenTile("Settings");
        PanelButton("Plugins:").OnClick(); Pump(200);
        PanelButton("Reload plugins").OnClick(); Pump(400);
        Call(Form, "ClosePanel"); Pump(100);
        try { Directory.Delete(dir, true); } catch { }
    }
}
