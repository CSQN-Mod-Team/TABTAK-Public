using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>v0.9.51: inside the Field Tablet's own windows. Stand-ins say what the tablet's window looks like.</summary>
static partial class Program
{
    /// <summary>
    /// The tablet passes typing on only when it sees a text box where the player clicked. It looks at the pixels in a
    /// narrow strip there: TABTAK's box fill with TABTAK's grey or green outline above and below. This is that rule,
    /// written from what the tablet accepts, so a change of colours or sizes here can't silently end typing in the tablet.
    /// </summary>
    static bool TabletSeesField(Bitmap b, Point at, float scale)
    {
        int reach = (int)Math.Ceiling(124 * Math.Max(1, scale));
        var strip = Rectangle.Intersect(new Rectangle(Point.Empty, b.Size), new Rectangle(at.X - 7, at.Y - reach, 15, reach * 2 + 1));
        if (!strip.Contains(at) || strip.Width < 7) return false;
        int Count(int y, Func<Color, bool> is_) => Enumerable.Range(strip.X, strip.Width).Count(x => is_(b.GetPixel(x, y)));
        bool Line(int y) => Count(y, c => c.R >= 33 && c.R <= 62 && c.G >= c.R + 2 && c.G <= c.R + 6 && c.B >= c.G + 3 && c.B <= c.G + 9
            || c.R >= 20 && c.R <= 43 && c.G >= 95 && c.G <= 202 && c.B >= 30 && c.B <= 72 && c.G > 2 * c.B) >= Math.Max(3, strip.Width / 3);
        bool Fill(int y) => Count(y, c => c.R == 14 && c.G == 16 && c.B == 18) >= strip.Width / 3 + 1;
        int top = at.Y, bottom = at.Y;
        while (top >= strip.Top && !Line(top)) top--;
        while (bottom < strip.Bottom && !Line(bottom)) bottom++;
        if (top < strip.Top || bottom >= strip.Bottom || bottom - top < 7) return false;
        return Enumerable.Range(top + 1, bottom - top - 1).Count(Fill) >= Math.Max(3, (bottom - top) / 5);
    }

    static void TabletHostChecks()
    {
        const string area = "in the tablet";
        var hostWas = DockWatch.HostOf; var titleWas = TabletHost.TitleOf; var guardWas = TabletHost.Guarded; var boundsWas = TabletHost.BoundsOf; var gameAreaWas = TabletHost.GameAreaOf;
        var gameWas = MapView.GameHasFocus; var sizeWas = Form.ClientSize; var openWas = Docs.Open; double recheckWas = DockWatch.RecheckSeconds;
        var host = new IntPtr(4343);
        string title = "Field Tablet Overlay"; bool guarded = true, game = true;
        var arma = new Rectangle(100, 50, 1920, 1080); var box = Rectangle.Empty;
        string library = Path.Combine(TabletFiles.TabletDir, "Library");
        void Save(string name, string place) => File.WriteAllText(Path.Combine(library, "rbt_" + name + ".state"), Convert.ToBase64String(Encoding.ASCII.GetBytes(place)));
        void Inside(bool on) { DockWatch.HostOf = _ => on ? host : IntPtr.Zero; Pump(900); }
        try
        {
            Call(Form, "ClosePanel"); Pump(100);
            TabletHost.TitleOf = _ => title; TabletHost.Guarded = _ => guarded; TabletHost.BoundsOf = _ => box; TabletHost.GameAreaOf = _ => arma;
            MapView.GameHasFocus = () => game;

            // ---- which window it is
            Check(area, "the overlay, both pop-outs and other programs' windows are told apart by their titles", () =>
            {
                TabletHost.Kind K(string t) { title = t; return TabletHost.KindOf(host); }
                bool ok = K("Field Tablet") == TabletHost.Kind.PopOut && K("Field Tablet S25") == TabletHost.Kind.PopOut && K("Notepad") == TabletHost.Kind.Other && K("Field Tablet Overlay") == TabletHost.Kind.Overlay;
                return ok && TabletHost.KindOf(IntPtr.Zero) == TabletHost.Kind.None;
            });

            // ---- docked or not
            Directory.CreateDirectory(library);
            foreach (var f in Directory.GetFiles(library, "rbt_*overlay_placement*")) File.Delete(f);
            box = new Rectangle(1428, 652, 576, 462);   // 30% of the game, 16 px from its corner
            Check(area, "never moved, the docked cTab tablet at the bottom right is known by its place", () => TabletHost.Docked(host) == true);
            box = new Rectangle(1428, 822, 576, 292);
            Check(area, "so is the docked S25", () => TabletHost.Docked(host) == true);
            box = new Rectangle(400, 200, 1100, 882);
            Check(area, "somewhere else, never saved, its place says nothing (the size decides, as before)", () => TabletHost.Docked(host) == null);
            Save("ctab_overlay_placement", "0.5 0.5 0.4");
            box = new Rectangle(676, 282, 768, 616);
            Check(area, "at the saved open place it is not docked, however small that is", () => TabletHost.Docked(host) == false);
            Save("ctab_overlay_placement_docked", "0 0 0.5");
            box = new Rectangle(100, 50, 960, 770);
            Check(area, "at the saved docked place it is docked, however big that is", () => TabletHost.Docked(host) == true);
            Save("ctab_overlay_placement", "0 0 0.5");
            Check(area, "docked and open in the same place: the size decides", () => TabletHost.Docked(host) == null);
            title = "Field Tablet";
            Check(area, "a pop-out is never docked", () => TabletHost.Docked(host) == false);
            title = "Field Tablet Overlay";
            File.WriteAllText(Path.Combine(library, "rbt_ctab_overlay_placement_docked.state"), "not base64!");
            Check(area, "a layout file that can't be read is ignored", () => TabletHost.Docked(host) == false);
            Save("ctab_overlay_placement_docked", "0 0 0.5"); Save("ctab_overlay_placement", "0.5 0.5 0.4");

            DockWatch.RecheckSeconds = 0.3;
            box = new Rectangle(676, 282, 768, 616); Form.ClientSize = new Size(700, 520); Inside(true); Pump(900);
            bool open = !Map.Docked;
            box = new Rectangle(100, 50, 960, 770); Pump(900);
            Check(area, "opened small it is not docked, and docking without a change of size is noticed", () => open && Map.Docked);
            title = "Field Tablet"; Pump(900);
            Check(area, "a small pop-out doesn't lock the map on yourself", () => !Map.Docked);
            title = "Field Tablet Overlay"; box = new Rectangle(676, 282, 768, 616); Form.ClientSize = sizeWas; Pump(900);

            // ---- the keyboard stays with Arma
            Check(area, "over the game, the keyboard is Arma's while the tablet guards it", () => TabletHost.GameKeepsFocus(Map));
            guarded = false; bool free = !TabletHost.GameKeepsFocus(Map); guarded = true;
            game = false; bool front = !TabletHost.GameKeepsFocus(Map); game = true;
            title = "Field Tablet"; bool pop = !TabletHost.GameKeepsFocus(Map); title = "Field Tablet Overlay";
            Check(area, "not with the tablet's own keyboard, not with another program in front, not in a pop-out", () => free && front && pop);

            ShowPageNow("goto"); Repaint();
            var field = Map.Side.Items.OfType<FieldItem>().First();
            Check(area, "Go to waits for a tap on its box, because typing goes to Arma until then", () => Map.Side.Focused == null);
            Tap(field.Rect); Type("1");
            Check(area, "a tapped box takes the typing the tablet passes on", () => Map.Side.Focused == field && field.Value.EndsWith("1"));
            Tap(new Point(Map.Width / 4, Map.Height / 2));
            Check(area, "a tap on the map ends typing", () => Map.Side.Focused == null);
            ShowPageNow("conv:" + CotWriter.AllChatRooms); Repaint();
            Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("tablet check\r"); Pump(200);
            Check(area, "so does Enter, also after sending a chat message", () => Map.Side.Focused == null && Map.Side.Items.OfType<FieldItem>().First().Value == "");

            // ---- messages
            int notes = Notes.Count;
            Call(Form, "Notify", "The first line.\nThe second line.", "Tablet message"); Pump(600); Repaint();
            Check(area, "a message shows on the map, not in a Windows box, and stays", () => Notes.Count == notes && Map.Popup?.Title == "Tablet message" && Map.PopupRect.Width > 100);
            Tap(Map.PopupButtons[0].Rect);
            Check(area, "OK takes it away", () => Map.Popup == null);
            Form.ClientSize = new Size(520, 400); Pump(900); ShowPageNow("settings"); Repaint();
            Call(Form, "Notify", "It has to be readable here too.", "Small tablet"); Pump(300); Repaint();
            Check(area, "in the small docked tablet the message covers the open panel instead of being cut off", () => Map.PopupRect.Left >= 0 && Map.PopupRect.Right <= Map.Width && Map.PopupRect.Width > 300 * Map.DpiScale);
            Shot("tablet-message");
            Tap(Map.PopupButtons[0].Rect);
            Check(area, "its OK works there, and the page under it stays", () => Map.Popup == null && Page == "settings" && Map.Side.Open);
            Form.ClientSize = sizeWas; Pump(900);

            // ---- woken by a second start
            Call(Form, "BringToFront2");
            Check(area, "started again while in the tablet, it says where it is and stays behind Arma", () => (Map.Toast ?? "").Contains("in the tablet"));
            Map.Toast = null;

            // ---- My Files
            Directory.CreateDirectory(TabletFiles.Desktop); Directory.CreateDirectory(Path.Combine(TabletFiles.Root, "Maps"));
            foreach (var f in Directory.GetFiles(TabletFiles.Root, "*", SearchOption.AllDirectories)) File.Delete(f);
            ShowPageNow("packages"); Repaint();
            Check(area, "with nothing in My Files the page is as before", () => !Map.Side.Items.OfType<HeadingItem>().Any(h => h.Text.Contains("My Files")));
            File.WriteAllText(Path.Combine(TabletFiles.Desktop, "patrol.kml"), "<kml xmlns=\"http://www.opengis.net/kml/2.2\"><Document><name>Patrol</name><Placemark><name>Start</name><Point><coordinates>25.2,39.85</coordinates></Point></Placemark></Document></kml>");
            File.WriteAllText(Path.Combine(TabletFiles.Root, "Maps", "gate_Sat.xml"), "<customMapSource><name>Gate Sat</name><url>http://127.0.0.1:1/{$z}/{$x}/{$y}.png</url></customMapSource>");
            foreach (var f in new[] { "screenshot.png", "notes.txt", "heights.asc" }) File.WriteAllText(Path.Combine(TabletFiles.Root, f), "x");
            ShowPageNow("packages"); Repaint();
            List<string> Buttons_() => Map.Side.Items.OfType<ButtonItem>().Select(b => b.Text).ToList();
            Check(area, "Data packages lists the packages in the tablet's My Files, not its maps, pictures or notes", () => Buttons_().Contains("Desktop/patrol.kml") && !Buttons_().Any(t => t.Contains("gate_Sat") || t.Contains("screenshot") || t.Contains("notes") || t.Contains("heights")));
            Shot("tablet-files");
            Tap(PanelButton("Desktop/patrol.kml").Rect); Pump(300);
            Check(area, "a tap on one asks how to open it, like any import", () => Page == "import-choice" && PanelButton("Open locally") != null);
            Tap(PanelButton("Cancel").Rect); Pump(300);
            ShowPageNow("mapsadvanced"); Repaint();
            Check(area, "Maps > Advanced lists the maps and heights there, not a picture without a world file", () => Buttons_().Contains("Maps/gate_Sat.xml") && Buttons_().Contains("heights.asc") && !Buttons_().Any(t => t.Contains("screenshot") || t.Contains("patrol")));
            string imagery = Cfg.Imagery;
            Tap(PanelButton("Maps/gate_Sat.xml").Rect); Pump(300);
            string kept = Path.Combine(Settings.UserDir, "mapsources", "gate_Sat.xml");
            Check(area, "a tap on a map source there adds it and puts it up", () => File.Exists(kept) && Cfg.Imagery == kept);
            Call(Form, "TakeMapDown"); File.Delete(kept); Cfg.Imagery = imagery;

            // ---- the manual
            var opened = new List<string>(); Docs.Open = f => opened.Add(f);
            Call(Form, "OpenDoc", true); Pump(200);
            string pdf = Path.Combine(TabletFiles.Desktop, Docs.ManualName(Settings.AppVersion));
            Check(area, "the manual goes on the tablet's desktop, and nothing opens behind Arma", () => opened.Count == 0 && File.Exists(pdf) && File.ReadAllBytes(pdf).Take(4).SequenceEqual(Encoding.ASCII.GetBytes("%PDF")));
            title = "Field Tablet"; Call(Form, "OpenDoc", true); Pump(200);
            Check(area, "in a pop-out it opens in the PDF reader", () => opened.Count == 1);
            title = "Field Tablet Overlay";

            // ---- the tablet recognises every text box
            var pages = new[] { "goto", "network", "bearings", "takserver", "bugreport", "settings", "set-ports", "set-map", "set-tablet", "symbols", "manualpos", "medevac", "nineline", "group-edit", "conv:" + CotWriter.AllChatRooms };
            int boxes = 0, seenPages = 0; var missed = new List<string>(); var wrong = new List<string>();
            void Look(string page)
            {
                for (int i = 0; ; i++)
                {
                    Repaint();
                    var all = Map.Side.Items.OfType<FieldItem>().ToList();
                    if (i >= all.Count) break;
                    var f = all[i];
                    if (Map.Side.PinFrom < 0 && (f.Rect.Top < 80 || f.Rect.Bottom > Map.Height - 80)) { Map.Side.Scroll += f.Rect.Top - Map.Height / 2; Repaint(); }
                    if (f.Rect.Bottom > Map.Height || f.Rect.Top < 0) continue;
                    boxes++;
                    foreach (bool on in new[] { false, true })
                    {
                        Map.Side.Focused = on ? f : null;
                        using (var pic = Capture("tablet-field"))
                        {
                            float w = f.Rect.Width * f.WidthFraction, s = Map.DpiScale;
                            foreach (float x in new[] { f.Rect.X + 12 * s, f.Rect.X + w / 2, f.Rect.X + w - 12 * s })
                                foreach (float y in new[] { f.Rect.Y + 5 * s, f.Rect.Y + f.Rect.Height / 2, f.Rect.Bottom - 5 * s })
                                    if (!TabletSeesField(pic, new Point((int)x, (int)y), s)) missed.Add($"{page} box {i + 1}{(on ? " active" : "")} at {x - f.Rect.X:0},{y - f.Rect.Y:0}");
                        }
                    }
                    Map.Side.Focused = null;
                }
            }
            foreach (var page in pages)
            {
                try { ShowPageNow(page); } catch { continue; }
                Repaint();
                if (!Map.Side.Items.OfType<FieldItem>().Any()) continue;
                seenPages++; Look(page);
                using (var pic = Capture("tablet-field"))
                    foreach (var b in Map.Side.Items.Where(i => i is ButtonItem || i is CheckItem || i is HeadingItem).Where(i => i.Rect.Top > 60 && i.Rect.Bottom < Map.Height - 10))
                        if (TabletSeesField(pic, new Point((int)(b.Rect.X + b.Rect.Width / 2), (int)(b.Rect.Y + b.Rect.Height / 2)), Map.DpiScale)) wrong.Add(page + " " + b.GetType().Name);
            }
            Check(area, $"the tablet sees a text box wherever one is tapped, active or not ({boxes} boxes on {seenPages} pages)" + (missed.Count > 0 ? ": missed " + string.Join("; ", missed.Take(5)) : ""), () => boxes >= 15 && seenPages >= 6 && missed.Count == 0);
            Check(area, "and none on buttons, check boxes or headings" + (wrong.Count > 0 ? ": " + string.Join("; ", wrong.Take(5)) : ""), () => wrong.Count == 0);
            Call(Form, "ClosePanel"); Pump(200);
            using (var pic = Capture("tablet-field"))
                Check(area, "nor on the map", () => !Enumerable.Range(1, 15).SelectMany(x => Enumerable.Range(1, 9).Select(y => new Point(pic.Width * x / 16, pic.Height * y / 10))).Any(p => TabletSeesField(pic, p, Map.DpiScale)));
            File.Delete(Path.Combine(Out, "tablet-field.png"));

            // ---- on the desktop nothing changed
            Inside(false);
            Call(Form, "Notify", "On the desktop.", "Desktop message");
            Check(area, "on the desktop a message is a Windows box as before", () => Map.Popup == null && Notes.Last().StartsWith("Desktop message"));
        }
        finally
        {
            DockWatch.HostOf = hostWas; TabletHost.TitleOf = titleWas; TabletHost.Guarded = guardWas; TabletHost.BoundsOf = boundsWas; TabletHost.GameAreaOf = gameAreaWas;
            MapView.GameHasFocus = gameWas; Docs.Open = openWas; DockWatch.RecheckSeconds = recheckWas;
            if (Directory.Exists(TabletFiles.Root)) Directory.Delete(TabletFiles.Root, true);
            if (Directory.Exists(library)) Directory.Delete(library, true);
            Form.ClientSize = sizeWas; Call(Form, "ClosePanel"); Pump(1200); Map.FollowSelf = false; Map.HidePointer(); Repaint();
        }
    }
}
