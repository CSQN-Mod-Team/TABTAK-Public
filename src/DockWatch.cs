using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ArmaTakMap
{
    /// <summary>
    /// Tells when Rabbit Field Tablet shows TABTAK docked, as the small tablet over the game. The tablet has no signal
    /// for it, only a smaller window. So: TABTAK sits in another program's window, and is now much smaller than the
    /// largest it has been in that same window. A size counts once it has stayed the same for a moment.
    /// </summary>
    public class DockWatch
    {
        /// <summary>Docked is less than this share of the largest area seen.</summary>
        public const double SmallShare = 0.6;
        public static double SettleSeconds = 0.4;

        readonly Dictionary<IntPtr, long> _largest = new Dictionary<IntPtr, long>();
        IntPtr _host; Size _size; DateTime _since;

        public bool Docked { get; private set; }

        /// <summary>Call often. host: the program window TABTAK sits in, zero on the desktop. True when a new size has settled.</summary>
        public bool Update(IntPtr host, Size size, DateTime now)
        {
            if (size.Width < 80 || size.Height < 80) return false;   // hidden or minimised: nothing to go by
            if (host != _host || size != _size) { _host = host; _size = size; _since = now; _settled = false; }
            if (_settled || (now - _since).TotalSeconds < SettleSeconds) return false;
            _settled = true;
            if (host == IntPtr.Zero) { Docked = false; return true; }
            long area = (long)size.Width * size.Height;
            _largest.TryGetValue(host, out long largest);
            if (area > largest) _largest[host] = largest = area;
            Docked = area < largest * SmallShare;
            return true;
        }
        bool _settled;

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
            if (_dock.Update(host, ClientSize, DateTime.UtcNow))
                AppLog.Info($"Window {ClientSize.Width}x{ClientSize.Height}, " + (host == IntPtr.Zero ? "on the desktop" : "in the tablet" + (_dock.Docked ? " (docked)" : "")));
            _map.Docked = _dock.Docked && _settings.DockedFollow;
        }
    }
}
