using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>An item of the side panel that takes a press, drag or wheel turn for itself, before the panel scrolls.
    /// Drawn and worked by hand like the rest of the panel, so that it also works inside the in-game tablet.</summary>
    public interface IPanelGrab
    {
        /// <summary>A button went down here. True when drags from this point are the item's.</summary>
        bool Grab(Point p, SidePanel panel);
        /// <summary>The held pointer moved. False gives the drag back to the panel.</summary>
        bool Drag(Point down, Point last, Point now, ref bool dragging, SidePanel panel);
        void Release(bool dragged, SidePanel panel);
        bool Wheel(Point p, int delta, SidePanel panel);
    }

    public partial class SidePanel
    {
        /// <summary>The key whose list is open, and how far that list is scrolled. Kept here because a plugin's page is
        /// rebuilt each time the plugin sends it.</summary>
        public string OpenList;
        public float ListScroll;
        /// <summary>The slider under the finger, and where it has been dragged to.</summary>
        internal string HeldSlider;
        internal double HeldValue;
        IPanelGrab _held;

        public void Grab(Point p)
        {
            _held = Open && _scrollArea.Contains(p) ? Items.OfType<IPanelGrab>().FirstOrDefault(i => i.Grab(p, this)) : null;
        }

        public bool DragHeld(Point down, Point last, Point now, ref bool dragging)
        {
            if (_held == null) return false;
            if (_held.Drag(down, last, now, ref dragging, this)) return true;
            _held = null; HeldSlider = null;
            return false;
        }

        public void ReleaseHeld(bool dragged)
        {
            _held?.Release(dragged, this);
            _held = null; HeldSlider = null;
        }

        public bool WheelHeld(Point p, int delta) => _scrollArea.Contains(p) && Items.OfType<IPanelGrab>().Any(i => i.Wheel(p, delta, this));
    }

    /// <summary>A key that opens a list of choices under its grid.</summary>
    public class PickerKey : GridKey
    {
        public string ListId = "";
        public List<GridKey> Options;
    }

    /// <summary>A line with a knob to drag or tap.</summary>
    public class PanelSlider
    {
        public string Id = "";
        public double Min, Max = 100, Step = 1, Value;
        public Action<double> Set;

        internal double At(double share)
        {
            double v = Min + Math.Round(Math.Max(0, Math.Min(1, share)) * (Max - Min) / Step) * Step;
            return Math.Max(Min, Math.Min(Max, v));
        }
    }

    /// <summary>A KeyGridItem whose keys may open lists, or which is a slider in place of keys.</summary>
    public class PickerGridItem : KeyGridItem, IPanelGrab
    {
        public PanelSlider Slider;
        const int Shown = 5;
        RectangleF _list, _track;

        PickerKey Opened(SidePanel p) => Keys.OfType<PickerKey>().FirstOrDefault(k => k.Options != null && k.ListId == p.OpenList);
        static float RowH(SidePanel p) => p.S(36);
        static float MaxScrollOf(PickerKey k, SidePanel p) => Math.Max(0, k.Options.Count - Shown) * RowH(p);
        float GridHeight(Graphics g, SidePanel p, float width) => base.Measure(g, p, width);

        public override float Measure(Graphics g, SidePanel p, float width)
        {
            if (Slider != null) return p.S(40);
            var open = Opened(p);
            return GridHeight(g, p, width) + (open == null ? 0 : p.S(5) + Math.Min(Shown, open.Options.Count) * RowH(p));
        }

        public override void Draw(Graphics g, SidePanel p)
        {
            if (Slider != null) { DrawSlider(g, p); return; }
            base.Draw(g, p);
            var open = Opened(p);
            if (open == null) { _list = RectangleF.Empty; return; }
            float row = RowH(p), top = Rect.Y + GridHeight(g, p, Rect.Width) + p.S(5);
            _list = new RectangleF(Rect.X, top, Rect.Width, Math.Min(Shown, open.Options.Count) * row);
            p.ListScroll = Math.Max(0, Math.Min(MaxScrollOf(open, p), p.ListScroll));
            var state = g.Save();
            using (var path = SidePanel.RoundRect(_list, p.S(4)))
            using (var b = new SolidBrush(SidePanel.TileBg)) g.FillPath(b, path);
            g.SetClip(_list, System.Drawing.Drawing2D.CombineMode.Intersect);
            using (var f = F(p, 14)) using (var fs = F(p, 11))
            using (var line = new Pen(SidePanel.Border, p.S(1)))
            using (var left = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                for (int i = 0; i < open.Options.Count; i++)
                {
                    var o = open.Options[i];
                    var r = new RectangleF(_list.X, _list.Y + i * row - p.ListScroll, _list.Width, row);
                    o.Rect = r;
                    if (r.Bottom < _list.Top || r.Top > _list.Bottom) continue;
                    if (o.On) using (var b = new SolidBrush(SidePanel.AccentBg)) g.FillRectangle(b, r);
                    g.DrawString(o.Text, f, Brushes.White, new RectangleF(r.X + p.S(12), r.Y, r.Width - p.S(24), r.Height), left);
                    if (o.Sub != null) using (var sb = new SolidBrush(Color.Silver))
                        g.DrawString(o.Sub, fs, sb, new RectangleF(r.X, r.Y, r.Width - p.S(14), r.Height), right);
                    g.DrawLine(line, r.X, r.Bottom, r.Right, r.Bottom);
                }
            if (MaxScrollOf(open, p) > 0)
            {
                float thumb = _list.Height * Shown / open.Options.Count;
                using (var b = new SolidBrush(Color.FromArgb(160, 200, 200, 200)))
                    g.FillRectangle(b, _list.Right - p.S(5), _list.Y + (_list.Height - thumb) * p.ListScroll / MaxScrollOf(open, p), p.S(3), thumb);
            }
            g.Restore(state);
            using (var path = SidePanel.RoundRect(_list, p.S(4)))
            using (var pen = new Pen(SidePanel.Accent, p.S(1.5f))) g.DrawPath(pen, path);
        }

        void DrawSlider(Graphics g, SidePanel p)
        {
            double v = p.HeldSlider == Slider.Id ? p.HeldValue : Slider.Value;
            float share = Slider.Max > Slider.Min ? (float)Math.Max(0, Math.Min(1, (v - Slider.Min) / (Slider.Max - Slider.Min))) : 0;
            _track = new RectangleF(Rect.X + p.S(14), Rect.Y + Rect.Height / 2 - p.S(4), Rect.Width - p.S(70), p.S(8));
            using (var path = SidePanel.RoundRect(_track, p.S(4)))
            using (var b = new SolidBrush(SidePanel.TileBg)) using (var pen = new Pen(SidePanel.Border, p.S(1))) { g.FillPath(b, path); g.DrawPath(pen, path); }
            if (share > 0)
                using (var path = SidePanel.RoundRect(new RectangleF(_track.X, _track.Y, _track.Width * share, _track.Height), p.S(4)))
                using (var b = new SolidBrush(SidePanel.Accent)) g.FillPath(b, path);
            float cx = _track.X + _track.Width * share, cy = Rect.Y + Rect.Height / 2;
            g.FillEllipse(Brushes.White, cx - p.S(11), cy - p.S(11), p.S(22), p.S(22));
            using (var pen = new Pen(SidePanel.Accent, p.S(2.5f))) g.DrawEllipse(pen, cx - p.S(11), cy - p.S(11), p.S(22), p.S(22));
            using (var f = F(p, 14)) using (var fmt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                g.DrawString(v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), f, Brushes.White, new RectangleF(_track.Right, Rect.Y, Rect.Right - _track.Right, Rect.Height), fmt);
        }

        double FromX(float x) => Slider.At((x - _track.X) / Math.Max(1, _track.Width));
        void Commit(double v)
        {
            if (v == Slider.Value) return;
            Slider.Value = v;   // shown at once; the plugin's next page says what it really is
            Slider.Set?.Invoke(v);
        }

        public override Action Click(Point pt, SidePanel p)
        {
            if (Slider != null) return () => Commit(FromX(pt.X));
            var open = Opened(p);
            if (open != null && _list.Contains(pt))
            {
                var option = open.Options.FirstOrDefault(o => o.Rect.Contains(pt));
                return option == null ? null : (Action)(() => { p.OpenList = null; option.OnClick?.Invoke(); });
            }
            if (Keys.FirstOrDefault(k => k.Rect.Contains(pt)) is PickerKey key && key.Options != null)
                return () =>
                {
                    if (p.OpenList == key.ListId) { p.OpenList = null; return; }
                    p.OpenList = key.ListId;
                    // Opens with the choice in use in view.
                    p.ListScroll = Math.Max(0, key.Options.FindIndex(o => o.On) - Shown / 2) * RowH(p);
                };
            var press = base.Click(pt, p);
            return press == null ? null : (Action)(() => { p.OpenList = null; press(); });
        }

        public bool Grab(Point pt, SidePanel p)
        {
            if (Slider != null)
            {
                if (!Rect.Contains(pt)) return false;
                p.HeldSlider = Slider.Id; p.HeldValue = Slider.Value;
                return true;
            }
            var open = Opened(p);
            return open != null && _list.Contains(pt) && MaxScrollOf(open, p) > 0;
        }

        public bool Drag(Point down, Point last, Point now, ref bool dragging, SidePanel p)
        {
            if (!dragging)
            {
                float dx = Math.Abs(now.X - down.X), dy = Math.Abs(now.Y - down.Y);
                if (Math.Max(dx, dy) <= 6) return true;
                // A mostly vertical drag over a slider scrolls the page.
                if (Slider != null && dy > dx) return false;
                dragging = true;
            }
            if (Slider != null) p.HeldValue = FromX(now.X);
            else p.ListScroll -= now.Y - last.Y;
            return true;
        }

        public void Release(bool dragged, SidePanel p)
        {
            if (Slider != null && dragged && p.HeldSlider == Slider.Id) Commit(p.HeldValue);
        }

        public bool Wheel(Point pt, int delta, SidePanel p)
        {
            var open = Slider == null ? Opened(p) : null;
            if (open == null || !_list.Contains(pt) || MaxScrollOf(open, p) <= 0) return false;
            p.ListScroll -= delta / 120f * RowH(p);
            return true;
        }
    }
}
