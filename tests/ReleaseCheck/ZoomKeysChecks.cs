using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>The zoom keys: typed to the map on the desktop, watched in the tablet while Arma keeps the keyboard.</summary>
static partial class Program
{
    static void ZoomKeysChecks()
    {
        const string area = "zoom keys";
        var hostWas = DockWatch.HostOf; var downWas = ZoomKeys.IsDown; var visibleWas = ZoomKeys.Visible; var gameWas = MapView.GameHasFocus;
        var held = new HashSet<int>();
        bool game = false, shown = true;
        const int pageUp = 33, pageDown = 34, shift = 0x10, ctrl = 0x11, keyN = 78;

        void Hold(params int[] keys) { foreach (var k in keys) held.Add(k); Pump(150); }
        void Release() { held.Clear(); Pump(150); }
        void Press(params int[] keys) { Hold(keys); Release(); }
        void Typed(Keys k) { Call(Map, "OnKeyDown", new KeyEventArgs(k)); Pump(50); }
        SettingRow The(string name) => Map.Side.Items.OfType<SettingRow>().First(r => r.Name == name);
        void Press1(string row) { The(row).OnClick(); Pump(200); Repaint(); }
        double z = 0;
        void Start() { Map.View.Zoom = 14; z = 14; }

        try
        {
            ZoomKeys.IsDown = vk => held.Contains(vk); ZoomKeys.Visible = _ => shown; MapView.GameHasFocus = () => game;
            Call(Form, "ClosePanel"); Pump(100);

            Start(); Typed(Keys.PageUp);
            Check(area, "on the desktop Page Up zooms in", () => Map.View.Zoom == z + 1);
            Typed(Keys.PageDown); Typed(Keys.PageDown);
            Check(area, "and Page Down zooms out", () => Map.View.Zoom == z - 1);
            Start(); game = true; Press(pageUp);
            Check(area, "on the desktop, keys pressed in Arma do nothing", () => Map.View.Zoom == z);

            DockWatch.HostOf = _ => new IntPtr(4444); Pump(1000);
            Start(); Press(pageUp);
            Check(area, "in the tablet, Page Up pressed in Arma zooms in one step", () => Map.View.Zoom == z + 1);
            Press(pageDown); Press(pageDown);
            Check(area, "and Page Down zooms out", () => Map.View.Zoom == z - 1);
            Start(); Hold(pageUp); Pump(500);
            Check(area, "a key held down zooms once", () => Map.View.Zoom == z + 1);
            Typed(Keys.PageUp);
            Check(area, "a key the tablet also passes on doesn't zoom twice", () => Map.View.Zoom == z + 1);
            Release();
            Start(); Press(shift, pageUp);
            Check(area, "it zooms while running (Shift held)", () => Map.View.Zoom == z + 1);
            Start(); Press(ctrl, pageUp);
            Check(area, "Ctrl with the key does nothing", () => Map.View.Zoom == z);
            shown = false; Press(pageUp); shown = true; Pump(100);
            Check(area, "with the tablet closed nothing zooms", () => Map.View.Zoom == z);
            game = false; Press(pageUp); Hold(pageUp); game = true; Pump(200);
            Check(area, "with another program in front nothing zooms, nor on coming back with the key held", () => Map.View.Zoom == z);
            Release();

            // ---- setting other keys
            Call(Form, "ShowPage", "set-map"); Pump(200); Repaint();
            Check(area, "the Map screen page shows both keys", () => The("Zoom in key").Value == "Page Up" && The("Zoom out key").Value == "Page Down");
            Start(); Press1("Zoom in key");
            Check(area, "a tap asks for a key", () => The("Zoom in key").Value == "press a key");
            Press(keyN);
            Check(area, "a key pressed in Arma is taken, saved, and doesn't zoom", () => The("Zoom in key").Value == "N" && Cfg.ZoomInKey == "N" && Map.View.Zoom == z);
            Press(keyN);
            Check(area, "the new key zooms", () => Map.View.Zoom == z + 1);
            Start(); Press(pageUp);
            Check(area, "and the old one no longer does", () => Map.View.Zoom == z);
            game = false; Press1("Zoom out key"); Typed(Keys.Control | Keys.F9);
            Check(area, "a key typed to TABTAK is taken too", () => The("Zoom out key").Value == "Ctrl+F9" && Cfg.ZoomOutKey == Map.ZoomOutKey.ToString());
            Check(area, "and it is read back from the text saved", () => ZoomKeys.Parse(Cfg.ZoomOutKey, Keys.None) == (Keys.Control | Keys.F9));
            Press1("Zoom out key"); Typed(Keys.Escape);
            Check(area, "Esc keeps the old key", () => The("Zoom out key").Value == "Ctrl+F9");
            Press1("Zoom out key"); Typed(Keys.N);
            Check(area, "given the other one's key, the other one is left with none", () => The("Zoom out key").Value == "N" && The("Zoom in key").Value == "none");
            Press1("Zoom out key"); Typed(Keys.Back);
            Check(area, "Backspace sets no key", () => The("Zoom out key").Value == "none" && Cfg.ZoomOutKey == "None");
            Shot("zoom-keys");
        }
        finally
        {
            Call(Form, "ClosePanel");
            Cfg.ZoomInKey = "PageUp"; Cfg.ZoomOutKey = "PageDown"; Cfg.Save(); Call(Form, "ApplyZoomKeys"); Call(Form, "StopSettingKey");
            DockWatch.HostOf = hostWas; ZoomKeys.IsDown = downWas; ZoomKeys.Visible = visibleWas; MapView.GameHasFocus = gameWas; Pump(1500);
        }
    }
}
