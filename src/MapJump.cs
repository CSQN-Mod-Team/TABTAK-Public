using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    public partial class JumpView
    {
        /// <summary>The jump as the map draws it: the plan and the line to the next point, without the line of text.</summary>
        public HaloView Halo => Lz == null ? null
            : new HaloView { Lz = Lz.Value, Turns = Turns, Plan = Plan, Target = Target, Short = Short, Quiet = true, ApproachFrom = ApproachFrom };
    }

    // The jumpmaster view of a screen inside the game: a screen worn on the chest, glanced at. Big figures in a panel at
    // the left, the map of the jump at the right, nothing to press.
    public partial class MapView
    {
        /// <summary>What the jumpmaster view says; null for the usual screen.</summary>
        public JumpView Jump;

        /// <summary>What the last drawing placed, for the release check.</summary>
        public RectangleF JumpPanelRect { get; private set; }
        public readonly List<(string Text, RectangleF Rect)> JumpTexts = new List<(string, RectangleF)>();
        public string JumpStatus { get; private set; } = "";

        const float JumpPanelShare = 0.42f, JumpZoomMost = 17, JumpZoomLeast = 8;
        /// <summary>The rig's screen hides about 7.5 % of the picture's width at each side: nothing to be read goes
        /// within this share of an edge. Colours and the map still run to the edges.</summary>
        public const float JumpHidden = 0.08f;

        float JumpInset => (float)Math.Ceiling(VW * JumpHidden);
        /// <summary>The panel's right edge: its share of what can be seen, after the hidden strip.</summary>
        float JumpPanelWidth => (float)Math.Round(JumpInset + (VW - 2 * JumpInset) * JumpPanelShare);
        bool JumpAlert => AlertBanners != null && AlertBanners.Count > 0 && !NoNames;

        /// <summary>North up, with yourself and the jump's points in the map beside the panel.</summary>
        void FitJump(List<Track> tracks)
        {
            var points = new List<GeoPoint>(Jump.Fit);
            var me = tracks.FirstOrDefault(t => t.Event.Uid == Store?.SelfUid);
            if (me != null) points.Add(new GeoPoint(me.Event.Lat, me.Event.Lon));
            if (points.Count == 0) return;
            var region = RectangleF.FromLTRB(JumpPanelWidth, 0, VW - JumpInset, Height - (JumpAlert ? S(22) : 0));
            var room = RectangleF.Inflate(region, -S(20), -S(22));

            double n = points.Max(p => p.Lat), s = points.Min(p => p.Lat), e = points.Max(p => p.Lon), w = points.Min(p => p.Lon);
            WebMercator.ToPixel(n, w, 0, out double x0, out double y0);
            WebMercator.ToPixel(s, e, 0, out double x1, out double y1);
            double fits = Math.Min(room.Width / Math.Max(1e-12, Math.Abs(x1 - x0)), room.Height / Math.Max(1e-12, Math.Abs(y1 - y0)));
            // In quarter steps: the basemap is not drawn anew at every metre flown.
            double zoom = Math.Max(JumpZoomLeast, Math.Min(JumpZoomMost, Math.Floor(Math.Log(fits, 2) * 4) / 4));
            View.Zoom = zoom; View.CenterLat = (n + s) / 2; View.CenterLon = (e + w) / 2;
            View.FromScreen(VW - (region.Left + region.Width / 2), Height - (region.Top + region.Height / 2), out double lat, out double lon);
            View.CenterLat = lat; View.CenterLon = lon;
        }

        /// <summary>Everything of the jumpmaster view that is not the map. In place of the screen's buttons and strip.</summary>
        void DrawJump(Graphics g, Track me)
        {
            var jump = Jump;
            ScreenButtons.Clear(); ScreenStrip.Clear(); ScreenBannerLines.Clear(); _bannerSizes.Clear();
            ScreenStripRect = ScreenBannerRect = ScreenScaleRect = RectangleF.Empty;
            JumpTexts.Clear();
            JumpStatus = jump.Status;
            var panel = JumpPanelRect = new RectangleF(0, 0, JumpPanelWidth, Height);
            var alert = JumpAlert ? RectangleF.FromLTRB(panel.Right, Height - S(22), VW, Height) : RectangleF.Empty;
            var border = jump.Tone == JumpTone.Go ? S(7) : 0;

            float inset = JumpInset;
            _blocked.Add(panel);
            _blocked.Add(new RectangleF(VW - inset, 0, inset, Height));   // no name where it can't be read
            if (!alert.IsEmpty) _blocked.Add(alert);
            PlaceNames(g, me);

            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Color.FromArgb(10, 12, 16))) g.FillRectangle(bg, panel);

            // The panel's words: from the hidden strip (and the border) to its right edge.
            float left = inset + (border > 0 ? border + S(1) : S(2)), width = panel.Right - S(4) - left;
            float pad = Math.Max(S(5), border + S(2));   // from the top and bottom
            var lines = JumpLines(jump.Lines, width);
            float lineHeight = S(22), linesHeight = lines.Count * lineHeight;
            var bigs = new[] { jump.Big1, jump.Big2 }.Where(b => !string.IsNullOrEmpty(b)).ToList();
            float top = bigs.Count > 0 ? S(54) : Height - linesHeight - pad - S(4);

            Color fill, ink;
            switch (jump.Tone)
            {
                case JumpTone.Go: fill = Color.FromArgb(0, 210, 75); ink = Color.Black; break;
                case JumpTone.Wait: fill = Color.FromArgb(255, 178, 0); ink = Color.Black; break;
                case JumpTone.Bad: fill = Color.FromArgb(215, 25, 25); ink = Color.White; break;
                default: fill = Color.FromArgb(34, 56, 84); ink = Color.White; break;
            }
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, panel.Left, 0, panel.Width, top);
            JumpStatusText(g, jump.Status, RectangleF.FromLTRB(left, pad, left + width, top - S(4)), ink);

            float y = top + S(2), bottom = Height - linesHeight - pad;
            for (int i = 0; i < bigs.Count; i++)
            {
                float h = (bottom - y) / (bigs.Count - i);
                var colour = jump.Tone == JumpTone.Bad && jump.Short && i == 1 ? Color.FromArgb(255, 105, 95) : Color.White;
                JumpText(g, bigs[i], new RectangleF(left, y + S(1), width, h - S(2)), S(58), colour);
                y += h;
            }
            y = Height - linesHeight - pad;
            for (int i = 0; i < lines.Count; i++, y += lineHeight)
            {
                var colour = i > 0 || bigs.Count == 0 ? Color.FromArgb(225, 230, 236)
                    : jump.Tone == JumpTone.Bad ? Color.FromArgb(255, 105, 95) : jump.Tone == JumpTone.Go ? Color.FromArgb(80, 230, 120) : Color.White;
                JumpText(g, lines[i], new RectangleF(left, y, width, lineHeight), S(19), colour, false);
            }
            using (var pen = new Pen(Color.FromArgb(200, 0, 0, 0), S(2))) g.DrawLine(pen, panel.Right, 0, panel.Right, Height);

            if (!alert.IsEmpty)
            {
                var first = AlertBanners[0];
                string what = (first.Title ?? first.Text).Replace('\n', ' ');
                // As on the ordinary screen: our own alert's "tap to cancel" is for the window.
                if (first.Own) what = what.Contains("NOT SENT") ? what.Split('·')[0].Trim() + " · NOT SENT" : what.Split('·')[0].Trim();
                if (AlertBanners.Count > 1) what = "(" + AlertBanners.Count + ") " + what;
                using (var b = new SolidBrush(Color.FromArgb(245, AlertRed))) g.FillRectangle(b, alert);
                var box = RectangleF.FromLTRB(alert.Left + S(4), alert.Top + S(2), VW - inset - border - S(2), alert.Bottom - Math.Max(S(2), border));
                while (what.Length > 2 && JumpSize(what, box.Size, S(15)) < S(12)) what = what.TrimEnd('…').Substring(0, what.TrimEnd('…').Length - 1).TrimEnd() + "…";
                JumpText(g, what, box, S(15), Color.White, false);
            }
            if (border > 0)
                using (var b = new SolidBrush(fill))
                {   // at the sides it reaches in past the hidden strips
                    g.FillRectangle(b, 0, 0, VW, border); g.FillRectangle(b, 0, Height - border, VW, border);
                    g.FillRectangle(b, 0, 0, inset + border, Height); g.FillRectangle(b, VW - inset - border, 0, inset + border, Height);
                }
            g.Restore(st);
            Darken(g, Light == 0 ? 0 : Light == 1 ? 20 : 45);
        }

        /// <summary>The smaller lines, a long one (why there is no plan) broken between words.</summary>
        List<string> JumpLines(List<string> lines, float width)
        {
            var result = new List<string>();
            foreach (var line in lines)
            {
                var size = new SizeF(width, S(22));
                // A shade smaller before it is broken: a line in two takes room from the figures.
                if (JumpSize(line, size, S(19)) >= S(16)) { result.Add(line); continue; }
                string row = "";
                foreach (var word in line.Split(' '))
                {
                    string longer = row.Length == 0 ? word : row + " " + word;
                    if (row.Length > 0 && JumpSize(longer, size, S(18)) < S(17)) { result.Add(row); row = word; }
                    else row = longer;
                }
                if (row.Length > 0) result.Add(row);
                // Two rows: break where they come out most alike, not with one word left over.
                if (result.Count >= 2 && line.EndsWith(result[result.Count - 1], StringComparison.Ordinal)
                    && line == result[result.Count - 2] + " " + result[result.Count - 1])
                {
                    var words = line.Split(' ');
                    var best = Enumerable.Range(1, words.Length - 1)
                        .Select(n => new[] { string.Join(" ", words.Take(n)), string.Join(" ", words.Skip(n)) })
                        .OrderByDescending(two => two.Min(t => JumpSize(t, size, S(100)))).First();
                    result[result.Count - 2] = best[0]; result[result.Count - 1] = best[1];
                }
            }
            return result;
        }

        /// <summary>The status as large as the block takes, on as many lines (up to three words apart) as gives the largest letters.</summary>
        void JumpStatusText(Graphics g, string status, RectangleF box, Color colour)
        {
            var words = status.Split(' ');
            var best = new[] { status };
            float bestSize = 0;
            for (int breaks = 0; breaks < 1 << (words.Length - 1); breaks++)
            {
                var rows = new List<string> { words[0] };
                for (int i = 1; i < words.Length; i++)
                    if ((breaks & 1 << (i - 1)) != 0) rows.Add(words[i]); else rows[rows.Count - 1] += " " + words[i];
                float size = rows.Min(r => JumpSize(r, new SizeF(box.Width, box.Height / rows.Count - (rows.Count > 1 ? S(3) : 0)), box.Height * 2));
                // Another line only for clearly larger letters: a phrase reads best in one piece.
                if (size > bestSize * (rows.Count > best.Length ? 1.15f : 1f)) { best = rows.ToArray(); bestSize = size; }
            }
            // Lines of one size, kept together in the middle of the block.
            float gap = S(6), capital = JumpCapital() * bestSize / 100;
            float height = best.Length * capital + (best.Length - 1) * gap, y = box.Top + (box.Height - height) / 2;
            foreach (var row in best)
            {
                float room = best.Length == 1 ? box.Height : capital + gap;
                JumpText(g, row, new RectangleF(box.X, best.Length == 1 ? box.Top : y - gap / 2, box.Width, room), bestSize, colour);
                y += capital + gap;
            }
        }

        // A figure and its unit: "12.40 km", "085°T", "1511 mils T", "HOLD 085°M".
        static readonly Regex JumpFigure = new Regex(@"^(.*?\d[\d,.:]*°?) ?([^\d ][^\d]*)$");

        /// <summary>The letters as a path at 100 pixels, the baseline at 0, a figure's unit set smaller.</summary>
        GraphicsPath JumpPath(string text, bool smallUnit)
        {
            var path = new GraphicsPath();
            var family = ScreenNameFont;
            float baseline = JumpBaseline();
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                var m = smallUnit ? JumpFigure.Match(text) : Match.Empty;
                path.AddString(m.Success ? m.Groups[1].Value : text, family, (int)FontStyle.Bold, 100, new PointF(0, -baseline), fmt);
                if (m.Success)
                {
                    float x = path.GetBounds().Right + 9;
                    path.StartFigure();
                    path.AddString(m.Groups[2].Value, family, (int)FontStyle.Bold, 55, new PointF(x, -baseline * 0.55f), fmt);
                }
            }
            return path;
        }

        float _jumpBaseline, _jumpCapital;

        float JumpBaseline() { JumpMeasureCapital(); return _jumpBaseline; }
        float JumpCapital() { JumpMeasureCapital(); return _jumpCapital; }

        void JumpMeasureCapital()
        {
            if (_jumpCapital > 0) return;
            using (var path = new GraphicsPath())
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                path.AddString("H", ScreenNameFont, (int)FontStyle.Bold, 100, PointF.Empty, fmt);
                var b = path.GetBounds();
                _jumpBaseline = b.Bottom; _jumpCapital = b.Height;
            }
        }

        /// <summary>The largest size in pixels, up to the most, at which the text fits.</summary>
        float JumpSize(string text, SizeF room, float most, bool smallUnit = true)
        {
            using (var path = JumpPath(text, smallUnit))
            {
                var b = path.GetBounds();
                return Math.Min(most, 100 * Math.Min(room.Width / Math.Max(1, b.Width), room.Height / Math.Max(JumpCapital(), b.Height)));
            }
        }

        /// <summary>Text in the middle of its box, shrunk as far as it must be to stay inside it.</summary>
        void JumpText(Graphics g, string text, RectangleF box, float most, Color colour, bool smallUnit = true)
        {
            float k = JumpSize(text, box.Size, most, smallUnit) / 100;
            using (var path = JumpPath(text, smallUnit))
            {
                var b = path.GetBounds();
                float x = box.Left + (box.Width - b.Width * k) / 2 - b.Left * k;
                // Capitals and figures in the middle; a tail below the line stays inside the box.
                float y = box.Top + (box.Height + JumpCapital() * k) / 2;
                y = Math.Max(box.Top - b.Top * k, Math.Min(y, box.Bottom - b.Bottom * k));
                using (var m = new Matrix(k, 0, 0, k, x, y)) path.Transform(m);
                using (var brush = new SolidBrush(colour)) g.FillPath(brush, path);
                JumpTexts.Add((text, path.GetBounds()));
            }
        }
    }
}
