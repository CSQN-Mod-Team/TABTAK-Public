using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    // The small map: the clear view of the docked R25, and one-line banners that leave your own position free.
    public partial class MapView
    {
        bool _cleanDocked;
        /// <summary>The docked R25 phone with "Clear map" on: only the menu, zoom, scale bar and one line about you.</summary>
        public bool CleanDocked
        {
            get => _cleanDocked;
            set { if (value == _cleanDocked) return; _cleanDocked = value; Invalidate(); }
        }

        /// <summary>The clear view's line at the bottom left, as drawn.</summary>
        public RectangleF CleanLineRect { get; private set; }

        static readonly Color LostRed = Color.FromArgb(255, 110, 110);
        static readonly Color HiddenAmber = Color.FromArgb(255, 176, 32);

        static string Age(double seconds) => seconds < 100 ? seconds.ToString("0") + " s" : (seconds / 60).ToString("0") + " min";

        void DrawCleanLine(Graphics g, Track me)
        {
            ManualRect = FilterPillRect = _imageryHintRect = RectangleF.Empty;
            ImageryHint = null;

            string flag = null, grid = null, course = null, speed = null;
            var flagColor = LostRed;
            if (me == null) flag = "NO GPS";
            else
            {
                var e = me.Event;
                grid = Mgrs.FromLatLon(e.Lat, e.Lon);
                double age = (DateTime.UtcNow - me.ReceivedUtc).TotalSeconds;
                if (Store.ManualActive && e.Uid == Store.SelfUid) { flag = "MANUAL"; flagColor = Color.Orange; }
                else if (age > 10) flag = "NO GPS " + Age(age);
                else
                {
                    if (!double.IsNaN(e.Course)) course = Bearings.Format(e.Course, e.Lat, e.Lon);
                    if (!double.IsNaN(e.Speed)) speed = $"{e.Speed * 3.6:0} km/h";
                }
            }

            using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces })
            {
                float Wide(string s) => s == null ? 0 : g.MeasureString(s, f, 2000, fmt).Width;
                string Rest() => string.Join("   ", new[] { grid, course, speed }.Where(x => x != null));
                // A forgotten filter must not go unseen: what it hides is counted at the end of the line.
                string hidden = FilterHiddenCount > 0 ? FilterHiddenCount + " hidden" : null;
                float Plain() => Wide(flag) + Wide(Rest()) + (flag != null && grid != null ? S(10) : 0) + S(16);
                float Total() => Plain() + (hidden == null ? 0 : Wide(hidden) + S(14));
                // On the narrow map beside a panel: the speed goes first, then the course.
                if (Total() > VW - S(16)) speed = null;
                if (Total() > VW - S(16)) course = null;
                // Still too long: the count gets its own small pill above the line.
                bool above = hidden != null && Total() > VW - S(16);
                var r = new RectangleF(S(8), Height - S(30), above ? Plain() : Total(), S(24));
                CleanLineRect = r;
                using (var path = RoundRect(r, S(6))) using (var b = new SolidBrush(PillBg)) g.FillPath(b, path);
                float x = r.X + S(8), y = r.Y + (r.Height - f.GetHeight(g)) / 2;
                if (flag != null)
                {
                    using (var b = new SolidBrush(flagColor)) g.DrawString(flag, f, b, x, y, fmt);
                    x += Wide(flag) + S(10);
                }
                g.DrawString(Rest(), f, Brushes.White, x, y, fmt);
                if (hidden != null)
                {
                    var h = above ? new RectangleF(r.X, r.Y - S(28), Wide(hidden) + S(16), S(24))
                        : new RectangleF(r.Right - Wide(hidden) - S(14), r.Y, Wide(hidden) + S(14), r.Height);
                    if (above) using (var path = RoundRect(h, S(6))) using (var b = new SolidBrush(PillBg)) g.FillPath(b, path);
                    using (var b = new SolidBrush(HiddenAmber)) g.DrawString(hidden, f, b, h.X + (above ? S(8) : S(6)), h.Y + (h.Height - f.GetHeight(g)) / 2, fmt);
                    FilterPillRect = h;
                    _buttons.Add((TapArea(h, 30), "filter"));   // before "goto": the first hit wins
                }
                Readout = string.Join("   ", new[] { flag, Rest() }.Where(s => !string.IsNullOrEmpty(s)));
                if (GotoClicked != null) _buttons.Add((Rectangle.Round(RectangleF.Inflate(r, S(2), S(5))), "goto"));
            }

            float top = FilterPillRect.IsEmpty ? CleanLineRect.Y : Math.Min(CleanLineRect.Y, FilterPillRect.Y);
            if (RbLabelPlace != "cursor" && !double.IsNaN(RbRange))
                using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    string rb = "R&B " + RbNow;
                    var sz = g.MeasureString(rb, f);
                    DrawRbPill(g, f, rb, S(8), top - sz.Height - S(10), sz);
                }

            // The scale bar at the bottom right; above the line where both don't fit side by side.
            float len = (float)(ScaleLength(View.MetersPerPixel) / View.MetersPerPixel);
            float sx = VW - len - S(16), sy = Height - S(14);
            if (sx < CleanLineRect.Right + S(14)) { sx = S(10); sy = top - S(10); }
            DrawScaleBar(g, sx, sy);

            // Without GPS the only way to set a position is this button.
            if (ManualClicked != null && !Store.GpsLive) DrawManualButton(g, new RectangleF(VW - S(10), CleanLineRect.Y, 0, 0));
        }

        // ---------- one-line banners ----------

        /// <summary>Low or docked: alerts, warnings and notices take one line, clear of your own position.</summary>
        bool OneLine => (Low || _smallButtons || _cleanDocked) && !ScreenMode && !NoNames;

        /// <summary>The one-line banner as drawn: where, what it says (after shortening) and how many more wait.</summary>
        public RectangleF LineRect { get; private set; }
        public string LineText { get; private set; }
        public int LineMore { get; private set; }

        string HintNow => PlaceAt != null ? PlaceHint : Drawing?.Hint;
        string ToastNow => Toast != null && DateTime.UtcNow < ToastUntil ? Toast : null;
        bool LineWaiting => AlertBanners?.Count > 0 || HintNow != null || ToastNow != null || !string.IsNullOrEmpty(Warning);

        /// <summary>Beside the zoom pill (clear view) or under the top bar; along the bottom where the map is too narrow.</summary>
        RectangleF LinePlace()
        {
            float h = S(26), x0, y, x1 = VW - S(8);
            if (_cleanDocked)
            {
                x0 = B(66); y = B(10);
                foreach (var (rect, id) in _buttons)
                    if (id == "menu" || id.StartsWith("tool:", StringComparison.Ordinal)) x1 = Math.Min(x1, rect.Left - S(4));
            }
            else { x0 = B(Low ? 126 : 66); y = B(58); }
            if (x1 - x0 < S(200))
            {
                x0 = S(8); x1 = VW - S(8); y = Height - h - (_cleanDocked ? S(34) : S(4));
                // Above the "N hidden" pill where that has its own place.
                if (_cleanDocked && !FilterPillRect.IsEmpty && FilterPillRect.Y < CleanLineRect.Y) y = FilterPillRect.Y - h - S(4);
            }
            return new RectangleF(x0, y, x1 - x0, h);
        }

        void DrawLine(Graphics g)
        {
            _alertRects.Clear(); _toastRect = RectangleF.Empty;
            LineRect = RectangleF.Empty; LineText = null; LineMore = 0;
            if (!LineWaiting) return;
            var alert = AlertBanners?.FirstOrDefault();
            string hint = HintNow, toast = ToastNow, warning = string.IsNullOrEmpty(Warning) ? null : Warning;
            string text = alert?.Text ?? hint ?? toast ?? warning;
            bool warn = alert == null && hint == null && toast == null;
            int more = (AlertBanners?.Sum(a => 1 + a.More) ?? 0) + (hint != null ? 1 : 0) + (toast != null ? 1 : 0) + (warning != null ? 1 : 0) - 1;

            var r = LinePlace();
            LineRect = r; LineMore = more;
            var back = alert != null ? Color.FromArgb(240, alert.Own ? Color.FromArgb(150, 20, 20) : AlertRed)
                : warn ? Color.FromArgb(230, 60, 30, 0) : PlaceAt != null ? Color.FromArgb(230, 30, 90, 45) : Color.FromArgb(230, 30, 58, 95);
            var edge = alert != null ? (AlertPhase ? Color.Yellow : Color.White) : warn ? Color.Orange : Chrome;
            using (var path = RoundRect(r, S(6)))
            using (var b = new SolidBrush(back))
            using (var pen = new Pen(edge, S(1.5f))) { g.FillPath(b, path); g.DrawPath(pen, path); }

            float left = r.X + S(8), right = r.Right - S(7), cy = r.Y + r.Height / 2;
            var dismiss = RectangleF.Empty;
            if (alert != null)
            {
                float cx = r.X + S(15);
                g.FillPolygon(Brushes.Yellow, new[] { new PointF(cx, cy - S(8)), new PointF(cx + S(9), cy + S(7)), new PointF(cx - S(9), cy + S(7)) });
                using (var ink = new Pen(Color.Black, S(2)))
                { g.DrawLine(ink, cx, cy - S(3), cx, cy + S(2)); g.DrawLine(ink, cx, cy + S(4), cx, cy + S(5.5f)); }
                left = r.X + S(27);
                if (alert.Dismiss != null)
                {
                    dismiss = new RectangleF(r.Right - S(28), r.Y, S(28), r.Height);
                    using (var pen = new Pen(Color.FromArgb(160, 255, 255, 255), S(1))) g.DrawLine(pen, dismiss.X, r.Y + S(5), dismiss.X, r.Bottom - S(5));
                    float x = dismiss.X + dismiss.Width / 2, k = S(4.5f);
                    using (var pen = new Pen(Color.White, S(2))) { g.DrawLine(pen, x - k, cy - k, x + k, cy + k); g.DrawLine(pen, x - k, cy + k, x + k, cy - k); }
                    right = dismiss.X - S(3);
                }
                _alertRects.Add((r, dismiss, alert));
            }
            else if (hint == null && toast != null) _toastRect = r;

            using (var f = new Font("Segoe UI", S(13), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            {
                float Wide(string s) => g.MeasureString(s, f, 4000, fmt).Width;
                if (more > 0)
                {
                    string plus = "+" + more;
                    float w = Wide(plus);
                    g.DrawString(plus, f, Brushes.White, new RectangleF(right - w, r.Y, w + S(2), r.Height), fmt);
                    right -= w + S(6);
                }
                LineText = alert != null ? AlertLine(alert, right - left, Wide) : Cut(OneRow(text), right - left, Wide);
                g.DrawString(LineText, f, warn ? Brushes.Orange : Brushes.White, new RectangleF(left, r.Y + S(0.5f), right - left + S(4), r.Height), fmt);
            }
        }

        static string OneRow(string text) => text.Replace("\r", "").Replace('\n', ' ');

        // Cut by measuring: the ellipsis trimming of GDI+ does not show everywhere.
        static string Cut(string text, float room, Func<string, float> wide)
        {
            if (wide(text) <= room) return text;
            while (text.Length > 1 && wide(text + "…") > room) text = text.Substring(0, text.Length - 1);
            return text.TrimEnd(' ', ',', ':', '·') + "…";
        }

        /// <summary>An alert on one line. Where it is (bearing and distance) must stay: the callsign is shortened first.</summary>
        static string AlertLine(AlertBanner alert, float room, Func<string, float> wide)
        {
            string text = OneRow(alert.Text), title = alert.Title;
            // Our own alert: that it did not go out matters more than the rest.
            int failed = alert.Own ? text.IndexOf(" · NOT SENT", StringComparison.Ordinal) : -1;
            if (failed >= 0) text = text.Substring(failed + 3) + " · " + text.Substring(0, failed);
            if (title == null || !text.StartsWith(title, StringComparison.Ordinal)) return Cut(text, room, wide);
            string where = text.Substring(title.Length);
            int extra = where.IndexOf("  (+", StringComparison.Ordinal);   // counted by "+N"
            if (extra >= 0) where = where.Substring(0, extra);
            if (wide(title + where) <= room) return title + where;
            int colon = title.IndexOf(": ", StringComparison.Ordinal);
            string what = colon < 0 ? "" : title.Substring(0, colon + 2), who = colon < 0 ? title : title.Substring(colon + 2);
            foreach (var head in new[] { what, "" })
                for (int n = who.Length - 1; n >= (head.Length > 0 ? 4 : 2); n--)
                {
                    string s = head + who.Substring(0, n).TrimEnd() + "…" + where;
                    if (wide(s) <= room) return s;
                }
            return Cut(where.TrimStart(' ', '·'), room, wide);
        }
    }
}
