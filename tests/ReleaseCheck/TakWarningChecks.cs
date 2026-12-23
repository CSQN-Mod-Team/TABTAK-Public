using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>The warning card when the TAK Server link doesn't work: a real unreachable port, then a server that has gone quiet.</summary>
static partial class Program
{
    static RectangleF PopupButtonRect(string text) { Repaint(); return Map.PopupButtons.First(b => b.Button.Text == text).Rect; }

    static string TakAccount(string host, int port, string user) =>
        $"<event version=\"2.0\" uid=\"ARMATAK-TAKSERVER\" type=\"y-a-t-s\" how=\"m-g\" time=\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}\" start=\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}\" stale=\"{DateTime.UtcNow.AddMinutes(5):yyyy-MM-ddTHH:mm:ss.fffZ}\"><point lat=\"0\" lon=\"0\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/><detail><__takserver host=\"{host}\" enrollPort=\"{port}\" streamPort=\"{port}\" username=\"{user}\" password=\"pw\" role=\"west\"/></detail></event>";

    static void TakWarningChecks()
    {
        const string A = "tak warning";
        Call(Form, "ClosePanel"); Map.Toast = null; Pump(100);
        var link = (TakServerLink)Field(Form, "_tak");
        var health = (TakHealth)Field(Form, "_takHealth");
        Check(A, "no warning without a TAK Server account", () => { Repaint(); return Map.Popup == null && Map.PopupRect.IsEmpty; });

        int closed; { var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); closed = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
        // A ready certificate (the test pack's), so the link goes straight to the streaming port, where nobody listens.
        string certs = Path.Combine(Repo, "tests", "data", "content-pack", "certs");
        var account = BuiltInTak.Load(File.ReadAllBytes(Path.Combine(certs, "tak.p12")), System.Text.Encoding.UTF8.GetBytes("host = 127.0.0.1\nstream_port = " + closed + "\nrole = west\n"),
            File.ReadAllBytes(Path.Combine(certs, "ca.cer")), "test");
        SetField(Form, "_takChosenAt", DateTime.MaxValue);   // keep this account
        link.Use(account);
        Check(A, "a failed first try alone does not warn", () => WaitFor(() => link.Status.Contains("retrying"), 8000) && Map.Popup == null);
        Check(A, "a server that can't be reached brings up the warning by itself, with the reason", () => WaitFor(() => Map.Popup != null, 25000)
            && Map.Popup.Title == "TAK Server not connected" && Map.Popup.Text.StartsWith("TABTAK can't connect to 127.0.0.1: ") && Map.Popup.Text.ToLowerInvariant().Contains("refused") && link.LastError.Length > 0 && Map.Popup.Text.Contains(link.LastError.TrimEnd('.')));
        Check(A, "it lies on the map, on screen, in the one map control", () => { Repaint(); return new RectangleF(0, 0, Map.Width, Map.Height).Contains(Map.PopupRect) && Map.PopupRect.Width > 100 && Form.Controls.Count == 1 && Map.PopupButtons.Count == 2; });
        using (var bmp = Capture("tak-warning"))
            Check(A, "it is drawn: amber edge, dark card", () => Painted(bmp, new PointF(Map.PopupRect.X, Map.PopupRect.Y + Map.PopupRect.Height / 2), Color.FromArgb(255, 176, 32), 3)
                && Painted(bmp, new PointF(Map.PopupRect.X + 8, Map.PopupRect.Bottom - 8), Color.FromArgb(24, 28, 34), 2));
        Shot("tak-warning");

        Map.Toast = "A notice"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(20); Repaint();
        Check(A, "a notice under the top bar stays readable above it", () => !((RectangleF)Field(Map, "_toastRect")).IntersectsWith(Map.PopupRect));
        Map.Toast = null; Repaint();
        string sel = Map.SelectedUid;
        Tap(new Point((int)Map.PopupRect.X + 20, (int)(Map.PopupRect.Y + Map.PopupRect.Height / 2)));
        Check(A, "a tap on the card does not reach the map under it", () => Map.Popup != null && Map.SelectedUid == sel);
        Map.PlaceAt = (a, b) => { }; Repaint();
        Check(A, "it steps aside while you place something", () => Map.PopupRect.IsEmpty);
        Map.PlaceAt = null; Repaint();
        foreach (var sz in new[] { new Size(800, 560), new Size(480, 320) })
        {
            Form.ClientSize = sz; Pump(300); Repaint();
            using (Capture("tak-warning-" + sz.Width)) { }
            Check(A, $"it fits a {sz.Width}x{sz.Height} window", () => new RectangleF(0, 0, Map.Width, Map.Height).Contains(Map.PopupRect) && Map.PopupButtons.All(b => Map.PopupRect.Contains(b.Rect)));
        }
        Form.ClientSize = new Size(1200, 760); Pump(300);

        Tap(PopupButtonRect("TAK Server page")); Pump(300);
        Check(A, "'TAK Server page' opens that page and takes the card down", () => Page == "takserver" && Map.Popup == null);
        Call(Form, "ClosePanel"); Pump(700); Repaint();
        Check(A, "seen once, it does not come back while the server is still away", () => Map.Popup == null && health.Current == TakHealth.Fault.Down);

        // The server that was out of memory: logged in, nothing comes back. The link's own thread is stopped and its state
        // set as it was then; the unit tests do the same over real TLS.
        try
        {
            link.Stop();
            SetField(link, "_connectedAt", DateTime.UtcNow.AddSeconds(-60).Ticks); SetField(link, "_heardAt", DateTime.UtcNow.Ticks); link.Connected = true;
            Check(A, "when it works again it says so", () => WaitFor(() => Map.Toast == "The TAK Server is working again.") && health.Current == TakHealth.Fault.None);
            Map.Toast = null;
            SetField(link, "_heardAt", DateTime.UtcNow.AddSeconds(-50).Ticks);
            Check(A, "logged in but no answer from the server: it warns although the link says connected", () => WaitFor(() => Map.Popup != null) && Map.Popup.Title == "TAK Server not answering");
            Shot("tak-warning-silent");
            ShowPageNow("takserver"); Pump(600); Repaint();
            Check(A, "the TAK Server page says it too, and the card is not over the map meanwhile", () => Map.Popup == null && Map.Side.Items.OfType<TextItem>().First().Text.Contains("TAK Server not answering"));
            Call(Form, "ClosePanel"); Pump(600);
            Tap(PopupButtonRect("Close")); Pump(600);
            Check(A, "'Close' closes it", () => Map.Popup == null && Page == null && health.Current == TakHealth.Fault.Silent);
            SetField(link, "_heardAt", DateTime.UtcNow.Ticks); Pump(600);
            link.DataSyncTimeouts = 3;
            Check(A, "Data Sync timing out again and again: it says the server may not be working", () => WaitFor(() => Map.Popup != null) && Map.Popup.Title == "TAK Server may not be working");
            Live.TakServer = false; Pump(600);
            Check(A, "with the link turned off there is no warning", () => Map.Popup == null);
        }
        finally
        {
            Live.TakServer = true; link.Connected = false; link.DataSyncTimeouts = 0; Map.Toast = null;
            Send(TeamPort, TakAccount("", closed, "")); Pump(300);
            SetField(Form, "_takChosenAt", DateTime.MinValue); Pump(500); Call(Form, "ClosePanel"); Pump(100);
        }
        Check(A, "and none for a slot without an account", () => link.Profile.IsEmpty && Map.Popup == null);

        // In a mission with a ready-made (planning) account that waits for ArmaTAK's, which never comes (the 90 s are skipped).
        string mode = Live.TakBuiltIn; var given = Field(Form, "_armaAccount");
        const string B = "planning account";
        Func<string> top = () => { Repaint(); return Map.Side.Items.OfType<TextItem>().First().Text; };
        try
        {
            Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.8533, 25.21, "Me")); Pump(500);
            Live.TakBuiltIn = "outside";
            BuiltInTak.SetPlugin("test", File.ReadAllBytes(Path.Combine(certs, "tak.p12")), System.Text.Encoding.UTF8.GetBytes("host = 127.0.0.1\nstream_port = " + closed + "\nrole = west\n"),
                File.ReadAllBytes(Path.Combine(certs, "ca.cer")), "test");
            SetField(given, "_since", DateTime.UtcNow.AddSeconds(-95)); Call(Form, "UseTakServer"); Pump(300);
            Check(B, "ArmaTAK said this slot has no account: that is an answer, no planning account", () => link.Profile.IsEmpty);
            SetField(Form, "_armaAccount", new MissionAccount()); Call(Form, "UseTakServer"); ShowPageNow("takserver"); Pump(300);
            Check(B, "joining a mission it waits for the mission's own account, and the page says so", () => link.Profile.IsEmpty && WaitFor(() => top().Contains("Waiting up to 90 seconds")));
            Map.Toast = null; SetField(Field(Form, "_armaAccount"), "_since", DateTime.UtcNow.AddSeconds(-95));
            Check(B, "a mission that hands out no account: TABTAK goes to the planning account by itself", () => WaitFor(() => link.Profile.BuiltIn && link.Profile.FromPlugin == "test"));
            Check(B, "it says so, on the map and on the page", () => Map.Toast == "This mission has no TAK Server account. Using the planning account (BLUFOR)." && WaitFor(() => top().Contains("so you are on the planning account")));
            Shot("tak-planning");
            Map.Toast = null; Pump(2500);
            Check(B, "it says it once", () => Map.Toast == null && link.Profile.BuiltIn);
            Send(TeamPort, TakAccount("127.0.0.1", closed, "late"));
            Check(B, "an account that ArmaTAK hands out late takes over", () => WaitFor(() => link.Profile.Username == "late"));
            Send(TeamPort, TakAccount("", closed, ""));
            Check(B, "'no account for your slot' takes it off the server", () => WaitFor(() => link.Profile.IsEmpty));
            SetField(Form, "_armaAccount", new MissionAccount()); Live.TakBuiltIn = "off"; Call(Form, "UseTakServer");
            SetField(Field(Form, "_armaAccount"), "_since", DateTime.UtcNow.AddSeconds(-95)); Call(Form, "UseTakServer"); Pump(300);
            Check(B, "set to 'never' there is no fallback", () => link.Profile.IsEmpty);
            Live.TakBuiltIn = "always"; SetField(Form, "_armaAccount", new MissionAccount()); Call(Form, "UseTakServer"); Pump(300);
            Check(B, "set to 'always' it doesn't wait", () => link.Profile.BuiltIn);
        }
        finally
        {
            Live.TakBuiltIn = mode; BuiltInTak.SetPlugin(null, null, null, null, null); SetField(Form, "_armaAccount", given);
            Call(Form, "UseTakServer"); Pump(300); Map.Toast = null; Call(Form, "ClosePanel"); Pump(100);
        }
    }
}
