using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ArmaTakMap
{
    // Which tools the top bar shows, and the unread badge.
    public partial class MapView
    {
        /// <summary>Every tool, pinned or not (MainForm).</summary>
        public List<ToolDef> AllTools = new List<ToolDef>();

        static readonly string[] BarFirst = { "emergency", "chat", "marker", "contacts", "basemap", "rangebearing", "shapes" };
        static readonly string[] BarLast = { "mgrsgrid", "fit", "labels", "trails", "network" };

        static int BarRank(string id)
        {
            int i = Array.IndexOf(BarFirst, id);
            if (i >= 0) return i;
            i = Array.IndexOf(BarLast, id);
            return i >= 0 ? 200 + i : 100;
        }

        /// <summary>The tools a bar this wide shows, left to right: the pinned ones that matter most, in the player's order.
        /// The clear docked map has only what is needed right now.</summary>
        List<ToolDef> BarTools(int width)
        {
            if (CleanDocked) return AllTools.Where(NeededNow).ToList();
            var keep = new HashSet<ToolDef>(TopTools.OrderBy(t => BarRank(t.Id)).Take(BarRoom(width)));
            return TopTools.Where(keep.Contains).ToList();
        }

        /// <summary>Emergency while an alert is in progress, and the tool that a tap on the map belongs to (to cancel it).</summary>
        bool NeededNow(ToolDef t)
        {
            if (t.Id == "emergency") return AlertBanners.Count > 0 || AlertMarks.Count > 0;
            bool pointing = PlaceAt != null && PlaceAt == PointerTool;
            if (t.Id == "pointer") return pointing || (t.IsActive?.Invoke() ?? false);
            if (t.Id != "marker" && t.Id != "shapes" && t.Id != "measure") return false;
            return !pointing && (PlaceAt != null || Drawing != null) && (t.IsActive?.Invoke() ?? false);
        }

        /// <summary>The pinned tools the top bar shows while the side panel is open; the menu lists the others.</summary>
        public List<string> ToolsOnBarBesidePanel() => BarTools(Math.Max(1, Width - OpenSideWidth)).Select(t => t.Id).ToList();

        void DrawBadge(Graphics g, RectangleF on, int count)
        {
            if (count <= 0) return;
            using (var f = new Font("Segoe UI", B(11), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                string txt = count > 99 ? "99+" : count.ToString();
                var bs = g.MeasureString(txt, f);
                float bw = Math.Max(B(18), bs.Width + B(6));
                var br = new RectangleF(on.Right - bw + B(4), on.Y - B(2), bw, B(18));
                using (var path = RoundRect(br, B(9))) using (var bb = new SolidBrush(Color.FromArgb(220, 40, 40))) g.FillPath(bb, path);
                g.DrawString(txt, f, Brushes.White, br.X + (bw - bs.Width) / 2, br.Y + (br.Height - bs.Height) / 2);
            }
        }

        /// <summary>Unread chat shows on the menu button while the Chat tool is not on the bar.</summary>
        public int MenuBadge { get; private set; }

        void DrawMenuBadge(Graphics g, RectangleF menu, List<ToolDef> shown)
        {
            var chat = AllTools.FirstOrDefault(t => t.Id == "chat");
            MenuBadge = chat == null || shown.Contains(chat) ? 0 : chat.Badge?.Invoke() ?? 0;
            DrawBadge(g, menu, MenuBadge);
        }
    }
}
