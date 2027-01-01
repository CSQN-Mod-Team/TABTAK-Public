using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ArmaTakMap;
using ArmaTakMap.Plugins;

static partial class Program
{
    /// <summary>Plugin pages: a key that opens a scrolling list, and a slider. Runs a test plugin written here.
    /// Needs python3 on the gate machine.</summary>
    static void PickerChecks()
    {
        var host = Form.PluginHostForChecks;
        string dir = Path.Combine(Path.GetTempPath(), "tabtak-pickers-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string plugin = Path.Combine(dir, "pickers");
        Directory.CreateDirectory(plugin);
        File.Copy(Path.Combine(Repo, "sdk", "python", "tabtak_plugin.py"), Path.Combine(plugin, "tabtak_plugin.py"));
        File.WriteAllText(Path.Combine(plugin, "plugin.json"), "{\"id\":\"pickers\",\"name\":\"Picker test\",\"version\":\"0.1\",\"run\":\"main.py\",\"permissions\":[]}");
        File.WriteAllText(Path.Combine(plugin, "main.py"), string.Join("\n", new[]
        {
            "import tabtak_plugin as tak",
            "p = tak.connect()",
            "options = [{'id': 'o%d' % i, 'text': 'Choice %d' % i, 'on': i == 9} for i in range(1, 17)]",
            "items = [{'type': 'keys', 'columns': 2, 'keys': [{'id': 'list', 'text': 'List', 'options': options}, {'id': 'plain', 'text': 'Plain'}]},",
            "         {'type': 'keys', 'columns': 2, 'keys': [{'id': 'step', 'text': '40'}], 'slider': {'id': 'vol=', 'value': 40, 'min': 0, 'max': 100, 'step': 10}}]",
            "@p.on('click')", "def click(m):",
            "    p.log('click ' + m.get('id', ''))",
            "    p.send({'type': 'page.set', 'page': 'main', 'title': 'Pickers', 'items': items})",
            "p.send({'type': 'page.set', 'page': 'main', 'title': 'Pickers', 'items': items})",
            "p.log('ready')",
            "p.run()",
        }));
        string before = Cfg.PluginFolder;
        Cfg.PluginFolder = dir; Cfg.Save();
        OpenTile("Settings");
        PanelButton("Plugins:").OnClick(); Pump(200);
        PanelButton("Reload plugins").OnClick(); Pump(500);
        var t = host.Plugins.FirstOrDefault(x => x.Id == "pickers");
        if (t == null) { Check("pickers", "the test plugin is found", () => false); return; }
        t.Approved = null; host.Enable(t);
        Func<string, bool> logged = s => { lock (t.Log) return t.Log.Any(l => l.Contains(s)); };
        Func<int> clicks = () => { lock (t.Log) return t.Log.Count(l => l.Contains("click ")); };
        WaitFor(() => logged("ready"), 8000);
        Call(Form, "ShowPageNow", "pp:pickers:main"); Pump(500); Repaint();
        Func<int, PickerGridItem> grid = i => Map.Side.Items.OfType<PickerGridItem>().ElementAt(i);
        Check("pickers", "the page has the two key grids, one as a slider", () => Map.Side.Items.OfType<PickerGridItem>().Count() == 2 && grid(1).Slider != null && grid(0).Keys.Count == 2);

        Tap(grid(0).Keys[0].Rect);
        var key = (PickerKey)grid(0).Keys[0];
        Check("pickers", "a key with options opens its list without sending a click", () => { Repaint(); return Map.Side.OpenList == "pickers/main:list" && clicks() == 0; });
        Check("pickers", "the list opens with the choice in use in view", () => key.Options[8].Rect.Height > 0 && grid(0).Rect.Contains(Middle(key.Options[8].Rect)));
        Shot("plugin-dropdown");

        float was = Map.Side.ListScroll;
        var from = Point.Round(Middle(key.Options[8].Rect));
        MouseEv("OnMouseDown", MouseButtons.Left, from);
        MouseEv("OnMouseMove", MouseButtons.Left, new Point(from.X, from.Y - 30));
        MouseEv("OnMouseMove", MouseButtons.Left, new Point(from.X, from.Y - 70));
        MouseEv("OnMouseUp", MouseButtons.Left, new Point(from.X, from.Y - 70)); Pump(200); Repaint();
        Check("pickers", "dragging the list scrolls it and picks nothing", () => Map.Side.ListScroll > was && Map.Side.OpenList == "pickers/main:list" && clicks() == 0);
        was = Map.Side.ListScroll;
        typeof(Control).GetMethod("OnMouseWheel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .Invoke(Map, new object[] { new MouseEventArgs(MouseButtons.None, 0, from.X, from.Y, 120) }); Repaint();
        Check("pickers", "the wheel over the list scrolls it back", () => Map.Side.ListScroll < was);

        key = (PickerKey)grid(0).Keys[0];
        var shown = key.Options.First(o => o.Rect.Height > 0 && grid(0).Rect.Contains(Middle(o.Rect)) && Middle(o.Rect).Y > key.Rect.Bottom + 20);
        string want = "click o" + (key.Options.IndexOf(shown) + 1);
        Tap(shown.Rect);
        Check("pickers", "a tap on a choice sends its id and closes the list", () => WaitFor(() => logged(want), 4000) && Map.Side.OpenList == null);

        Pump(300); Repaint();
        var bar = grid(1).Rect;
        int y = (int)(bar.Y + bar.Height / 2);
        var start = new Point((int)(bar.X + bar.Width * 0.35f), y);
        MouseEv("OnMouseDown", MouseButtons.Left, start);
        MouseEv("OnMouseMove", MouseButtons.Left, new Point((int)(bar.X + bar.Width * 0.6f), y));
        MouseEv("OnMouseMove", MouseButtons.Left, new Point((int)bar.Right - 2, y));
        int held = clicks();
        MouseEv("OnMouseUp", MouseButtons.Left, new Point((int)bar.Right - 2, y)); Pump(200); Repaint();
        Check("pickers", "a dragged slider sends its value once, on letting go", () => held == 1 && WaitFor(() => logged("click vol=100"), 4000) && clicks() == 2);
        Tap(new Point((int)bar.X + 2, y));
        Check("pickers", "a tap on the slider sets it there", () => WaitFor(() => logged("click vol=0"), 4000));
        Shot("plugin-slider");

        Cfg.PluginFolder = before; Cfg.Save();
        Call(Form, "ShowPageNow", "settings"); Pump(200);
        PanelButton("Plugins:").OnClick(); Pump(200);
        PanelButton("Reload plugins").OnClick(); Pump(500);
        Call(Form, "ClosePanel"); Pump(200);
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    static PointF Middle(RectangleF r) => new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);
}
