using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ArmaTakMap
{
    /// <summary>
    /// Tells when Rabbit Field Tablet shows TABTAK docked, as the small tablet over the game. TabletHost knows where the
    /// tablet docks (v0.9.51). When that doesn't settle it, the size does: TABTAK sits in another program's window, and is now much smaller than the
    /// largest it has been in that same window. A size counts once it has stayed the same for a moment.
    /// </summary>
    public class DockWatch
    {
        /// <summary>Docked is less than this share of the largest area seen.</summary>
        public const double SmallShare = 0.6;
        public static double SettleSeconds = 0.4;
        /// <summary>The player can dock the tablet without changing its size or place, so look again this often.</summary>
        public static double RecheckSeconds = 2;

        readonly Dictionary<IntPtr, long> _largest = new Dictionary<IntPtr, long>();
        IntPtr _host; Size _size; DateTime _since;

        public bool Docked { get; private set; }

        /// <summary>Call often. host: the program window TABTAK sits in, zero on the desktop. known: whether the tablet is
        /// docked, null when it can't be told. True when a new size has settled or the answer changed.</summary>
        public bool Update(IntPtr host, Size size, DateTime now, Func<IntPtr, bool?> known = null)
        {
            if (size.Width < 80 || size.Height < 80) return false;   // hidden or minimised: nothing to go by
            if (host != _host || size != _size) { _host = host; _size = size; _since = now; _settled = false; }
            if (_settled)
            {
                if (host == IntPtr.Zero || known == null || (now - _asked).TotalSeconds < RecheckSeconds) return false;
                _asked = now;
                bool was = Docked;
                Docked = known(host) ?? Docked;
                return Docked != was;
            }
            if ((now - _since).TotalSeconds < SettleSeconds) return false;
            _settled = true; _asked = now;
            if (host == IntPtr.Zero) { Docked = false; return true; }
            long area = (long)size.Width * size.Height;
            _largest.TryGetValue(host, out long largest);
            if (area > largest) _largest[host] = largest = area;
            Docked = known?.Invoke(host) ?? area < largest * SmallShare;
            return true;
        }
        bool _settled; DateTime _asked;

        /// <summary>The program window a window of ours sits in (its child or owned by it); zero when it stands alone.</summary>
        public static Func<IntPtr, IntPtr> HostOf = h =>
        {
            try
            {
                var root = GetAncestor(h, 2 /* GA_ROOT */);
                if (root != IntPtr.Zero && root != h) return root;
                return GetWindow(h, 4 /* GW_OWNER */);
            }
            catch { return IntPtr.Zero; }
        };

        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    }

    public partial class MainForm
    {
        readonly DockWatch _dock = new DockWatch();

        void DockTick()
        {
            var host = DockWatch.HostOf(Handle);
            if (_dock.Update(host, ClientSize, DateTime.UtcNow, TabletHost.Docked))
                AppLog.Info($"Window {ClientSize.Width}x{ClientSize.Height}, " + (host == IntPtr.Zero ? "on the desktop" : "in the tablet" + (_dock.Docked ? " (docked)" : "")));
            _map.SmallButtons = _dock.Docked;
            _map.Docked = _dock.Docked && _settings.DockedFollow;
            // Where the tablet doesn't say which it is: the R25 leaves about 2.5 wide per high, the Field Tablet 2.2.
            _map.CleanDocked = _dock.Docked && _settings.DockedClean && (TabletHost.Phone(host) ?? ClientSize.Width > ClientSize.Height * 2.35);
        }
    }
}
