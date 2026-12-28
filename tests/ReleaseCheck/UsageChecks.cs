using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>v0.9.52: the question about anonymous usage data, its switch and page, and one real day sent to a stand-in server.</summary>
static partial class Program
{
    static void UsageChecks()
    {
        const string A = "usage data";
        var usage = (Usage)Field(Form, "_usage");
        string dir = Usage.DefaultDir, url = Usage.Url, answer = Live.UsageData;
        var got = new List<string>();
        var web = new HttpListener();
        int port; { var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
        web.Prefixes.Add("http://127.0.0.1:" + port + "/"); web.Start();
        new Thread(() =>
        {
            try { while (true) { var c = web.GetContext(); string body = new StreamReader(c.Request.InputStream).ReadToEnd(); lock (got) got.Add(c.Request.Url.AbsolutePath + " " + body); c.Response.StatusCode = 204; c.Response.Close(); } }
            catch { }
        }) { IsBackground = true }.Start();
        Func<bool> asked = () => { Repaint(); return Map.Popup != null && Map.Popup.Title == "Share anonymous usage data?"; };
        Func<string> pageText = () => string.Join("\n", Map.Side.Items.OfType<TextItem>().Select(t => t.Text));
        try
        {
            Call(Form, "ClosePanel"); Map.Toast = null; Pump(600);
            // The picture in a bug report: two players and a notice on the map, none of them named in it.
            Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.8533, 25.21, "Picture Me")); Send(TeamPort, Ev("PIC-2", "a-f-G-U-C", 39.856, 25.215, "Picture Two")); Pump(500);
            Map.View.CenterLat = 39.8533; Map.View.CenterLon = 25.21; Map.Toast = "Picture Two cancelled"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(20);
            bool shown = Map.ShowLabels; Map.ShowLabels = true; Repaint();
            var picture = (Bitmap)Call(Form, "MapPicture");
            picture.Save(Path.Combine(Out, "bugreport-picture.png"));
            Check("bug report", "the picture has no names in it, and the map keeps its own", () => Map.LabelBoxes.Count == 0 && Map.ShowLabels && !Map.NoNames);
            Repaint(); Capture("bugreport-picture-map").Dispose();
            Map.ShowLabels = shown; Map.Toast = null;
            Check(A, "with an answer given there is no question", () => !asked());
            Usage.Url = ""; Live.UsageData = "ask"; Pump(600);
            Check(A, "a build without an address for it doesn't ask", () => !asked());
            Usage.Url = "http://127.0.0.1:" + port + "/v1/day";
            Check(A, "the first start of this version asks", () => WaitFor(asked));
            Check(A, "nothing is counted, written or sent while it waits for an answer", () => { OpenTile("Contacts"); Pump(600); Call(Form, "ClosePanel"); Pump(300); return !usage.On && !Directory.Exists(dir) && got.Count == 0; });
            Check(A, "Yes and No are the same size, side by side", () => { var y = PopupButtonRect("Yes"); var n = PopupButtonRect("No"); return y.Size == n.Size && y.Y == n.Y && Map.PopupButtons.Count == 3; });
            using (var bmp = Capture("usage-question"))
                Check(A, "and the same colour", () => Painted(bmp, new PointF(PopupButtonRect("Yes").X + 10, PopupButtonRect("Yes").Y + 10), Color.FromArgb(48, 56, 66), 3) && Painted(bmp, new PointF(PopupButtonRect("No").X + 10, PopupButtonRect("No").Y + 10), Color.FromArgb(48, 56, 66), 3));
            Shot("usage-question");
            foreach (var sz in new[] { new Size(800, 560), new Size(480, 320) })
            {
                Form.ClientSize = sz; Pump(300); Repaint();
                using (Capture("usage-question-" + sz.Width)) { }
                Check(A, $"the question fits a {sz.Width}x{sz.Height} window", () => new RectangleF(0, 0, Map.Width, Map.Height).Contains(Map.PopupRect) && Map.PopupButtons.All(b => Map.PopupRect.Contains(b.Rect)));
            }
            Form.ClientSize = new Size(1200, 760); Pump(300);

            Tap(PopupButtonRect("What is sent")); Pump(600);
            Check(A, "'What is sent' opens the page, with the question off the map and Yes and No on the page", () => Page == "usage" && !asked() && PanelButton("Yes, share it") != null && PanelButton("No") != null && Live.UsageData == "ask");
            Check(A, "the page says what is sent, what never is, who gets it and for how long", () => new[] { "Which tools were used", "Names, callsigns or accounts", "TAK Server: how long you were connected", "Which server you use", "Positions, markers", "12 months", "does not write it down", "deleted at once" }.All(pageText().Contains));
            string standIn = Usage.Url; Usage.Url = Usage.DefaultUrl;   // for the guide's picture; nothing is sent before an answer
            ShowPageNow("usage"); Shot("usage"); CheckPageRender("usage"); Usage.Url = standIn;
            Call(Form, "ClosePanel");
            Check(A, "closing the page without an answer brings the question back", () => WaitFor(asked));
            Tap(PopupButtonRect("No")); Pump(600);
            Check(A, "No: it goes away, is remembered, and nothing is counted", () => !asked() && Live.UsageData == "off" && Settings.LoadFrom(Live.Path).UsageData == "off" && !usage.On && !Directory.Exists(dir));

            OpenSettings("usage");
            Tap(PanelButton("Share anonymous usage data: off").Rect); Pump(400);
            Check(A, "the switch in Settings turns it on", () => Live.UsageData == "on" && usage.On && PanelButton("Share anonymous usage data: on") != null);
            Call(Form, "ClosePanel"); SetField(Form, "_used", null); usage.Today.Used.Clear();
            OpenTile("Contacts"); Pump(200); Call(Form, "ClosePanel"); Pump(100);
            bool labels = Map.ShowLabels;
            OpenTile("Labels"); Pump(2200); OpenTile("Labels"); Pump(200); Map.ShowLabels = labels; Call(Form, "ClosePanel");
            Check(A, "a tool counts once each time it is opened or turned on (" + string.Join(", ", usage.Today.Used.Select(k => k.Key + " " + k.Value)) + ")", () => usage.Today.Used.TryGetValue("contacts", out int c) && c == 1 && usage.Today.Used.TryGetValue("labels", out int l) && l == 1);
            for (int i = 0; i < 60; i++) Repaint();
            Check(A, "drawing time is measured", () => !usage.Today.Json().Contains("\"typical\":0"));
            // The TAK Server link: a port where nobody listens, then a link that is up and goes quiet.
            var link = (TakServerLink)Field(Form, "_tak");
            try
            {
                int closed; { var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); closed = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
                string certs = Path.Combine(Repo, "tests", "data", "content-pack", "certs");
                SetField(Form, "_takChosenAt", DateTime.MaxValue);   // keep this account
                link.Use(BuiltInTak.Load(File.ReadAllBytes(Path.Combine(certs, "tak.p12")), System.Text.Encoding.UTF8.GetBytes("host = 127.0.0.1\nstream_port = " + closed + "\nrole = west\n"), File.ReadAllBytes(Path.Combine(certs, "ca.cer")), "test"));
                Check(A, "a TAK Server that can't be reached is counted by the kind of error", () => WaitFor(() => usage.Today.Tak.ContainsKey("fail.refused"), 10000) && !usage.Today.Tak.ContainsKey("on.ready"));
                link.Stop();
                SetField(link, "_connectedAt", DateTime.UtcNow.AddSeconds(-60).Ticks); SetField(link, "_heardAt", DateTime.UtcNow.AddSeconds(-50).Ticks); link.Connected = true;
                Check(A, "time connected counts under where the account came from, and a server that goes quiet counts", () => WaitFor(() => usage.Today.Tak.ContainsKey("on.ready") && usage.Today.Tak.ContainsKey("silent"), 8000));
                Check(A, "no server or account name in the summary", () => { string j = usage.Today.Json(); return j.Contains("\"takserver\":{\"minutes\":{\"ready\":5}") && !j.Contains("127.0.0.1") && !j.Contains(link.Profile.Username); });
            }
            finally
            {
                link.Connected = false; link.Use(new TakServerProfile()); SetField(Form, "_takChosenAt", DateTime.MinValue); Pump(600); Map.Popup = null; Map.Toast = null;
            }
            ShowPageNow("usage"); Repaint();
            Check(A, "the page shows today's summary as it will be sent", () => pageText().Replace(", \"", ",\"").Contains(usage.Today.Json().Substring(0, 60)));
            Shot("usage-on"); Call(Form, "ClosePanel");

            // Yesterday's file, and the sender's timer moved up.
            string day = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");
            Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, day + "_0.9.52.txt"), "day=" + day + "\nversion=0.9.52\nseconds=1200\nstarts=1\nfeature.chat=3\n");
            Check(A, "nothing goes out in the first minute", () => { Pump(700); return got.Count == 0; });
            SetField(Form, "_usageNext", DateTime.UtcNow);
            Check(A, "then yesterday is sent, today is not, and the sent file is gone", () => WaitFor(() => got.Count == 1 && !File.Exists(Path.Combine(dir, day + "_0.9.52.txt")), 8000)
                && got[0] == "/v1/day {\"v\":1,\"day\":\"" + day + "\",\"version\":\"0.9.52\",\"minutes\":20,\"starts\":1,\"crashes\":0,\"terrains\":{},\"features\":{\"chat\":3},\"takserver\":{\"minutes\":{},\"connects\":0,\"drops\":{},\"failed\":{},\"silent\":0},\"draw_ms\":{\"typical\":0,\"slow\":0}}");
            usage.Save();
            OpenSettings("usage"); Tap(PanelButton("Share anonymous usage data: on").Rect); Pump(400);
            Check(A, "turned off, what was counted and not sent is deleted", () => Live.UsageData == "off" && !usage.On && !Directory.Exists(dir));
        }
        finally
        {
            web.Close();
            Usage.Url = url; if (usage.On) Call(Form, "AnswerUsage", false);
            Live.UsageData = answer; Live.Save(); Form.ClientSize = new Size(1200, 760); Call(Form, "ClosePanel"); Map.Toast = null; Pump(300);
        }
    }
}
