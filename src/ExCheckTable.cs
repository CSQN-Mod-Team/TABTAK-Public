using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// A checklist with columns, drawn as the execution table it was written as: in the panel's dark colours: a row of
    /// column names over lined rows, a box to tick at the left, and a ticked row turned green.
    /// </summary>
    public class ExTable
    {
        /// <summary>The panel width a table asks for, unscaled.</summary>
        public const float PanelWidth = 860;

        public List<string> Names;
        public bool Tick;
        List<List<string>> _rows;
        float[] _widths;
        List<int> _shown;
        float _for = -1;

        /// <summary>Null for a checklist of one or two columns, which reads better as a plain list.</summary>
        public static ExTable For(ExChecklist c, bool tick) => c.Columns.Count < 3 ? null : new ExTable
        {
            Names = c.Columns.Select(x => x.Name).ToList(), Tick = tick,
            _rows = c.Tasks.Where(t => !t.IsHeading).Select(t => t.Values).ToList(),
        };

        public static float TickWidth(SidePanel p) => p.S(32);
        /// <summary>Too narrow even for the condition (the docked phone): the code word and its time are left.</summary>
        internal static bool Tiny(SidePanel p, float width) => width < p.S(300);

        int Find(Func<string, bool> name) => Names.FindIndex(n => name(n));
        int Condition => Find(n => n.Equals("Condition", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The columns drawn in this width, as places in Names. A narrow panel keeps the code word, the condition and
        /// the NLT time; the rest are read by opening the row.
        /// </summary>
        public List<int> Shown(SidePanel p, float width)
        {
            if (width >= p.S(500)) return Enumerable.Range(0, Names.Count).ToList();
            int code = Find(n => n == "Code word"), condition = Condition >= 0 ? Condition : 1;
            var keep = new List<int> { code >= 0 ? code : 0 };
            if (!Tiny(p, width) || code < 0) keep.Add(condition);
            keep.Add(Find(n => n.IndexOf("NLT", StringComparison.OrdinalIgnoreCase) >= 0));
            return keep.Where(i => i >= 0).Distinct().OrderBy(i => i).ToList();
        }

        internal static float FontSize(SidePanel p, float width) => width >= p.S(600) ? 13 : 11;
        internal static Font Font(SidePanel p, float px, FontStyle style = FontStyle.Regular) => new Font("Segoe UI", p.S(px), style, GraphicsUnit.Pixel);

        /// <summary>
        /// Each column shown gets the width of its longest text. With room over, all grow alike; short of room, the widest
        /// are narrowed to a common limit and their text wraps.
        /// </summary>
        public float[] Widths(Graphics g, SidePanel p, float width)
        {
            float room = width - (Tick ? TickWidth(p) : 0);
            if (_for == room) return _widths;
            float px = FontSize(p, width), pad = p.S(10);
            _shown = Shown(p, width);
            var want = new float[_shown.Count];
            using (var f = Font(p, px)) using (var bold = Font(p, px, FontStyle.Bold))
                for (int i = 0; i < want.Length; i++)
                {
                    // A column name may wrap between its words.
                    int c = _shown[i];
                    want[i] = Names[c].Split(' ').Max(w => g.MeasureString(w, bold).Width) + pad;
                    foreach (var r in _rows)
                        if (c < r.Count) want[i] = Math.Max(want[i], g.MeasureString(r[c].Trim(), f).Width + pad);
                }
            float total = want.Sum();
            if (total <= room) _widths = want.Select(w => w * room / total).ToArray();
            else
            {
                float low = 0, high = room;
                for (int n = 0; n < 30; n++) { float mid = (low + high) / 2; if (want.Sum(w => Math.Min(w, mid)) > room) high = mid; else low = mid; }
                _widths = want.Select(w => Math.Min(w, low)).ToArray();
            }
            _for = room;
            return _widths;
        }

        internal static void CellBox(Graphics g, SidePanel p, RectangleF r, Color fill)
        {
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, r);
            using (var pen = new Pen(Color.FromArgb(92, 98, 108), p.S(1))) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }

        internal static void Centred(Graphics g, string text, Font f, Brush b, RectangleF r)
        {
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, f, b, r, fmt);
        }
    }

    /// <summary>The column names. "Code word" and "Condition" share one heading, as on the unit's tables.</summary>
    public class ExHeaderItem : PanelItem
    {
        public ExTable Table;
        public override float BottomGap(SidePanel p) => 0;

        // From and To are places among the columns shown.
        List<(string Name, int From, int To)> Heads(List<int> shown)
        {
            var heads = new List<(string, int, int)>();
            for (int i = 0; i < shown.Count; i++)
                if (Table.Names[shown[i]] == "Code word" && i + 1 < shown.Count && Table.Names[shown[i + 1]].Equals("Condition", StringComparison.OrdinalIgnoreCase))
                { heads.Add((Table.Names[shown[i + 1]], i, i + 1)); i++; }
                else heads.Add((Table.Names[shown[i]], i, i));
            return heads;
        }

        public override float Measure(Graphics g, SidePanel p, float width)
        {
            var w = Table.Widths(g, p, width);
            using (var f = ExTable.Font(p, ExTable.FontSize(p, width), FontStyle.Bold))
                return Math.Max(p.S(24), Heads(Table.Shown(p, width)).Max(h => g.MeasureString(h.Name, f, (int)w.Skip(h.From).Take(h.To - h.From + 1).Sum()).Height) + p.S(6));
        }

        public override void Draw(Graphics g, SidePanel p)
        {
            var w = Table.Widths(g, p, Rect.Width);
            float x = Rect.X;
            var head = SidePanel.HeaderBg;
            if (Table.Tick) { ExTable.CellBox(g, p, new RectangleF(x, Rect.Y, ExTable.TickWidth(p), Rect.Height), head); x += ExTable.TickWidth(p); }
            using (var f = ExTable.Font(p, ExTable.FontSize(p, Rect.Width), FontStyle.Bold))
                foreach (var h in Heads(Table.Shown(p, Rect.Width)))
                {
                    var cell = new RectangleF(x, Rect.Y, w.Skip(h.From).Take(h.To - h.From + 1).Sum(), Rect.Height);
                    ExTable.CellBox(g, p, cell, head);
                    ExTable.Centred(g, h.Name, f, Brushes.White, cell);
                    x += cell.Width;
                }
        }
    }

    /// <summary>A heading row across the whole table.</summary>
    public class ExBandItem : PanelItem
    {
        public string Text;
        public override float BottomGap(SidePanel p) => 0;
        public override float Measure(Graphics g, SidePanel p, float width)
        { using (var f = ExTable.Font(p, 12, FontStyle.Bold)) return g.MeasureString(Text, f, (int)width).Height + p.S(6); }
        public override void Draw(Graphics g, SidePanel p)
        {
            ExTable.CellBox(g, p, Rect, Color.FromArgb(52, 57, 66));
            using (var f = ExTable.Font(p, 12, FontStyle.Bold)) ExTable.Centred(g, Text, f, Brushes.White, Rect);
        }
    }

    /// <summary>One row of the table. Who ticked it and any note stand under the condition.</summary>
    public class ExRowItem : ExTaskItem
    {
        public ExTable Table;
        public List<string> Cells;
        public override float BottomGap(SidePanel p) => 0;

        /// <summary>The place among the columns shown that the small print goes in; -1 where there is no room for it.</summary>
        int NoteColumn(SidePanel p, float width, List<int> shown)
        {
            if (ExTable.Tiny(p, width)) return -1;   // green and red say it
            int i = shown.FindIndex(c => Table.Names[c].Equals("Condition", StringComparison.OrdinalIgnoreCase));
            return i >= 0 ? i : Math.Min(1, shown.Count - 1);
        }

        string Cell(int i) => i < Cells.Count ? Cells[i].Trim() : "";

        public override float Measure(Graphics g, SidePanel p, float width)
        {
            var w = Table.Widths(g, p, width);
            var shown = Table.Shown(p, width);
            int note = NoteColumn(p, width, shown);
            float px = ExTable.FontSize(p, width), h = p.S(30);
            using (var f = ExTable.Font(p, px)) using (var fs = ExTable.Font(p, 10.5f))
                for (int i = 0; i < w.Length; i++)
                {
                    float th = g.MeasureString(Cell(shown[i]), f, (int)w[i]).Height;
                    if (i == note && Sub.Length > 0) th += g.MeasureString(Sub, fs, (int)w[i]).Height;
                    h = Math.Max(h, th + p.S(8));
                }
            return h;
        }

        public override void Draw(Graphics g, SidePanel p)
        {
            var w = Table.Widths(g, p, Rect.Width);
            var shown = Table.Shown(p, Rect.Width);
            int note = NoteColumn(p, Rect.Width, shown);
            var fill = Done ? SidePanel.AccentBg : Late ? Color.FromArgb(95, 32, 36) : SidePanel.TileBg;
            float x = Rect.X;
            Box = RectangleF.Empty;
            if (Table.Tick)
            {
                var cell = new RectangleF(x, Rect.Y, ExTable.TickWidth(p), Rect.Height);
                ExTable.CellBox(g, p, cell, fill);
                float bs = p.S(18);
                Box = new RectangleF(cell.X + (cell.Width - bs) / 2, cell.Y + (cell.Height - bs) / 2, bs, bs);
                using (var pen = new Pen(Done ? SidePanel.Accent : Color.FromArgb(150, 156, 166), p.S(1.5f))) g.DrawRectangle(pen, Box.X, Box.Y, Box.Width, Box.Height);
                if (Done)
                    using (var pen = new Pen(Color.White, p.S(2.6f)))
                        g.DrawLines(pen, new[] { new PointF(Box.X + bs * 0.2f, Box.Y + bs * 0.52f), new PointF(Box.X + bs * 0.42f, Box.Y + bs * 0.75f), new PointF(Box.X + bs * 0.82f, Box.Y + bs * 0.25f) });
                x += cell.Width;
            }
            float px = ExTable.FontSize(p, Rect.Width);
            using (var f = ExTable.Font(p, px)) using (var fs = ExTable.Font(p, 10.5f))
            using (var grey = new SolidBrush(Color.FromArgb(175, 190, 180)))
                for (int i = 0; i < w.Length; i++)
                {
                    var cell = new RectangleF(x, Rect.Y, w[i], Rect.Height);
                    ExTable.CellBox(g, p, cell, fill);
                    if (i == note && Sub.Length > 0)
                    {
                        float th = g.MeasureString(Cell(shown[i]), f, (int)w[i]).Height, sh = g.MeasureString(Sub, fs, (int)w[i]).Height;
                        float y = cell.Y + (cell.Height - th - sh) / 2;
                        ExTable.Centred(g, Cell(shown[i]), f, Brushes.White, new RectangleF(cell.X, y, cell.Width, th));
                        ExTable.Centred(g, Sub, fs, grey, new RectangleF(cell.X, y + th, cell.Width, sh));
                    }
                    else ExTable.Centred(g, Cell(shown[i]), f, Brushes.White, cell);
                    x += cell.Width;
                }
        }

        public override Action Click(Point pt, SidePanel p) => Table.Tick && pt.X < Rect.X + ExTable.TickWidth(p) ? Tick ?? Open : Open;
    }
}
