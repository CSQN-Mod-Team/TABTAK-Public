using System.Drawing;

namespace ArmaTakMap
{
    public partial class MapView
    {
        /// <summary>Where the last type label was drawn (for the release check).</summary>
        public RectangleF LastVehicleLabelBox;

        /// <summary>A vehicle's type label, centred just below its frame.</summary>
        void DrawVehicleLabel(Graphics g, CotEvent e, RectangleF dest, int alpha)
        {
            string text = e.VehicleLabel;
            if (text.Length == 0) return;
            var frame = RectangleF.Inflate(dest, -dest.Width * 0.06f, -dest.Height * 0.06f);
            using (var font = new Font("Segoe UI", S(9.5f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var halo = new SolidBrush(Color.FromArgb(alpha * 235 / 255, 255, 255, 255)))
            using (var ink = new SolidBrush(Color.FromArgb(alpha, 10, 10, 10)))
            {
                var sz = g.MeasureString(text, font);
                float x = frame.Left + (frame.Width - sz.Width) / 2, y = frame.Bottom - S(1);
                LastVehicleLabelBox = new RectangleF(x, y, sz.Width, sz.Height);
                foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1), (-1, 1), (1, -1) })
                    g.DrawString(text, font, halo, x + dx, y + dy);
                g.DrawString(text, font, ink, x, y);
            }
        }
    }
}
