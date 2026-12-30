using System;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>
    /// Asks before TABTAK exits while it is on the TAK Server in a mission. The in-game tablet leaves TABTAK
    /// minimised on the taskbar when its app is closed there, where it is easily closed for good by mistake.
    /// </summary>
    public partial class MainForm
    {
        MapPopup _exitAsk;   // the question, while it is up
        bool _exitSure;      // Exit was pressed

        /// <summary>The release checks swap this: their screen on Linux has no taskbar.</summary>
        public static Action<Form> ToTaskbar = f => f.WindowState = FormWindowState.Minimized;

        /// <summary>True when closing has to wait for an answer. Closing once more while the question is up exits.</summary>
        bool HoldExit(CloseReason reason)
        {
            // Windows shutting down, the Task Manager and TABTAK's own restarts are never held up.
            bool restart = RestartFromMod;
#if !NO_UPDATER
            restart |= RestartInto != null;
#endif
            if (reason != CloseReason.UserClosing || _exitSure || _exitAsk != null || restart) return false;
            if (!InArma || !_settings.TakServer || !_tak.Connected) return false;

            _exitAsk = new MapPopup
            {
                Title = "Exit during a mission?",
                Text = _selfQuiet ? "The Arma server keeps sending your position, but chat from the TAK Server can't reach you."
                    : "Your position stops going to the TAK Server, and chat from the server can't reach you.",
                Question = true, OverPanel = true, Asked = true,
                Buttons = new[]
                {
                    new PopupButton { Text = "Exit", Danger = true, Run = () => { _exitSure = true; BeginInvoke((Action)Close); } },
                    new PopupButton { Text = "Keep running", Run = KeepRunning },
                },
            };
            AppLog.Info("Asked before exiting: in a mission, connected to the TAK Server.");
            // Closed from the taskbar while minimised: the question has to be seen.
            if (DockWatch.HostOf(Handle) == IntPtr.Zero) BringToFront2();
            _map.Popup = _exitAsk;
            _dirty = true; _map.Invalidate();
            return true;
        }

        void KeepRunning()
        {
            _exitAsk = null;
            _map.Popup = _notice;
            _dirty = true; _map.Invalidate();
            // Out of the way, as the player wanted. In the tablet there is no taskbar to go to.
            if (DockWatch.HostOf(Handle) == IntPtr.Zero) ToTaskbar(this);
        }
    }
}
