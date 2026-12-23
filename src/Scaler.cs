using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ArmaTakMap
{
    /// <summary>
    /// A picture in plain memory that map imagery is scaled into. Windows' own GDI+ takes about 150 ms to enlarge one
    /// 1080p screen of imagery smoothly, on one core; this does the same (bilinear, premultiplied colours) in a few,
    /// spread over the cores. Used by one thread at a time.
    /// </summary>
    public sealed unsafe class ScaleCanvas : IDisposable
    {
        [ThreadStatic] static int[] _spare;   // the last buffer, kept: a 4K view needs about 60 MB every time

        public readonly int Width, Height;
        int[] _px;
        GCHandle _pin;
        Bitmap _bmp;
        bool _any;

        public ScaleCanvas(int width, int height)
        {
            Width = Math.Max(1, width); Height = Math.Max(1, height);
            int n = checked(Width * Height);
            _px = _spare != null && _spare.Length >= n && _spare.Length / 4 <= n ? _spare : new int[n];
            _spare = null;
            Array.Clear(_px, 0, n);
            _pin = GCHandle.Alloc(_px, GCHandleType.Pinned);
        }

        /// <summary>Source pixels and their weights (adding up to 256) for each destination pixel along one axis.</summary>
        struct Axis { public int From, To, Taps; public int[] At, W; }

        static Axis MakeAxis(double d0, double d1, double s0, double s1, int limit, int size, bool nearest)
        {
            var a = new Axis { From = Math.Max(0, (int)Math.Round(d0)), To = Math.Min(limit, (int)Math.Round(d1)) };
            if (a.To <= a.From || size < 1) { a.To = a.From; return a; }
            double step = (s1 - s0) / (d1 - d0);          // source pixels per destination pixel
            double reach = Math.Max(1, step);             // shrinking averages everything that falls in the pixel
            a.Taps = nearest ? 1 : (int)Math.Ceiling(2 * reach);
            int n = a.To - a.From;
            a.At = new int[n * a.Taps]; a.W = new int[n * a.Taps];
            var w = new double[a.Taps];
            for (int i = 0; i < n; i++)
            {
                double c = s0 + (a.From + i + 0.5 - d0) * step - 0.5;
                if (nearest) { a.At[i] = Math.Max(0, Math.Min(size - 1, (int)Math.Floor(c + 0.5))); a.W[i] = 256; continue; }
                int first = (int)Math.Floor(c - reach) + 1; double sum = 0;
                for (int t = 0; t < a.Taps; t++) sum += w[t] = Math.Max(0, 1 - Math.Abs(first + t - c) / reach);
                int left = 256, best = 0;
                for (int t = 0; t < a.Taps; t++)
                {
                    int v = (int)(w[t] / sum * 256 + 0.5);
                    a.At[i * a.Taps + t] = Math.Max(0, Math.Min(size - 1, first + t));
                    a.W[i * a.Taps + t] = v; left -= v;
                    if (w[t] > w[best]) best = t;
                }
                a.W[i * a.Taps + best] += left;
            }
            return a;
        }

        /// <summary>Draws the part (sx0,sy0)-(sx1,sy1) of a 32-bit premultiplied bitmap over (dx0,dy0)-(dx1,dy1).
        /// Neighbours that share an edge meet without a seam.</summary>
        public void Draw(Bitmap src, double sx0, double sy0, double sx1, double sy1, double dx0, double dy0, double dx1, double dy1, bool nearest = false)
        {
            if (!(dx1 > dx0 && dy1 > dy0 && sx1 > sx0 && sy1 > sy0)) return;
            int sw = src.Width, sh = src.Height;
            var ax = MakeAxis(dx0, dx1, sx0, sx1, Width, sw, nearest);
            var ay = MakeAxis(dy0, dy1, sy0, sy1, Height, sh, nearest);
            if (ax.To <= ax.From || ay.To <= ay.From) return;
            var data = src.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                byte* s = (byte*)data.Scan0; int stride = data.Stride;
                int* d = (int*)_pin.AddrOfPinnedObject();
                if ((long)(ax.To - ax.From) * (ay.To - ay.From) < 20000) for (int y = ay.From; y < ay.To; y++) Row(s, stride, d, y, ax, ay);
                else Parallel.For(ay.From, ay.To, y => Row(s, stride, d, y, ax, ay));
                _any = true;
            }
            finally { src.UnlockBits(data); }
        }

        const ulong Lanes = 0x00FF00FF00FF00FF, Half = 0x0080008000800080;
        /// <summary>Blue, red, green and alpha of a pixel, each in 16 bits of its own.</summary>
        static ulong Spread(uint p) => (p | (ulong)p << 24) & Lanes;

        void Row(byte* s, int stride, int* d, int y, Axis ax, Axis ay)
        {
            int nx = ax.Taps, ny = ay.Taps, yi = (y - ay.From) * ny, n = ax.To - ax.From;
            var o = (uint*)d + (long)y * Width + ax.From;
            fixed (int* xat = ax.At, xw = ax.W)
            {
                if (nx == 1 && ny == 1)
                {
                    var r = (uint*)(s + (long)ay.At[yi] * stride);
                    for (int i = 0; i < n; i++) Put(o + i, r[xat[i]]);
                    return;
                }
                if (nx == 2 && ny == 2)
                {
                    var r0 = (uint*)(s + (long)ay.At[yi] * stride); var r1 = (uint*)(s + (long)ay.At[yi + 1] * stride);
                    uint w0 = (uint)ay.W[yi], w1 = (uint)ay.W[yi + 1];
                    for (int i = 0; i < n; i++)
                    {
                        int a = xat[2 * i], b = xat[2 * i + 1]; uint u = (uint)xw[2 * i], v = (uint)xw[2 * i + 1];
                        ulong t = (Spread(r0[a]) * u + Spread(r0[b]) * v + Half) >> 8 & Lanes, q = (Spread(r1[a]) * u + Spread(r1[b]) * v + Half) >> 8 & Lanes;
                        Put(o + i, Pack((t * w0 + q * w1 + Half) >> 8 & Lanes));
                    }
                    return;
                }
                for (int i = 0; i < n; i++)
                {
                    ulong sum = Half;
                    for (int j = 0; j < ny; j++)
                    {
                        uint wy = (uint)ay.W[yi + j]; if (wy == 0) continue;
                        var r = (uint*)(s + (long)ay.At[yi + j] * stride); ulong line = Half;
                        for (int t = 0; t < nx; t++) line += Spread(r[xat[i * nx + t]]) * (uint)xw[i * nx + t];
                        sum += (line >> 8 & Lanes) * wy;
                    }
                    Put(o + i, Pack(sum >> 8 & Lanes));
                }
            }
        }

        static uint Pack(ulong v) => (uint)(v | v >> 24);

        static void Put(uint* o, uint p)
        {
            uint a = p >> 24;
            if (a == 0) return;
            if (a == 255) { *o = p; return; }
            ulong under = Spread(*o) * (255 - a) + Half;
            *o = p + Pack((under + (under >> 8 & Lanes)) >> 8 & Lanes);
        }

        /// <summary>Copies the canvas over g, 1:1.</summary>
        public void PaintTo(Graphics g)
        {
            if (!_any) return;
            if (_bmp == null) _bmp = new Bitmap(Width, Height, Width * 4, PixelFormat.Format32bppPArgb, _pin.AddrOfPinnedObject());
            var im = g.InterpolationMode; var po = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.None;
            g.DrawImage(_bmp, new Rectangle(0, 0, Width, Height), 0, 0, Width, Height, GraphicsUnit.Pixel);
            g.InterpolationMode = im; g.PixelOffsetMode = po;
        }

        public void Dispose()
        {
            if (_px == null) return;
            _bmp?.Dispose(); _pin.Free(); _spare = _px; _px = null;
        }
    }
}
