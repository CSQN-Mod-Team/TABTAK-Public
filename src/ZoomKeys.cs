using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>
    /// The two keys that zoom the map. In the in-game tablet Arma keeps the keyboard, docked and at full size, so
    /// TABTAK looks at the two keys itself. It only looks: the game gets them as well.
    /// </summary>
    public class ZoomKeys
    {
        public const Keys DefaultIn = Keys.PageUp, DefaultOut = Keys.PageDown;

        // The release checks swap these for stand-ins.
        public static Func<int, bool> IsDown = vk => { try { return (GetAsyncKeyState(vk) & 0x8000) != 0; } catch { return false; } };
        public static Func<IntPtr, bool> Visible = h => { try { return IsWindowVisible(h); } catch { return false; } };

        bool _armed, _in, _out;

        /// <summary>Stop looking. A key already held when looking starts again does nothing until it is let go.</summary>
        public void Rest() => _armed = false;

        /// <summary>Call often. +1 when the zoom in key has just gone down, -1 for zoom out, else 0.</summary>
        public int Poll(Keys zoomIn, Keys zoomOut)
        {
            bool i = Held(zoomIn), o = Held(zoomOut);
            int step = !_armed ? 0 : (i && !_in ? 1 : 0) - (o && !_out ? 1 : 0);
            _armed = true; _in = i; _out = o;
            return step;
        }

        static bool Held(Keys key)
        {
            int vk = (int)(key & Keys.KeyCode);
            if (vk == 0 || !IsDown(vk)) return false;
            // Shift is how you run in Arma: it only counts where the key was set with it.
            if ((key & Keys.Shift) != 0 && !IsDown(0x10)) return false;
            return IsDown(0x11) == ((key & Keys.Control) != 0) && IsDown(0x12) == ((key & Keys.Alt) != 0);
        }

        /// <summary>Keys that can be set: not the ones that pan, close or type in TABTAK, and not a modifier alone.</summary>
        public static bool Allowed(Keys key)
        {
            var k = key & Keys.KeyCode;
            if (k < Keys.Back || k > Keys.OemClear) return false;   // nothing, mouse buttons, or past the keyboard
            switch (k)
            {
                case Keys.ShiftKey: case Keys.ControlKey: case Keys.Menu:
                case Keys.LShiftKey: case Keys.RShiftKey: case Keys.LControlKey: case Keys.RControlKey: case Keys.LMenu: case Keys.RMenu:
                case Keys.LWin: case Keys.RWin: case Keys.Apps: case Keys.Capital:
                case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
                case Keys.Escape: case Keys.Enter: case Keys.Tab: case Keys.Back: case Keys.Delete: case Keys.F7:
                    return false;
                default: return true;
            }
        }

        /// <summary>The setting's text as a key; None for "None"; the fallback for anything else.</summary>
        public static Keys Parse(string text, Keys fallback)
            => Enum.TryParse(text, true, out Keys k) && (k == Keys.None || Allowed(k)) ? k : fallback;

        public static string Name(Keys key)
        {
            var k = key & Keys.KeyCode;
            if (k == Keys.None) return "none";
            string s;
            if (k == Keys.PageUp) s = "Page Up";
            else if (k == Keys.PageDown) s = "Page Down";
            else if (k >= Keys.D0 && k <= Keys.D9) s = ((int)(k - Keys.D0)).ToString();
            else if (k >= Keys.NumPad0 && k <= Keys.NumPad9) s = "Num " + (int)(k - Keys.NumPad0);
            else if (k == Keys.Add) s = "Num +";
            else if (k == Keys.Subtract) s = "Num -";
            else if (k == Keys.Multiply) s = "Num *";
            else if (k == Keys.Divide) s = "Num /";
            else if (k == Keys.Oemplus) s = "+";
            else if (k == Keys.OemMinus) s = "-";
            else if (k == Keys.Oemcomma) s = ",";
            else if (k == Keys.OemPeriod) s = ".";
            else s = k.ToString();
            if ((key & Keys.Shift) != 0) s = "Shift+" + s;
            if ((key & Keys.Alt) != 0) s = "Alt+" + s;
            if ((key & Keys.Control) != 0) s = "Ctrl+" + s;
            return s;
        }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    }

    public partial class MainForm
    {
        readonly ZoomKeys _zoomKeys = new ZoomKeys();
        readonly Timer _zoomKeyTimer = new Timer { Interval = 30 };
        bool _zoomKeyWired, _inTablet;
        /// <summary>The zoom key being set on the Map screen page: 1 in, -1 out, 0 none.</summary>
        int _settingKey;
        readonly bool[] _keysAtSet = new bool[256];

        /// <summary>The keys are watched here, not typed to TABTAK: in the tablet, with Arma in front.</summary>
        bool WatchingKeys => _inTablet && ArmaInFront();

        /// <summary>Call now and then: starts or stops the watching as TABTAK goes into the tablet or out of it.</summary>
        void ZoomKeysTick()
        {
            if (!_zoomKeyWired)
            {
                _zoomKeyWired = true;
                _zoomKeyTimer.Tick += (s, e) => PollZoomKeys();
                _map.KeysWatched = () => WatchingKeys;
                FormClosed += (s, e) => _zoomKeyTimer.Stop();
                ApplyZoomKeys();
            }
            _inTablet = DockWatch.HostOf(Handle) != IntPtr.Zero;
            _zoomKeyTimer.Enabled = _inTablet;
        }

        void ApplyZoomKeys()
        {
            _map.ZoomInKey = ZoomKeys.Parse(_settings.ZoomInKey, ZoomKeys.DefaultIn);
            _map.ZoomOutKey = ZoomKeys.Parse(_settings.ZoomOutKey, ZoomKeys.DefaultOut);
        }

        void PollZoomKeys()
        {
            if (_page != "set-map" || !Side.Open) StopSettingKey();
            if (!WatchingKeys || !ZoomKeys.Visible(Handle)) { _zoomKeys.Rest(); return; }
            if (_settingKey != 0) { LookForNewKey(); _zoomKeys.Rest(); return; }
            int step = _zoomKeys.Poll(_map.ZoomInKey, _map.ZoomOutKey);
            if (step == 0 || Side.Open && Side.Focused != null) return;   // not while typing in a box
            _map.ZoomBy(step);
        }

        void LookForNewKey()
        {
            for (int vk = 8; vk < 255; vk++)
            {
                bool down = ZoomKeys.IsDown(vk), was = _keysAtSet[vk];
                _keysAtSet[vk] = down;
                if (!down || was) continue;
                var key = (Keys)vk;
                if (ZoomKeys.IsDown(0x10)) key |= Keys.Shift;
                if (ZoomKeys.IsDown(0x11)) key |= Keys.Control;
                if (ZoomKeys.IsDown(0x12)) key |= Keys.Alt;
                if (SetZoomKey(key)) return;
            }
        }

        void StartSettingKey(int which)
        {
            _settingKey = _settingKey == which ? 0 : which;
            // What is held now is not the new key.
            for (int vk = 8; vk < 255; vk++) _keysAtSet[vk] = _settingKey != 0 && WatchingKeys && ZoomKeys.IsDown(vk);
            _map.KeyWanted = _settingKey == 0 ? (Func<Keys, bool>)null : TypedKey;
            _dirty = true; ShowPage(_page);
        }

        void StopSettingKey() { _settingKey = 0; _map.KeyWanted = null; }

        /// <summary>A key typed to TABTAK while one is being set. True when it was used up.</summary>
        bool TypedKey(Keys key)
        {
            if (_page != "set-map" || !Side.Open) { StopSettingKey(); return false; }
            var k = key & Keys.KeyCode;
            if (k == Keys.Escape) { StartSettingKey(_settingKey); return true; }
            if (k == Keys.Back || k == Keys.Delete) { SetZoomKey(Keys.None); return true; }
            SetZoomKey(key);
            return true;
        }

        bool SetZoomKey(Keys key)
        {
            if (_settingKey == 0 || key != Keys.None && !ZoomKeys.Allowed(key)) return false;
            bool zoomIn = _settingKey > 0;
            // One key can't do both: the other one gives it up.
            if (key != Keys.None && key == (zoomIn ? _map.ZoomOutKey : _map.ZoomInKey))
            { if (zoomIn) _settings.ZoomOutKey = "None"; else _settings.ZoomInKey = "None"; }
            if (zoomIn) _settings.ZoomInKey = key.ToString(); else _settings.ZoomOutKey = key.ToString();
            _settings.Save(); ApplyZoomKeys(); StopSettingKey();
            AppLog.Info("Setting: zoom " + (zoomIn ? "in" : "out") + " key " + ZoomKeys.Name(key));
            _dirty = true; ShowPage(_page);
            return true;
        }

        void AddZoomKeyRows()
        {
            Row("Zoom in key", _settingKey > 0 ? "press a key" : ZoomKeys.Name(_map.ZoomInKey), null, false, () => StartSettingKey(1));
            Row("Zoom out key", _settingKey < 0 ? "press a key" : ZoomKeys.Name(_map.ZoomOutKey), null, false, () => StartSettingKey(-1));
            Hint(_settingKey != 0 ? "Press the new key. Backspace sets none, Esc keeps the old one."
                : "These zoom the map in the tablet, docked or full size, while you play. Arma gets the key too.");
        }
    }
}
