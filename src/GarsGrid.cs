using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArmaTakMap
{
    /// <summary>
    /// The Global Area Reference System: 30-minute cells (three figures for the column, counted east from 180°W, and
    /// two letters for the row, counted north from the South Pole, without I and O), split into 15-minute quadrants
    /// (1 NW, 2 NE, 3 SW, 4 SE) and those into 5-minute keypad squares (1 to 9, laid out like a telephone). Works in
    /// lat/lon only (no drawing), so the unit tests can check it; MapView turns it into pixels.
    /// </summary>
    public static class GarsGrid
    {
        /// <summary>Cell sizes in minutes, coarsest first.</summary>
        public static readonly int[] Steps = { 30, 15, 5 };

        const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const int Columns = 360 * 12, Rows = 180 * 12;   // 5-minute squares around and up the world

        public class Line
        {
            /// <summary>Lies on a 30, 15 or 5 minute boundary (the coarsest that fits).</summary>
            public int Step;
            /// <summary>True: a meridian (runs north-south).</summary>
            public bool Meridian;
            /// <summary>Longitude of a meridian, latitude of a parallel.</summary>
            public double Value;
        }

        public class Cell
        {
            public string Text;
            public double North, South, West, East;
        }

        public class Result
        {
            /// <summary>Cell size in minutes; 0 = zoomed out too far for any.</summary>
            public int Step;
            public readonly List<Line> Lines = new List<Line>();
            public readonly List<Cell> Cells = new List<Cell>();
        }

        /// <summary>The reference of the 30, 15 or 5 minute cell a point is in, e.g. 411LV, 411LV1, 411LV16.</summary>
        public static string FromLatLon(double lat, double lon, int step = 5)
        {
            if (double.IsNaN(lat) || double.IsNaN(lon) || double.IsInfinity(lon)) return "";
            lon = ((lon + 180) % 360 + 360) % 360 - 180;     // 180°E is 180°W, column 001
            // A hair of slack, so a point on a line belongs to the cell north or east of it in spite of rounding.
            int x = (int)Math.Floor((lon + 180) * 12 + 1e-7), y = (int)Math.Floor((lat + 90) * 12 + 1e-7);
            return Name(x % Columns, Math.Max(0, Math.Min(Rows - 1, y)), step);
        }

        /// <summary>Name of the cell holding 5-minute square x (east from 180°W), y (north from the pole).</summary>
        static string Name(int x, int y, int step)
        {
            int row = y / 6, qx = x % 6 / 3, qy = y % 6 / 3;
            string s = (x / 6 + 1).ToString("000", CultureInfo.InvariantCulture) + Letters[row / 24] + Letters[row % 24];
            if (step <= 15) s += (char)('1' + (1 - qy) * 2 + qx);
            if (step <= 5) s += (char)('1' + (2 - y % 3) * 3 + x % 3);
            return s;
        }

        /// <summary>The finest cell size (minutes) at least minPx wide at this scale; 0 = none.</summary>
        public static int StepFor(double pixelsPerDegree, double minPx)
        {
            int best = 0;
            foreach (int s in Steps) if (pixelsPerDegree * s / 60 >= minPx) best = s;
            return best;
        }

        /// <summary>Lines and cells for a view bounded by north/south latitudes and west/east longitudes.</summary>
        public static Result Build(double north, double south, double west, double east, int step)
        {
            var r = new Result { Step = step };
            north = Math.Min(90, north); south = Math.Max(-90, south);
            west = Math.Max(-180, west); east = Math.Min(180, east);
            if (step <= 0 || north <= south || east <= west) return r;

            int k = step / 5;
            int x0 = (int)Math.Floor((west + 180) * 12 / k) * k, x1 = (int)Math.Ceiling((east + 180) * 12 / k) * k;
            int y0 = (int)Math.Floor((south + 90) * 12 / k) * k, y1 = (int)Math.Ceiling((north + 90) * 12 / k) * k;
            if ((long)((x1 - x0) / k) * ((y1 - y0) / k) > 40000) return r;   // a guard; StepFor keeps this far smaller

            for (int x = x0; x <= x1; x += k)
                r.Lines.Add(new Line { Step = StepOf(x), Meridian = true, Value = x / 12.0 - 180 });
            for (int y = y0; y <= y1; y += k)
                r.Lines.Add(new Line { Step = StepOf(y), Value = y / 12.0 - 90 });
            for (int x = x0; x < x1; x += k)
                for (int y = y0; y < y1; y += k)
                    r.Cells.Add(new Cell
                    {
                        Text = Name(x, y, step),
                        West = x / 12.0 - 180, East = (x + k) / 12.0 - 180, South = y / 12.0 - 90, North = (y + k) / 12.0 - 90,
                    });
            return r;
        }

        static int StepOf(int fives) => fives % 6 == 0 ? 30 : fives % 3 == 0 ? 15 : 5;
    }
}
