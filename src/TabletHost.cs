using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.51: what TABTAK can tell about the Rabbit Field Tablet window it sits in. Everything here only looks:
    /// nothing of the tablet's is changed. What a tablet doesn't say leaves TABTAK working as it did before.
    /// </summary>
    public static class TabletHost
    {
        /// <summary>Overlay: over the game. PopOut: a window of its own. Other: another program's window, or a tablet we don't know.</summary>
        public enum Kind { None, Overlay, PopOut, Other }

        /// <summary>The tablet puts this on its overlay while Arma must keep the keyboard, and passes typing on itself.</summary>
        const string GuardProperty = "Rabbit.FieldTablet.ProtectNativeFocus.1";

        // The release checks swap these for stand-ins.
        public static Func<IntPtr, string> TitleOf = h => { var s = new StringBuilder(64); GetWindowText(h, s, s.Capacity); return s.ToString(); };
        public static Func<IntPtr, bool> Guarded = h => GetProp(h, GuardProperty) != IntPtr.Zero;
        public static Func<IntPtr, Rectangle> BoundsOf = h => GetWindowRect(h, out RECT r) ? Rectangle.FromLTRB(r.L, r.T, r.R, r.B) : Rectangle.Empty;
        /// <summary>The game's picture on the screen: the overlay belongs to Arma's window.</summary>
        public static Func<IntPtr, Rectangle> GameAreaOf = h =>
        {
            var game = GetWindow(h, 4 /* GW_OWNER */);
            var at = Point.Empty;
            return game != IntPtr.Zero && GetClientRect(game, out RECT r) && ClientToScreen(game, ref at) ? new Rectangle(at, new Size(r.R, r.B)) : Rectangle.Empty;
        };

        public static Kind KindOf(IntPtr host)
        {
            if (host == IntPtr.Zero) return Kind.None;
            string title;
            try { title = TitleOf(host) ?? ""; } catch { return Kind.Other; }
            return title == "Field Tablet Overlay" ? Kind.Overlay : title == "Field Tablet" || title == "Field Tablet S25" ? Kind.PopOut : Kind.Other;
        }

        /// <summary>The tablet a window of ours sits in.</summary>
        public static Kind Around(Control c) => c.IsHandleCreated ? KindOf(DockWatch.HostOf(c.Handle)) : Kind.None;

        /// <summary>Arma has the keyboard and the tablet wants it to stay there: a click must not take it.</summary>
        public static bool GameKeepsFocus(Control c)
        {
            try
            {
                if (!c.IsHandleCreated) return false;
                var host = DockWatch.HostOf(c.Handle);
                return KindOf(host) == Kind.Overlay && Guarded(host) && MapView.GameHasFocus();
            }
            catch { return false; }
        }

        // ---------- docked or not ----------

        /// <summary>The overlay has the shape of the R25 phone, not of the tablet.</summary>
        static bool PhoneShaped(Rectangle box) => box.Width > box.Height * 1.6;

        /// <summary>Whether the tablet around the window is the R25 phone. Null when it can't be told.</summary>
        public static bool? Phone(IntPtr host)
        {
            try
            {
                if (KindOf(host) != Kind.Overlay) return null;
                var box = BoundsOf(host);
                return box.Width < 50 || box.Height < 50 ? (bool?)null : PhoneShaped(box);
            }
            catch { return null; }
        }

        /// <summary>Whether the overlay is where the tablet docks. A pop-out is never docked. Null when it can't be told.</summary>
        public static bool? Docked(IntPtr host)
        {
            try
            {
                var kind = KindOf(host);
                if (kind == Kind.PopOut) return false;
                if (kind != Kind.Overlay) return null;
                Rectangle game = GameAreaOf(host), box = BoundsOf(host);
                if (game.Width < 100 || game.Height < 100 || box.Width < 50 || box.Height < 50) return null;
                bool phone = PhoneShaped(box);
                string record = phone ? "s25_overlay_placement" : "ctab_overlay_placement";
                bool docked = Near(box, DockedPlace(game, phone, ReadPlace(record + "_docked")), game);
                var full = ReadPlace(record);
                bool open = full != null && Near(box, Place(game, phone, full), game);
                return docked == open ? (bool?)null : docked;
            }
            catch { return null; }
        }

        static bool Near(Rectangle a, Rectangle b, Rectangle game)
        {
            int slack = Math.Max(6, game.Width / 100);
            return Math.Abs(a.Left - b.Left) <= slack && Math.Abs(a.Top - b.Top) <= slack && Math.Abs(a.Right - b.Right) <= slack && Math.Abs(a.Bottom - b.Bottom) <= slack;
        }

        /// <summary>The tablet keeps its shape and is never narrower than its smallest width, if that fits.</summary>
        static Size Fit(double width, Rectangle game, bool phone)
        {
            double aspect = phone ? 2432.0 / 1232 : 1696.0 / 1360;
            double most = Math.Min(game.Width, Math.Floor(game.Height * aspect));
            double w = Math.Max(Math.Min(phone ? 480 : 320, most), Math.Min(most, Math.Round(width)));
            return new Size((int)w, (int)Math.Round(w / aspect));
        }

        /// <summary>place: how far along the free space it sits, across and down, and its width as a share of the game's.</summary>
        public static Rectangle Place(Rectangle game, bool phone, double[] place)
        {
            var size = Fit(game.Width * place[2], game, phone);
            return new Rectangle(game.X + (int)Math.Round((game.Width - size.Width) * place[0]), game.Y + (int)Math.Round((game.Height - size.Height) * place[1]), size.Width, size.Height);
        }

        /// <summary>Where the docked tablet sits: as saved, else at the bottom right, 30% of the game wide.</summary>
        public static Rectangle DockedPlace(Rectangle game, bool phone, double[] saved)
        {
            if (saved != null) return Place(game, phone, saved);
            var size = Fit(game.Width * 0.3, game, phone);
            int margin = Math.Min(16, Math.Max(0, Math.Min(game.Width - size.Width, game.Height - size.Height)));
            return new Rectangle(game.Right - size.Width - margin, game.Bottom - size.Height - margin, size.Width, size.Height);
        }

        /// <summary>A layout the player saved in the tablet, or null.</summary>
        static double[] ReadPlace(string name)
        {
            try
            {
                string f = Path.Combine(TabletFiles.TabletDir, "Library", "rbt_" + name + ".state");
                if (!File.Exists(f) || new FileInfo(f).Length > 1024) return null;
                var parts = Encoding.ASCII.GetString(Convert.FromBase64String(File.ReadAllText(f).Trim())).Split(' ');
                var v = new double[3];
                if (parts.Length != 3) return null;
                for (int i = 0; i < 3; i++)
                    if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !(v[i] >= 0 && v[i] <= 1)) return null;
                return v[2] > 0 ? v : null;
            }
            catch { return null; }
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string name);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    }

    /// <summary>v0.9.51: the tablet's own My Files, so that files can be opened without a Windows file window.</summary>
    public static class TabletFiles
    {
        public static string TabletDir => Path.Combine(Settings.LocalAppData, "Rabbit Field Tablet");
        public static string Root => Path.Combine(TabletDir, "Files");
        /// <summary>The tablet's desktop. It shows the files in it, and opens PDFs in its own viewer.</summary>
        public static string Desktop => Path.Combine(Root, "Desktop");

        const int MaxFolders = 200, MaxDepth = 4;

        /// <summary>The files wanted, newest first, with their name in My Files. Links to elsewhere are not followed.</summary>
        public static List<(string Path, string Name)> List(Func<string, bool> want, int max = 12)
        {
            var found = new List<FileInfo>();
            var todo = new Queue<(DirectoryInfo Dir, int Depth)>();
            var root = new DirectoryInfo(Root);
            if (root.Exists && !IsLink(root)) todo.Enqueue((root, 0));
            for (int n = 0; todo.Count > 0 && n < MaxFolders; n++)
            {
                var (dir, depth) = todo.Dequeue();
                try
                {
                    foreach (var f in dir.GetFiles()) if (!IsLink(f) && (f.Attributes & FileAttributes.Hidden) == 0 && want(f.FullName)) found.Add(f);
                    if (depth < MaxDepth) foreach (var d in dir.GetDirectories()) if (!IsLink(d)) todo.Enqueue((d, depth + 1));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return found.OrderByDescending(f => f.LastWriteTimeUtc).Take(max)
                .Select(f => (f.FullName, f.FullName.Substring(root.FullName.Length + 1).Replace('\\', '/'))).ToList();
        }

        static bool IsLink(FileSystemInfo f) => (f.Attributes & FileAttributes.ReparsePoint) != 0;
        static string Ext(string f) => Path.GetExtension(f).ToLowerInvariant();

        /// <summary>A data package, an overlay, a CoT file or a plugin's zip.</summary>
        public static bool IsPackage(string f) => new[] { ".zip", ".dpk", ".kml", ".kmz", ".cot" }.Contains(Ext(f)) || Ext(f) == ".xml" && !IsMapSource(f);

        /// <summary>A map TABTAK can open. Pictures only with their world file, or every screenshot would be listed.</summary>
        public static bool IsMap(string f)
        {
            switch (Ext(f))
            {
                case ".mbtiles": case ".tif": case ".tiff": return true;
                case ".xml": return IsMapSource(f);
                case ".png": case ".jpg": case ".jpeg":
                    try { return GeoRef.FindSidecar(f, 1, 1) != null; } catch { return false; }
                default: return false;
            }
        }

        public static bool IsElevation(string f) => new[] { ".dt0", ".dt1", ".dt2", ".asc" }.Contains(Ext(f));

        public static bool IsMapSource(string f)
        {
            if (Ext(f) != ".xml") return false;
            try
            {
                using (var r = new StreamReader(f))
                {
                    var head = new char[4096];
                    return new string(head, 0, r.ReadBlock(head, 0, head.Length)).Contains("<customMapSource");
                }
            }
            catch { return false; }
        }

        /// <summary>Puts a copy of a document on the tablet's desktop and returns its name there.</summary>
        public static string PutOnDesktop(string file)
        {
            Directory.CreateDirectory(Desktop);
            string name = Path.GetFileName(file), to = Path.Combine(Desktop, name);
            if (!File.Exists(to) || new FileInfo(to).Length != new FileInfo(file).Length) File.Copy(file, to, true);
            return name;
        }
    }
}
