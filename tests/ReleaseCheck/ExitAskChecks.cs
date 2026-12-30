using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>The question before TABTAK exits while it sends the player's position from a mission.</summary>
static partial class Program
{
    static void ExitAskChecks()
    {
        const string area = "exit question", title = "Exit during a mission?";
        var hostWas = DockWatch.HostOf;
        var link = (TakServerLink)Field(Form, "_tak");
        bool takWas = Live.TakServer, connectedWas = link.Connected;
        var sizeWas = Form.ClientSize;
        var taskbarWas = MainForm.ToTaskbar; int minimised = 0;
        bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT;   // the Linux check screen can't minimise

        bool Held(CloseReason why = CloseReason.UserClosing) => (bool)Call(Form, "HoldExit", why);
        bool Up() => Map.Popup?.Title == title;
        void Gone() { SetField(Form, "_exitAsk", null); Map.Popup = null; Pump(400); }

        try
        {
            MainForm.ToTaskbar = f => { minimised++; taskbarWas(f); };
            Call(Form, "ClosePanel"); Map.Toast = null;
            Live.TakServer = true; link.Connected = false;
            Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.853, 25.208, "Me"));
            WaitFor(() => Store.Self != null && DateTime.UtcNow - Store.Self.ReceivedUtc < TimeSpan.FromSeconds(10));

            Check(area, "in a mission without a TAK Server connection it exits without asking", () => !Held() && Map.Popup == null);
            link.Connected = true;
            Store.Self.ReceivedUtc = DateTime.UtcNow.AddMinutes(-3);
            Check(area, "connected, but not in a mission: no question", () => !Held() && Map.Popup == null);
            Store.Self.ReceivedUtc = DateTime.UtcNow;
            Live.TakServer = false;
            Check(area, "the TAK Server link turned off: no question", () => !Held() && Map.Popup == null);
            Live.TakServer = true;
            Check(area, "Windows shutting down or the Task Manager never waits", () => !Held(CloseReason.WindowsShutDown) && !Held(CloseReason.TaskManagerClosing) && Map.Popup == null);
            SetField(Form, "RestartFromMod", true);
            Check(area, "TABTAK's restart for the mod's copy does not ask", () => !Held() && Map.Popup == null);
            SetField(Form, "RestartFromMod", false);
            if (Form.GetType().GetField("RestartInto") != null)
            {
                SetField(Form, "RestartInto", "x");
                Check(area, "nor does the restart after an update", () => !Held() && Map.Popup == null);
                SetField(Form, "RestartInto", null);
            }

            // For real: the window is closed.
            Store.Self.ReceivedUtc = DateTime.UtcNow;
            Form.Close(); Pump(700); Repaint();
            Check(area, "closing the window in a mission asks, and TABTAK stays open and connected", () => Up() && !Form.IsDisposed && Form.Visible && link.Connected
                && string.Join(",", Map.PopupButtons.Select(b => b.Button.Text)) == "Exit,Keep running");
            Shot("exit-question");
            foreach (var sz in new[] { new Size(800, 560), new Size(480, 320) })
            {
                Form.ClientSize = sz; Pump(300); Repaint();
                using (Capture("exit-question-" + sz.Width + "x" + sz.Height)) { }
                Check(area, $"it fits a {sz.Width}x{sz.Height} window", () => Map.PopupButtons.Count == 2 && new RectangleF(0, 0, Map.Width, Map.Height).Contains(Map.PopupRect) && Map.PopupButtons.All(b => Map.PopupRect.Contains(b.Rect)));
            }
            Form.ClientSize = sizeWas; Pump(300);
            ShowPageNow("layers"); Pump(600);
            Check(area, "opening a page leaves it up", Up);
            Call(Form, "ClosePanel"); Pump(300); Repaint();

            Tap(PopupButtonRect("Keep running")); Pump(600);
            Check(area, "Keep running takes it down, puts TABTAK on the taskbar and stays connected", () => !Up() && minimised == 1 && (!windows || Form.WindowState == FormWindowState.Minimized) && !Form.IsDisposed && link.Connected);

            // Closed from the taskbar while minimised, as the tablet leaves it.
            Store.Self.ReceivedUtc = DateTime.UtcNow;
            Form.Close(); Pump(700); Repaint();
            Check(area, "closed again, it asks again" + (windows ? " and the window comes back from the taskbar" : ""), () => Up() && Form.WindowState == FormWindowState.Normal);
            Check(area, "closing once more exits, so nobody is stuck", () => !Held());
            Gone();

            DockWatch.HostOf = _ => new IntPtr(4444);
            Store.Self.ReceivedUtc = DateTime.UtcNow; Map.Toast = null;
            Check(area, "inside the tablet it asks too, without another message", () => Held() && Up() && Map.Toast == null);
            Repaint(); Tap(PopupButtonRect("Keep running")); Pump(600);
            Check(area, "there Keep running only takes the question down", () => !Up() && minimised == 1);
            DockWatch.HostOf = hostWas; Pump(300);

            // Exit, on a second window: this one is needed for the rest of the checks.
            using (var other = new MainForm(Settings.LoadFrom(Cfg.Path)) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
            {
                other.Show(); Pump(500);
                ((Settings)Field(other, "_settings")).TakServer = true;
                var link2 = (TakServerLink)Field(other, "_tak"); link2.Connected = true;
                var store2 = (TrackStore)Field(other, "_store");
                store2.Apply(CotParser.Parse(Ev("SELF-1", "a-f-G-U-C", 39.853, 25.208, "Me")).Single(), FeedRole.Self);
                bool closed = false; other.FormClosed += (s, e) => closed = true;
                other.Close(); Pump(300);
                var card = ((MapView)Field(other, "_map")).Popup;
                Check(area, "a second window asks as well", () => !closed && card?.Title == title);
                card?.Buttons.First(b => b.Text == "Exit").Run();
                Check(area, "Exit closes TABTAK", () => WaitFor(() => closed, 8000));
            }
        }
        finally
        {
            DockWatch.HostOf = hostWas; MainForm.ToTaskbar = taskbarWas; link.Connected = connectedWas; Live.TakServer = takWas;
            SetField(Form, "RestartFromMod", false);
            Form.WindowState = FormWindowState.Normal; Form.ClientSize = sizeWas;
            Gone(); Map.Toast = null; Call(Form, "ClosePanel"); Pump(300);
        }
    }
}
