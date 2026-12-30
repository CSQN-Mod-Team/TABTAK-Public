using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>The tap menu: the ring round a tapped item, the row on a small map, and the list where items lie on each other.</summary>
static partial class Program
{
    static void TapMenuChecks()
    {
        const string area = "tap menu";
        // Away from where the other checks leave their drawings: on top of one, a tap brings the list.
        const double lat = 39.9300, lon = 25.3200;

        Check(area, "a new settings file has the tap menu", () =>
        {
            string ini = Path.Combine(Out, "tapmenu-new.ini"); File.WriteAllText(ini, "");
            return new Settings().TapOpens == "menu" && Settings.LoadFrom(ini).TapOpens == "menu";
        });

        Call(Form, "ClosePanel"); Pump(100);
        var hostWas = DockWatch.HostOf; var sizeWas = Form.ClientSize; var minWas = Form.MinimumSize;
        string tapWas = Cfg.TapOpens; bool followWas = Map.FollowSelf, cleanWas = Cfg.DockedClean, dockFollowWas = Cfg.DockedFollow;
        double zoomWas = Map.View.Zoom, latWas = Map.View.CenterLat, lonWas = Map.View.CenterLon;
        var made = new List<string>();
        var host = new IntPtr(4747);

        void Me() { Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat, lon, "Viper 1-1", "<track course=\"72\" speed=\"3\"/>")); WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lat - lat) < 1e-6); Repaint(); }
        void Resize(int w, int h) { Form.ClientSize = new Size(w, h); Pump(1200); Repaint(); }
        Point At(string uid) { Repaint(); var e = Get(uid).Event; var p = Map.View.ToScreen(e.Lat, e.Lon); return new Point((int)Math.Round(p.X), (int)Math.Round(p.Y)); }
        void Put(string uid, int x, int y, string type, string call, string detail = "")
        {
            Map.View.FromScreen(x, y, out double la, out double lo);
            string xml = Ev(uid, type, la, lo, call, detail);
            // A player is someone with a chat endpoint.
            if (detail.Contains("__group")) xml = xml.Replace("<contact callsign=\"" + call + "\"/>", "<contact callsign=\"" + call + "\" endpoint=\"*:-1:stcp\"/>");
            Send(Cfg.TeamPort, xml);
            made.Add(uid);
            WaitFor(() => Get(uid) != null && Math.Abs(Get(uid).Event.Lat - la) < 2e-6 && Math.Abs(Get(uid).Event.Lon - lo) < 2e-6); Repaint();
        }
        string[] Names() => Map.TapSlots.Select(s => s.Slot.Name).ToArray();
        string Said() => string.Join(", ", Names());
        RectangleF Slot(string name) => Map.TapSlots.First(s => s.Slot.Name == name).Rect;
        RectangleF MapArea() => new RectangleF(0, 0, Map.Width - Map.SideWidth, Map.Height);
        bool Inside() => Map.TapSlots.Count > 0 && Map.TapSlots.All(s => MapArea().Contains(s.Rect)) && MapArea().Contains(Map.TapPillRect);
        bool OffButtons() => !Buttons().Where(b => b.Key != "goto").Select(b => b.Value).ToList().Any(b => Map.TapSlots.Any(s => s.Rect.IntersectsWith(b)) || Map.TapPillRect.IntersectsWith(b));
        bool Apart() => !Map.TapSlots.Any(a => Map.TapSlots.Any(b => a.Slot != b.Slot && a.Rect.IntersectsWith(b.Rect)));
        void Open(string uid) { Call(Form, "ClosePanel"); Pump(100); Map.CloseTapMenu(); Tap(At(uid)); }
        void Choose(string name) { Tap(Slot(name)); Pump(200); Repaint(); }
        void Key(Keys k) { typeof(Control).GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Map, new object[] { new KeyEventArgs(k) }); Repaint(); }

        try
        {
            Form.MinimumSize = Size.Empty;
            Cfg.TapOpens = "menu"; Cfg.DockedClean = true; Cfg.DockedFollow = true;
            foreach (var c in ((System.Collections.IDictionary)Field(Store.Chat, "_unread")).Keys.Cast<string>().ToList()) Store.Chat.MarkRead(c);
            Resize(1282, 575);
            Map.Toast = null;
            Me(); Map.FollowSelf = false; Map.View.Zoom = 15; Map.CenterOn(lat, lon); Repaint();
            int w = Map.Width, h = Map.Height;
            Put("TAP-H", w / 2 - 250, h / 2 - 30, "a-h-G-E-V-A-T", "T-72");

            // ---------- the ring ----------
            Tap(At("TAP-H"));
            Check(area, "a tap on an item opens the ring, not its details", () => Map.TapUid == "TAP-H" && !Map.TapRow && Page == null && !Map.Side.Open);
            Check(area, "a hostile has Details, Navigate to, 9-line, Measure and Centre (" + Said() + ")",
                () => Names().SequenceEqual(new[] { "Details", "Navigate to", "9-line", "Measure from here", "Centre on map" }));
            Check(area, "round the item: Details on top, evenly spread, 44 px slots on a 62 px radius", () =>
            {
                var c = At("TAP-H"); float k = Map.DpiScale;
                return Map.TapSlots.All(s => Math.Abs(s.Rect.Width - 44 * k) < 1 && Math.Abs(Math.Sqrt(Math.Pow(s.Rect.X + s.Rect.Width / 2 - c.X, 2) + Math.Pow(s.Rect.Y + s.Rect.Height / 2 - c.Y, 2)) - 62 * k) < 2)
                    && Math.Abs(Slot("Details").X + Slot("Details").Width / 2 - c.X) < 2 && Slot("Details").Bottom < c.Y && Slot("Navigate to").X > c.X && Apart();
            });
            Check(area, "inside the map and off its buttons", () => Inside() && OffButtons());
            Check(area, "the pill says name, range, bearing and age (" + Map.TapPillText + ")",
                () => Map.TapPillText.StartsWith("T-72 · ") && Map.TapPillText.Contains(" m · ") && Map.TapPillText.Contains("°") && Map.TapPillText.EndsWith(" s ago"));
            using (var b = Capture("tapmenu-hostile"))
                Check(area, "a yellow ring round the item", () => { var c = At("TAP-H"); return Painted(b, new PointF(c.X, c.Y - 16 * Map.DpiScale), Color.Yellow); });
            Shot("tapmenu-1282-hostile");
            var over = Slot("9-line");
            MouseEv("OnMouseMove", MouseButtons.None, new Point((int)over.X + 20, (int)over.Y + 20)); Repaint();
            Check(area, "a slot under the pointer says its name", () => Map.TapHint == "9-line");
            Shot("tapmenu-1282-hover");
            MouseEv("OnMouseMove", MouseButtons.None, new Point(5, h / 2)); Repaint();

            // ---------- what the slots do ----------
            Tap(At("TAP-H")); Pump(200);
            Check(area, "a tap on the item in the middle opens its details", () => Page == "details" && Map.SelectedUid == "TAP-H" && !Map.TapMenuOpen);
            Open("TAP-H"); Choose("Details");
            Check(area, "Details opens them too", () => Page == "details" && Map.SelectedUid == "TAP-H" && !Map.TapMenuOpen);
            Open("TAP-H"); Choose("Navigate to");
            Check(area, "Navigate to navigates, and the menu closes", () => Map.IsNavTarget("TAP-H") && !Map.TapMenuOpen && Page == null);
            Open("TAP-H");
            Check(area, "the target's slot stops it (" + Said() + ")", () => Names().Contains("Stop navigating") && !Names().Contains("Navigate to"));
            Choose("Stop navigating");
            Check(area, "and does", () => !Map.IsNavTarget("TAP-H"));
            Open("TAP-H"); Choose("Measure from here");
            Check(area, "Measure from here starts a range and bearing line at the item", () => Map.Drawing != null && Map.Drawing.Kind == "rbline" && Map.Drawing.Pts.Count == 1
                && Math.Abs(Map.Drawing.Pts[0].Lat - Get("TAP-H").Event.Lat) < 1e-6 && !Map.TapMenuOpen);
            var away = new Point(w / 2 - 250, h / 2 + 120);
            MouseEv("OnMouseDown", MouseButtons.Right, away); MouseEv("OnMouseUp", MouseButtons.Right, away); Pump(200); Repaint();
            Check(area, "a right-click cancels it: no line, no panel and no other menu", () => Map.Drawing == null && Page == null && Map.ContextMenu == null && !Map.TapMenuOpen);
            Open("TAP-H"); Choose("9-line");
            Check(area, "9-line starts one on the hostile", () => Page == "nineline");
            Call(Form, "ClosePanel"); Pump(200);
            Open("TAP-H"); Choose("Centre on map");
            Check(area, "Centre on map centres on it", () => Math.Abs(Map.View.CenterLat - Get("TAP-H").Event.Lat) < 1e-6 && Math.Abs(Map.View.CenterLon - Get("TAP-H").Event.Lon) < 1e-6 && !Map.TapMenuOpen);
            Map.CenterOn(lat, lon); Repaint();

            // ---------- a player ----------
            const string team = "<__group name=\"Cyan\" role=\"Team Member\"/>";
            Put("TAP-P", w / 2 + 260, h / 2 - 40, "a-f-G-U-C-I", "Viper 1-2", team);
            Open("TAP-P");
            Check(area, "a player has Message (" + Said() + ")", () => Names().Contains("Message") && !Names().Contains("9-line") && !Names().Contains("More"));
            Shot("tapmenu-1282-infantry");
            Choose("Message");
            Check(area, "Message opens the conversation", () => Page == "conv:TAP-P");
            Call(Form, "ClosePanel"); Pump(200);
            Put("TAP-V", w / 2 + 60, h / 2 - 170, "a-f-A-M-F-A", "Hawg 1", team + "<__video url=\"udp://239.1.1.1:5000\"/>");
            Open("TAP-V");
            Check(area, "with a stream, Video takes the place and Message goes to More (" + Said() + ")",
                () => Names().Contains("Watch video") && !Names().Contains("Message") && Names().Contains("More") && Names().Length == 6);
            Check(area, "six slots, on the map and clear of the top bar", () => Inside() && OffButtons() && Apart());
            Shot("tapmenu-1282-video");
            Choose("More");
            Check(area, "More is the text list with what the ring has not", () => Map.ContextMenu != null && Map.ContextUid == "TAP-V" && !Map.TapMenuOpen
                && Map.ContextMenu.Select(x => x.Label).SequenceEqual(new[] { "Message Hawg 1…" }));
            Shot("tapmenu-1282-more");
            Tap(Map.ContextMenu[0].Rect); Pump(200);
            Check(area, "and its lines work", () => Page == "conv:TAP-V" && Map.ContextMenu == null);
            Call(Form, "ClosePanel"); Pump(200);

            // ---------- closing ----------
            Open("TAP-H");
            double z = Map.View.Zoom;
            TapButton("in"); Repaint();
            Check(area, "zoom works with the first tap, and the ring stays on its item", () => Map.View.Zoom > z && Map.TapUid == "TAP-H" && Math.Abs(Map.TapCentre.X - At("TAP-H").X) < 2);
            TapButton("out"); Map.CenterOn(lat, lon); Repaint();
            Open("TAP-H"); Map.FollowSelf = false; TapButton("self"); Repaint();
            Check(area, "another map button closes it and does its job with the same tap", () => !Map.TapMenuOpen && Map.FollowSelf);
            Map.FollowSelf = false; Map.CenterOn(lat, lon); Repaint();
            Open("TAP-H");
            bool toasted = false;
            Map.Toast = "A notice"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(20); Map.ToastClicked = () => toasted = true; Repaint();
            var notice = (RectangleF)Field(Map, "_toastRect");
            Tap(new Point((int)(notice.X + notice.Width / 2), (int)(notice.Y + notice.Height / 2)));
            Check(area, "so does a tap on a notice", () => toasted && !Map.TapMenuOpen);
            string alertAt = T(DateTime.UtcNow);
            Map.View.FromScreen(w / 2 + 300, h / 2 + 150, out double ela, out double elo);
            Send(Cfg.TeamPort, $"<event version=\"2.0\" uid=\"TAP-SOS-9-1-1\" type=\"b-a-o-tbl\" how=\"h-g-i-g-o\" time=\"{alertAt}\" start=\"{alertAt}\" stale=\"{T(DateTime.UtcNow.AddSeconds(120))}\"><point lat=\"{ela:0.000000}\" lon=\"{elo:0.000000}\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/><detail><link uid=\"TAP-SOS\" type=\"a-f-G-U-C\" relation=\"p-p\"/><contact callsign=\"Tap-Alert\"/><emergency type=\"911 Alert\">Tap</emergency></detail></event>");
            WaitFor(() => { Repaint(); return Map.AlertBannerRects.Any(); });
            Call(Form, "ClosePanel"); Pump(200); Map.FollowSelf = false; Map.CenterOn(lat, lon); Repaint();
            Open("TAP-H");
            var banner = Map.AlertBannerRects.First();
            Tap(new Point((int)(banner.Dismiss.X + banner.Dismiss.Width / 2), (int)(banner.Dismiss.Y + banner.Dismiss.Height / 2))); Repaint();
            Check(area, "and a tap on an alert banner", () => !Map.TapMenuOpen && !Map.AlertBannerRects.Any(b => b.Text == banner.Text));
            alertAt = T(DateTime.UtcNow);
            Send(Cfg.TeamPort, $"<event version=\"2.0\" uid=\"TAP-SOS-9-1-1\" type=\"b-a-o-can\" how=\"h-g-i-g-o\" time=\"{alertAt}\" start=\"{alertAt}\" stale=\"{T(DateTime.UtcNow.AddSeconds(120))}\"><point lat=\"{ela:0.000000}\" lon=\"{elo:0.000000}\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/><detail><link uid=\"TAP-SOS\" type=\"a-f-G-U-C\" relation=\"p-p\"/><emergency cancel=\"true\">Tap</emergency></detail></event>");
            Pump(500);
            Put("TAP-O", w / 2 + 180, h / 2 + 60, "a-h-G-U-C-I", "Other");
            Open("TAP-H"); Tap(At("TAP-O"));
            Check(area, "a tap on another item opens its ring at once", () => Map.TapUid == "TAP-O" && Page == null);
            Store.Remove("TAP-O"); Map.CloseTapMenu();
            Call(Form, "ClosePanel"); Pump(100);
            Map.Select("TAP-H"); Call(Form, "ClosePanel"); Pump(100);
            Open("TAP-H"); var chosen = Map.SelectedUid; Tap(new Point(w / 2 + 120, h / 2 + 150));
            Check(area, "a tap on the bare map only closes it", () => !Map.TapMenuOpen && Page == null && Map.SelectedUid == chosen);
            Open("TAP-H"); Key(Keys.Escape);
            Check(area, "Esc closes it", () => !Map.TapMenuOpen);
            Open("TAP-H"); ShowPageNow("contacts"); Repaint();
            Check(area, "a page opened from the panel closes it", () => !Map.TapMenuOpen);
            Call(Form, "ClosePanel"); Pump(200);
            Open("TAP-H"); Call(Form, "StartPlacing"); Repaint();
            Check(area, "placing a marker closes it", () => !Map.TapMenuOpen);
            Call(Form, "StartPlacing"); Repaint();
            Open("TAP-H");
            var was = Slot("Details");
            Map.Pan(40, 20); Repaint();
            Check(area, "it stays on its item while the map moves", () => Map.TapUid == "TAP-H" && Math.Abs(Slot("Details").X - (was.X - 40)) < 2 && Math.Abs(Slot("Details").Y - (was.Y - 20)) < 2);
            Map.CenterOn(lat, lon); Repaint();
            var moved = Get("TAP-H").Event;
            Send(Cfg.TeamPort, Ev("TAP-H", "a-h-G-E-V-A-T", moved.Lat - 0.0005, moved.Lon, "T-72"));
            WaitFor(() => Get("TAP-H").Event.Lat < moved.Lat - 0.0004); Repaint();
            Check(area, "and while the item moves", () => Map.TapUid == "TAP-H" && Math.Abs(Map.TapCentre.Y - At("TAP-H").Y) < 2);
            Store.Remove("TAP-H"); Repaint();
            Check(area, "it goes when the item does", () => !Map.TapMenuOpen && Map.TapSlots.Count == 0);
            Put("TAP-H", w / 2 - 250, h / 2 - 30, "a-h-G-E-V-A-T", "T-72");

            // ---------- the panel is open ----------
            ShowPageNow("conv:TAP-P"); Pump(200); Repaint();
            Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("on my");
            Tap(At("TAP-H"));
            Check(area, "with a page open a tap brings the ring; the page and the text box stay", () => Map.TapUid == "TAP-H" && Page == "conv:TAP-P" && Map.Side.Focused != null);
            Check(area, "the ring is on the map beside the panel", () => Inside() && OffButtons());
            Shot("tapmenu-1282-beside-panel");
            Call(Form, "ClosePanel"); Pump(200);

            // ---------- your own marker ----------
            Map.View.FromScreen(w / 2 - 60, h / 2 + 130, out double mla, out double mlo);
            var before = Store.Snapshot().Select(t => t.Event.Uid).ToList();
            Call(Form, "DropMarker", mla, mlo, double.NaN); Pump(300); Call(Form, "ClosePanel"); Pump(200);
            string mark = Store.Snapshot().Select(t => t.Event.Uid).Except(before).First(); made.Add(mark);
            Open(mark);
            Check(area, "your own mark has 9-line and a red Delete (" + Said() + ")",
                () => Names().SequenceEqual(new[] { "Details", "Navigate to", "9-line", "Measure from here", "Centre on map", "Delete" })
                      && Map.TapSlots.Last().Slot.Danger && Map.TapSlots.Count(s => s.Slot.Danger) == 1);
            Shot("tapmenu-1282-own");
            Choose("Delete");
            Check(area, "Delete asks first", () => Map.Popup != null && Map.Popup.Question && Map.Popup.Title.StartsWith("Delete Marker") && Get(mark) != null);
            Tap(Map.PopupButtons.First(b => b.Button.Text == "Keep").Rect);
            Check(area, "Keep keeps it", () => Map.Popup == null && Get(mark) != null);
            Open("TAP-P"); Choose("Details");
            Tap(At(mark)); Choose("Delete");
            Tap(Map.PopupButtons.First(b => b.Button.Text == "Delete").Rect); Pump(300);
            Check(area, "Delete deletes, and another item's details stay open", () => Get(mark) == null && Page == "details" && Map.SelectedUid == "TAP-P");
            Call(Form, "ClosePanel"); Pump(200);

            // ---------- yourself ----------
            Tap(At("SELF-1"));
            Check(area, "yourself: Details and Centre only (" + Said() + ")", () => Map.TapUid == "SELF-1" && Names().SequenceEqual(new[] { "Details", "Centre on map" }));
            Choose("Centre on map");
            Check(area, "Centre on yourself follows you again", () => Map.FollowSelf && !Map.TapMenuOpen);
            Map.FollowSelf = false; Map.CenterOn(lat, lon); Repaint();

            // ---------- several items in one place ----------
            var me = At("SELF-1");
            Put("TAP-S1", me.X + 9, me.Y, "a-h-G-U-C-I", "Dismounts");
            Put("TAP-S2", me.X + 3, me.Y + 2, "b-m-p-s-m", "RV Amber");
            Tap(me);
            Check(area, "items on each other: a list, nearest first, yourself last (" + string.Join(", ", Map.TapChoices.Select(c => c.Text)) + ")",
                () => Map.TapSlots.Count == 0 && Map.TapChoices.Select(c => c.Uid).SequenceEqual(new[] { "TAP-S2", "TAP-S1", "SELF-1" }) && Map.TapChoices[2].Text == "Viper 1-1 (you)"
                      && Map.TapChoices.All(c => MapArea().Contains(c.Rect)));
            Shot("tapmenu-1282-stacked");
            Tap(Map.TapChoices[1].Rect);
            Check(area, "the chosen one gets the ring", () => Map.TapUid == "TAP-S1" && Map.TapSlots.Count == 5 && Page == null);
            Map.CloseTapMenu(); Tap(me); Tap(new Point(40, h / 2 + 100));
            Check(area, "a tap elsewhere closes the list", () => !Map.TapMenuOpen && Map.TapChoices.Count == 0);
            for (int i = 0; i < 6; i++) Put("TAP-M" + i, me.X - 4 - i, me.Y - 3, "b-m-p-s-m", "Mark " + i);
            Tap(me);
            Check(area, "six at most, yourself still among them", () => Map.TapChoices.Count == 6 && Map.TapChoices[5].Uid == "SELF-1");
            Map.CloseTapMenu();
            foreach (var uid in made.Where(u => u.StartsWith("TAP-M") || u.StartsWith("TAP-S")).ToList()) Store.Remove(uid);

            // ---------- corners and the top bar ----------
            Put("TAP-C", w - 14, h - 14, "a-h-G-U-C-I", "Corner");
            Open("TAP-C");
            var corner = At("TAP-C");
            Check(area, "an item in a corner: the ring is shifted onto the map, off the position box", () => Map.TapUid == "TAP-C" && !Map.TapRow && Inside() && OffButtons() && Apart()
                && !Map.TapSlots.Any(x => x.Rect.Contains(corner)));
            Shot("tapmenu-1282-corner");
            Put("TAP-T", w - 330, 66, "a-f-G-E-V-A-A", "Hammer 2");
            var tp = At("TAP-T");
            if (!Buttons().Values.Any(b => b.Contains(tp)))
            {
                Open("TAP-T");
                Check(area, "an item under the top bar: the ring stays below the bar", () => Map.TapUid == "TAP-T" && Inside() && OffButtons() && Apart());
                Shot("tapmenu-1282-topbar");
            }
            else Check(area, "an item under the top bar can be reached", () => false);
            Map.CloseTapMenu();

            // ---------- near your own position ----------
            RectangleF Me28() { var p = Map.View.ToScreen(Get("SELF-1").Event.Lat, Get("SELF-1").Event.Lon); float k = Map.DpiScale; return new RectangleF(p.X - 14 * k, p.Y - 14 * k, 28 * k, 28 * k); }
            var near = At("SELF-1");
            var covered = new List<string>();
            foreach (var (dx, dy) in new[] { (62, 0), (-62, 0), (0, 62), (0, -62), (36, 50), (-50, -36), (40, -40) })
            {
                Put("TAP-NEAR", near.X + dx, near.Y + dy, "a-h-G-U-C-I", "Near");
                Open("TAP-NEAR");
                if (Map.TapUid != "TAP-NEAR" || Map.TapSlots.Any(s => s.Rect.IntersectsWith(Me28())) || Map.TapPillRect.IntersectsWith(Me28())) covered.Add(dx + "," + dy);
                Map.CloseTapMenu(); Store.Remove("TAP-NEAR");
            }
            Check(area, "round an item near you, no slot covers your own position" + (covered.Count > 0 ? ": " + string.Join(" ", covered) : ""), () => covered.Count == 0);

            // ---------- a route ----------
            var start = DateTime.UtcNow;
            string Leg(string n, int x, int y) { Map.View.FromScreen(x, y, out double la, out double lo); return $"<link uid=\"{n}\" callsign=\"{n}\" type=\"b-m-p-w\" point=\"{la:0.000000},{lo:0.000000},0\" relation=\"c\"/>"; }
            Send(Cfg.TeamPort, $"<event version=\"2.0\" uid=\"TAP-RT\" type=\"b-m-r\" how=\"h-e\" time=\"{T(start)}\" start=\"{T(start)}\" stale=\"{T(start.AddHours(1))}\"><point lat=\"0.0\" lon=\"0.0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail>"
                + Leg("Alpha", w / 2 - 200, h / 2 + 180) + Leg("Bravo", w / 2 + 200, h / 2 + 180) + "<contact callsign=\"Route Tap\"/></detail></event>");
            made.Add("TAP-RT");
            WaitFor(() => Get("TAP-RT") != null); Repaint();
            var onRoute = new Point(w / 2 + 60, h / 2 + 180);
            Tap(onRoute);
            Check(area, "a route's ring has Follow route (" + Said() + ")", () => Map.TapUid == "TAP-RT" && Names().Contains("Follow route"));
            Choose("Follow route");
            Check(area, "which follows it", () => Map.FollowedRoute == "TAP-RT" && !Map.TapMenuOpen);
            Call(Form, "ClosePanel"); Pump(200); Map.FollowSelf = false; Map.CenterOn(lat, lon); Repaint();
            Tap(onRoute);
            Check(area, "then the slot stops following (" + Said() + ")", () => Names().Contains("Stop following"));
            Choose("Stop following");
            Check(area, "and does", () => Map.FollowedRoute == null);
            Store.Remove("TAP-RT"); Call(Form, "ClosePanel"); Pump(200);

            // ---------- lines and shapes ----------
            Map.View.FromScreen(w / 2 - 420, h / 2 + 90, out double ra, out double ro);
            Send(Cfg.TeamPort, Ev("TAP-RB", "u-rb-a", ra, ro, "Line 1", "<range value=\"600\"/><bearing value=\"90\"/>")); made.Add("TAP-RB");
            WaitFor(() => Get("TAP-RB") != null); Repaint();
            var line = Get("TAP-RB").Event;
            var a = Map.View.ToScreen(line.Points[0].Lat, line.Points[0].Lon); var z2 = Map.View.ToScreen(line.Points[1].Lat, line.Points[1].Lon);
            var onLine = new Point((int)(a.X * 0.4f + z2.X * 0.6f), (int)(a.Y * 0.4f + z2.Y * 0.6f));
            Tap(onLine);
            Check(area, "a range and bearing line: the ring opens where it was tapped", () => Map.TapUid == "TAP-RB" && Math.Abs(Map.TapCentre.X - onLine.X) <= 1 && Math.Abs(Map.TapCentre.Y - onLine.Y) <= 1);
            Map.Pan(30, 0); Repaint();
            Check(area, "and stays at that place on the line", () => Math.Abs(Map.TapCentre.X - (onLine.X - 30)) <= 2);
            Map.CloseTapMenu(); Map.CenterOn(lat, lon); Repaint();

            // ---------- the other ways stay ----------
            var hp = At("TAP-H");
            MouseEv("OnMouseDown", MouseButtons.Right, hp); MouseEv("OnMouseUp", MouseButtons.Right, hp); Repaint();
            Check(area, "right-click still opens the text list", () => Map.ContextMenu != null && !Map.TapMenuOpen);
            Map.CloseContextMenu();
            Open("TAP-H");
            MouseEv("OnMouseDown", MouseButtons.Right, hp); MouseEv("OnMouseUp", MouseButtons.Right, hp); Repaint();
            Check(area, "also with the ring up, which it replaces", () => Map.ContextMenu != null && !Map.TapMenuOpen);
            Map.CloseContextMenu();
            double hold = MapView.LongPressSeconds; MapView.LongPressSeconds = 0;
            Tap(hp);
            Check(area, "so does a long press", () => Map.ContextMenu != null && !Map.TapMenuOpen);
            MapView.LongPressSeconds = hold; Map.CloseContextMenu();
            Call(Form, "OpenTrack", "TAP-H"); Pump(300);
            Check(area, "picked in a list, an item still opens its details", () => Page == "details" && !Map.TapMenuOpen);
            Call(Form, "ClosePanel"); Pump(200); Map.FollowSelf = false; Map.CenterOn(lat, lon); Repaint();
            Map.NoNames = true; Tap(At("TAP-H"));
            Check(area, "drawn without names, there is no ring", () => !Map.TapMenuOpen);
            Map.NoNames = false; Call(Form, "ClosePanel"); Pump(200);
            Cfg.TapOpens = "details"; Tap(At("TAP-H"));
            Check(area, "TapOpens=details: a tap opens the details, as before", () => Page == "details" && !Map.TapMenuOpen);
            Cfg.TapOpens = "menu"; Call(Form, "ClosePanel"); Pump(200);

            // ---------- little room: the docked R25 ----------
            foreach (var uid in made) Store.Remove(uid);
            DockWatch.HostOf = _ => host; Resize(1200, 700); Resize(470, 183); Me(); Map.View.Zoom = 15; Repaint();
            Put("TAP-H", 390, 60, "a-h-G-E-V-A-T", "T-72");
            Put("TAP-P", 90, 120, "a-f-G-U-C-I", "Viper 1-2", team);
            RectangleF Own() { var p = Map.View.ToScreen(Get("SELF-1").Event.Lat, Get("SELF-1").Event.Lon); return new RectangleF(p.X - 14, p.Y - 14, 28, 28); }
            bool OneRow() => Map.TapRow && Map.TapSlots.Select(s => s.Rect.Y).Distinct().Count() == 1 && Apart();
            bool OwnFree() => !Map.TapSlots.Any(s => s.Rect.IntersectsWith(Own())) && !Map.TapPillRect.IntersectsWith(Own());
            Tap(At("TAP-H"));
            Check(area, "docked R25: one row along the bottom (" + Said() + ")", () => Map.CleanDocked && OneRow() && Map.TapSlots[0].Rect.Bottom > Map.Height - 50 && Inside() && OffButtons());
            Check(area, "no Centre while held on yourself", () => !Names().Contains("Centre on map") && Names().Length == 4);
            Check(area, "your own position stays free", OwnFree);
            Check(area, "the pill keeps off the tapped item (" + Map.TapPillText + ")", () => { var p = At("TAP-H"); return !Map.TapPillRect.IntersectsWith(new RectangleF(p.X - 14, p.Y - 14, 28, 28)); });
            // The item where the pill to the side of you would lie.
            var me0 = At("SELF-1");
            Put("TAP-B", me0.X + 140, (int)Map.TapPillRect.Y + 8, "a-h-G-U-C-I", "Beside");
            Open("TAP-B");
            Check(area, "also where its first place would be on the item", () => { var p = At("TAP-B"); return Map.TapUid == "TAP-B" && !Map.TapPillRect.IntersectsWith(new RectangleF(p.X - 14, p.Y - 14, 28, 28)) && OwnFree(); });
            Shot("tapmenu-470-beside");
            Store.Remove("TAP-B"); Open("TAP-H");
            Check(area, "full-size slots", () => Math.Abs(Map.TapSlots[0].Rect.Width - 44 * Map.DpiScale) < 1);
            Shot("tapmenu-470-hostile");
            Open("TAP-P");
            Check(area, "a player on the R25", () => OneRow() && Names().Contains("Message") && Inside() && OwnFree());
            Shot("tapmenu-470-infantry");
            before = Store.Snapshot().Select(t => t.Event.Uid).ToList();
            Map.View.FromScreen(255, 48, out mla, out mlo);
            Call(Form, "DropMarker", mla, mlo, double.NaN); Pump(300); Call(Form, "ClosePanel"); Pump(200);
            mark = Store.Snapshot().Select(t => t.Event.Uid).Except(before).First(); made.Add(mark);
            Open(mark);
            Check(area, "an own mark on the R25: Delete in the row", () => OneRow() && Names().Last() == "Delete" && Inside() && OwnFree());
            Shot("tapmenu-470-own");
            var mine = At("SELF-1");
            Put("TAP-S1", mine.X + 8, mine.Y, "a-h-G-U-C-I", "Dismounts");
            Put("TAP-S2", mine.X + 2, mine.Y + 2, "b-m-p-s-m", "RV Amber");
            Call(Form, "ClosePanel"); Pump(100); Map.CloseTapMenu(); Tap(mine);
            Check(area, "the list fits the R25", () => Map.TapChoices.Count == 3 && Map.TapChoices.All(c => MapArea().Contains(c.Rect)));
            Shot("tapmenu-470-stacked");
            Map.CloseTapMenu(); Store.Remove("TAP-S1"); Store.Remove("TAP-S2");
            Put("TAP-C", 456, 170, "a-h-G-U-C-I", "Corner");
            Open("TAP-C");
            Check(area, "an item in a corner of the R25", () => Map.TapUid == "TAP-C" && OneRow() && Inside() && OwnFree());
            Shot("tapmenu-470-corner");
            Store.Remove("TAP-C");
            Put("TAP-T", 250, 22, "a-f-G-E-V-A-A", "Hammer 2");
            Open("TAP-T");
            Check(area, "an item at the top of the R25", () => Map.TapUid == "TAP-T" && OneRow() && Inside() && OwnFree());
            Shot("tapmenu-470-top");
            Map.CloseTapMenu(); Store.Remove("TAP-T");

            // ---------- the own-position box's place ----------
            RectangleF SelfBox() => (RectangleF)Field(Map, "_selfBoxRect");
            Cfg.DockedClean = false; Pump(1200); Repaint();
            bool drawn = !SelfBox().IsEmpty;
            Cfg.DockedClean = true; Pump(1200); Repaint();
            Check(area, "the own-position box's place is forgotten where the box is no longer drawn", () => drawn && Map.CleanDocked && SelfBox().IsEmpty);

            // ---------- beside a panel: 170 px of map ----------
            ShowPageNow("contacts"); Repaint();
            int mapWide = Map.Width - Map.SideWidth;
            mine = At("SELF-1");
            Put("TAP-N", mine.X - 10, mine.Y - 48, "a-h-G-E-V-A-T", "T-72");
            Tap(At("TAP-N"));
            Check(area, $"beside a panel ({mapWide} px of map): three slots and More ({Said()})",
                () => mapWide < 260 && OneRow() && Names().SequenceEqual(new[] { "Details", "Navigate to", "9-line", "More" }) && Inside() && Page == "contacts");
            Check(area, "and your own position stays free there (" + Map.TapPillText + ")", OwnFree);
            Shot("tapmenu-170-hostile");
            Choose("More");
            Check(area, "what did not fit is under More", () => Map.ContextMenu.Any(x => x.Label == "Measure from here"));
            Shot("tapmenu-170-more");
            Map.CloseContextMenu();
            Tap(At(mark));
            Check(area, "an own mark there: Delete is under More", () => Names().Length == 4 && Names().Last() == "More");
            Choose("More");
            Check(area, "as a line that asks", () => Map.ContextMenu.Any(x => x.Label == "Delete…"));
            Tap(Map.ContextMenu.First(x => x.Label == "Delete…").Rect); Pump(200); Repaint();
            Check(area, "and does ask", () => Map.Popup != null && Map.Popup.Question);
            Tap(Map.PopupButtons.First(b => b.Button.Text == "Keep").Rect);
            Call(Form, "ClosePanel"); Pump(200);

            // ---------- the docked Field Tablet ----------
            Resize(700, 316); Me(); Map.View.Zoom = 15; Repaint();
            Put("TAP-H", 500, 150, "a-h-G-E-V-A-T", "T-72");
            Open("TAP-H");
            Check(area, "the docked Field Tablet has room for the ring", () => !Map.TapRow && Inside() && OffButtons() && Apart() && !Names().Contains("Centre on map"));
            Shot("tapmenu-700-hostile");
            Put("TAP-P", 200, 140, "a-f-G-U-C-I", "Viper 1-2", team);
            Open("TAP-P");
            Check(area, "and for a player", () => Inside() && OffButtons());
            Shot("tapmenu-700-infantry");
            Put("TAP-C", 686, 302, "a-h-G-U-C-I", "Corner");
            Open("TAP-C");
            Check(area, "and in its corner", () => Map.TapUid == "TAP-C" && Inside() && OffButtons() && Apart());
            Shot("tapmenu-700-corner");
            Put("TAP-T", 420, 62, "a-f-G-E-V-A-A", "Hammer 2");
            if (!Buttons().Values.Any(b => b.Contains(At("TAP-T"))))
            {
                Open("TAP-T");
                Check(area, "and under its top bar", () => Map.TapUid == "TAP-T" && Inside() && OffButtons() && Apart());
                Shot("tapmenu-700-topbar");
            }
            Check(area, "nothing failed to draw", () => Map.PaintErrors == 0);
        }
        finally
        {
            Cfg.TapOpens = tapWas; Map.NoNames = false; Map.CloseTapMenu(); Map.CloseContextMenu(); Map.Drawing = null; Map.PlaceAt = null; Map.StopAllNav(); Map.Popup = null;
            Call(Form, "ClosePanel");
            foreach (var t in Store.Snapshot().Where(t => made.Contains(t.Event.Uid)).ToList())
            {
                if (t.Package == "__mine") Call(Form, "DeleteMarker", t.Event); else Store.Remove(t.Event.Uid);
            }
            Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.8500, 25.2050, "Viper 1-1", "<track course=\"72\" speed=\"3\"/>")); Pump(300);
            DockWatch.HostOf = hostWas; Cfg.DockedClean = cleanWas; Cfg.DockedFollow = dockFollowWas; Cfg.Save();
            Form.MinimumSize = minWas; Form.ClientSize = sizeWas; Pump(1200);
            Map.View.Zoom = zoomWas; Map.FollowSelf = followWas; Map.CenterOn(latWas, lonWas); Repaint();
        }
    }
}
