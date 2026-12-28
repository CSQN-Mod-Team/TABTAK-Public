using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>
    /// Video feeds on map items (v0.9.35). ArmaTAK puts a pilot's TGP stream on their aircraft's contact as ATAK's
    /// &lt;__video&gt;; ATAK and WinTAK show their video button for it. Watch video plays it in TABTAK's own window on
    /// the map (v0.9.40), or in an external player (VLC, ffplay, or Windows' own handler) when there is no decoder.
    /// </summary>
    public partial class MainForm
    {
        /// <summary>The video part of a details page: Watch video (accent), another player, the address, Copy address.</summary>
        void AddVideoButtons(CotEvent ev)
        {
            var v = ev.Video;
            string title = VideoTitle(ev);
            Side.Button("▶ Watch video", () => WatchVideo(v, title, ev.Uid), true);
            Side.Button("Open in another player", () => Toast(VideoFeed.Open(v, _settings.VideoPlayer, title), "Video: opened outside TABTAK."));
            Side.Text("Video: " + v.Url, Color.Gainsboro, 12);
            Side.Button("Copy video address", () =>
            {
                try { Clipboard.SetText(v.Url); Toast("Video address copied: " + v.Url, "Video address copied."); }
                catch { Toast("Could not copy. The address is " + v.Url, "Video address not copied."); }
            });
        }

        static string VideoTitle(CotEvent ev)
        {
            string alias = ev.Video.Alias;
            return ev.DisplayName + (string.IsNullOrEmpty(alias) || alias == ev.DisplayName ? "" : " - " + alias);
        }

        void WatchVideo(VideoFeed v, string title, string uid)
        {
            if (!VideoFeed.IsSafe(v)) { Toast("That video address can't be opened."); return; }
            string decoder = VideoFeed.FindDecoder(_settings.VideoDecoder, v.Protocol);
            if (decoder == null)
            {
                Toast((v.Protocol == "srt" ? "TABTAK's window can't play SRT. " : "The video folder that comes with TABTAK is missing. ") + VideoFeed.Open(v, _settings.VideoPlayer, title), "Video: opened outside TABTAK.");
                return;
            }
            AppLog.Info("Video: watching " + AppLog.Name(v.Url) + " with " + decoder);
            _map.VideoOpenOutside = () => Toast(VideoFeed.Open(v, _settings.VideoPlayer, title), "Video: opened outside TABTAK.");
            _map.VideoSnapshot = () => SaveVideoPicture(title);
            _map.ShowVideo(new VideoStream(v, decoder), title, uid);
            CountUse("video");
            ClosePanel(); // just the map and the video
        }

        /// <summary>v0.9.41: the picture on screen, as a PNG in Pictures\TABTAK.</summary>
        void SaveVideoPicture(string title)
        {
            using (var frame = _map.VideoFrame())
            {
                if (frame == null) { Toast("There is no picture to save yet."); return; }
                try
                {
                    string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                    string dir = System.IO.Path.Combine(pictures.Length > 0 ? pictures : Settings.UserDir, "TABTAK");
                    System.IO.Directory.CreateDirectory(dir);
                    string name = string.Join("_", title.Split(System.IO.Path.GetInvalidFileNameChars()));
                    string file = System.IO.Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd HH.mm.ss.fff} {name}.png");
                    frame.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    Toast("Picture saved: " + file, "Video: picture saved.");
                }
                catch (Exception ex) { AppLog.Info("Video: picture not saved: " + ex.Message); Toast("The picture could not be saved: " + ex.Message); }
            }
        }

        // ---------- the Videos page: every feed that is being sent right now ----------

        /// <summary>Seconds between two questions about one stream, and how long an answer is believed.</summary>
        const double VideoAskEvery = 5, VideoAnswerGood = 15;
        const int VideoAsksAtOnce = 8;

        class StreamCheck { public StreamState State; public DateTime Answered, Asked; public bool Asking; }

        /// <summary>By stream address. Used on the window's thread only.</summary>
        readonly Dictionary<string, StreamCheck> _streams = new Dictionary<string, StreamCheck>(StringComparer.Ordinal);
        string _videosShown;

        /// <summary>One row per stream address: aircraft crews and DCS stand-ins can put one stream on several items.</summary>
        class VideoRow { public CotEvent Event; public int Items = 1; public bool Mine; }

        List<VideoRow> VideoRows()
        {
            var rows = new Dictionary<string, VideoRow>(StringComparer.Ordinal);
            void Add(CotEvent ev, bool mine)
            {
                if (ev?.Video == null) return;
                if (rows.TryGetValue(ev.Video.Url, out var row))
                {
                    row.Items++;
                    if (row.Event.Video.Login.Length == 0 && ev.Video.Login.Length > 0) row.Event = ev;   // the one that can be played
                }
                else rows[ev.Video.Url] = new VideoRow { Event = ev, Mine = mine };
            }
            Add(_store.Self?.Event, true);
            foreach (var t in _store.Snapshot().OrderBy(t => t.Event.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Event.Uid, StringComparer.Ordinal))
                if (t.Event.Uid != _store.SelfUid) Add(t.Event, false);
            return rows.Values.ToList();
        }

        /// <summary>Asks the servers, in the background, about each stream that is due.</summary>
        void CheckStreams(List<VideoRow> rows)
        {
            var now = DateTime.UtcNow;
            int asking = _streams.Values.Count(c => c.Asking);
            // The longest unasked first, so that every stream gets its turn when there are many.
            foreach (var feed in rows.Select(r => r.Event.Video).Where(v => VideoProbe.CanCheck(v.Protocol))
                                     .OrderBy(v => _streams.TryGetValue(v.Url, out var c) ? c.Asked : DateTime.MinValue).ToList())
            {
                string url = feed.Url;
                if (!_streams.TryGetValue(url, out var check)) _streams[url] = check = new StreamCheck();
                if (check.Asking || (now - check.Asked).TotalSeconds < VideoAskEvery) continue;
                if (asking >= VideoAsksAtOnce) break;
                check.Asking = true; check.Asked = now; asking++;
                new System.Threading.Thread(() =>
                {
                    var state = VideoProbe.Check(feed);
                    try { BeginInvoke((Action)(() => { check.State = state; check.Answered = DateTime.UtcNow; check.Asking = false; })); }
                    catch (InvalidOperationException) { }   // the window has closed
                }) { IsBackground = true }.Start();
            }
        }

        /// <summary>What is known about a stream, or null while the first answer is awaited.</summary>
        StreamState? StreamStateOf(VideoFeed v)
        {
            if (!VideoProbe.CanCheck(v.Protocol)) return StreamState.CannotCheck;
            return _streams.TryGetValue(v.Url, out var c) && (DateTime.UtcNow - c.Answered).TotalSeconds < VideoAnswerGood ? c.State : (StreamState?)null;
        }

        /// <summary>Everything the page shows, in one line: the page is rebuilt only when this changes.</summary>
        string VideosSignature(List<VideoRow> rows)
            => string.Join("\n", rows.Select(r => r.Event.Uid + "|" + r.Event.Video.Url + "|" + VideoTitle(r.Event) + "|" + r.Items + "|" + StreamStateOf(r.Event.Video)));

        void BuildVideosPage()
        {
            Side.Title = "Videos";
            var rows = VideoRows();
            CheckStreams(rows);
            var live = rows.Where(r => StreamStateOf(r.Event.Video) == StreamState.Live).ToList();
            var unsure = rows.Where(r => StreamStateOf(r.Event.Video) is StreamState s && s != StreamState.Live && s != StreamState.Off).ToList();
            int waiting = rows.Count(r => StreamStateOf(r.Event.Video) == null), off = rows.Count(r => StreamStateOf(r.Event.Video) == StreamState.Off);

            void Row(VideoRow row, bool accent, string note)
            {
                var ev = row.Event;
                var v = ev.Video;
                string title = VideoTitle(ev), uid = ev.Uid;
                Side.Button("▶ " + title + (row.Mine ? " (you)" : row.Items > 1 ? " +" + (row.Items - 1) : ""), () => WatchVideo(v, title, uid), accent);
                if (note != null) Side.Text(note, Color.Gray, 12);
            }

            Side.Heading("Streaming now");
            foreach (var r in live) Row(r, true, null);
            if (waiting > 0) Side.Text("Checking " + waiting + (waiting == 1 ? " feed…" : " feeds…"), Color.Gray, 12);
            else if (live.Count == 0) Side.Text(rows.Count == 0
                ? "Nothing on the map has a video feed. An aircraft or camera shows up here when ArmaTAK, DCS or the TAK Server puts a stream on it."
                : "Nobody is streaming right now.");
            if (unsure.Count > 0)
            {
                Side.Heading("Couldn't check");
                foreach (var r in unsure)
                    Row(r, false, StreamStateOf(r.Event.Video) == StreamState.NeedsLogin ? "The video server wants a login."
                        : StreamStateOf(r.Event.Video) == StreamState.NoAnswer ? "No answer from " + r.Event.Video.Address + "."
                        : "TABTAK can't tell whether this " + r.Event.Video.Protocol.ToUpperInvariant() + " stream is being sent.");
            }
            if (off > 0) Side.Text(off == 1 ? "1 other feed on the map isn't sending." : off + " other feeds on the map aren't sending.", Color.Gray, 12);
            if (rows.Count > 0) Side.Text("This list updates by itself.", Color.Gray, 12);

            _videosShown = VideosSignature(rows);
            _refreshPage = () =>
            {
                var now = VideoRows();
                CheckStreams(now);
                if (VideosSignature(now) != _videosShown) ShowPageNow("videos");
            };
        }

        /// <summary>Right-click / long-press on an item with a video feed: Watch video, Details.</summary>
        IEnumerable<(string Label, Action Run)> VideoContextItems(CotEvent ev)
        {
            if (ev?.Video == null) yield break;
            var v = ev.Video;
            string uid = ev.Uid, title = VideoTitle(ev);
            yield return ("▶ Watch video", () => WatchVideo(v, title, uid));
            if (ev.NineLine == null && !ev.Type.StartsWith("a-h", StringComparison.Ordinal)) yield return ("Details", () => _map.Select(uid));
        }
    }
}
