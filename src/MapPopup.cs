using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    public class PopupButton
    {
        public string Text; public Action Run;
        /// <summary>Red: it deletes.</summary>
        public bool Danger;
    }

    /// <summary>A warning or question card over the map with buttons (MapView.Popup). It stays until its owner takes it away.</summary>
    public class MapPopup
    {
        public string Title, Text;
        public PopupButton[] Buttons = new PopupButton[0];
        /// <summary>May cover the side panel where the map beside it is too narrow for the card (the docked tablet).</summary>
        public bool OverPanel;
        /// <summary>A question, not a warning: a "?" in TABTAK's own colour.</summary>
        public bool Question;
        /// <summary>The user just asked for it, so it shows even while a tap on the map means something else.</summary>
        public bool Asked;
    }

    // Drawn by the map like the rest of the UI: a real window or message box would not show in the Field Tablet.
    public partial class MapView
    {
        public MapPopup Popup;
        /// <summary>Where the card and its buttons were drawn last; empty while it is not shown.</summary>
        public RectangleF PopupRect { get; private set; }
        public readonly List<(RectangleF Rect, PopupButton Button)> PopupButtons = new List<(RectangleF, PopupButton)>();

        /// <summary>Not while a tap on the map means something (placing, drawing): the card would be in the way.</summary>
        bool PopupUp => Popup != null && (Popup.Asked || PlaceAt == null && Drawing == null);
        bool PopupOverPanel => PopupUp && Popup.OverPanel && VW < S(260);
        bool OnPopup(Point p) => PopupUp && PopupRect.Contains(p);

        /// <summary>Draws the card below the banners and notices that end at <paramref name="top"/>.</summary>
        void DrawPopup(Graphics g, float top)
        {
            PopupRect = RectangleF.Empty; PopupButtons.Clear();
            if (!PopupUp) return;
            var amber = Popup.Question ? Chrome : Color.FromArgb(255, 176, 32);
            float space = PopupOverPanel ? Width : VW;
            float pad = S(14), w = Math.Max(S(200), Math.Min(S(420), space - S(16))), inner = w - pad * 2;
            using (var ft = new Font("Segoe UI", S(16), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var f = new Font("Segoe UI", S(13.5f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fb = new Font("Segoe UI", S(13.5f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                float icon = S(26), titleH = Math.Max(icon, g.MeasureString(Popup.Title, ft, (int)(inner - icon - S(8))).Height);
                float textH = g.MeasureString(Popup.Text, f, (int)inner).Height + S(2), btnH = S(38);
                float h = pad + titleH + S(8) + textH + S(12) + btnH + pad;
                // On a very low window the buttons matter most: keep the whole card in view.
                float y = Math.Max(S(4), Math.Min(top, Height - h - S(8)));
                var r = new RectangleF((space - w) / 2, y, w, h);
                PopupRect = r;
                using (var path = RoundRect(r, S(8)))
                using (var back = new SolidBrush(Color.FromArgb(245, 24, 28, 34)))
                using (var pen = new Pen(amber, S(2))) { g.FillPath(back, path); g.DrawPath(pen, path); }

                float ix = r.X + pad, iy = r.Y + pad;
                using (var b = new SolidBrush(amber))
                {
                    if (Popup.Question)
                    {
                        g.FillEllipse(b, ix, iy, icon, icon);
                        g.DrawString("?", fb, Brushes.Black, new RectangleF(ix, iy, icon, icon), mid);
                    }
                    else
                    {
                        g.FillPolygon(b, new[] { new PointF(ix + icon / 2, iy), new PointF(ix + icon, iy + icon * 0.88f), new PointF(ix, iy + icon * 0.88f) });
                        g.DrawString("!", fb, Brushes.Black, new RectangleF(ix, iy + S(5), icon, icon * 0.75f), mid);
                    }
                    g.DrawString(Popup.Title, ft, b, new RectangleF(ix + icon + S(8), iy, inner - icon - S(8), titleH + S(2)));
                }
                g.DrawString(Popup.Text, f, Brushes.White, new RectangleF(ix, iy + titleH + S(8), inner, textH));

                float gap = S(8), bw = (inner - gap * (Popup.Buttons.Length - 1)) / Math.Max(1, Popup.Buttons.Length), bx = ix;
                foreach (var button in Popup.Buttons)
                {
                    var br = new RectangleF(bx, r.Bottom - pad - btnH, bw, btnH);
                    using (var path = RoundRect(br, S(6)))
                    using (var fill = new SolidBrush(button.Danger ? Color.FromArgb(255, 150, 25, 25) : Color.FromArgb(255, 48, 56, 66)))
                    using (var pen = new Pen(button.Danger ? Color.FromArgb(255, 90, 90) : Color.FromArgb(150, 160, 170), S(1))) { g.FillPath(fill, path); g.DrawPath(pen, path); }
                    g.DrawString(button.Text, fb, Brushes.White, br, mid);
                    PopupButtons.Add((br, button));
                    bx += bw + gap;
                }
            }
        }

        /// <summary>A tap on the card runs the button under it. True when the tap was on the card at all.</summary>
        bool PopupClick(Point p)
        {
            if (!OnPopup(p)) return false;
            PopupButtons.FirstOrDefault(b => b.Rect.Contains(p)).Button?.Run?.Invoke();
            Invalidate();
            return true;
        }
    }
}
