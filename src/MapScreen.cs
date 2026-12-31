using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace ArmaTakMap
{
    // The layout for a tablet screen inside the game (GameScreen): a second MapView that is never on the desktop,
    // 440 units wide whatever its picture's size, with a few big buttons, one strip of text and names that never
    // cover a symbol. Nothing here happens on the map in TABTAK's own window.
    public partial class MapView
    {
        /// <summary>Design width of the screen layout, in units.</summary>
        public const float ScreenWidth = 440f;
        /// <summary>Where you are drawn while locked on yourself, as a share of the picture's height.</summary>
        public const float ScreenSelfAt = 0.45f;
        /// <summary>This view is a screen inside the game. Set before its first drawing.</summary>
        public bool ScreenMode;
        /// <summary>Light from the game: 0 day, 1 dusk, 2 night.</summary>
        public int GameLight;
        /// <summary>The day/night button: 0 follows the game, 1 day, 2 night.</summary>
        public int LightChoice;
        public int Light => LightChoice == 1 ? 0 : LightChoice == 2 ? 2 : Math.Max(0, Math.Min(2, GameLight));
        /// <summary>Where the player looks, in picture pixels; null when he doesn't look at the screen.</summary>
        public Point? Gaze;

        /// <summary>What the last drawing placed, for the release check.</summary>
        public readonly List<(string Text, RectangleF Rect)> ScreenNames = new List<(string, RectangleF)>();
        public readonly List<(string Uid, RectangleF Rect)> ScreenSymbols = new List<(string, RectangleF)>();
        public readonly List<(string Id, RectangleF Rect)> ScreenButtons = new List<(string, RectangleF)>();
        public readonly List<string> ScreenStrip = new List<string>();
        public RectangleF ScreenStripRect, ScreenBannerRect, ScreenScaleRect;
        /// <summary>The banner's lines as drawn (after any shortening), each with the room its letters take.</summary>
        public readonly List<(string Text, RectangleF Rect)> ScreenBannerLines = new List<(string, RectangleF)>();
        readonly List<float> _bannerSizes = new List<float>();

        sealed class NameAt { public string Uid, Text; public PointF At; public RectangleF Symbol; public int Alpha, Rank; }
        readonly List<NameAt> _screenNames = new List<NameAt>();
        readonly List<RectangleF> _blocked = new List<RectangleF>();   // alert and navigation labels: no name over them
        RectangleF _lastIcon;
        float _pillDpi, _pillMiddle;
        // The strip's font; Windows' generic sans (Microsoft Sans Serif) sits badly in the pills.
        static readonly FontFamily ScreenNameFont = FindScreenNameFont();

        static FontFamily FindScreenNameFont()
        {
            try { var f = new FontFamily("Segoe UI"); if (f.IsStyleAvailable(FontStyle.Bold)) return f; }
            catch (ArgumentException) { }
            return FontFamily.GenericSansSerif;
        }

        /// <summary>Puts the view so that you are a little above the middle: from a seat in a vehicle the bottom of the
        /// tablet is out of sight.</summary>
        void CenterOnOwn(double lat, double lon)
        {
            View.CenterLat = lat; View.CenterLon = lon;
            if (!ScreenMode) return;
            View.FromScreen(View.Width / 2.0, View.Height * (1 - ScreenSelfAt), out double la, out double lo);
            View.CenterLat = la; View.CenterLon = lo;
        }

        /// <summary>Draws the screen into a picture, through the same OnPaint as the window (and its guards).</summary>
        public void DrawScreen(Bitmap b)
        {
            if (Width != b.Width || Height != b.Height) Size = b.Size;
            _dpi = Math.Min(b.Width / ScreenWidth, b.Height / 220f);   // the second only matters for very low pictures
            using (var g = Graphics.FromImage(b)) OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, b.Width, b.Height)));
        }

        /// <summary>A press on the screen, in picture pixels of the last drawing.</summary>
        public void ScreenPress(Point p)
        {
            View.Width = VW; View.Height = Height;
            foreach (var (id, rect) in ScreenButtons)
            {
                if (!RectangleF.Inflate(rect, S(3), S(3)).Contains(p)) continue;
                if (id == "self") { FollowSelf = true; CenterOnSelf(); }
                else if (id == "in") ZoomBy(1);
                else if (id == "out") ZoomBy(-1);
                else if (id == "light") LightChoice = (LightChoice + 1) % 3;
                return;
            }
            if (ScreenStripRect.Contains(p)) { SelectedUid = null; return; }
            if (ScreenBannerRect.Contains(p)) return;
            var near = NearestAt(p, S(22), Store?.SelfUid);
            if (near != null) { SelectedUid = near.Uid == SelectedUid ? null : near.Uid; return; }
            View.FromScreen(p.X, p.Y, out double lat, out double lon);
            FollowSelf = false;
            CenterOn(lat, lon);
        }

        void Darken(Graphics g, int alpha)
        {
            if (alpha <= 0) return;
            using (var b = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0))) g.FillRectangle(b, 0, 0, Width, Height);
        }

        int BaseShade => Light == 0 ? 51 : Light == 1 ? 110 : 166;   // 20, 43 and 65 percent darker

        /// <summary>Notes a contact's or marker's symbol (no name may cover it) and its name, to be placed later.</summary>
        void ScreenTrack(CotEvent e, PointF p, int alpha)
        {
            bool unit = e.Type.StartsWith("a-", StringComparison.Ordinal);
            var box = _lastIcon;
            if (box.IsEmpty)
            {
                float h = S(unit ? 15 : e.IsSpi || e.Medevac != null ? 11 : 6);
                box = new RectangleF(p.X - h, p.Y - h, h * 2, h * 2);
            }
            if (unit && e.DrawnSidc != null && e.DrawnSidc.Length >= 12 && EchelonText(e.DrawnSidc[11]).Length > 0)
                box = RectangleF.FromLTRB(box.Left, box.Top - S(10), box.Right, box.Bottom);
            ScreenSymbols.Add((e.Uid, box));
            if (ShowLabels && (!e.HideLabel || e.Uid == SelectedUid))
                _screenNames.Add(new NameAt { Uid = e.Uid, Text = e.DisplayName, At = p, Symbol = box, Alpha = alpha, Rank = e.Uid == SelectedUid ? 0 : unit ? 2 : 3 });
        }

        void ScreenSelf(CotEvent e, PointF p)
        {
            float h = S(e.ManualFix ? 21 : 13);
            var box = new RectangleF(p.X - h, p.Y - h, h * 2, h * 2);
            ScreenSymbols.Add((e.Uid, box));
            if (ShowLabels) _screenNames.Add(new NameAt { Uid = e.Uid, Text = e.DisplayName, At = p, Symbol = box, Alpha = 255, Rank = 1 });
        }

        /// <summary>The dark pill behind a name: the same height for every name, its middle that of a capital letter,
        /// whatever the font's own spacing is.</summary>
        RectangleF Pill(RectangleF letters)
        {
            if (_pillDpi != _dpi)
            {
                using (var path = LabelPath("H")) { var h = path.GetBounds(); _pillMiddle = h.Top + h.Height / 2; }
                _pillDpi = _dpi;
            }
            return RectangleF.FromLTRB(letters.Left - S(3), _pillMiddle - S(9.5f), letters.Right + S(3), _pillMiddle + S(9.5f));
        }

        /// <summary>Everything of the screen that is not the map itself. Called in place of the window's chrome.</summary>
        void DrawScreenChrome(Graphics g, Track me, List<Track> all)
        {
            if (Jump != null) { DrawJump(g, me); return; }
            var sel = SelectedUid == null ? null : all.FirstOrDefault(t => t.Event.Uid == SelectedUid);
            if (sel == null) SelectedUid = null;

            // ---- where the buttons, strip, scale bar and banner go ----
            ScreenButtons.Clear();
            // The strip is along the top. The buttons stay below the room for its two lines, so none moves when the second shows.
            float lh = S(23), d = S(44), x = S(10), y = lh * 2 + S(16);
            var loc = new RectangleF(x, y, d, d);
            var zin = new RectangleF(x, loc.Bottom + S(12), d, d);
            var zout = new RectangleF(x, zin.Bottom + S(5), d, d);
            var light = new RectangleF(VW - S(64), y, S(54), d);
            ScreenButtons.Add(("self", loc)); ScreenButtons.Add(("in", zin)); ScreenButtons.Add(("out", zout)); ScreenButtons.Add(("light", light));

            var own = OwnLine(me);
            var other = sel == null ? null : SelectedLine(sel.Event, me?.Event);
            ScreenStrip.Clear();
            ScreenStrip.Add(string.Join("  ", own.Select(o => o.Text)));
            if (other != null) ScreenStrip.Add(string.Join("  ", other));
            ScreenStripRect = new RectangleF(0, 0, VW, lh * ScreenStrip.Count + S(8));

            double nice = ScaleLength(View.MetersPerPixel);
            float len = (float)(nice / View.MetersPerPixel);
            // At the right, above the lowest quarter; on a low picture, below the day/night button.
            var scaleAt = new PointF(VW - len - S(14), Math.Max(Height * 0.7f, light.Bottom + S(24)));
            ScreenScaleRect = RectangleF.FromLTRB(scaleAt.X - S(6), scaleAt.Y - S(12), VW, scaleAt.Y + S(10));
            LayoutScreenBanner(g, me?.Event, RectangleF.FromLTRB(loc.Right + S(10), y, light.Left - S(10), y));

            bool onButton = Gaze is Point at && ScreenButtons.Any(b => RectangleF.Inflate(b.Rect, S(3), S(3)).Contains(at));
            if (!onButton && Gaze is Point gp && !ScreenStripRect.Contains(gp)) DrawGaze(g, gp);   // under the names

            PlaceNames(g, me);

            foreach (var b in ScreenButtons) DrawScreenButton(g, b.Id, b.Rect);
            DrawScaleBar(g, scaleAt.X, scaleAt.Y);
            DrawStrip(g, own, other);
            if (!ScreenBannerRect.IsEmpty) DrawScreenBanner(g);
            Darken(g, Light == 0 ? 0 : Light == 1 ? 20 : 45);   // the whole screen, gently
            if (onButton)
            {
                var r = ScreenButtons.First(b => RectangleF.Inflate(b.Rect, S(3), S(3)).Contains(Gaze.Value)).Rect;
                r.Inflate(S(3), S(3));
                using (var path = RoundRect(r, S(12)))
                using (var fill = new SolidBrush(Color.FromArgb(70, 255, 230, 40)))
                using (var pen = new Pen(Color.FromArgb(255, 230, 40), S(3.5f))) { g.FillPath(fill, path); g.DrawPath(pen, path); }
            }
            else if (Gaze is Point sp && ScreenStripRect.Contains(sp)) DrawGaze(g, sp);
        }

        void DrawGaze(Graphics g, Point p)
        {
            float r = S(12), dot = S(2.5f);
            using (var halo = new Pen(Color.FromArgb(210, 0, 0, 0), S(5)))
            using (var pen = new Pen(Color.FromArgb(255, 230, 40), S(2.6f)))
            using (var fill = new SolidBrush(pen.Color))
            {
                g.DrawEllipse(halo, p.X - r, p.Y - r, r * 2, r * 2); g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);
                g.FillEllipse(Brushes.Black, p.X - dot - S(1), p.Y - dot - S(1), (dot + S(1)) * 2, (dot + S(1)) * 2);
                g.FillEllipse(fill, p.X - dot, p.Y - dot, dot * 2, dot * 2);
            }
        }

        /// <summary>Selected first, then yourself, then units from near to far, then marks, then names of shapes. Each goes
        /// right, left, below or above its symbol, where it covers no symbol, name or button; else it is left out.</summary>
        void PlaceNames(Graphics g, Track me)
        {
            ScreenNames.Clear(); LabelBoxes.Clear();
            var taken = new List<RectangleF>(_blocked) { ScreenStripRect, ScreenScaleRect };
            taken.AddRange(ScreenButtons.Select(b => b.Rect));
            if (!ScreenBannerRect.IsEmpty) taken.Add(ScreenBannerRect);
            var symbols = ScreenSymbols.Select(s => s.Rect).ToList();
            var from = me != null ? View.ToScreen(me.Event.Lat, me.Event.Lon) : new PointF(VW / 2f, Height / 2f);
            var area = new RectangleF(0, 0, VW, Height);
            bool Free(RectangleF r) => area.Contains(r) && !taken.Any(t => t.IntersectsWith(r)) && !symbols.Any(t => t.IntersectsWith(r));

            bool Put(string text, int alpha, Func<SizeF, IEnumerable<PointF>> spots)
            {
                if (text.Length > 18) text = text.Substring(0, 17) + "…";
                var label = LabelPicture(text, alpha);
                var pill = Pill(label.Box);
                foreach (var spot in spots(pill.Size))
                {
                    var r = new RectangleF(spot, pill.Size);
                    if (!Free(r)) continue;
                    taken.Add(r); LabelBoxes.Add(r); ScreenNames.Add((text, r));
                    ShowLabel(g, label, text, r.X - pill.X, r.Y - pill.Y, alpha);
                    return true;
                }
                return false;
            }

            foreach (var n in _screenNames.Where(n => !string.IsNullOrEmpty(n.Text))
                                          .OrderBy(n => n.Rank).ThenBy(n => (n.At.X - from.X) * (n.At.X - from.X) + (n.At.Y - from.Y) * (n.At.Y - from.Y)))
            {
                var s = n.Symbol; float cx = s.X + s.Width / 2, cy = s.Y + s.Height / 2;
                Put(n.Text, n.Alpha, sz => new[]
                {
                    new PointF(s.Right + S(2), cy - sz.Height / 2), new PointF(s.Left - sz.Width - S(2), cy - sz.Height / 2),
                    new PointF(cx - sz.Width / 2, s.Bottom + S(1)), new PointF(cx - sz.Width / 2, s.Top - sz.Height - S(1)),
                });
            }
            foreach (var l in _labelQueue.OrderBy(q => q.priority))
                Put(l.text, l.alpha, sz => new[] { new PointF(l.x, l.y), new PointF(l.x, l.y + sz.Height + S(2)), new PointF(l.x, l.y - sz.Height - S(2)) });
            LastLabels = ScreenNames.Select(n => n.Text).ToArray();
            _labelQueue.Clear();
            LetOldPicturesGo();
        }

        void DrawScreenButton(Graphics g, string id, RectangleF r)
        {
            using (var path = RoundRect(r, id == "self" ? r.Width / 2 : S(10)))
            using (var bg = new SolidBrush(id == "self" && FollowSelf ? Color.FromArgb(235, 20, 110, 45) : Color.FromArgb(190, 12, 16, 20)))
            using (var pen = new Pen(Chrome, S(2.2f))) { g.FillPath(bg, path); g.DrawPath(pen, path); }
            if (id == "self") Icons.Draw(g, "locate", RectangleF.Inflate(r, -S(8), -S(8)), Color.White, S(2.6f));
            else if (id == "in") Icons.Draw(g, "plus", RectangleF.Inflate(r, -S(11), -S(11)), Color.White, S(3.6f));
            else if (id == "out") Icons.Draw(g, "minus", RectangleF.Inflate(r, -S(11), -S(11)), Color.White, S(3.6f));
            else
            {
                float cx = r.X + r.Width / 2, cy = r.Y + S(14), k = S(6);
                if (Light == 0)
                {
                    g.FillEllipse(Brushes.Gold, cx - k * 0.75f, cy - k * 0.75f, k * 1.5f, k * 1.5f);
                    using (var ray = new Pen(Color.Gold, S(1.8f)))
                        for (int i = 0; i < 8; i++)
                        {
                            float dx = (float)Math.Cos(i * Math.PI / 4), dy = (float)Math.Sin(i * Math.PI / 4);
                            g.DrawLine(ray, cx + dx * k, cy + dy * k, cx + dx * k * 1.5f, cy + dy * k * 1.5f);
                        }
                }
                else
                    using (var moon = new GraphicsPath())
                    {
                        moon.AddArc(cx - k * 1.2f, cy - k * 1.2f, k * 2.4f, k * 2.4f, 40, 260);
                        moon.AddBezier(moon.GetLastPoint(), new PointF(cx - k * 0.5f, cy - k * 0.4f), new PointF(cx - k * 0.2f, cy + k * 0.8f), moon.PathPoints[0]);
                        using (var b = new SolidBrush(Light == 1 ? Color.Orange : Color.LightSteelBlue)) g.FillPath(b, moon);
                    }
                using (var f = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
                using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(LightChoice == 0 ? "AUTO" : LightChoice == 1 ? "DAY" : "NIGHT", f, Brushes.White, new RectangleF(r.X, r.Bottom - S(19), r.Width, S(17)), mid);
            }
        }

        static readonly Color OwnColor = Color.FromArgb(80, 220, 255), LostColor = Color.FromArgb(255, 70, 70);

        List<(string Text, Color Color)> OwnLine(Track me)
        {
            var parts = new List<(string Text, Color Color)>();
            bool manual = me != null && Store.ManualActive && me.Event.Uid == Store.SelfUid;
            if (manual) parts.Add(("MANUAL", Color.Orange));
            else if (me == null || (DateTime.UtcNow - me.ReceivedUtc).TotalSeconds > 10) parts.Add(("NO GPS", LostColor));
            if (me == null) return parts;
            parts.Add((Mgrs.FromLatLon(me.Event.Lat, me.Event.Lon), OwnColor));
            if (!manual) parts.Add((Bearings.Format(me.Event.Course, me.Event.Lat, me.Event.Lon), Color.White));
            return parts;
        }

        /// <summary>Name, grid, range and bearing of the selected item.</summary>
        static List<string> SelectedLine(CotEvent e, CotEvent me)
        {
            var parts = new List<string> { string.IsNullOrEmpty(e.DisplayName) ? "Marker" : e.DisplayName, Mgrs.FromLatLon(e.Lat, e.Lon) };
            if (me != null && me.Uid != e.Uid)
            {
                parts.Add(GeoMath.FormatDistance(GeoMath.Distance(me.Lat, me.Lon, e.Lat, e.Lon)));
                parts.Add(Bearings.Format(GeoMath.Bearing(me.Lat, me.Lon, e.Lat, e.Lon), me.Lat, me.Lon));
            }
            return parts;
        }

        void DrawStrip(Graphics g, List<(string Text, Color Color)> own, List<string> other)
        {
            var r = ScreenStripRect;
            using (var b = new SolidBrush(Color.FromArgb(235, 8, 10, 14))) g.FillRectangle(b, r);
            using (var pen = new Pen(Color.FromArgb(120, 40, 200, 70), S(1.5f))) g.DrawLine(pen, r.Left, r.Bottom, r.Right, r.Bottom);
            float y = r.Y + S(4);
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
            {
                void Line(List<(string Text, Color Color)> parts)
                {
                    float size = 17, gap, width;
                    // Too long for the screen: smaller letters first, then a shorter name.
                    while (true)
                    {
                        using (var f = new Font("Segoe UI", S(size), FontStyle.Bold, GraphicsUnit.Pixel))
                        {
                            gap = S(size * 0.6f);
                            width = parts.Sum(p => g.MeasureString(p.Text, f, int.MaxValue, fmt).Width) + gap * (parts.Count - 1);
                            if (width <= r.Width - S(16))
                            {
                                float x = S(8);
                                foreach (var (text, color) in parts)
                                {
                                    using (var tb = new SolidBrush(color)) g.DrawString(text, f, tb, x, y + (S(23) - f.GetHeight(g)) / 2, fmt);
                                    x += g.MeasureString(text, f, int.MaxValue, fmt).Width + gap;
                                }
                                break;
                            }
                        }
                        string name = parts[0].Text;
                        if (size > 14) size--;
                        else if (name.Length > 4) parts[0] = (name.TrimEnd('…').Substring(0, name.TrimEnd('…').Length - 1) + "…", parts[0].Color);
                        else if (size > 8) size--;
                        else break;
                    }
                    y += S(23);
                }
                Line(own.ToList());
                if (other != null) Line(other.Select((t, i) => (t, i == 0 ? Color.Yellow : Color.White)).ToList());
            }
        }

        /// <summary>One line when it all fits; else what and who on the first (shortened if it must be) and the grid,
        /// range and bearing on the second, which is never shortened, only set smaller.</summary>
        void LayoutScreenBanner(Graphics g, CotEvent me, RectangleF at)
        {
            ScreenBannerLines.Clear(); _bannerSizes.Clear();
            ScreenBannerRect = RectangleF.Empty;
            if (AlertBanners == null || AlertBanners.Count == 0 || NoNames) return;
            var first = AlertBanners[0];
            string what = (first.Title ?? first.Text).Replace('\n', ' '), rest = null, join = "  ";
            if (first.Own)
            {   // "sent every 5 s, tap to cancel" is for the window: nothing to tap here
                if (what.Contains("NOT SENT")) { rest = "NOT SENT"; join = " · "; }
                what = what.Split('·')[0].Trim();
            }
            else if (!double.IsNaN(first.Lat) && !double.IsNaN(first.Lon))
            {
                rest = Mgrs.FromLatLon(first.Lat, first.Lon);
                if (me != null)
                    rest += "  " + GeoMath.FormatDistance(GeoMath.Distance(me.Lat, me.Lon, first.Lat, first.Lon))
                          + "  " + Bearings.Format(GeoMath.Bearing(me.Lat, me.Lon, first.Lat, first.Lon), me.Lat, me.Lon);
                if (rest.Length == 0) rest = null;
            }
            if (AlertBanners.Count > 1) what = "(" + AlertBanners.Count + ") " + what;

            float width = at.Width - S(16);
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
            {
                SizeF Measure(string text, float size)
                {
                    using (var f = new Font("Segoe UI", S(size), FontStyle.Bold, GraphicsUnit.Pixel)) return g.MeasureString(text, f, int.MaxValue, fmt);
                }
                float Fit(string text, float least)
                {
                    float size = 15;
                    while (size > least && Measure(text, size).Width > width) size -= 0.5f;
                    return size;
                }
                var lines = new List<(string Text, float Size)>();
                string all = rest == null ? what : what + join + rest;
                float one = Fit(all, rest == null ? 12 : 14);
                if (Measure(all, one).Width <= width) lines.Add((all, one));
                else
                {
                    float size = Fit(what, 12);
                    string cut = what;
                    for (int n = what.Length - 1; n > 0 && Measure(cut, size).Width > width; n--) cut = what.Substring(0, n).TrimEnd() + "…";
                    lines.Add((cut, size));
                    if (rest != null) lines.Add((rest, Fit(rest, 6)));
                }
                float height = S(lines.Count == 1 ? 32 : 44), lineHeight = height / lines.Count - S(lines.Count == 1 ? 0 : 2);
                ScreenBannerRect = new RectangleF(at.X, at.Y, at.Width, height);
                float y = at.Y + (height - lineHeight * lines.Count) / 2;
                foreach (var (text, size) in lines)
                {
                    var sz = Measure(text, size);
                    ScreenBannerLines.Add((text, new RectangleF(at.X + S(8), y + (lineHeight - sz.Height) / 2, sz.Width, sz.Height)));
                    _bannerSizes.Add(size);
                    y += lineHeight;
                }
            }
        }

        void DrawScreenBanner(Graphics g)
        {
            var r = ScreenBannerRect;
            using (var path = RoundRect(r, S(6)))
            using (var fill = new SolidBrush(Color.FromArgb(240, AlertRed)))
            using (var pen = new Pen(AlertPhase ? Color.Yellow : Color.White, S(2.2f))) { g.FillPath(fill, path); g.DrawPath(pen, path); }
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
                for (int i = 0; i < ScreenBannerLines.Count; i++)
                    using (var f = new Font("Segoe UI", S(_bannerSizes[i]), FontStyle.Bold, GraphicsUnit.Pixel))
                        g.DrawString(ScreenBannerLines[i].Text, f, Brushes.White, ScreenBannerLines[i].Rect.Location, fmt);
        }
    }
}
