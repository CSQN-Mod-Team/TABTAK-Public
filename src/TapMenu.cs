using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>One button of the tap menu.</summary>
    public class TapSlot
    {
        /// <summary>"details", "navigate", "action", "measure", "centre", "delete" or "more".</summary>
        public string Id;
        public string Glyph, Name;
        public Action Run;
        public bool Danger;
    }

    /// <summary>What an item's tap menu offers: the ring, clockwise from the top, and what goes under More.</summary>
    public class TapItems
    {
        public List<TapSlot> Ring = new List<TapSlot>();
        public List<(string Label, Action Run)> More = new List<(string Label, Action Run)>();
    }

    /// <summary>
    /// The tap menu: a ring of buttons round the tapped item, one row along the bottom where the map is small, and
    /// first a short list where several items lie on each other. Which actions: TapMenuUi.cs.
    /// </summary>
    public partial class MapView
    {
        /// <summary>The actions for an item. The second argument says where on the map the menu is.</summary>
        public Func<CotEvent, Func<GeoPoint>, TapItems> TapActions;
        /// <summary>False: a tap opens the details, as before.</summary>
        public Func<bool> TapMenuWanted;

        sealed class TapState
        {
            public string Uid;
            /// <summary>The menu's place relative to the item: not zero for a shape or line tapped away from its point.</summary>
            public double OffLat, OffLon;
            public TapItems Items;
            public List<string> Choices;
            public Point At;
        }

        TapState _tap;
        const float TapSlotSize = 44, TapRadius = 62;

        public bool TapMenuOpen => _tap != null;
        /// <summary>The item the ring or row is for; null while closed or while the list to choose from is up.</summary>
        public string TapUid => _tap?.Uid;
        /// <summary>The buttons as drawn last (for the release check).</summary>
        public readonly List<(TapSlot Slot, RectangleF Rect)> TapSlots = new List<(TapSlot, RectangleF)>();
        /// <summary>The list to choose from as drawn last: uid, text and row.</summary>
        public readonly List<(string Uid, string Text, RectangleF Rect)> TapChoices = new List<(string, string, RectangleF)>();
        public bool TapRow { get; private set; }
        public RectangleF TapPillRect { get; private set; }
        public string TapPillText { get; private set; }
        /// <summary>The slot name shown for the pointer or a press.</summary>
        public string TapHint { get; private set; }
        /// <summary>Where the item is on the screen, or the tapped point of a shape.</summary>
        public PointF TapCentre { get; private set; }

        public void CloseTapMenu()
        {
            if (_tap == null) return;
            _tap = null;
            TapSlots.Clear(); TapChoices.Clear(); TapPillRect = RectangleF.Empty; TapPillText = TapHint = null;
            Invalidate();
        }

        /// <summary>Opens the menu for what was tapped. False: nothing there, or a tap opens details.</summary>
        bool OpenTapMenu(Point p)
        {
            if (TapActions == null || ScreenMode || NoNames || TapMenuWanted?.Invoke() != true) return false;
            string self = Store?.SelfUid;
            double Far(CotEvent e) { var s = View.ToScreen(e.Lat, e.Lon); return Math.Sqrt((s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y)); }
            var hits = Visible(TracksNow()).Select(t => t.Event).Where(e => Drawable(e) && Far(e) < S(18)).OrderBy(Far).ToList();
            var me = hits.FirstOrDefault(e => e.Uid == self);
            if (me != null) { hits.Remove(me); hits = hits.Take(5).ToList(); hits.Add(me); }
            else hits = hits.Take(6).ToList();
            if (hits.Count == 0)
            {
                var line = MeasureAt(p) ?? RouteAt(p);
                if (line == null) return false;
                hits.Add(line);
            }
            if (hits.Count == 1) OpenTapItem(hits[0], p);
            else { _tap = new TapState { Choices = hits.Select(e => e.Uid).ToList(), At = p }; Invalidate(); }
            return true;
        }

        void OpenTapItem(CotEvent e, Point p)
        {
            var state = new TapState { Uid = e.Uid, At = p };
            if (e.IsDrawing || e.IsRoute || e.IsMeasure)
            {
                View.FromScreen(p.X, p.Y, out double lat, out double lon);
                state.OffLat = lat - e.Lat; state.OffLon = lon - e.Lon;
            }
            state.Items = TapActions(e, () =>
            {
                var now = TracksNow().FirstOrDefault(t => t.Event.Uid == state.Uid)?.Event ?? e;
                return new GeoPoint(now.Lat + state.OffLat, now.Lon + state.OffLon);
            });
            TapSlots.Clear(); TapChoices.Clear();
            _tap = state.Items == null ? null : state;
            Invalidate();
        }

        /// <summary>The point is on a button of the menu, a row of its list or the item in its middle.</summary>
        bool OnTapMenu(Point p) => _tap != null && (TapSlots.Any(s => s.Rect.Contains(p)) || TapChoices.Any(c => c.Rect.Contains(p))
            || _tap.Uid != null && NearCentre(p));

        bool NearCentre(Point p) => Math.Abs(p.X - TapCentre.X) <= S(18) && Math.Abs(p.Y - TapCentre.Y) <= S(18);

        /// <summary>The click being handled closed the menu: on the bare map it does nothing more.</summary>
        bool _tapClosed;

        /// <summary>
        /// A click while the menu is up. True when the menu used it. A tap elsewhere closes it and goes on to what is
        /// there: a button, a banner, another item (HandleClick leaves the bare map alone).
        /// </summary>
        bool TapMenuClick(Point p, bool left)
        {
            if (_tap == null) return false;
            var state = _tap;
            if (!left) { CloseTapMenu(); return false; }
            var choice = TapChoices.FirstOrDefault(c => c.Rect.Contains(p));
            var slot = TapSlots.FirstOrDefault(s => s.Rect.Contains(p)).Slot;
            bool centre = slot == null && state.Uid != null && NearCentre(p) && !_buttons.Any(b => b.rect.Contains(p));
            var at = TapCentre;
            bool elsewhere = choice.Uid == null && slot == null && !centre;
            // The ring follows its item through a zoom, so it can stay.
            if (elsewhere && state.Uid != null && _buttons.Any(b => (b.id == "in" || b.id == "out") && b.rect.Contains(p))) return false;
            CloseTapMenu();
            if (PlaceAt != null || Drawing != null) return false;
            if (choice.Uid != null)
            {
                var e = TracksNow().FirstOrDefault(t => t.Event.Uid == choice.Uid)?.Event;
                if (e != null) OpenTapItem(e, state.At);
            }
            else if (slot?.Id == "more") OpenTapList(state, at);
            else if (slot != null) slot.Run();
            else if (centre) state.Items.Ring.First(s => s.Id == "details").Run();
            else { _tapClosed = true; return false; }
            return true;
        }

        /// <summary>More: the text list of the long press, with what the ring has no room for.</summary>
        void OpenTapList(TapState state, PointF at)
        {
            var more = MoreNow(state.Items);
            if (more.Count == 0) return;
            _ctxItems = more; _ctxAt = at; ContextUid = state.Uid; _ctxRects.Clear();
            Invalidate();
        }

        /// <summary>The map beside a panel is too narrow for more than three buttons and More.</summary>
        bool TapNarrow => VW < S(260);

        bool TapOverflows(TapItems items) => TapNarrow && items.Ring.Count > 3;

        List<TapSlot> SlotsNow(TapItems items)
        {
            var ring = items.Ring.ToList();
            bool more = items.More.Count > 0;
            if (TapOverflows(items)) { ring = ring.Take(3).ToList(); more = true; }
            else if (more && ring.Count >= 6) ring.RemoveAll(s => s.Id == "centre");
            if (more)
            {
                var slot = new TapSlot { Id = "more", Glyph = "more", Name = "More" };
                int delete = ring.FindIndex(s => s.Id == "delete");
                // Where Centre gave up its place, More takes it and Delete stays last.
                if (delete >= 0 && !ring.Any(s => s.Id == "centre") && items.Ring.Any(s => s.Id == "centre")) ring.Insert(delete, slot);
                else ring.Add(slot);
            }
            return ring;
        }

        List<(string Label, Action Run)> MoreNow(TapItems items)
        {
            var shown = SlotsNow(items);
            var rest = items.Ring.Where(s => !shown.Contains(s)).Select(s => (s.Id == "delete" ? "Delete…" : s.Name, s.Run)).ToList();
            rest.AddRange(items.More);
            return rest;
        }

        // ---------- drawing ----------

        void DrawTapMenu(Graphics g, Track me, List<Track> tracks)
        {
            TapSlots.Clear(); TapChoices.Clear(); TapPillRect = RectangleF.Empty; TapPillText = TapHint = null; TapRow = false;
            if (_tap == null) return;
            if (PlaceAt != null || Drawing != null) { _tap = null; return; }
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_tap.Choices != null) DrawTapChoices(g, tracks);
            else DrawTapButtons(g, me, tracks);
            g.Restore(state);
        }

        void DrawTapButtons(Graphics g, Track me, List<Track> tracks)
        {
            var track = tracks.FirstOrDefault(t => t.Event.Uid == _tap.Uid);
            if (track == null || !Drawable(track.Event)) { _tap = null; return; }
            var e = track.Event;
            double lat = e.Lat + _tap.OffLat, lon = e.Lon + _tap.OffLon;
            var at = View.ToScreen(lat, lon);
            TapCentre = at;
            var slots = SlotsNow(_tap.Items);
            var own = RectangleF.Empty;
            if (me != null) { var m = View.ToScreen(me.Event.Lat, me.Event.Lon); own = new RectangleF(m.X - S(14), m.Y - S(14), S(28), S(28)); }

            // Smaller on a low map, so the pill more often fits beside your own position.
            using (var f = new Font("Segoe UI", S(Height < S(260) ? 12 : 13.5f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces })
            {
                float Wide(string s) => g.MeasureString(s, f, 2000, fmt).Width;
                string text = TapText(track, me, lat, lon, VW - S(24), Wide);
                var pill = new SizeF(Wide(text) + S(16), S(22));

                var rects = new RectangleF[slots.Count];
                var box = RectangleF.Empty;
                // Your callsign is written on the side away from your heading: the pill keeps off that too.
                double course = me == null ? double.NaN : me.Event.Course % 360;
                bool labelLeft = course > 0 && course < 180;
                var labelled = own.IsEmpty ? own : RectangleF.FromLTRB(own.Left - (labelLeft ? S(80) : 0), own.Top, own.Right + (labelLeft ? 0 : S(80)), own.Bottom);
                TapRow = Height < S(260) || VW < S(260) || !PlaceRing(at, own, labelled, pill, rects, out box);
                if (TapRow)
                {
                    // In the row the pill tries the side without your callsign first.
                    PlaceRow(own, new RectangleF(at.X - S(14), at.Y - S(14), S(28), S(28)), labelLeft, pill, rects, out box);
                }

                if (!TapRow)
                {
                    // Shifted to stay on the map and off the buttons: a thin line says whose ring it is.
                    var c = _ringCentre;
                    double len = Math.Sqrt((c.X - at.X) * (c.X - at.X) + (c.Y - at.Y) * (c.Y - at.Y));
                    if (len > S(3))
                    {
                        var from = new PointF(at.X + (float)((c.X - at.X) / len) * Math.Min(S(16), (float)len), at.Y + (float)((c.Y - at.Y) / len) * Math.Min(S(16), (float)len));
                        using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), S(3.5f))) g.DrawLine(halo, from, c);
                        using (var line = new Pen(Color.Yellow, S(1.3f))) g.DrawLine(line, from, c);
                    }
                }
                using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), S(4))) g.DrawEllipse(halo, at.X - S(16), at.Y - S(16), S(32), S(32));
                using (var ring = new Pen(Color.Yellow, S(2))) g.DrawEllipse(ring, at.X - S(16), at.Y - S(16), S(32), S(32));

                TapPillRect = box; TapPillText = text;
                using (var path = RoundRect(box, S(6))) using (var b = new SolidBrush(PillBg)) g.FillPath(b, path);
                g.DrawString(text, f, Brushes.White, box.X + S(8), box.Y + (box.Height - f.GetHeight(g)) / 2, fmt);

                var point = _mouseDown ? _down : _cursorAt;
                int hot = -1;
                for (int i = 0; i < slots.Count; i++)
                {
                    TapSlots.Add((slots[i], rects[i]));
                    if (point is Point q && rects[i].Contains(q)) hot = i;
                    DrawTapSlot(g, slots[i], rects[i], i == hot);
                }
                if (hot >= 0)
                {
                    var r = rects[hot];
                    TapHint = slots[hot].Name;
                    float w = Wide(TapHint) + S(14), h = S(22);
                    var label = new RectangleF(Math.Max(S(2), Math.Min(VW - w - S(2), r.X + (r.Width - w) / 2)), r.Y - h - S(3), w, h);
                    if (label.Y < S(2)) label.Y = r.Bottom + S(3);
                    using (var path = RoundRect(label, S(5))) using (var b = new SolidBrush(Color.FromArgb(245, 30, 34, 40))) using (var pen = new Pen(Color.White, S(1)))
                    { g.FillPath(b, path); g.DrawPath(pen, path); }
                    g.DrawString(TapHint, f, Brushes.White, label.X + S(7), label.Y + (h - f.GetHeight(g)) / 2, fmt);
                }
            }
        }

        static readonly Color TapFill = Color.FromArgb(217, 12, 14, 11);

        void DrawTapSlot(Graphics g, TapSlot slot, RectangleF r, bool hot)
        {
            var ring = slot.Danger ? Color.FromArgb(255, 80, 80) : Chrome;
            using (var b = new SolidBrush(hot ? Color.FromArgb(240, 45, 70, 50) : TapFill)) g.FillEllipse(b, r);
            using (var pen = new Pen(ring, S(2))) g.DrawEllipse(pen, r);
            float d = r.Width * 0.5f;
            Icons.Draw(g, slot.Glyph, new RectangleF(r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d), slot.Danger ? ring : Color.White, S(2.6f), halo: false);
        }

        /// <summary>"T-72 · 474 m · 306°T · 3 s ago", with the age, then the bearing, left out where it gets long.</summary>
        string TapText(Track t, Track me, double lat, double lon, float room, Func<string, float> wide)
        {
            var e = t.Event;
            string name = e.DisplayName ?? "";
            if (name.Length > 20) name = name.Substring(0, 19) + "…";
            var parts = new List<string> { name };
            string bearing = null;
            if (me != null && me.Event.Uid != e.Uid)
            {
                parts.Add(GeoMath.FormatDistance(GeoMath.Distance(me.Event.Lat, me.Event.Lon, lat, lon)));
                bearing = Bearings.Format(GeoMath.Bearing(me.Event.Lat, me.Event.Lon, lat, lon), me.Event.Lat, me.Event.Lon);
                parts.Add(bearing);
            }
            string age = Age(Math.Max(0, (DateTime.UtcNow - t.ReceivedUtc).TotalSeconds)) + " ago";
            parts.Add(age);
            string Text() => string.Join(" · ", parts);
            if (wide(Text()) > room) parts.Remove(age);
            if (wide(Text()) > room && bearing != null) parts.Remove(bearing);
            while (wide(Text()) > room && parts[0].Length > 3) parts[0] = parts[0].TrimEnd('…').Substring(0, parts[0].TrimEnd('…').Length - 1) + "…";
            return Text();
        }

        PointF _ringCentre;

        /// <summary>What the menu keeps off: the map's own buttons and boxes.</summary>
        List<RectangleF> TapKeepOff()
        {
            var off = _buttons.Select(b => (RectangleF)b.rect).ToList();
            var bar = _buttons.Where(b => b.id == "menu" || b.id.StartsWith("tool:", StringComparison.Ordinal)).Select(b => (RectangleF)b.rect).ToList();
            if (bar.Count > 1) off.Add(bar.Aggregate(RectangleF.Union));
            off.Add(CleanDocked ? CleanLineRect : _selfBoxRect);
            if (OneLine) off.Add(LineRect);
            off.AddRange(_alertRects.Select(a => a.Rect));
            off.Add(PopupRect);
            off.RemoveAll(r => r.IsEmpty);
            return off;
        }

        /// <summary>
        /// The ring round the item, or as near to it as it fits: clear of your own position where such a place is within
        /// reach. False when there is no place at all.
        /// </summary>
        bool PlaceRing(PointF at, RectangleF me, RectangleF labelled, SizeF pill, RectangleF[] rects, out RectangleF box)
        {
            var off = TapKeepOff();
            var map = new RectangleF(S(3), S(3), VW - S(6), Height - S(6));
            var item = new RectangleF(at.X - S(17), at.Y - S(17), S(34), S(34));
            float d = S(TapSlotSize), radius = S(TapRadius);
            // An item that is off the map: the search starts at the edge.
            var start = new PointF(Math.Max(0, Math.Min(VW, at.X)), Math.Max(0, Math.Min(Height, at.Y)));
            box = RectangleF.Empty;
            bool Free(RectangleF r) => map.Contains(r) && !off.Any(o => o.IntersectsWith(r)) && !r.IntersectsWith(item);
            foreach (bool clearOfMe in new[] { true, false })
            for (float far = 0; far <= S(240); far += S(8))
                for (int k = 0; k < (far == 0 ? 1 : 24); k++)
                {
                    double a = k * Math.PI / 12 + Math.PI / 2;   // below first
                    var c = new PointF(start.X + (float)(Math.Cos(a) * far), start.Y + (float)(Math.Sin(a) * far));
                    bool ok = true;
                    for (int i = 0; ok && i < rects.Length; i++)
                    {
                        double s = -Math.PI / 2 + i * 2 * Math.PI / rects.Length;
                        rects[i] = new RectangleF(c.X + (float)Math.Cos(s) * radius - d / 2, c.Y + (float)Math.Sin(s) * radius - d / 2, d, d);
                        ok = Free(rects[i]) && !(clearOfMe && rects[i].IntersectsWith(me));
                    }
                    if (!ok) continue;
                    float x = Math.Max(S(4), Math.Min(VW - pill.Width - S(4), c.X - pill.Width / 2));
                    float top = rects.Min(r => r.Y), bottom = rects.Max(r => r.Bottom);
                    // The pill goes below the ring; above it where only that leaves your own position free.
                    var places = new[] { bottom + S(4), top - pill.Height - S(4) }.Select(y => new RectangleF(x, y, pill.Width, pill.Height)).Where(r => Free(r) && !(clearOfMe && r.IntersectsWith(me))).ToList();
                    if (places.Count == 0) continue;
                    box = places.OrderBy(r => r.IntersectsWith(labelled)).First();
                    _ringCentre = c;
                    return true;
                }
            return false;
        }

        /// <summary>
        /// One row above the bottom line, the pill above it. The pill keeps off your own position and, where one of
        /// its places allows that too, off the tapped item.
        /// </summary>
        void PlaceRow(RectangleF own, RectangleF item, bool rightFirst, SizeF pill, RectangleF[] rects, out RectangleF box)
        {
            int n = rects.Length;
            float gap = S(TapNarrow ? 4 : 8), d = Math.Min(S(TapSlotSize), (VW - S(8) - (n - 1) * gap) / n);
            float width = n * d + (n - 1) * gap, x = (VW - width) / 2;
            float line = CleanDocked ? CleanLineRect.Y : Height - S(34);
            float above = line - d - S(2), over = Height - d - S(4);

            // The pill's places from left to right: in the middle, or to one side of you.
            var across = new List<float> { (VW - pill.Width) / 2 };
            if (!own.IsEmpty)
            {
                float left = own.Left - S(2) - pill.Width, right = own.Right + S(2);
                foreach (float side in rightFirst ? new[] { right, left } : new[] { left, right })
                    if (side >= S(4) && side + pill.Width <= VW - S(4)) across.Add(side);
            }

            float y = over;
            box = RectangleF.Empty;
            // Above the bottom line; over it only where there is no room for you above.
            foreach (float row in new[] { above, over })
            {
                if (!box.IsEmpty) break;
                if (!own.IsEmpty && new RectangleF(x, row, width, d).IntersectsWith(own)) continue;
                var places = across.SelectMany(px => new[] { S(3), 0f, -S(3) }.Select(air => new RectangleF(px, row - pill.Height - air, pill.Width, pill.Height)))
                    .Where(r => own.IsEmpty || !r.IntersectsWith(own)).ToList();
                if (places.Count == 0) continue;
                box = places.OrderBy(r => r.IntersectsWith(item)).First();
                y = row;
            }
            if (box.IsEmpty) box = new RectangleF((VW - pill.Width) / 2, over - pill.Height - S(3), pill.Width, pill.Height);
            for (int i = 0; i < n; i++) rects[i] = new RectangleF(x + i * (d + gap), y, d, d);
        }

        // ---------- several items in one place ----------

        void DrawTapChoices(Graphics g, List<Track> tracks)
        {
            var items = _tap.Choices.Select(uid => tracks.FirstOrDefault(t => t.Event.Uid == uid)).Where(t => t != null).ToList();
            if (items.Count == 0) { _tap = null; return; }
            using (var f = new Font("Segoe UI", S(14), GraphicsUnit.Pixel))
            {
                var texts = items.Select(t => (t.Event.DisplayName ?? "") + (t.Event.Uid == Store?.SelfUid ? " (you)" : "")).Select(s => s.Length > 24 ? s.Substring(0, 23) + "…" : s).ToList();
                float icon = S(48), h = Math.Min(S(38), (Height - S(8)) / items.Count);
                float w = Math.Min(VW - S(8), icon + texts.Max(s => g.MeasureString(s, f).Width) + S(14));
                float x = _tap.At.X + S(20), y = _tap.At.Y - h * items.Count / 2;
                if (x + w > VW - S(4)) x = _tap.At.X - S(20) - w;
                x = Math.Max(S(4), Math.Min(VW - w - S(4), x));
                y = Math.Max(S(4), Math.Min(Height - h * items.Count - S(4), y));
                var all = new RectangleF(x, y, w, h * items.Count);
                using (var path = RoundRect(all, S(5)))
                using (var b = new SolidBrush(Color.FromArgb(240, 24, 26, 30)))
                using (var pen = new Pen(Chrome, S(1.5f))) { g.FillPath(b, path); g.DrawPath(pen, path); }
                for (int i = 0; i < items.Count; i++)
                {
                    var r = new RectangleF(x, y + i * h, w, h);
                    TapChoices.Add((items[i].Event.Uid, texts[i], r));
                    if (i > 0) using (var pen = new Pen(Color.FromArgb(60, 64, 72), S(1))) g.DrawLine(pen, r.X + S(6), r.Y, r.Right - S(6), r.Y);
                    DrawTapSymbol(g, items[i], new RectangleF(r.X + S(2), r.Y + 1, icon - S(4), r.Height - 2));
                    using (var fmt = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(texts[i], f, Brushes.White, new RectangleF(r.X + icon, r.Y, r.Width - icon, r.Height), fmt);
                }
            }
        }

        /// <summary>The item's symbol as on the map, moved into a row of the list.</summary>
        void DrawTapSymbol(Graphics g, Track t, RectangleF box)
        {
            var mid = new PointF(box.X + box.Width / 2, box.Y + box.Height / 2);
            var state = g.Save();
            g.SetClip(box, CombineMode.Intersect);
            var p = View.ToScreen(t.Event.Lat, t.Event.Lon);
            if (t.Event.Uid == Store?.SelfUid) DrawOwnArrow(g, mid, double.NaN, false);
            else
            {
                bool labels = ShowLabels; string selected = SelectedUid;
                ShowLabels = false; SelectedUid = null;
                g.TranslateTransform(mid.X - p.X, mid.Y - p.Y);
                try { DrawTrack(g, t, DateTime.UtcNow); }
                finally { ShowLabels = labels; SelectedUid = selected; }
            }
            g.Restore(state);
        }

        /// <summary>The pointer or a press moved onto or off a button: its name comes or goes.</summary>
        void TapHover()
        {
            if (_tap == null || _tap.Choices != null) return;
            var point = _mouseDown ? _down : _cursorAt;
            string name = point is Point q ? TapSlots.FirstOrDefault(s => s.Rect.Contains(q)).Slot?.Name : null;
            if (name != TapHint) Invalidate();
        }
    }
}
