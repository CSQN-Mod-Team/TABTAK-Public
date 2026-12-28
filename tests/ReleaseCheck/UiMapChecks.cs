using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>The small UI fixes of the map screen: the clear docked R25, top bar, alerts, tapped item, own marker, callsigns.</summary>
static partial class Program
{
    static void UiMapChecks()
    {
        const string area = "ui map";
        const double lat = 39.8500, lon = 25.2050;
        double mLat = 1 / 111320.0, mLon = 1 / (111320.0 * Math.Cos(lat * Math.PI / 180));

        Call(Form, "ClosePanel"); Pump(100);
        var hostWas = DockWatch.HostOf; var titleWas = TabletHost.TitleOf; var boundsWas = TabletHost.BoundsOf;
        var sizeWas = Form.ClientSize; var minWas = Form.MinimumSize;
        string barWas = Cfg.Toolbar; bool followWas = Map.FollowSelf; double zoomWas = Map.View.Zoom;
        double latWas = Map.View.CenterLat, lonWas = Map.View.CenterLon;

        Dictionary<string, Rectangle> Drawn() => Buttons();
        string[] Bar() => Drawn().Keys.Where(k => k.StartsWith("tool:")).OrderBy(k => Drawn()[k].X).Select(k => k.Substring(5)).ToArray();
        void Heard(double age)
        {
            var tracks = (IDictionary)Field(Store, "_tracks");
            ((Track)tracks["SELF-1"]).ReceivedUtc = DateTime.UtcNow.AddSeconds(-age);
        }
        void Me(double course)
        {
            Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat, lon, "Me", double.IsNaN(course) ? "" : $"<track course=\"{course:0}\" speed=\"3\"/>"));
            WaitFor(() => Store.Self != null && (double.IsNaN(course) ? double.IsNaN(Store.Self.Event.Course) : Math.Abs(Store.Self.Event.Course - course) < 1));
            Repaint();
        }
        void Resize(int w, int h) { Form.ClientSize = new Size(w, h); Pump(1200); Repaint(); }
        var host = new IntPtr(4545);
        void Dock(int w, int h) { DockWatch.HostOf = _ => host; Resize(1200, 700); Resize(w, h); Heard(0); Repaint(); }
        void Undock() { DockWatch.HostOf = hostWas; Resize(1282, 575); Pump(600); Repaint(); }
        Point OnMap(double la, double lo) { Repaint(); var p = Map.View.ToScreen(la, lo); return new Point((int)p.X, (int)p.Y); }
        void ReadAll() { foreach (var c in ((IDictionary)Field(Store.Chat, "_unread")).Keys.Cast<string>().ToList()) Store.Chat.MarkRead(c); }
        void Chat(string id, string text) => Send(Cfg.TeamPort, GeoChatFrom("T-UIMAP", "Viper", id, text));
        string alertUid = "UIMAP-9-1-1";
        void Alert(bool on, string who)
        {
            string now = T(DateTime.UtcNow);
            Send(Cfg.TeamPort, $"<event version=\"2.0\" uid=\"{alertUid}\" type=\"{(on ? "b-a-o-tbl" : "b-a-o-can")}\" how=\"h-g-i-g-o\" time=\"{now}\" start=\"{now}\" stale=\"{T(DateTime.UtcNow.AddSeconds(120))}\">" +
                           $"<point lat=\"{lat + 900 * mLat:0.000000}\" lon=\"{lon + 900 * mLon:0.000000}\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/><detail><contact callsign=\"{who}-Alert\"/>" +
                           $"<emergency {(on ? "type=\"911 Alert\"" : "cancel=\"true\"")}>{who}</emergency></detail></event>");
            WaitFor(() => Store.Emergencies.Snapshot().Any(a => a.Uid == alertUid) == on);
            Pump(1200); Repaint();
        }

        try
        {
            Form.MinimumSize = Size.Empty;
            Cfg.DockedClean = true; Cfg.DockedFollow = true;
            ReadAll();
            Me(72);

            // ---------- the phone or the tablet ----------
            TabletHost.TitleOf = _ => "Field Tablet Overlay";
            TabletHost.BoundsOf = _ => new Rectangle(0, 0, 600, 304);
            Check(area, "an overlay shaped like the R25 is told to be the phone", () => TabletHost.Phone(host) == true);
            TabletHost.BoundsOf = _ => new Rectangle(0, 0, 424, 340);
            Check(area, "an overlay shaped like the Field Tablet is not", () => TabletHost.Phone(host) == false);
            TabletHost.TitleOf = titleWas; TabletHost.BoundsOf = boundsWas;
            Check(area, "any other window can't be told", () => TabletHost.Phone(host) == null);

            // ---------- the clear docked R25 ----------
            Dock(470, 183);
            Check(area, "the docked R25 has the clear map", () => Map.CleanDocked);
            Check(area, "clear: only the menu, zoom and the grid line can be tapped (" + string.Join(" ", Drawn().Keys) + ")",
                () => new HashSet<string>(Drawn().Keys).SetEquals(new[] { "menu", "in", "out", "goto" }));
            Check(area, "clear: the zoom pill is in the top left corner", () => Drawn()["in"].X < 20 && Drawn()["in"].Y < 20);
            Check(area, "clear: the line has my grid, course and speed (" + Map.Readout + ")",
                () => Map.Readout.StartsWith(Mgrs.FromLatLon(lat, lon)) && Map.Readout.Contains("°") && Map.Readout.Contains("11 km/h"));
            Check(area, "clear: the line is one short strip at the bottom left", () => Map.CleanLineRect.X < 20 && Map.CleanLineRect.Height <= 30 && Map.CleanLineRect.Bottom <= Map.Height && Map.CleanLineRect.Width < Map.Width * 0.75f);
            Check(area, "clear: no position box button and no filter pill", () => Map.ManualRect.IsEmpty && Map.FilterPillRect.IsEmpty);
            Check(area, "the scale bar says a round distance without decimals (" + Map.ScaleText + ")", () => Map.ScaleText != null && !Map.ScaleText.Contains(".") && !Map.ScaleText.Contains(","));
            var zoomWasHere = Map.View.Zoom; Map.View.Zoom = 12; Repaint();
            Check(area, "and in km when it is that long (" + Map.ScaleText + ")", () => Map.ScaleText.EndsWith(" km") && !Map.ScaleText.Contains("."));
            Map.View.Zoom = zoomWasHere; Repaint();
            Shot("uimap-clean-470");

            Tap(Map.CleanLineRect); Pump(300);
            Check(area, "tapping the line opens Go to", () => Page == "goto");
            Call(Form, "ClosePanel"); Pump(200);

            // A filter somebody forgot: the clear view says how much it hides.
            Send(Cfg.TeamPort, Ev("HIDDEN-1", "a-h-G-U-C", lat + 300 * mLat, lon + 300 * mLon, "Hidden"));
            WaitFor(() => Get("HIDDEN-1") != null);
            LayerFilter.Set("spi", false); Repaint();
            Check(area, "clear: a filter that hides nothing says nothing", () => Map.FilterHiddenCount == 0 && Map.FilterPillRect.IsEmpty);
            LayerFilter.Set("hostile", false); Repaint();
            Check(area, "clear: what the filter hides is counted at the end of the line (" + Map.FilterHiddenCount + ")",
                () => Map.FilterHiddenCount > 0 && !Map.FilterPillRect.IsEmpty && Map.CleanLineRect.Contains(Map.FilterPillRect) && Map.FilterPillRect.Right >= Map.CleanLineRect.Right - 1);
            bool Amber(Color c) => c.R > 220 && c.G > 140 && c.G < 205 && c.B < 80;
            using (var b = Capture("uimap-clean-470-hidden"))
                Check(area, "clear: in amber", () => Fraction(b, Rectangle.Round(Map.FilterPillRect), Amber) > 0.03);
            Shot("uimap-clean-470-hidden");
            Tap(Map.FilterPillRect); Pump(300);
            Check(area, "tapping the count opens the layer filter", () => Page == "layers");
            Repaint();
            Check(area, "beside a panel the count stays, inside the map (" + Map.Readout + ")",
                () => !Map.FilterPillRect.IsEmpty && Map.FilterPillRect.Right <= Map.Width - Map.SideWidth && !Map.FilterPillRect.IntersectsWith(Drawn()["out"]));
            Shot("uimap-clean-470-hidden-panel");
            Call(Form, "ClosePanel"); Pump(200);
            LayerFilter.Set("hostile", true); LayerFilter.Set("spi", true); Store.Remove("HIDDEN-1"); Repaint();

            Chat("u1", "Radio check"); WaitFor(() => Store.Chat.Unread > 0); Pump(300); Repaint();
            Check(area, "clear: an unread message is counted on the menu button", () => Map.MenuBadge == Store.Chat.Unread && Map.MenuBadge > 0);
            Check(area, "the message is one line beside the zoom pill, clear of the middle of the map",
                () => !Map.LineRect.IsEmpty && Map.LineRect.Height <= 30 && Map.LineRect.Left >= Drawn()["in"].Right && Map.LineRect.Right <= Drawn()["menu"].Left
                      && !Map.LineRect.Contains(OnMap(lat, lon)) && Map.LineRect.Bottom < Map.Height / 2 - 12 && Map.LineText.Contains("Radio check"));
            Shot("uimap-clean-470-toast");
            Tap(Map.LineRect); Pump(300);
            Check(area, "tapping it opens the conversation", () => Page == "conv:T-UIMAP");
            Call(Form, "ClosePanel"); Pump(200); ReadAll(); Map.Toast = null; Repaint();
            Check(area, "read, the badge goes", () => Map.MenuBadge == 0);

            Alert(true, "JUMPMASTER-ALPHA-ONE-SEVEN");
            Check(area, "clear: while an alert is in progress the emergency button is on the bar", () => Bar().SequenceEqual(new[] { "emergency" }));
            Check(area, "the alert is one line that keeps bearing and distance, with the callsign shortened (" + Map.LineText + ")",
                () => Map.LineRect.Height <= 30 && Map.LineText.Contains("…") && Map.LineText.Contains("045°") && (Map.LineText.EndsWith(" km") || Map.LineText.EndsWith(" m")));
            Check(area, "it ends left of the emergency button and leaves the middle free", () => Map.LineRect.Right <= Drawn()["tool:emergency"].Left && !Map.LineRect.Contains(OnMap(lat, lon)));
            Map.Toast = "Something else"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(30); Repaint();
            Check(area, "what else waits is counted as +1", () => Map.LineMore == 1 && Map.LineText.StartsWith("911"));
            Shot("uimap-clean-470-alert");
            Map.Toast = null; Repaint();
            var dismiss = Map.AlertBannerRects[0].Dismiss;
            Tap(dismiss); Pump(600); Repaint();
            Check(area, "its × takes the line down; the button stays while the alert lasts", () => Map.LineRect.IsEmpty && Bar().SequenceEqual(new[] { "emergency" }));
            Alert(false, "JUMPMASTER-ALPHA-ONE-SEVEN");
            Check(area, "cancelled, the button goes too", () => Bar().Length == 0);

            TapButton("menu"); Pump(300);
            var tiles = Map.Side.Items.OfType<TilesItem>().First().Tiles.Select(t => t.Name).ToList();
            Check(area, "clear: the menu lists the tools the bar doesn't show (" + Map.ToolsOnBarBesidePanel().Count + " on the bar)",
                () => Map.ToolsOnBarBesidePanel().Count == 0 && new[] { "Chat", "Drop marker", "Contacts", "Maps", "Emergency" }.All(tiles.Contains));
            Shot("uimap-clean-470-menu");
            Map.Toast = "A long notice while the panel is open on the phone"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(30); Repaint();
            Check(area, "with the panel open the notice is along the bottom, off the middle", () => Map.LineRect.Top > Map.Height / 2 + 14 && Map.LineRect.Right <= Map.Width - Map.SideWidth);
            Shot("uimap-clean-470-menu-toast");
            Map.Toast = null; Call(Form, "ClosePanel"); Pump(200);

            Call(Form, "StartPlacing"); Pump(300); Repaint();
            Check(area, "while placing a marker its button is on the bar, to cancel", () => Bar().SequenceEqual(new[] { "marker" }) && Map.LineText.StartsWith("Tap the map"));
            Shot("uimap-clean-470-placing");
            TapButton("tool:marker"); Pump(300); Repaint();
            Check(area, "and cancels", () => Map.PlaceAt == null && Bar().Length == 0 && Map.LineRect.IsEmpty);

            Heard(25); Repaint();
            Check(area, "an old position says NO GPS and its age on the line (" + Map.Readout + ")", () => Map.Readout.StartsWith("NO GPS 2") && !Map.Readout.Contains("km/h"));
            Check(area, "and under the marker", () => Map.OwnAgeText != null && Map.OwnAgeText.StartsWith("GPS 2"));
            Shot("uimap-clean-470-nogps");
            Heard(0); Repaint();

            Cfg.DockedFollow = false; Pump(700); Map.FollowSelf = false; Map.Pan(120, 0); Repaint();
            Check(area, "clear, not on yourself: locate shows", () => Drawn().ContainsKey("self") && !Drawn()["self"].IntersectsWith(Drawn()["out"]));
            TapButton("self"); Repaint();
            Check(area, "and goes once the map is on you again", () => Map.FollowSelf && !Drawn().ContainsKey("self"));
            Cfg.DockedFollow = true; Pump(700);

            // ---------- the setting off: the bar by priority ----------
            ShowPageNow("settings"); Repaint();
            var button = PanelButton("Clear map when the R25 is docked: on");
            Tap(button.Rect); Pump(700);
            Check(area, "the Settings button turns the clear map off, and it is saved", () => !Cfg.DockedClean && !Settings.Load().DockedClean && !Map.CleanDocked);
            Call(Form, "ClosePanel"); Pump(200);
            Cfg.Toolbar = "basemap,contacts,chat,marker,shapes,rangebearing,mgrsgrid,labels,trails,fit,network,emergency";
            Call(Form, "ApplyToolbar"); Heard(0); Repaint();
            var bar = Bar();
            Check(area, "no room for all: the tools that matter stay, in the player's order (" + string.Join(" ", bar) + ")",
                () => bar.Length >= 5 && bar.Length < 12 && bar.Contains("emergency") && bar.Contains("chat") && bar.Contains("marker")
                      && bar.SequenceEqual(Cfg.Toolbar.Split(',').Where(bar.Contains)) && !new[] { "labels", "trails", "network", "fit", "mgrsgrid" }.Any(bar.Contains));
            Check(area, "not clear: north, locate and the grid are back", () => new[] { "north", "self", "goto" }.All(Drawn().ContainsKey));
            Check(area, "docked, the position box has no callsign and no grid", () => !Map.SelfBoxText(Store.Self).Any(l => l.StartsWith("Callsign") || l == Mgrs.FromLatLon(lat, lon)));
            Map.Toast = "A notice"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(30); Repaint();
            Check(area, "not clear: the notice is one line under the bar, above the middle",
                () => Map.LineRect.Height <= 30 && Map.LineRect.Top >= Drawn()["menu"].Bottom - 6 && Map.LineRect.Bottom < Map.Height / 2 - 12 && Map.LineRect.Left >= Drawn()["in"].Right);
            Shot("uimap-docked-470-off");
            Map.Toast = null;
            Chat("u2", "Second"); WaitFor(() => Store.Chat.Unread > 0); Map.Toast = null; Repaint();
            Check(area, "with Chat on the bar its badge is there, not on the menu", () => bar.Contains("chat") && Map.MenuBadge == 0);
            ShowPageNow("menu"); Repaint();
            var drawn = Bar();
            Check(area, "beside a panel the menu and the bar agree", () => Map.ToolsOnBarBesidePanel().SequenceEqual(drawn));
            Check(area, "with no room for Chat, its badge is on the menu button", () => !drawn.Contains("chat") && Map.MenuBadge > 0);
            Call(Form, "ClosePanel"); Pump(200); ReadAll(); Map.Toast = null;
            Cfg.Toolbar = barWas; Call(Form, "ApplyToolbar");
            Cfg.DockedClean = true;

            // ---------- the docked tablet ----------
            Dock(700, 316);
            Check(area, "the docked Field Tablet is not cleared", () => Map.SmallButtons && !Map.CleanDocked && Drawn().ContainsKey("north") && Drawn().ContainsKey("self"));
            Map.Toast = "Viper: moving to the rally point now"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(30); Repaint();
            Check(area, "there a notice is one line under the bar too", () => Map.LineRect.Height <= 30 && Map.LineRect.Bottom < Map.Height / 2 - 20);
            Shot("uimap-docked-700");
            Map.Toast = null;
            Heard(25); Repaint(); Shot("uimap-docked-700-nogps"); Heard(0);

            // ---------- full size ----------
            Undock();
            Check(area, "at full size nothing is cleared", () => !Map.CleanDocked && !Map.SmallButtons);
            Alert(true, "JUMP");
            Check(area, "at full size alerts are the banners as before", () => Map.LineRect.IsEmpty && Map.AlertBannerRects.Count == 1 && Map.AlertBannerRects[0].Rect.Top >= 60);
            Alert(false, "JUMP");
            Check(area, "and the position box has the callsign and grid", () => Map.SelfBoxText(Store.Self).Any(l => l.StartsWith("Callsign")) && Map.SelfBoxText(Store.Self).Contains(Mgrs.FromLatLon(lat, lon)));

            // ---------- own marker ----------
            Map.FollowSelf = true; Map.View.Zoom = 15; Me(90); Heard(0); Repaint();
            Color Pixel(int dx, int dy) { var at = OnMap(lat, lon); using (var b = Capture("uimap-own")) return b.GetPixel(at.X + dx, at.Y + dy); }
            bool Blue(Color c) => c.B > 200 && c.R < 90 && c.G > 80 && c.G < 150;
            Check(area, "own marker: a blue arrow", () => Blue(Pixel(3, 0)));
            Check(area, "it points along the course: east, nothing behind it to the west", () => Blue(Pixel(8, 0)) && !Blue(Pixel(-11, 0)));
            Check(area, "heading east, my callsign is on the west side", () => Map.LabelBoxes[0].Right < OnMap(lat, lon).X);
            Shot("uimap-own-east");
            Me(270);
            Check(area, "heading west, on the east side", () => Map.LabelBoxes[0].Left > OnMap(lat, lon).X);
            Me(double.NaN);
            Check(area, "without a course it is a blue dot", () => Blue(Pixel(5, 0)) && Blue(Pixel(-5, 0)) && Blue(Pixel(0, -5)));
            Me(45); Heard(25); Repaint();
            Check(area, "after 10 s without GPS it is grey (" + Map.OwnAgeText + ")", () => { var c = Pixel(-2, 4); return !Blue(c) && Math.Abs(c.R - 130) < 20 && Math.Abs(c.B - 142) < 20 && Map.OwnAgeText.StartsWith("GPS 2"); });
            Shot("uimap-own-nogps");
            Heard(9); Repaint();
            Check(area, "and it turns grey by itself, with nothing else to repaint for", () => Map.OwnAgeText == null && WaitFor(() => Map.OwnAgeText != null, 4000));
            Heard(0); Map.ShowOwnSymbol = true; Me(90);
            Shot("uimap-own-symbol");
            Heard(25); Repaint();
            Check(area, "the 2525C symbol says the age too", () => Map.OwnAgeText != null);
            Map.ShowOwnSymbol = false; Heard(0); Repaint();

            // ---------- callsigns and the waiting text ----------
            var semi = FontFamily.Families.FirstOrDefault(f => f.Name == "Segoe UI Semibold");
            using (var path = new GraphicsPath())
            {
                path.AddString("Me", semi ?? FontFamily.GenericSansSerif, (int)(semi != null ? FontStyle.Regular : FontStyle.Bold), 13 * Map.DpiScale, new PointF(0, 0), StringFormat.GenericDefault);
                float want = path.GetBounds().Height;
                Check(area, $"callsigns are 13 px ({Map.LabelBoxes[0].Height - 2 * Map.DpiScale:0.0} of {want:0.0})", () => Math.Abs(Map.LabelBoxes[0].Height - 2 * Map.DpiScale - want) < 0.6f);
            }
            var all = Store.Snapshot();
            var store = Map.Store; Map.Store = new TrackStore(); Repaint();
            using (var b = Capture("uimap-waiting"))
                Check(area, "the waiting text is on a dark pill", () => Map.HintRect.Width > 100 && Fraction(b, Rectangle.Round(Map.HintRect), c => c.R < 60 && c.G < 60 && c.B < 70) > 0.5);
            Map.Store = store; Repaint();

            // ---------- the tapped item stays in sight ----------
            Map.FollowSelf = false; Map.View.Zoom = 15; Map.CenterOn(lat, lon); Repaint();
            void Put(string uid, int px, int py)
            {
                Map.View.FromScreen(px, py, out double la, out double lo);
                Send(Cfg.TeamPort, Ev(uid, "a-h-G-U-C", la, lo, uid));
                WaitFor(() => Get(uid) != null); Repaint();
            }
            var e1 = new Point(Map.Width - 100, Map.Height / 2);
            Put("EDGE-1", e1.X, e1.Y);
            Tap(e1); Pump(300); Repaint();
            var t1 = Get("EDGE-1").Event;
            Check(area, "not following: the tapped item is brought just inside the map beside the panel",
                () => Page == "details" && Math.Abs(OnMap(t1.Lat, t1.Lon).X - (Map.Width - Map.SideWidth - 60 * Map.DpiScale)) <= 2 && Math.Abs(OnMap(t1.Lat, t1.Lon).Y - e1.Y) <= 2);
            Check(area, "and no arrow", () => Map.EdgeArrowRect.IsEmpty);
            Call(Form, "ClosePanel"); Pump(200);

            Map.FollowSelf = true; Repaint();
            var e2 = new Point(Map.Width - 100, Map.Height / 2 - 80);
            Put("EDGE-2", e2.X, e2.Y);
            Tap(e2); Pump(300); Repaint();
            var t2 = Get("EDGE-2").Event;
            Check(area, "locked on you: the map stays", () => Page == "details" && Math.Abs(Map.View.CenterLat - lat) < 1e-6 && Math.Abs(Map.View.CenterLon - lon) < 1e-6);
            Check(area, "an arrow at the edge points to the item, with its range (" + Map.EdgeArrowText + ")",
                () => OnMap(t2.Lat, t2.Lon).X > Map.Width - Map.SideWidth && !Map.EdgeArrowRect.IsEmpty && Map.EdgeArrowRect.Right <= Map.Width - Map.SideWidth
                      && Map.EdgeArrowRect.Left > Map.Width - Map.SideWidth - 60 && Map.EdgeArrowText == GeoMath.FormatDistance(GeoMath.Distance(lat, lon, t2.Lat, t2.Lon)));
            Shot("uimap-edge-arrow");
            Call(Form, "ClosePanel"); Pump(200); Repaint();
            Check(area, "no longer selected, no arrow", () => Map.EdgeArrowRect.IsEmpty);

            // ---------- a tap while typing ----------
            Chat("u3", "Type check"); WaitFor(() => Store.Chat.Unread > 0);
            ShowPageNow("conv:T-UIMAP"); Pump(200); Repaint();
            Tap(Map.Side.Items.OfType<FieldItem>().First().Rect);
            Type("on my");
            var e3 = new Point(120, Map.Height / 2);
            Put("EDGE-3", e3.X, e3.Y);
            Check(area, "a text box has the focus", () => Map.Side.Focused != null);
            Tap(e3); Pump(300);
            Check(area, "tapping a map item while typing selects it and keeps the page", () => Page == "conv:T-UIMAP" && Map.SelectedUid == "EDGE-3" && Map.Side.Focused == null);
            Tap(e3); Pump(300);
            Check(area, "tapped again, its details open", () => Page == "details" && Map.SelectedUid == "EDGE-3");
            Call(Form, "ClosePanel"); Pump(200);
        }
        finally
        {
            DockWatch.HostOf = hostWas; TabletHost.TitleOf = titleWas; TabletHost.BoundsOf = boundsWas;
            Cfg.Toolbar = barWas; Call(Form, "ApplyToolbar");
            Cfg.DockedClean = true; Cfg.DockedFollow = true; Cfg.Save();
            Map.ShowOwnSymbol = Cfg.OwnSymbol; Map.Toast = null; Map.PlaceAt = null;
            LayerFilter.Load(Cfg.HiddenLayers); Store.Remove("HIDDEN-1");
            Call(Form, "ClosePanel");
            foreach (var uid in new[] { "EDGE-1", "EDGE-2", "EDGE-3" }) Store.Remove(uid);
            Store.Emergencies.Dismiss(alertUid);
            ReadAll();
            Form.MinimumSize = minWas; Form.ClientSize = sizeWas; Pump(1200);
            Map.View.Zoom = zoomWas; Map.FollowSelf = followWas; Map.CenterOn(latWas, lonWas); Repaint();
        }
    }
}
