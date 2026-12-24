using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.40: the video window. Drawn by the map like the rest of the UI (child windows don't show inside Rabbit
    /// Field Tablet). v0.9.41: it opens docked, as a pane down the right half with the map beside it. The handle on the
    /// edge between them resizes or folds the pane; dragging its header out makes it a window over the map.
    /// </summary>
    public partial class MapView
    {
        /// <summary>A pane beside the map, a window over it, or all of the map area.</summary>
        public enum VideoMode { Docked, Window, Full }

        VideoStream _video;
        string _videoTitle = "", _videoUid;
        VideoMode _videoMode = VideoMode.Docked, _videoBefore = VideoMode.Docked;
        float _videoSplit = 0.5f;             // the docked pane's share of the map area
        bool _videoFolded;                    // docked but put away: only the handle shows
        PointF _videoAt = new PointF(1, 0);   // where the window is, as a fraction of the free space
        bool _videoDown, _videoDrag, _videoHandleDown;
        int _videoInvalidate, _videoSecond;
        DateTime? _videoSince;                // when the pictures started, for the clock
        RectangleF _videoRect, _videoBar, _videoPicture, _videoFoot, _videoHandle, _videoFullBtn, _videoOpenBtn, _videoCloseBtn, _videoTargetBtn, _videoSnapBtn;

        /// <summary>Runs for the "open in another player" button.</summary>
        public Action VideoOpenOutside;
        /// <summary>Runs for the "save this picture" button.</summary>
        public Action VideoSnapshot;
        public VideoStream Video => _video;
        /// <summary>How the video shows now: a docked pane takes the whole map area when there is no room for both.</summary>
        public VideoMode VideoShown => _videoMode == VideoMode.Docked && UW < S(400) ? VideoMode.Full : _videoMode;
        public bool VideoFolded => _videoFolded && VideoShown == VideoMode.Docked;
        public RectangleF VideoRect => _video == null ? RectangleF.Empty : _videoRect;
        public RectangleF VideoTitleBar => _videoBar;
        public RectangleF VideoPictureRect => _videoPicture;
        public RectangleF VideoHandle => _videoHandle;
        public RectangleF VideoFullButton => _videoFullBtn;
        public RectangleF VideoOpenButton => _videoOpenBtn;
        public RectangleF VideoCloseButton => _videoCloseBtn;
        public RectangleF VideoTargetButton => _videoTargetBtn;
        public RectangleF VideoSnapshotButton => _videoSnapBtn;
        /// <summary>What the pane's header and clock say (release checks).</summary>
        public string VideoTargetLine { get; private set; }
        public string VideoClock { get; private set; }

        /// <summary>Pixels the docked pane takes from the right of the map.</summary>
        int VideoDockWidth => _video == null || _videoFolded || VideoShown != VideoMode.Docked ? 0
            : (int)Math.Max(S(200), Math.Min(UW - S(180), UW * _videoSplit));

        /// <summary>Paints that redrew only the video picture, not the map (release checks).</summary>
        public int VideoOnlyPaints { get; private set; }

        /// <summary>Opens the video window on a stream, in place of the one that was open.</summary>
        public void ShowVideo(VideoStream stream, string title, string uid = null)
        {
            CloseVideo();
            _video = stream; _videoTitle = title ?? ""; _videoUid = uid; _videoFolded = false; _videoSince = null;
            stream.FrameReady += () =>
            {
                // At most one repaint waiting: a slow PC skips pictures instead of falling behind.
                if (Interlocked.Exchange(ref _videoInvalidate, 1) == 0)
                    OnUi(() => { Volatile.Write(ref _videoInvalidate, 0); if (_video == stream) InvalidateVideo(); });
            };
            stream.StatusChanged += () => OnUi(() => { if (_video == stream) { if (!stream.Live) _videoSince = null; Invalidate(); } });
            Volatile.Write(ref _videoInvalidate, 0);
            stream.Start();
            Invalidate();
        }

        public void CloseVideo()
        {
            var v = _video;
            if (v == null) return;
            _video = null; _videoDown = _videoDrag = _videoHandleDown = _followTarget = false;
            v.Dispose();
            Invalidate();
        }

        void OnUi(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

        void InvalidateVideo()
        {
            if (_videoSince == null && _video.Live) _videoSince = DateTime.UtcNow;
            if (VideoFolded) return; // nothing of the picture shows
            // The first picture (or a new shape) also changes the window's own size.
            if (_videoPicture.IsEmpty || _videoAspect != Aspect()) { Invalidate(); return; }
            var r = _videoPicture;
            int second = _videoSince == null ? 0 : (int)(DateTime.UtcNow - _videoSince.Value).TotalSeconds;
            if (second != _videoSecond && !_videoFoot.IsEmpty) { _videoSecond = second; r = RectangleF.Union(r, _videoFoot); }
            Invalidate(Rectangle.Truncate(r));
        }

        /// <summary>The aim point of the aircraft whose video this is: its SPI, if it sends one.</summary>
        CotEvent VideoTarget() => _video == null || _videoUid == null ? null
            : Store?.Snapshot().Where(t => t.Event.IsSpi && t.Event.ParentUid == _videoUid).OrderByDescending(t => t.ReceivedUtc).FirstOrDefault()?.Event;

        string TargetText(CotEvent e)
        {
            double z = !double.IsNaN(e.Hae) ? Geoid.MslFromHae(e.Hae, e.Lat, e.Lon) : Elevation != null ? Elevation.Sample(e.Lat, e.Lon) : double.NaN;
            return "TGT " + Mgrs.FromLatLon(e.Lat, e.Lon) + (double.IsNaN(z) ? "" : "   " + Units.FtMsl(z));
        }

        /// <summary>The picture on screen now, at the stream's own size; null before the first one.</summary>
        public Bitmap VideoFrame()
        {
            var size = _video?.FrameSize ?? Size.Empty;
            if (size.IsEmpty) return null;
            var b = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b)) _video.Draw(g, new RectangleF(PointF.Empty, size));
            return b;
        }

        float _videoAspect;
        float Aspect()
        {
            var s = _video?.FrameSize ?? Size.Empty;
            return s.IsEmpty ? 16f / 9 : Math.Max(0.5f, Math.Min(3f, s.Width / (float)s.Height));
        }

        void LayoutVideo()
        {
            float bar = S(32), foot = 0, top = (float)Math.Round(S(54)), aspect = _videoAspect = Aspect();
            var mode = VideoShown;
            _videoHandle = RectangleF.Empty;
            if (mode == VideoMode.Window)
            {
                var area = new RectangleF(S(62), S(60), Math.Max(S(120), UW - S(62)), Math.Max(S(100), Height - S(68)));
                float w = Math.Min(area.Width, Math.Max(S(260), area.Width * 0.4f)), h = w / aspect;
                if (h > area.Height - bar) { h = area.Height - bar; w = Math.Max(S(120), h * aspect); }
                _videoRect = new RectangleF(area.X + (area.Width - w) * _videoAt.X, area.Y + (area.Height - bar - h) * _videoAt.Y, w, bar + h);
            }
            else
            {
                bar = S(44); foot = S(42);
                _videoRect = mode == VideoMode.Full ? new RectangleF(0, top, UW, Math.Max(S(120), Height - top)) : new RectangleF(VW, top, UW - VW, Math.Max(S(120), Height - top));
                if (mode == VideoMode.Docked)
                    _videoHandle = new RectangleF(VW - S(24), top + (Height - top - S(88)) / 2, S(24), S(88));
                if (VideoFolded)
                {
                    _videoRect = _videoBar = _videoPicture = _videoFoot = _videoCloseBtn = _videoFullBtn = _videoOpenBtn = _videoTargetBtn = _videoSnapBtn = RectangleF.Empty;
                    return;
                }
            }
            // Whole pixels, so repainting just the picture covers exactly the picture; the border is outside it.
            bar = (float)Math.Round(bar); foot = (float)Math.Round(foot);
            _videoRect = Rectangle.Round(_videoRect);
            _videoBar = new RectangleF(_videoRect.X, _videoRect.Y, _videoRect.Width, bar);
            _videoPicture = new RectangleF(_videoRect.X + 1, _videoBar.Bottom, _videoRect.Width - 2, _videoRect.Height - bar - foot - 1);
            _videoFoot = foot > 0 ? new RectangleF(_videoPicture.X, _videoPicture.Bottom, _videoPicture.Width, foot) : RectangleF.Empty;
            _videoCloseBtn = new RectangleF(_videoBar.Right - S(34), _videoBar.Y, S(34), bar);
            _videoFullBtn = new RectangleF(_videoCloseBtn.X - S(34), _videoBar.Y, S(34), bar);
            _videoOpenBtn = new RectangleF(_videoFullBtn.X - S(34), _videoBar.Y, S(34), bar);
            _videoTargetBtn = foot > 0 && VideoTarget() != null ? new RectangleF(_videoOpenBtn.X - S(34), _videoBar.Y, S(34), bar) : RectangleF.Empty;
            _videoSnapBtn = foot > 0 ? new RectangleF(_videoFoot.Right - S(46), _videoFoot.Y, S(46), foot) : RectangleF.Empty;
        }

        /// <summary>Behind the tools over the docked pane, so the bar reads as one with it.</summary>
        void DrawVideoStrip(Graphics g)
        {
            if (VideoDockWidth > 0) using (var b = new SolidBrush(SidePanel.PanelBg)) g.FillRectangle(b, VW, 0, UW - VW, (float)Math.Round(S(54)));
        }

        void DrawVideo(Graphics g)
        {
            VideoTargetLine = VideoClock = null;
            if (_video == null) { _videoRect = _videoPicture = _videoFoot = _videoHandle = RectangleF.Empty; return; }
            LayoutVideo();
            if (!_videoHandle.IsEmpty) DrawVideoHandle(g);
            if (VideoFolded) return;
            bool live = _video.Live, pane = !_videoFoot.IsEmpty;
            var target = pane && !NoNames ? VideoTarget() : null;
            using (var b = new SolidBrush(pane ? Color.Black : SidePanel.HeaderBg)) g.FillRectangle(b, _videoBar);
            float line = target != null ? _videoBar.Height / 2 : _videoBar.Height, textW = Math.Max(1, (_videoTargetBtn.IsEmpty ? _videoOpenBtn.X : _videoTargetBtn.X) - _videoBar.X - S(28));
            using (var b = new SolidBrush(live ? Color.FromArgb(230, 50, 50) : Color.Gray))
                g.FillEllipse(b, _videoBar.X + S(10), _videoBar.Y + line / 2 - S(5), S(10), S(10));
            using (var f = new Font("Segoe UI", S(13), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(NoNames ? "Video" : _videoTitle, f, Brushes.White, new RectangleF(_videoBar.X + S(26), _videoBar.Y, textW, line), fmt);
                if (target != null) g.DrawString(VideoTargetLine = TargetText(target), f, Brushes.White, new RectangleF(_videoBar.X + S(26), _videoBar.Y + line - S(2), textW, line), fmt);
            }
            using (var pen = new Pen(Color.White, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                RectangleF Icon(RectangleF btn, float size) => new RectangleF(btn.X + (btn.Width - S(size)) / 2, btn.Y + (btn.Height - S(size)) / 2, S(size), S(size));
                var c = Icon(_videoCloseBtn, 12);
                g.DrawLine(pen, c.Left, c.Top, c.Right, c.Bottom); g.DrawLine(pen, c.Right, c.Top, c.Left, c.Bottom);
                // Full: corners pointing out; from full, corners pointing in.
                var z = Icon(_videoFullBtn, 16); float a = S(5); bool full = VideoShown == VideoMode.Full;
                foreach (var (x, y, sx, sy) in new[] { (z.Left, z.Top, 1, 1), (z.Right, z.Top, -1, 1), (z.Left, z.Bottom, 1, -1), (z.Right, z.Bottom, -1, -1) })
                {
                    float px = full ? x + sx * a : x, py = full ? y + sy * a : y; int d = full ? -1 : 1;
                    g.DrawLines(pen, new[] { new PointF(px + sx * a * d, py), new PointF(px, py), new PointF(px, py + sy * a * d) });
                }
                // Another player: an arrow leaving a box.
                var o = Icon(_videoOpenBtn, 14);
                g.DrawLines(pen, new[] { new PointF(o.X + o.Width * 0.45f, o.Y + S(2)), new PointF(o.X, o.Y + S(2)), new PointF(o.X, o.Bottom), new PointF(o.Right - S(2), o.Bottom), new PointF(o.Right - S(2), o.Y + o.Height * 0.55f) });
                g.DrawLine(pen, o.X + o.Width * 0.45f, o.Y + o.Height * 0.55f, o.Right, o.Y);
                g.DrawLines(pen, new[] { new PointF(o.Right - S(5), o.Y), new PointF(o.Right, o.Y), new PointF(o.Right, o.Y + S(5)) });
                // Keep the map on the target: a reticle, green while it does.
                if (!_videoTargetBtn.IsEmpty)
                    using (var tp = new Pen(FollowTarget ? Chrome : Color.White, S(2)))
                    {
                        var t = Icon(_videoTargetBtn, 12); float mx = t.X + t.Width / 2, my = t.Y + t.Height / 2, k = S(4);
                        g.DrawEllipse(tp, t);
                        g.DrawLine(tp, mx, t.Top - k, mx, t.Top + S(3)); g.DrawLine(tp, mx, t.Bottom - S(3), mx, t.Bottom + k);
                        g.DrawLine(tp, t.Left - k, my, t.Left + S(3), my); g.DrawLine(tp, t.Right - S(3), my, t.Right + k, my);
                    }
            }
            DrawVideoPicture(g);
            if (pane) DrawVideoFoot(g);
            using (var pen = new Pen(SidePanel.Border, S(1))) g.DrawRectangle(pen, _videoRect.X, _videoRect.Y, _videoRect.Width - 1, _videoRect.Height - 1);
        }

        /// <summary>The tab on the edge between map and pane, on the map's side.</summary>
        void DrawVideoHandle(Graphics g)
        {
            var r = _videoHandle; float d = S(12);
            using (var path = new GraphicsPath())
            {
                path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddLine(r.Right, r.Y, r.Right, r.Bottom); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90); path.CloseFigure();
                using (var b = new SolidBrush(Color.FromArgb(215, 50, 54, 60))) g.FillPath(b, path);
            }
            using (var pen = new Pen(Color.FromArgb(200, 205, 210), S(2)))
                foreach (float x in new[] { r.X + S(9), r.X + S(15) }) g.DrawLine(pen, x, r.Y + S(34), x, r.Bottom - S(34));
        }

        /// <summary>Under the picture: how long it has been playing, and the button that saves a picture.</summary>
        void DrawVideoFoot(Graphics g)
        {
            g.FillRectangle(Brushes.Black, _videoFoot);
            var up = _videoSince == null || !_video.Live ? (TimeSpan?)null : DateTime.UtcNow - _videoSince.Value;
            VideoClock = up == null ? "" : $"{(int)up.Value.TotalHours:00}:{up.Value.Minutes:00}:{up.Value.Seconds:00}";
            using (var f = new Font("Segoe UI", S(20), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(VideoClock, f, Brushes.White, _videoFoot, fmt);
            // A camera.
            float cx = _videoSnapBtn.X + _videoSnapBtn.Width / 2, cy = _videoSnapBtn.Y + _videoSnapBtn.Height / 2 + S(1);
            using (var pen = new Pen(_video.FrameSize.IsEmpty ? Color.Gray : Color.White, S(2)) { LineJoin = LineJoin.Round })
            {
                g.DrawPolygon(pen, new[] { new PointF(cx - S(11), cy - S(6)), new PointF(cx - S(5), cy - S(6)), new PointF(cx - S(3), cy - S(9)), new PointF(cx + S(3), cy - S(9)),
                                           new PointF(cx + S(5), cy - S(6)), new PointF(cx + S(11), cy - S(6)), new PointF(cx + S(11), cy + S(8)), new PointF(cx - S(11), cy + S(8)) });
                g.DrawEllipse(pen, cx - S(4), cy - S(3), S(8), S(8));
            }
        }

        /// <summary>The picture, fitted inside its area on black, with the status over it while it isn't live.</summary>
        void DrawVideoPicture(Graphics g)
        {
            var r = _videoPicture;
            g.FillRectangle(Brushes.Black, r);
            var size = _video.FrameSize;
            if (!size.IsEmpty)
            {
                float k = Math.Min(r.Width / size.Width, r.Height / size.Height), w = size.Width * k, h = size.Height * k;
                _video.Draw(g, new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
            }
            string status = _video.Live ? "" : _video.Status;
            if (status.Length == 0) return;
            if (!size.IsEmpty) using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(b, r);
            using (var f = new Font("Segoe UI", S(13.5f), GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(status, f, Brushes.Gainsboro, RectangleF.Inflate(r, -S(10), -S(6)), fmt);
        }

        /// <summary>
        /// A paint asked for only because a new picture arrived draws the picture and nothing else, so 25 pictures a
        /// second don't redraw the map 25 times. Not when something is drawn over the video.
        /// </summary>
        bool PaintVideoOnly(Graphics g, Rectangle clip)
        {
            if (_video == null || _videoPicture.IsEmpty || clip.Width <= 0 || clip.Height <= 0 || !(_videoFoot.IsEmpty ? _videoPicture : RectangleF.Union(_videoPicture, _videoFoot)).Contains(clip) || _videoAspect != Aspect()) return false;
            // Beside the map nothing lies over the picture; over it, a notice might.
            if (VideoShown != VideoMode.Docked && (_ctxItems != null || PlaceAt != null || Drawing != null || !string.IsNullOrEmpty(Warning) || AlertBanners.Count > 0 || Popup != null
                || (Toast != null && DateTime.UtcNow < ToastUntil))) return false;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawVideoPicture(g);
            if (!_videoFoot.IsEmpty && _videoFoot.IntersectsWith(clip)) DrawVideoFoot(g);
            if (_ptrShown) DrawPointer(g);
            VideoOnlyPaints++;
            return true;
        }

        // ---------- input ----------

        /// <summary>The point is on the video window and nothing drawn above it is there.</summary>
        bool OnVideo(Point p) => _video != null && (_videoRect.Contains(p) || _videoHandle.Contains(p)) && _ctxItems == null && !OnPopup(p) && !_alertRects.Any(a => a.Rect.Contains(p))
            && !(Toast != null && DateTime.UtcNow < ToastUntil && _toastRect.Contains(p));

        void VideoMouseMove(Point p)
        {
            bool moved = Math.Abs(p.X - _down.X) > 4 || Math.Abs(p.Y - _down.Y) > 4;
            if (!_videoDrag && moved)
            {
                _videoHandleDown = _videoHandle.Contains(_down);
                _videoDrag = _videoHandleDown || (_videoBar.Contains(_down) && VideoShown != VideoMode.Full);
            }
            if (_videoDrag && _videoHandleDown)
            {
                // The edge follows the pointer. Almost all the way right puts the pane away.
                float share = (UW - p.X - _videoHandle.Width / 2) / UW;
                _videoFolded = share < 0.15f;
                if (!_videoFolded) _videoSplit = Math.Max(0.25f, Math.Min(0.75f, share));
                Invalidate();
            }
            else if (_videoDrag)
            {
                if (_videoMode == VideoMode.Docked)
                {
                    if (Math.Abs(p.X - _down.X) < S(16) && Math.Abs(p.Y - _down.Y) < S(16)) { _last = p; return; }
                    // Pulled out of the dock: a window under the pointer.
                    _videoMode = VideoMode.Window; LayoutVideo();
                    PlaceVideo(p.X - _videoRect.Width / 2, p.Y - _videoBar.Height / 2);
                }
                else PlaceVideo(_videoRect.X + p.X - _last.X, _videoRect.Y + p.Y - _last.Y);
                LayoutVideo();
                Invalidate();
            }
            _last = p;
        }

        void PlaceVideo(float x, float y) => _videoAt = new PointF(
            Clamp01((x - S(62)) / Math.Max(1, UW - S(62) - _videoRect.Width)), Clamp01((y - S(60)) / Math.Max(1, Height - S(68) - _videoRect.Height)));

        static float Clamp01(float v) => Math.Max(0, Math.Min(1, v));

        /// <summary>The window let go at the right edge docks there.</summary>
        void VideoDragEnd(Point p)
        {
            if (_videoDrag && !_videoHandleDown && _videoMode == VideoMode.Window && p.X >= UW - S(24)) { _videoMode = VideoMode.Docked; _videoFolded = false; Invalidate(); }
            _videoHandleDown = false;
        }

        void VideoClick(Point p)
        {
            if (_videoHandle.Contains(p)) _videoFolded = !_videoFolded;
            else if (_videoCloseBtn.Contains(p)) CloseVideo();
            else if (_videoFullBtn.Contains(p))
            {
                if (_videoMode == VideoMode.Full) _videoMode = _videoBefore;
                else { _videoBefore = _videoMode; _videoMode = VideoMode.Full; }
            }
            else if (_videoOpenBtn.Contains(p)) VideoOpenOutside?.Invoke();
            else if (_videoTargetBtn.Contains(p)) { if (Docked) return; bool on = !_followTarget; FollowSelf = false; _followTarget = on; }
            else if (_videoSnapBtn.Contains(p)) VideoSnapshot?.Invoke();
            Invalidate();
        }

        bool _followTarget;
        /// <summary>The map stays on what the pod looks at, until the map is moved or follows yourself again.</summary>
        public bool FollowTarget => _followTarget && !Docked;
    }
}
