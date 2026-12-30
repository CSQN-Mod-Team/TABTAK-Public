using System;

namespace ArmaTakMap
{
    /// <summary>What can be seen from one spot: a square grid of cells centred on it, rows from north to south.</summary>
    public class ViewshedResult
    {
        public const byte Outside = 0, Seen = 1, Hidden = 2, Unknown = 3;

        public int Size;                 // cells along each side, odd, the observer in the middle one
        public double CellMetres, Range; // Range: metres from the observer that were looked at
        public double North, South, East, West;
        /// <summary>Size x Size of Outside, Seen, Hidden or Unknown.</summary>
        public byte[] Cells;
        public double Eye = double.NaN;  // metres above mean sea level

        public byte At(int column, int row) => Cells[row * Size + column];

        /// <summary>What the cell holding a position says.</summary>
        public byte Sample(double lat, double lon)
        {
            int column = (int)Math.Floor((lon - West) / (East - West) * Size);
            int row = (int)Math.Floor((North - lat) / (North - South) * Size);
            return column < 0 || row < 0 || column >= Size || row >= Size ? Outside : At(column, row);
        }

        /// <summary>The share of the cells with heights that can be seen, 0 to 1.</summary>
        public double SeenShare
        {
            get
            {
                int seen = 0, known = 0;
                foreach (var c in Cells)
                {
                    if (c == Seen) { seen++; known++; }
                    else if (c == Hidden) known++;
                }
                return known == 0 ? 0 : (double)seen / known;
            }
        }
    }

    /// <summary>
    /// Everything one spot can see within a range, over the bare ground of the terrain heights: the same look as
    /// <see cref="LineOfSight"/>, along a ray to every cell on the edge of the square.
    /// </summary>
    public static class Viewshed
    {
        /// <summary>Cells are no smaller than this, and there are no more than this many from the middle to an edge.</summary>
        public const double MinCellMetres = 5;
        public const int MaxHalf = 400;

        const double MetresPerDegree = 6371000 * Math.PI / 180;   // as GeoMath has the earth

        /// <param name="from">The spot looking; how high above the ground, and its own altitude if it is in the air.</param>
        /// <param name="targetAbove">How high above the ground the thing to be seen is, in metres.</param>
        public static ViewshedResult Compute(Func<double, double, double> ground, LosPoint from, double targetAbove, double range)
        {
            int half = (int)Math.Max(1, Math.Min(MaxHalf, Math.Ceiling(range / MinCellMetres)));
            double cell = range / half;
            int size = half * 2 + 1;
            double dLat = cell / MetresPerDegree, dLon = dLat / Math.Max(0.01, Math.Cos(from.Lat * Math.PI / 180));
            var r = new ViewshedResult
            {
                Size = size, CellMetres = cell, Range = range, Cells = new byte[size * size],
                North = from.Lat + (half + 0.5) * dLat, South = from.Lat - (half + 0.5) * dLat,
                West = from.Lon - (half + 0.5) * dLon, East = from.Lon + (half + 0.5) * dLon,
            };

            // Each height is read once.
            var height = new float[size * size];
            for (int row = 0; row < size; row++)
                for (int column = 0; column < size; column++)
                {
                    double x = column - half, y = row - half;
                    if (Math.Sqrt(x * x + y * y) * cell <= range + cell / 2)
                        height[row * size + column] = (float)ground(from.Lat - y * dLat, from.Lon + x * dLon);
                }

            int middle = half * size + half;
            r.Eye = LineOfSight.Eye(from, height[middle]);
            if (double.IsNaN(r.Eye))
            {
                for (int row = 0; row < size; row++)
                    for (int column = 0; column < size; column++)
                        if (Math.Sqrt((column - half) * (column - half) + (row - half) * (row - half)) * cell <= range + cell / 2)
                            r.Cells[row * size + column] = ViewshedResult.Unknown;
                return r;
            }
            r.Cells[middle] = ViewshedResult.Seen;

            // A cell is passed by several rays: the one that runs closest to its centre has the say.
            var off = new float[size * size];
            for (int i = 0; i < off.Length; i++) off[i] = float.MaxValue;

            void Ray(int endX, int endY)
            {
                double steepest = double.NegativeInfinity;
                bool gap = false;
                for (int step = 1; step <= half; step++)
                {
                    double exactX = (double)endX * step / half, exactY = (double)endY * step / half;
                    int x = (int)Math.Round(exactX), y = (int)Math.Round(exactY);
                    double d = Math.Sqrt((double)x * x + (double)y * y) * cell;
                    if (d > range + cell / 2) return;
                    int i = (y + half) * size + (x + half);
                    double g = height[i];
                    float miss = (float)(Math.Abs(exactX - x) + Math.Abs(exactY - y));
                    bool mine = miss < off[i];
                    if (double.IsNaN(g))
                    {
                        gap = true;
                        if (mine) { off[i] = miss; r.Cells[i] = ViewshedResult.Unknown; }
                        continue;
                    }
                    if (mine)
                    {
                        off[i] = miss;
                        // Behind known ground it is hidden whatever a gap holds; otherwise a gap leaves it open.
                        bool over = (g + targetAbove - r.Eye) / d >= steepest - 1e-9;
                        r.Cells[i] = !over ? ViewshedResult.Hidden : gap ? ViewshedResult.Unknown : ViewshedResult.Seen;
                    }
                    double slope = (g - r.Eye) / d;
                    if (slope > steepest) steepest = slope;
                }
            }

            for (int i = -half; i <= half; i++)
            {
                Ray(i, -half); Ray(i, half);
                if (i > -half && i < half) { Ray(-half, i); Ray(half, i); }
            }
            return r;
        }
    }
}
