using System.Drawing;
using System.Drawing.Drawing2D;

namespace ArmaTakMap
{
    public partial class MapView
    {
        /// <summary>
        /// The words of a symbol (UnitSymbol) over its frame: "SOF" or "CSAR" inside it, and for "HQ" the 2525C
        /// headquarters staff down from its lower left corner. The frame stays on the position, not the staff's foot.
        /// </summary>
        void DrawSymbolWords(Graphics g, CotEvent e, RectangleF dest, int alpha)
        {
            if (e.SymbolWords.Length == 0) return;
            var frame = RectangleF.Inflate(dest, -dest.Width * 0.06f, -dest.Height * 0.06f);
            if (UnitSymbol.Has(e.SymbolWords, "HQ")) DrawStaff(g, frame, alpha);
            bool csar = UnitSymbol.Has(e.SymbolWords, "CSAR");
            if (!csar && !UnitSymbol.Has(e.SymbolWords, "SOF")) return;
            using (var font = new Font("Segoe UI", frame.Height * (csar ? 0.36f : 0.31f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(Color.FromArgb(alpha, 10, 10, 10)))
            using (var centred = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            {
                void Put(string text, float x, float y) => g.DrawString(text, font, ink, frame.Left + frame.Width * x, frame.Top + frame.Height * y, centred);
                // CSAR's frame is empty, so both words go on it; reconnaissance has "SOF" beside its line, lower right.
                if (csar) { Put("SOF", 0.5f, 0.3f); Put("CSAR", 0.5f, 0.72f); }
                else Put("SOF", 0.68f, 0.73f);
            }
        }

        void DrawStaff(Graphics g, RectangleF frame, int alpha)
        {
            using (var halo = new Pen(Color.FromArgb(alpha * 235 / 255, 255, 255, 255), S(4f)))
            using (var pen = new Pen(Color.FromArgb(alpha, 10, 10, 10), S(1.4f)))
                foreach (var pn in new[] { halo, pen })
                    g.DrawLine(pn, frame.Left, frame.Bottom - S(1), frame.Left, frame.Bottom + frame.Height * 0.9f);
        }
    }
}
