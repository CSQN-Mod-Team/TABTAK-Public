using System;
using System.Collections.Generic;
using System.Drawing;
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
