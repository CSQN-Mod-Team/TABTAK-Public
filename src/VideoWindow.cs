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
    /// Field Tablet): a title bar to drag it by, a size button, a button for an external player, and close.
    /// </summary>
    public partial class MapView
    {
        /// <summary>How big the video window is: a corner of the map, about two thirds of it, or all of it.</summary>
        public enum VideoSize { Small, Large, Full }

        VideoStream _video;
        string _videoTitle = "";
        PointF _videoAt;              // where the user dragged it, as a fraction of the free space
        bool _videoDown, _videoDrag;
        int _videoInvalidate;
        RectangleF _videoRect, _videoBar, _videoPicture, _videoSizeBtn, _videoOpenBtn, _videoCloseBtn;

        /// <summary>Runs for the "open in another player" button.</summary>
        public Action VideoOpenOutside;
        public VideoSize VideoWindowSize = VideoSize.Small;
        public VideoStream Video => _video;
        public RectangleF VideoRect => _video == null ? RectangleF.Empty : _videoRect;
        public RectangleF VideoTitleBar => _videoBar;
        public RectangleF VideoPictureRect => _videoPicture;
        public RectangleF VideoSizeButton => _videoSizeBtn;
        public RectangleF VideoOpenButton => _videoOpenBtn;
        public RectangleF VideoCloseButton => _videoCloseBtn;
        /// <summary>Paints that redrew only the video picture, not the map (release checks).</summary>
        public int VideoOnlyPaints { get; private set; }

        /// <summary>Opens the video window on a stream, in place of the one that was open.</summary>
        public void ShowVideo(VideoStream stream, string title)
        {
            CloseVideo();
            _video = stream; _videoTitle = title ?? "";
            stream.FrameReady += () =>
            {
                // At most one repaint waiting: a slow PC skips pictures instead of falling behind.
                if (Interlocked.Exchange(ref _videoInvalidate, 1) == 0)
                    OnUi(() => { Volatile.Write(ref _videoInvalidate, 0); if (_video == stream) InvalidateVideo(); });
            };
            stream.StatusChanged += () => OnUi(() => { if (_video == stream) Invalidate(); });
            Volatile.Write(ref _videoInvalidate, 0);
            stream.Start();
            Invalidate();
        }

        public void CloseVideo()
        {
            var v = _video;
            if (v == null) return;
            _video = null; _videoDown = _videoDrag = false;
            v.Dispose();
            Invalidate();
        }

        void OnUi(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

        void InvalidateVideo()
        {
            // The first picture (or a new shape) also changes the window's own size.
            if (_videoPicture.IsEmpty || _videoAspect != Aspect()) Invalidate();
            else Invalidate(Rectangle.Truncate(_videoPicture));
        }

        float _videoAspect;
        float Aspect()
        {
            var s = _video?.FrameSize ?? Size.Empty;
            return s.IsEmpty ? 16f / 9 : Math.Max(0.5f, Math.Min(3f, s.Width / (float)s.Height));
        }

        void LayoutVideo()
        {
            float bar = S(32), top = S(60), m = S(8), aspect = _videoAspect = Aspect();
            var area = VideoWindowSize == VideoSize.Full ? new RectangleF(0, S(54), VW, Math.Max(S(80), Height - S(54)))
                                                         : new RectangleF(S(62), top, Math.Max(S(120), VW - S(62) - m), Math.Max(S(100), Height - top - m));
            if (VideoWindowSize == VideoSize.Full) _videoRect = area;
            else
            {
                float w = Math.Min(area.Width, Math.Max(S(260), area.Width * (VideoWindowSize == VideoSize.Large ? 0.72f : 0.4f)));
                float h = w / aspect;
                if (h > area.Height - bar) { h = area.Height - bar; w = Math.Max(S(120), h * aspect); }
                _videoRect = new RectangleF(area.X + (area.Width - w) * _videoAt.X, area.Y + (area.Height - bar - h) * _videoAt.Y, w, bar + h);
            }
            // Whole pixels, so repainting just the picture covers exactly the picture; the border is outside it.
            bar = (float)Math.Round(bar);
            _videoRect = Rectangle.Round(_videoRect);
            _videoBar = new RectangleF(_videoRect.X, _videoRect.Y, _videoRect.Width, bar);
            _videoPicture = new RectangleF(_videoRect.X + 1, _videoBar.Bottom, _videoRect.Width - 2, _videoRect.Height - bar - 1);
            _videoCloseBtn = new RectangleF(_videoBar.Right - S(34), _videoBar.Y, S(34), bar);
            _videoSizeBtn = new RectangleF(_videoCloseBtn.X - S(34), _videoBar.Y, S(34), bar);
            _videoOpenBtn = new RectangleF(_videoSizeBtn.X - S(34), _videoBar.Y, S(34), bar);
        }

        void DrawVideo(Graphics g)
        {
            if (_video == null) { _videoRect = _videoPicture = RectangleF.Empty; return; }
            LayoutVideo();
            bool live = _video.Live;
            using (var b = new SolidBrush(SidePanel.HeaderBg)) g.FillRectangle(b, _videoBar);
            using (var b = new SolidBrush(live ? Color.FromArgb(230, 50, 50) : Color.Gray))
                g.FillEllipse(b, _videoBar.X + S(10), _videoBar.Y + _videoBar.Height / 2 - S(5), S(10), S(10));
            using (var f = new Font("Segoe UI", S(13), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(_videoTitle, f, Brushes.White, new RectangleF(_videoBar.X + S(26), _videoBar.Y, Math.Max(1, _videoOpenBtn.X - _videoBar.X - S(28)), _videoBar.Height), fmt);
            using (var pen = new Pen(Color.White, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                var c = RectangleF.Inflate(_videoCloseBtn, -S(11), -S(10));
                g.DrawLine(pen, c.Left, c.Top, c.Right, c.Bottom); g.DrawLine(pen, c.Right, c.Top, c.Left, c.Bottom);
                // Size: a small window grows (outline), a full one shrinks (small box in the corner).
                var z = RectangleF.Inflate(_videoSizeBtn, -S(9), -S(9));
                g.DrawRectangle(pen, z.X, z.Y, z.Width, z.Height);
                float k = VideoWindowSize == VideoSize.Small ? 0.45f : VideoWindowSize == VideoSize.Large ? 0.7f : 0f;
                if (k > 0) using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, z.X, z.Bottom - z.Height * k, z.Width * k, z.Height * k);
                // Another player: an arrow leaving a box.
                var o = RectangleF.Inflate(_videoOpenBtn, -S(10), -S(9));
                g.DrawLines(pen, new[] { new PointF(o.X + o.Width * 0.45f, o.Y + S(2)), new PointF(o.X, o.Y + S(2)), new PointF(o.X, o.Bottom), new PointF(o.Right - S(2), o.Bottom), new PointF(o.Right - S(2), o.Y + o.Height * 0.55f) });
                g.DrawLine(pen, o.X + o.Width * 0.45f, o.Y + o.Height * 0.55f, o.Right, o.Y);
                g.DrawLines(pen, new[] { new PointF(o.Right - S(5), o.Y), new PointF(o.Right, o.Y), new PointF(o.Right, o.Y + S(5)) });
            }
            DrawVideoPicture(g);
            using (var pen = new Pen(SidePanel.Border, S(1))) g.DrawRectangle(pen, _videoRect.X, _videoRect.Y, _videoRect.Width - 1, _videoRect.Height - 1);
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
            if (_video == null || _videoPicture.IsEmpty || clip.Width <= 0 || clip.Height <= 0 || !_videoPicture.Contains(clip) || _videoAspect != Aspect()) return false;
            if (_ctxItems != null || PlaceAt != null || Drawing != null || !string.IsNullOrEmpty(Warning) || AlertBanners.Count > 0
                || (Toast != null && DateTime.UtcNow < ToastUntil)) return false;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawVideoPicture(g);
            if (_ptrShown) DrawPointer(g);
            VideoOnlyPaints++;
            return true;
        }

        // ---------- input ----------

        /// <summary>The point is on the video window and nothing drawn above it is there.</summary>
        bool OnVideo(Point p) => _video != null && _videoRect.Contains(p) && _ctxItems == null && !_alertRects.Any(a => a.Rect.Contains(p))
            && !(Toast != null && DateTime.UtcNow < ToastUntil && _toastRect.Contains(p));

        void VideoMouseMove(Point p)
        {
            if (!_videoDrag && _videoBar.Contains(_down) && VideoWindowSize != VideoSize.Full && (Math.Abs(p.X - _down.X) > 4 || Math.Abs(p.Y - _down.Y) > 4)) _videoDrag = true;
            if (_videoDrag)
            {
                float freeX = Math.Max(1, VW - S(70) - _videoRect.Width), freeY = Math.Max(1, Height - S(68) - _videoRect.Height);
                _videoAt = new PointF(Clamp01(_videoAt.X + (p.X - _last.X) / freeX), Clamp01(_videoAt.Y + (p.Y - _last.Y) / freeY));
                Invalidate();
            }
            _last = p;
        }

        static float Clamp01(float v) => Math.Max(0, Math.Min(1, v));

        void VideoClick(Point p)
        {
            if (_videoCloseBtn.Contains(p)) CloseVideo();
            else if (_videoSizeBtn.Contains(p)) { VideoWindowSize = (VideoSize)(((int)VideoWindowSize + 1) % 3); Invalidate(); }
            else if (_videoOpenBtn.Contains(p)) VideoOpenOutside?.Invoke();
        }
    }
}
