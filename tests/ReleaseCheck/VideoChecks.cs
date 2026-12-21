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
        public int Port, Opened;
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

    static bool Running(int pid) { try { return pid > 0 && !Process.GetProcessById(pid).HasExited; } catch { return false; } }

    static void Mouse(string handler, Point p) => typeof(System.Windows.Forms.Control).GetMethod(handler, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        .Invoke(Map, new object[] { new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, p.X, p.Y, 0) });

    // The run's own settings, taken out of the environment at once: a plugin inherits the environment, and its check lists every TABTAK name in it.
    static string GateFfmpeg, GateVideoUrl;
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
        void Watch(string uid) { Map.Select(uid); Pump(300); Repaint(); Tap(PanelButton("▶ Watch video").Rect); Call(Form, "ClosePanel"); Pump(200); Repaint(); }
        Point Mid(RectangleF r) => new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        Color At(Bitmap b, float fx, float fy) { var r = Map.VideoPictureRect; return b.GetPixel((int)(r.X + r.Width * fx), (int)(r.Y + r.Height * fy)); }

        Aircraft("TGP-LIVE", "corners", 620);
        Watch("TGP-LIVE");
        Check("video window", "Watch video opens the window on the map, saying it is connecting", () => Map.Video != null && Map.VideoRect.Width >= 250 && Map.Controls.Count == 0);
        Check("video window", "the stream plays: pictures arrive and it shows as live", () => WaitFor(() => Map.Video.Live && Map.Video.Frames > 10, 15000));
        Repaint();
        Check("video window", "the picture keeps the stream's shape (320x240)", () => Map.Video.FrameSize == new Size(320, 240) && Math.Abs(Map.VideoPictureRect.Width / Map.VideoPictureRect.Height - 4 / 3f) < 0.03);
        using (var b = Capture("video-window-corners"))
        {
            Check("video window", "the map is still drawn around the window, and its title bar has the name on it", () =>
                Fraction(b, new Rectangle(0, 0, Map.Width, Map.Height), c => c.A < 255 || Same(c, Color.Magenta)) < 0.001
                && Fraction(b, Rectangle.Round(Map.VideoTitleBar), c => Same(c, SidePanel.HeaderBg)) > 0.6
                && Fraction(b, new Rectangle((int)Map.VideoTitleBar.X + 26, (int)Map.VideoTitleBar.Y, 80, 32), c => c.R > 200 && c.G > 200 && c.B > 200) > 0.01);
            Check("video window", "the right way up and in the right colours, also through WM_PRINT (the tablet)", () =>
            {
                Color tl = At(b, .2f, .2f), tr = At(b, .8f, .2f), bl = At(b, .2f, .8f), br = At(b, .8f, .8f);
                return tl.R > 180 && tl.G < 80 && tl.B < 80 && tr.G > 180 && tr.R < 80 && bl.B > 180 && bl.R < 80 && br.R > 200 && br.G > 200 && br.B > 200;
            });
        }
        Map.Toast = null; Repaint(); // a notice left by an earlier check lies over the window, and then the whole map is drawn
        int f0 = Map.Video.Frames, p0 = Map.VideoOnlyPaints; var clock = Stopwatch.StartNew(); Pump(2000);
        double fps = (Map.Video.Frames - f0) / clock.Elapsed.TotalSeconds;
        Check("video window", "about 25 pictures a second (" + fps.ToString("0") + ")", () => fps > 15 && fps < 35);
        Check("video window", "new pictures repaint only the video, not the map (" + (Map.VideoOnlyPaints - p0) + " of them)", () => Map.VideoOnlyPaints - p0 > 10);

        // Taps, drags and the wheel on the video stay on the video.
        var before = Map.VideoRect; double lat = Map.View.CenterLat, lon = Map.View.CenterLon, zoom = Map.View.Zoom;
        Map.Select(null); Pump(100); Repaint();
        Tap(Mid(Map.VideoPictureRect));
        Check("video window", "a tap on the picture does nothing to the map under it", () => Map.SelectedUid == null && Map.Video != null && Map.View.CenterLat == lat && Map.View.CenterLon == lon && Map.View.Zoom == zoom);
        var grab = new Point((int)Map.VideoTitleBar.X + 60, (int)Map.VideoTitleBar.Y + 12);
        Mouse("OnMouseDown", grab);
        for (int i = 1; i <= 8; i++) Mouse("OnMouseMove", new Point(grab.X + i * 25, grab.Y + i * 15));
        Mouse("OnMouseUp", new Point(grab.X + 200, grab.Y + 120)); Repaint();
        Check("video window", "dragging the title bar moves the window with the pointer and leaves the map alone", () =>
            Math.Abs(Map.VideoRect.X - before.X - 200) < 6 && Math.Abs(Map.VideoRect.Y - before.Y - 120) < 6 && Map.View.CenterLat == lat && Map.View.CenterLon == lon);
        float small = Map.VideoRect.Width;
        Tap(Mid(Map.VideoSizeButton)); float large = Map.VideoRect.Width;
        Tap(Mid(Map.VideoSizeButton)); var full = Map.VideoRect;
        Check("video window", "the size button goes small, large, whole map", () => large > small * 1.3 && full.Width == Map.Width && full.Bottom == Map.Height);
        Capture("video-window-full").Dispose();
        Tap(Mid(Map.VideoSizeButton));
        Check("video window", "and back to small", () => Math.Abs(Map.VideoRect.Width - small) < 2);
        foreach (var size in new[] { new Size(420, 320), new Size(1700, 960), new Size(1200, 760) })
        {
            Form.ClientSize = size; Pump(300); Repaint();
            Check("video window", "at " + size.Width + "x" + size.Height + " the window stays on the map", () => Map.VideoRect.X >= 0 && Map.VideoRect.Right <= Map.Width && Map.VideoRect.Bottom <= Map.Height && Map.VideoCloseButton.Right <= Map.Width);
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
        Tap(Mid(Map.VideoSizeButton)); Map.Select("TGP-POD"); Pump(400);
        Shot("video-window");
        Call(Form, "ClosePanel"); Tap(Mid(Map.VideoSizeButton)); Tap(Mid(Map.VideoSizeButton));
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
