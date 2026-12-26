using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using ArmaTakMap;

/// <summary>
/// v0.9.40: the video window on the map, playing real H.264 from a stand-in stream server. Needs an ffmpeg: the one
/// named by TABTAK_FFMPEG (use the build that ships), else one on PATH. Without one these checks are skipped.
/// TABTAK_GATE_VIDEO_URL also watches that address, e.g. an RTSP path on a real MediaMTX server.
/// </summary>
static partial class Program
{
    /// <summary>Serves tests/data/video/*.ts over HTTP at the speed it plays, like a live stream. Other paths are 404.</summary>
    sealed class StreamStandIn : IDisposable
    {
        readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
        readonly string _dir;
        public int Port, Opened, Unlocked;
        /// <summary>The Authorization header a path starting "locked-" wants; it serves the stream named after the dash.</summary>
        public string Wants = "";
        public volatile bool Hold, Offline;
        readonly List<TcpClient> _clients = new List<TcpClient>();
        public StreamStandIn(string dir)
        {
            _dir = dir; _l.Start(); Port = ((IPEndPoint)_l.LocalEndpoint).Port;
            new Thread(() => { while (true) try { var c = _l.AcceptTcpClient(); lock (_clients) _clients.Add(c); new Thread(() => Serve(c)) { IsBackground = true }.Start(); } catch { return; } }) { IsBackground = true }.Start();
        }
        void Serve(TcpClient c)
        {
            try
            {
                using (c)
                {
                    var s = c.GetStream(); var buf = new byte[4096]; int n = s.Read(buf, 0, buf.Length);
                    string name = Encoding.ASCII.GetString(buf, 0, n).Split(' ')[1].Trim('/');
                    if (name.StartsWith("locked-", StringComparison.Ordinal))
                    {
                        if (!Encoding.ASCII.GetString(buf, 0, n).Contains("Authorization: " + Wants)) { var who = Encoding.ASCII.GetBytes("HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"v\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); s.Write(who, 0, who.Length); return; }
                        name = name.Substring(7); Interlocked.Increment(ref Unlocked);
                    }
                    string file = Path.Combine(_dir, name + ".ts");
                    if (Offline || !File.Exists(file)) { var no = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); s.Write(no, 0, no.Length); return; }
                    Interlocked.Increment(ref Opened);
                    var ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n"); s.Write(ok, 0, ok.Length);
                    var data = File.ReadAllBytes(file); double seconds = name == "pod" ? 8 : 30; var t = Stopwatch.StartNew();
                    for (int at = 0; at < data.Length;)
                    {
                        // Two seconds at once, then at playing speed.
                        int due = Hold ? at : (int)Math.Min(data.Length, data.Length * ((t.Elapsed.TotalSeconds + 2) / seconds));
                        if (due > at) { s.Write(data, at, due - at); at = due; }
                        Thread.Sleep(20);
                    }
                    Thread.Sleep(60000);
                }
            }
            catch { }
        }
        public void DropAll() { lock (_clients) { foreach (var c in _clients) try { c.Close(); } catch { } _clients.Clear(); } }
        public void Dispose() { try { _l.Stop(); } catch { } DropAll(); }
    }

    /// <summary>The Videos page: which feeds on the map are being sent, asked of a stand-in server (no ffmpeg needed).</summary>
    static void VideoListChecks()
    {
        const double lat0 = 39.866, lon0 = 25.232;
        double mLat = 1 / 111320.0;
        Call(Form, "ClosePanel"); Pump(100);
        var srv = new StreamStandIn(Path.Combine(Repo, "tests", "data", "video"));
        bool Row(string text) { Repaint(); return Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text == text); }
        bool Live(string text) { Repaint(); return Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text == text && b.Accent); }
        string Feed(string protocol, string path) => "<__video><ConnectionEntry protocol=\"" + protocol + "\" path=\"/" + path + "\" address=\"127.0.0.1\" port=\"" + srv.Port + "\" uid=\"x\"/></__video>";
        void Aircraft(string uid, string name, string video, double north) => Send(TeamPort, Ev(uid, "a-f-A-M-F-A", lat0 + north * mLat, lon0, name, video));
        try
        {
            Aircraft("LIST-LIVE", "Viper 1", Feed("http", "pod"), 800);
            Aircraft("LIST-WING", "Viper 1 WSO", Feed("http", "pod"), 820);
            Aircraft("LIST-OFF", "Viper 2", Feed("http", "nobody"), 850);
            Aircraft("LIST-UDP", "Viper 3", "<__video url=\"udp://239.1.1.1:5000\"/>", 900);
            WaitFor(() => Get("LIST-UDP") != null && Get("LIST-OFF") != null && Get("LIST-WING") != null && Get("LIST-LIVE") != null);
            OpenTile("Videos");
            Check("videos", "Videos is on the menu and opens its page", () => Page == "videos");
            Check("videos", "a stream that is being sent is listed once, though two items carry it", () => WaitFor(() => Live("▶ Viper 1 +1"), 15000) && !Row("▶ Viper 1 WSO"));
            Check("videos", "a stream nobody is sending is left out and only counted", () => !Row("▶ Viper 2") && Map.Side.Items.OfType<TextItem>().Any(t => t.Text.Contains("sending.")));
            Check("videos", "a stream that can't be asked about is listed apart", () => Row("▶ Viper 3") && Map.Side.Items.OfType<HeadingItem>().Any(h => h.Text == "Couldn't check"));
            Shot("videos");
            srv.Offline = true;
            Check("videos", "a stream that stops leaves the list by itself", () => WaitFor(() => !Row("▶ Viper 1 +1"), 20000));
            srv.Offline = false;
            Check("videos", "and comes back when it starts again", () => WaitFor(() => Live("▶ Viper 1 +1"), 20000));
        }
        finally
        {
            srv.Dispose(); Call(Form, "ClosePanel");
            foreach (var uid in new[] { "LIST-LIVE", "LIST-WING", "LIST-OFF", "LIST-UDP" }) Store.Remove(uid);
            Pump(100);
        }
    }

    /// <summary>A stream with a read login: it lists and plays, and the login is nowhere a person or a file gets it.</summary>
    static void VideoLoginChecks()
    {
        const double lat0 = 39.866, lon0 = 25.232;
        const string secret = "Zq9SecretPw", login = "viewer:" + secret;
        string header = Convert.ToBase64String(Encoding.ASCII.GetBytes(login));
        Call(Form, "ClosePanel"); Pump(100);
        var srv = new StreamStandIn(Path.Combine(Repo, "tests", "data", "video")) { Wants = "Basic " + header };
        bool Leaks(string text) => text != null && (text.Contains(secret) || text.Contains(header));
        bool Clean() { Repaint(); return !Map.Side.Items.OfType<TextItem>().Any(t => Leaks(t.Text)) && !Map.Side.Items.OfType<ButtonItem>().Any(b => Leaks(b.Text)) && !Leaks(Map.Toast); }
        string was = Cfg.VideoDecoder;
        try
        {
            Send(TeamPort, Ev("LOCKED", "a-f-A-M-F-A", lat0 + 700 / 111320.0, lon0, "Viper 4",
                "<__video url=\"http://" + login + "@127.0.0.1:" + srv.Port + "/locked-pod\"><ConnectionEntry protocol=\"http\" path=\"/locked-pod\" address=\"127.0.0.1\" port=\"" + srv.Port + "\" uid=\"x\"/></__video>"));
            WaitFor(() => Get("LOCKED")?.Event.Video != null);
            OpenTile("Videos");
            Check("video login", "a stream with a read login is listed as sending", () => WaitFor(() => { Repaint(); return Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text == "▶ Viper 4" && b.Accent); }, 15000));
            Check("video login", "the Videos page doesn't show the login", Clean);
            Map.Select("LOCKED"); Pump(400);
            Check("video login", "nor does the aircraft's page", () => Clean() && Map.Side.Items.OfType<TextItem>().Any(t => t.Text == "Video: http://127.0.0.1:" + srv.Port + "/locked-pod"));
            string decoder = GateFfmpeg;
            if (string.IsNullOrEmpty(decoder)) decoder = VideoFeed.FindDecoder("", "http");
            if (decoder == null) Results.Add("SKIP  " + "video login".PadRight(14) + "no ffmpeg on this machine: playing not tried");
            else
            {
                Cfg.VideoDecoder = decoder;
                int before = srv.Unlocked;
                Tap(PanelButton("▶ Watch video").Rect); Pump(200);
                Check("video login", "Watch video plays it with the login", () => WaitFor(() => Map.Video != null && Map.Video.Live && srv.Unlocked > before, 20000));
                Check("video login", "the video window shows no login", () => Clean() && !Leaks(Map.Video.Status));
                Map.CloseVideo(); Pump(200);
            }
            Call(Form, "OpenBugReport"); Pump(300); Repaint();
            var seenBefore = Directory.Exists(BugReport.Folder) ? Directory.GetFiles(BugReport.Folder, "*.zip") : new string[0];
            Call(Form, "SaveBugReport", false); Pump(600);   // the button can be below the fold
            var zip = Directory.Exists(BugReport.Folder) ? Directory.GetFiles(BugReport.Folder, "*.zip").Except(seenBefore).FirstOrDefault() : null;
            Check("video login", "a bug report has no login in any of its files or its link", () =>
            {
                if (zip == null || Leaks((string)Field(Form, "_bugUrl"))) return false;
                using (var za = System.IO.Compression.ZipFile.OpenRead(zip))
                    return za.Entries.Where(e => !e.Name.EndsWith(".png", StringComparison.Ordinal)).All(e => { using (var r = new StreamReader(e.Open())) return !Leaks(r.ReadToEnd()); });
            });
            Check("video login", "nor does the log", () => !AppLog.Lines().Any(Leaks) && !AppLog.ReadFiles().Any(f => Leaks(Encoding.UTF8.GetString(f.Value))));
            Check("video login", "nor the usage data", () => !Directory.Exists(Usage.DefaultDir)
                || Directory.GetFiles(Usage.DefaultDir, "*", SearchOption.AllDirectories).All(f => !Leaks(File.ReadAllText(f))));
        }
        finally
        {
            Cfg.VideoDecoder = was; Map.CloseVideo(); srv.Dispose(); Call(Form, "ClosePanel");
            Store.Remove("LOCKED"); Pump(100);
        }
    }

    static bool Running(int pid) { try { return pid > 0 && !Process.GetProcessById(pid).HasExited; } catch { return false; } }

    static void Mouse(string handler, Point p) => typeof(System.Windows.Forms.Control).GetMethod(handler, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        .Invoke(Map, new object[] { new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, p.X, p.Y, 0) });

    // The run's own settings, taken out of the environment at once: a plugin inherits the environment, and its check lists every TABTAK name in it.
    static string GateFfmpeg, GateVideoUrl, GateMap, GateNext, GateExample;
    static string TakeEnv(string name) { string v = Environment.GetEnvironmentVariable(name); Environment.SetEnvironmentVariable(name, null); return v; }

    static void VideoWindowChecks()
    {
        const double lat0 = 39.866, lon0 = 25.232;
        string decoder = GateFfmpeg;
        if (string.IsNullOrEmpty(decoder)) decoder = VideoFeed.FindDecoder("", "rtsp");
        if (decoder == null) { Results.Add("SKIP  " + "video window".PadRight(14) + "no ffmpeg on this machine (set TABTAK_FFMPEG to the one that ships)"); return; }
        string was = Cfg.VideoDecoder; Cfg.VideoDecoder = decoder;
        double stall = VideoStream.StallSeconds; VideoStream.StallSeconds = 4;
        var srv = new StreamStandIn(Path.Combine(Repo, "tests", "data", "video"));
        Call(Form, "ClosePanel"); Pump(100);
        string Feed(string path) => "<__video><ConnectionEntry protocol=\"http\" path=\"/" + path + "\" address=\"127.0.0.1\" port=\"" + srv.Port + "\" uid=\"TGP-LIVE\" alias=\"Hawg 1\"/></__video>";
        void Aircraft(string uid, string path, double dy)
        {
            Send(TeamPort, Ev(uid, "a-f-A-M-F-A", lat0 + dy / 111320.0, lon0, "Hawg 1", Feed(path)));
            WaitFor(() => Get(uid)?.Event.Video != null);
        }
        void Watch(string uid) { Map.Select(uid); Pump(300); Repaint(); Tap(PanelButton("▶ Watch video").Rect); Pump(200); Repaint(); }
        Point Mid(RectangleF r) => new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        Color At(Bitmap b, float fx, float fy) { var r = Shown(); return b.GetPixel((int)(r.X + r.Width * fx), (int)(r.Y + r.Height * fy)); }

        Aircraft("TGP-LIVE", "corners", 620);
        Watch("TGP-LIVE");
        Check("video window", "Watch video opens the window on the map, saying it is connecting", () => Map.Video != null && Map.VideoRect.Width >= 250 && Map.Controls.Count == 0);
        Check("video window", "and closes the aircraft's page, leaving the map on the left and the video on the right", () => Page == null && Map.SideWidth == 0);
        Check("video window", "it opens docked: a pane down the right half, from under the tools to the bottom, the map beside it", () =>
            Map.VideoShown == MapView.VideoMode.Docked && Map.VideoRect.Right == Map.Width && Math.Abs(Map.VideoRect.X - Map.Width / 2f) < 2 && Map.VideoRect.Y >= 50 && Map.VideoRect.Y < 60
            && Map.VideoRect.Bottom == Map.Height && Map.View.Width == (int)Map.VideoRect.X);
        Check("video window", "the stream plays: pictures arrive and it shows as live", () => WaitFor(() => Map.Video.Live && Map.Video.Frames > 10, 15000));
        Repaint();
        Check("video window", "the stream is 320x240", () => Map.Video.FrameSize == new Size(320, 240));
        // The stand-in's picture fitted (4:3) in the picture area.
        RectangleF Shown() { var r = Map.VideoPictureRect; var f = Map.Video.FrameSize; float k = Math.Min(r.Width / f.Width, r.Height / f.Height), w = f.Width * k, h = f.Height * k; return new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h); }
        using (var b = Capture("video-window-corners"))
        {
            Check("video window", "the map is still drawn around the window, and its title bar has the name on it", () =>
                Fraction(b, new Rectangle(0, 0, Map.Width, Map.Height), c => c.A < 255 || Same(c, Color.Magenta)) < 0.001
                && Fraction(b, Rectangle.Round(Map.VideoTitleBar), c => Same(c, Color.Black)) > 0.6
                && Fraction(b, new Rectangle((int)Map.VideoTitleBar.X + 26, (int)Map.VideoTitleBar.Y, 80, 32), c => c.R > 200 && c.G > 200 && c.B > 200) > 0.01);
            Check("video window", "the right way up and in the right colours, also through WM_PRINT (the tablet)", () =>
            {
                Color tl = At(b, .2f, .2f), tr = At(b, .8f, .2f), bl = At(b, .2f, .8f), br = At(b, .8f, .8f);
                return tl.R > 180 && tl.G < 80 && tl.B < 80 && tr.G > 180 && tr.R < 80 && bl.B > 180 && bl.R < 80 && br.R > 200 && br.G > 200 && br.B > 200;
            });
        }
        Map.Toast = null; Map.HidePointer(); Repaint();
        using (var b = Capture("video-window-clean"))
            Check("video window", "TABTAK draws nothing over a live picture: each quarter holds only its own colour and the stream's moving square", () =>
            {
                var r = Shown(); int bad = 0, n = 0;
                for (float fy = .03f; fy < .97f; fy += .004f)
                    for (float fx = .03f; fx < .97f; fx += .004f)
                    {
                        if (Math.Abs(fx - .5f) < .008f || Math.Abs(fy - .5f) < .008f) continue;
                        var c = b.GetPixel((int)(r.X + r.Width * fx), (int)(r.Y + r.Height * fy)); n++;
                        bool red = fx < .5f == fy < .5f && fy < .5f || fx > .5f && fy > .5f, green = fx > .5f, blue = fy > .5f;
                        bool own = c.R > 180 == red && c.G > 180 == green && c.B > 180 == blue;
                        if (!own && Math.Max(c.R, Math.Max(c.G, c.B)) > 60) bad++;
                    }
                return bad < n * 0.003; // the soft edge of the square
            });
        Map.Toast = null; Repaint(); // a notice left by an earlier check lies over the window, and then the whole map is drawn
        int f0 = Map.Video.Frames, p0 = Map.VideoOnlyPaints; var clock = Stopwatch.StartNew(); Pump(2000);
        double fps = (Map.Video.Frames - f0) / clock.Elapsed.TotalSeconds;
        Check("video window", "about 25 pictures a second (" + fps.ToString("0") + ")", () => fps > 15 && fps < 35);
        Check("video window", "new pictures repaint only the video, not the map (" + (Map.VideoOnlyPaints - p0) + " of them)", () => Map.VideoOnlyPaints - p0 > 10);
        {
            // Zooming with the pane open, captured the way the tablet captures the window.
            int r = Map.BaseRenders, pv = Map.BasePreviews; bool fol = Map.FollowSelf; Map.FollowSelf = false; double zoomWas = Map.View.Zoom;
            for (int i = 0; i < 4; i++) { Map.ZoomBy(0.25); Capture("video-zoom").Dispose(); }
            Check("video window", "zooming beside the video stretches the map instead of drawing it at every step (" + (Map.BasePreviews - pv) + " stretched, " + (Map.BaseRenders - r) + " drawn)", () => Map.BasePreviews - pv >= 4 && Map.BaseRenders - r <= 3);
            int n = Map.BaseRenders;
            Check("video window", "and the sharp map follows while the video plays", () => WaitFor(() => Map.BaseRenders > n, 2000));
            Map.View.Zoom = zoomWas; Map.FollowSelf = fol; Repaint();
        }

        // Taps, drags and the wheel on the video stay on the video.
        var before = Map.VideoRect; double lat = Map.View.CenterLat, lon = Map.View.CenterLon, zoom = Map.View.Zoom;
        Map.Select(null); Pump(100); Repaint();
        Tap(Mid(Map.VideoPictureRect));
        Check("video window", "a tap on the picture does nothing to the map under it", () => Map.SelectedUid == null && Map.Video != null && Map.View.CenterLat == lat && Map.View.CenterLon == lon && Map.View.Zoom == zoom);
        Mouse("OnMouseMove", new Point(200, 300)); Repaint();
        bool Centre() => Map.Readout.StartsWith(Mgrs.FromLatLon(Map.View.CenterLat, Map.View.CenterLon), StringComparison.Ordinal);
        bool onMap = !Centre();
        Mouse("OnMouseMove", Mid(Map.VideoPictureRect)); Repaint();
        Check("video window", "with the mouse on the picture the box at the bottom left shows the map's centre", () => onMap && Centre());
        void Drag(Point from, Point to)
        {
            Mouse("OnMouseDown", from);
            for (int i = 1; i <= 8; i++) Mouse("OnMouseMove", new Point(from.X + (to.X - from.X) * i / 8, from.Y + (to.Y - from.Y) * i / 8));
            Mouse("OnMouseUp", to); Pump(50); Repaint();
        }
        bool MapStill() => Map.View.CenterLat == lat && Map.View.CenterLon == lon && Map.View.Zoom == zoom;

        // The handle on the edge between map and pane.
        Drag(Mid(Map.VideoHandle), new Point(Mid(Map.VideoHandle).X + 120, Mid(Map.VideoHandle).Y));
        Check("video window", "the handle on the edge makes the pane narrower, and the map gets the room", () => Math.Abs(Map.VideoRect.X - before.X - 120) < 4 && Map.VideoRect.Right == Map.Width && Map.View.Width == (int)Map.VideoRect.X && MapStill());
        Drag(Mid(Map.VideoHandle), new Point(5, Mid(Map.VideoHandle).Y));
        Check("video window", "and wider, but never over the whole map", () => Map.VideoRect.X >= 180 && Map.VideoRect.Width > Map.Width * 0.7);
        Drag(Mid(Map.VideoHandle), new Point((int)before.X - (int)(Map.VideoHandle.Width / 2), Mid(Map.VideoHandle).Y));
        int kept = Map.Video.ProcessId;
        Tap(Mid(Map.VideoHandle)); Repaint();
        Check("video window", "a tap on the handle puts the pane away: the map has the whole width, the handle stays, the stream goes on", () => Map.VideoFolded && Map.VideoRect.IsEmpty && Map.View.Width == Map.Width && Math.Abs(Map.VideoHandle.Right - Map.Width) < 1 && Running(kept));
        Capture("video-window-folded").Dispose();
        Tap(Mid(Map.VideoHandle)); Repaint();
        Check("video window", "another tap brings it back where it was", () => !Map.VideoFolded && Math.Abs(Map.VideoRect.X - before.X) < 3 && Map.Video.ProcessId == kept);

        // What the pod looks at.
        Check("video window", "without an aim point from the aircraft there is no target line or button", () => Map.VideoTargetLine == null && Map.VideoTargetButton.IsEmpty);
        void Spi(double dx) => Send(TeamPort, Ev("TGP-LIVE.SPI1", "b-m-p-s-p-i", lat0 + 900 / 111320.0, lon0 + dx / 85000.0, "Hawg 1 SPI", "<link uid=\"TGP-LIVE\" type=\"a-f-A-M-F-A\" relation=\"p-p\"/>"));
        Spi(400); WaitFor(() => Get("TGP-LIVE.SPI1") != null); Repaint();
        Check("video window", "the header gives the target's grid and elevation from the aircraft's SPI", () => { var e = Get("TGP-LIVE.SPI1").Event; return Map.VideoTargetLine.StartsWith("TGT " + Mgrs.FromLatLon(e.Lat, e.Lon), StringComparison.Ordinal) && Map.VideoTargetLine.EndsWith("ft MSL", StringComparison.Ordinal); });
        Tap(Mid(Map.VideoTargetButton)); Repaint();
        bool OnSpi() { var e = Get("TGP-LIVE.SPI1").Event; return Math.Abs(Map.View.CenterLat - e.Lat) < 1e-7 && Math.Abs(Map.View.CenterLon - e.Lon) < 1e-7; }
        Check("video window", "the target button puts the map on it", () => Map.FollowTarget && !Map.FollowSelf && OnSpi());
        double lon1 = Get("TGP-LIVE.SPI1").Event.Lon; Spi(700); WaitFor(() => Get("TGP-LIVE.SPI1").Event.Lon != lon1); Repaint();
        Check("video window", "and keeps it there as the pod moves", OnSpi);
        Capture("video-window-target").Dispose();
        Drag(new Point(250, 420), new Point(300, 460));
        Check("video window", "moving the map by hand lets go of the target", () => !Map.FollowTarget && !OnSpi());
        Map.CenterOn(lat, lon); Repaint();

        // Clock and picture.
        string clock0 = Map.VideoClock; Pump(2200);
        Check("video window", "a clock counts how long it has been playing (" + Map.VideoClock + ")", () => clock0.Length == 8 && string.CompareOrdinal(Map.VideoClock, clock0) > 0);
        Tap(Mid(Map.VideoSnapshotButton));
        string saved = Map.Toast != null && Map.Toast.StartsWith("Picture saved: ", StringComparison.Ordinal) ? Map.Toast.Substring(15) : null;
        Check("video window", "the camera button saves the picture at the stream's size", () => { using (var pic = new Bitmap(saved)) return pic.Size == new Size(320, 240) && pic.GetPixel(64, 48).R > 180 && pic.GetPixel(256, 48).G > 180; });
        if (saved != null) File.Delete(saved);
        Map.Toast = null; Repaint();

        // Out of the dock and back.
        var grab = new Point((int)Map.VideoTitleBar.X + 60, (int)Map.VideoTitleBar.Y + 14);
        Drag(grab, new Point(grab.X - 250, grab.Y + 150));
        Check("video window", "dragging the header out of the dock makes it a window under the pointer, over a full-width map", () =>
            Map.VideoShown == MapView.VideoMode.Window && Map.VideoTitleBar.Contains(grab.X - 250, grab.Y + 150) && Map.View.Width == Map.Width && MapStill() && Math.Abs(Map.VideoPictureRect.Width / Map.VideoPictureRect.Height - 4 / 3f) < 0.03);
        Capture("video-window-floating").Dispose();
        var win = Map.VideoRect; grab = new Point((int)Map.VideoTitleBar.X + 60, (int)Map.VideoTitleBar.Y + 12);
        Drag(grab, new Point(grab.X - 80, grab.Y + 40));
        Check("video window", "the window moves with the pointer and leaves the map alone", () => Math.Abs(Map.VideoRect.X - win.X + 80) < 4 && Math.Abs(Map.VideoRect.Y - win.Y - 40) < 4 && MapStill());
        Tap(Mid(Map.VideoFullButton)); Repaint(); var full = Map.VideoRect;
        Check("video window", "the full button gives it the whole map area", () => Map.VideoShown == MapView.VideoMode.Full && full.X == 0 && full.Width == Map.Width && full.Bottom == Map.Height);
        Capture("video-window-full").Dispose();
        Tap(Mid(Map.VideoFullButton)); Repaint();
        Check("video window", "and back to the window", () => Map.VideoShown == MapView.VideoMode.Window && Math.Abs(Map.VideoRect.Width - win.Width) < 2);
        grab = new Point((int)Map.VideoTitleBar.X + 60, (int)Map.VideoTitleBar.Y + 12);
        Drag(grab, new Point(Map.Width - 4, 300));
        Check("video window", "let go at the right edge it docks again", () => Map.VideoShown == MapView.VideoMode.Docked && Math.Abs(Map.VideoRect.X - before.X) < 3);
        foreach (var size in new[] { new Size(420, 320), new Size(1700, 960), new Size(1200, 760) })
        {
            Form.ClientSize = size; Pump(300); Repaint();
            Check("video window", "at " + size.Width + "x" + size.Height + " the pane and its buttons stay on the map", () => Map.VideoRect.X >= 0 && Map.VideoRect.Right <= Map.Width && Map.VideoRect.Bottom <= Map.Height
                && Map.VideoOpenButton.X > Map.VideoRect.X && Map.VideoPictureRect.Height > 50 && Map.View.Width >= 180);
        }

        // The stream freezes, the server goes away, and it comes back.
        int pid = Map.Video.ProcessId;
        Check("video window", "the decoder is a process of its own", () => Running(pid));
        srv.Hold = true;
        Check("video window", "a stream that goes quiet is shown as not live", () => WaitFor(() => !Map.Video.Live && Map.Video.Status.Length > 0, 9000));
        srv.Offline = true; srv.DropAll();
        Check("video window", "with nobody sending, it says so and keeps trying", () => WaitFor(() => Map.Video.Status.StartsWith("Nobody is sending this stream right now."), 15000));
        Repaint(); Capture("video-window-waiting").Dispose();
        Pump(9000); // long enough for the wait between tries to grow, if it did
        srv.Hold = false; srv.Offline = false; int opened = srv.Opened;
        Check("video window", "and plays again by itself within seconds of the stream being back", () => WaitFor(() => Map.Video.Live && srv.Opened > opened, 6000));

        // Another stream takes the window; closing ends the decoder.
        pid = Map.Video.ProcessId;
        Aircraft("TGP-POD", "pod", 560);
        Watch("TGP-POD");
        Check("video window", "watching another stream takes over the window and stops the first decoder", () => WaitFor(() => Map.Video.Live && Map.Video.FrameSize.Width == 640 && !Running(pid), 15000));
        Map.Select("TGP-POD"); Pump(400);
        Repaint();
        Check("video window", "docked, it stands beside the open page, not under it", () => Map.SideWidth > 0 && Map.View.Width >= 180 && Math.Abs(Map.VideoRect.Right - (Map.Width - Map.SideWidth)) < 2);
        Form.ClientSize = new Size(640, 480); Pump(300); Repaint();
        Check("video window", "with no room for page, map and pane, the video takes the map's place until the page closes", () => Map.VideoShown == MapView.VideoMode.Full && Map.VideoRect.Right == Map.Width - Map.SideWidth);
        Call(Form, "ClosePanel"); Pump(100); Repaint();
        Check("video window", "and is docked again after it", () => Map.VideoShown == MapView.VideoMode.Docked && Map.View.Width >= 180);
        Form.ClientSize = new Size(1200, 760); Map.Select(null);
        Send(TeamPort, Ev("TGP-POD.SPI1", "b-m-p-s-p-i", lat0 + 1100 / 111320.0, lon0 + 900 / 85000.0, "Hawg 1 SPI", "<link uid=\"TGP-POD\" type=\"a-f-A-M-F-A\" relation=\"p-p\"/>"));
        WaitFor(() => Get("TGP-POD.SPI1") != null); Pump(1500); Repaint(); Tap(Mid(Map.VideoTargetButton)); Repaint();
        Shot("video-window");
        pid = Map.Video.ProcessId;
        Tap(Mid(Map.VideoCloseButton));
        Check("video window", "× closes the window and ends the decoder", () => Map.Video == null && Map.VideoRect.IsEmpty && WaitFor(() => !Running(pid), 5000));

        string url = GateVideoUrl;
        if (!string.IsNullOrEmpty(url))
        {
            Send(TeamPort, Ev("TGP-REAL", "a-f-A-M-F-A", lat0 + 500 / 111320.0, lon0, "Hawg 2", "<__video url=\"" + url + "\"/>"));
            WaitFor(() => Get("TGP-REAL")?.Event.Video != null);
            var start = Stopwatch.StartNew(); Watch("TGP-REAL");
            bool live = WaitFor(() => Map.Video.Live, 15000);
            Check("video window", "plays " + url.Split(':')[0] + " from the given server (first picture after " + start.Elapsed.TotalSeconds.ToString("0.0") + " s, " + Map.Video.FrameSize.Width + "x" + Map.Video.FrameSize.Height + ")", () => live);
            Pump(2000); Capture("video-window-real").Dispose();
            Map.CloseVideo();
        }
        Cfg.VideoDecoder = was; VideoStream.StallSeconds = stall;
        srv.Dispose();
        Call(Form, "ClosePanel"); Pump(100);
    }
}
