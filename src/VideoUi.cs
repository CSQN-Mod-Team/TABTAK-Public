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
            Side.Button("▶ Watch video", () => WatchVideo(v, title), true);
            Side.Button("Open in another player", () => Toast(VideoFeed.Open(v, _settings.VideoPlayer, title)));
            Side.Text("Video: " + v.Url, Color.Gainsboro, 12);
            Side.Button("Copy video address", () =>
            {
                try { Clipboard.SetText(v.Url); Toast("Video address copied: " + v.Url); }
                catch { Toast("Could not copy. The address is " + v.Url); }
            });
        }

        static string VideoTitle(CotEvent ev)
        {
            string alias = ev.Video.Alias;
            return ev.DisplayName + (string.IsNullOrEmpty(alias) || alias == ev.DisplayName ? "" : " - " + alias);
        }

        void WatchVideo(VideoFeed v, string title)
        {
            if (!VideoFeed.IsSafe(v)) { Toast("That video address can't be opened."); return; }
            string decoder = VideoFeed.FindDecoder(_settings.VideoDecoder, v.Protocol);
            if (decoder == null)
            {
                Toast((v.Protocol == "srt" ? "TABTAK's window can't play SRT. " : "The video folder that comes with TABTAK is missing. ") + VideoFeed.Open(v, _settings.VideoPlayer, title));
                return;
            }
            AppLog.Info("Video: watching " + v.Url + " with " + decoder);
            _map.VideoOpenOutside = () => Toast(VideoFeed.Open(v, _settings.VideoPlayer, title));
            _map.ShowVideo(new VideoStream(v, decoder), title);
        }

        /// <summary>Right-click / long-press on an item with a video feed: Watch video, Details.</summary>
        IEnumerable<(string Label, Action Run)> VideoContextItems(CotEvent ev)
        {
            if (ev?.Video == null) yield break;
            var v = ev.Video;
            string uid = ev.Uid, title = VideoTitle(ev);
            yield return ("▶ Watch video", () => WatchVideo(v, title));
            if (ev.NineLine == null && !ev.Type.StartsWith("a-h", StringComparison.Ordinal)) yield return ("Details", () => _map.Select(uid));
        }
    }
}
