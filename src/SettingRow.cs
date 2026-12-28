using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ArmaTakMap
{
    /// <summary>
    /// One line on a settings page: the name at the left and, at the right, a tick box (on/off), the value a tap
    /// changes, or the value and an arrow to a page of its own. Text holds the same words for the checks.
    /// A name is never cut off: it wraps, and the row grows if it has to.
    /// </summary>
    public class SettingRow : ButtonItem
    {
        public string Name = "", Value;
        /// <summary>On/off: drawn as a tick box. Null for any other kind of row.</summary>
        public bool? On;
        public bool Opens;
        /// <summary>The value asks for attention (an update is ready): orange.</summary>
        public bool Alert;

        public static string Words(string name, string value, bool? on, bool opens)
            => name + (on.HasValue ? on.Value ? ": on" : ": off" : string.IsNullOrEmpty(value) ? "" : ": " + value) + (opens ? "  ›" : "");

        bool HasValue => !On.HasValue && !string.IsNullOrEmpty(Value);
        /// <summary>The width left for words on a row of this width: beside the margins and the tick box or arrow.</summary>
        float Room(SidePanel p, float width) => width - p.S(20) - (On.HasValue ? p.S(28) : Opens ? p.S(13) : 0);

        /// <summary>Whether the value stands under the name, and how high the two are.</summary>
        bool Stack(Graphics g, SidePanel p, float w, out float nameHeight, out float valueHeight)
        {
            using (var f = F(p, 13.5f)) using (var fv = F(p, 13f)) using (var fs = F(p, 11.5f))
            {
                bool under = HasValue && g.MeasureString(Name, f).Width + g.MeasureString(Value, fv).Width + p.S(6) > w;
                nameHeight = g.MeasureString(Name, f, (int)w).Height;
                valueHeight = under ? g.MeasureString(Value, fs).Height : 0;
                return under;
            }
        }

        public override float Measure(Graphics g, SidePanel p, float width)
        {
            Stack(g, p, Room(p, width), out float nh, out float vh);
            return Math.Max(p.S(40), nh + vh + p.S(4));
        }

        /// <summary>Whether the whole name shows on the row as laid out (read by the release check).</summary>
        public bool NameWhole(Graphics g, SidePanel p)
        {
            float w = Room(p, Rect.Width);
            Stack(g, p, w, out float nh, out float vh);
            using (var f = F(p, 13.5f))
            {
                foreach (var word in Name.Split(' '))
                    if (g.MeasureString(word, f).Width > w) return false;
            }
            return nh + vh <= Rect.Height + 0.5f;
        }

        public override void Draw(Graphics g, SidePanel p)
        {
            using (var path = SidePanel.RoundRect(Rect, p.S(4)))
            using (var b = new SolidBrush(SidePanel.TileBg)) using (var pen = new Pen(SidePanel.Border, p.S(1)))
            { g.FillPath(b, path); g.DrawPath(pen, path); }
            float left = Rect.X + p.S(10), right = Rect.Right - p.S(10), mid = Rect.Y + Rect.Height / 2;
            if (On.HasValue)
            {
                float bs = p.S(20);
                var box = new RectangleF(right - bs, mid - bs / 2, bs, bs);
                // Not the fill of a text box: Rabbit Field Tablet tells those by their colour.
                using (var b = new SolidBrush(On.Value ? SidePanel.AccentBg : SidePanel.PanelBg)) g.FillRectangle(b, box);
                using (var pen = new Pen(On.Value ? SidePanel.Accent : Color.FromArgb(120, 124, 132), p.S(1.5f))) g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
                if (On.Value)
                    using (var pen = new Pen(Color.White, p.S(2.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLines(pen, new[] { new PointF(box.X + bs * 0.22f, box.Y + bs * 0.52f), new PointF(box.X + bs * 0.42f, box.Y + bs * 0.74f), new PointF(box.X + bs * 0.8f, box.Y + bs * 0.28f) });
            }
            else if (Opens)
            {
                float a = p.S(5);
                using (var pen = new Pen(TextItem.HintColor, p.S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(pen, new[] { new PointF(right - a, mid - a), new PointF(right, mid), new PointF(right - a, mid + a) });
            }
            float w = Room(p, Rect.Width);
            bool under = Stack(g, p, w, out float nh, out float vh);
            var colour = Alert ? Color.Orange : Opens ? TextItem.HintColor : Color.White;   // green is for on and chosen
            using (var f = F(p, 13.5f)) using (var fv = F(p, 13f)) using (var fs = F(p, 11.5f)) using (var vb = new SolidBrush(colour))
            using (var wrap = new StringFormat { LineAlignment = StringAlignment.Center })
            using (var near = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var far = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                if (under)
                {
                    float top = Rect.Y + (Rect.Height - nh - vh) / 2;
                    g.DrawString(Name, f, Brushes.White, new RectangleF(left, top, w, nh + 1), wrap);
                    g.DrawString(Value, fs, vb, new RectangleF(left, top + nh, w, vh + 1), near);
                    return;
                }
                float vw = HasValue ? g.MeasureString(Value, fv).Width : 0;
                g.DrawString(Name, f, Brushes.White, new RectangleF(left, Rect.Y, w - vw, Rect.Height), wrap);
                if (HasValue) g.DrawString(Value, fv, vb, new RectangleF(left + w - vw - 1, Rect.Y, vw + 1, Rect.Height), far);
            }
        }
    }
}
