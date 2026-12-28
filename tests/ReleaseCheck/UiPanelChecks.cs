using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>The small UI fixes of the side panel: deletes, chat list, back arrow, colours, small texts.</summary>
static partial class Program
{
    /// <summary>The button on the question card that does what was asked.</summary>
    static void Confirm(string yes = "Delete") { Tap(PopupButtonRect(yes)); Pump(300); }

    /// <summary>The arrow in the side panel's header.</summary>
    static void BackArrow() { Repaint(); Tap(new RectangleF(Map.Width - Map.SideWidth, 0, 44, 44)); Pump(300); Repaint(); }

    static void UiPanelChecks()
    {
        const string area = "ui panel";
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        const double lat0 = 39.8800, lon0 = 25.3300;   // clear of what the other checks left on the map
        var sizeWas = Form.ClientSize; var minWas = Form.MinimumSize; var hostWas = DockWatch.HostOf;
        bool followWas = Map.FollowSelf; var viewWas = (Map.View.CenterLat, Map.View.CenterLon, Map.View.Zoom);
        string teamWas = Cfg.MyTeam, roleWas = Cfg.MyRole, gridWas = Cfg.GridColour;
        var host = new IntPtr(4343);
        void Resize(int w, int h) { Form.ClientSize = new Size(w, h); Pump(1200); Repaint(); }
        void Docked(int w, int h) { Form.MinimumSize = Size.Empty; DockWatch.HostOf = _ => host; Resize(1200, 700); Resize(w, h); }
        void Undocked(int w, int h) { DockWatch.HostOf = hostWas; Resize(w, h); Form.MinimumSize = minWas; Map.FollowSelf = false; }
        List<ButtonItem> Buttons_() => Map.Side.Items.OfType<ButtonItem>().ToList();
        ButtonItem Named(string text) => Buttons_().FirstOrDefault(b => b.Text == text);
        bool Has(string start) => Buttons_().Any(b => b.Text.StartsWith(start));
        void Open(string page) { Call(Form, "ClosePanel"); Pump(100); Call(Form, "ShowPage", page); Pump(200); Repaint(); }
        void Go(string page) { Call(Form, "ShowPageNow", page); Pump(100); Repaint(); }

        Call(Form, "ClosePanel"); Map.Toast = null; Pump(100);
        Map.FollowSelf = false; Map.CenterOn(lat0, lon0); Map.View.Zoom = 15; Repaint();
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0 - 0.002, lon0, "Me")); WaitFor(() => Store.Self != null);
        string Player(string uid, string name, double d, string endpoint) => Ev(uid, "a-f-G-U-C-I", lat0 + d, lon0 + 0.002, name)
            .Replace("<contact callsign=\"" + name + "\"/>", "<contact callsign=\"" + name + "\"" + (endpoint == null ? "" : " endpoint=\"" + endpoint + "\"") + "/>");
        Send(Cfg.TeamPort, Player("UI-ARMA", "Ui Arma", 0.000, "127.0.0.1:17013:tcp"));
        Send(Cfg.TeamPort, Player("UI-ATAK", "Ui Atak", 0.001, "192.168.1.20:4242:tcp"));
        Send(Cfg.TeamPort, Player("UI-SRV", "Ui Wintak", 0.002, "*:-1:stcp"));
        Send(Cfg.TeamPort, Player("UI-AI", "Ui Rifleman", 0.003, null));
        WaitFor(() => new[] { "UI-ARMA", "UI-ATAK", "UI-SRV", "UI-AI" }.All(u => Get(u) != null));

        var made = new List<string>();
        CotEvent Mark(string name, string type, double d)
        {
            var ev = new CotEvent { Uid = "TABTAK-ui-" + Guid.NewGuid().ToString("N").Substring(0, 10), Type = type, Lat = lat0 + d, Lon = lon0 - 0.002,
                Callsign = name, How = "h-g-i-g-o", Time = DateTime.UtcNow, Start = DateTime.UtcNow, Stale = DateTime.UtcNow.AddHours(2), StrokeArgb = unchecked((int)0xFFFF0000) };
            Call(Form, "PublishMarker", ev, false); made.Add(ev.Uid); Pump(100);
            return ev;
        }
        void Select(string uid) { Call(Form, "ClosePanel"); Pump(100); Map.Select(uid); Pump(300); Repaint(); }

        try
        {
            // ---- deleting for everyone ----
            var mk = Mark("Ui cache", "b-m-p-s-m", 0.001);
            Select(mk.Uid);
            Check(area, "delete is a red button, last on the page, apart from the rest", () =>
            {
                var del = Map.Side.Items.Last() as ButtonItem;
                return del != null && del.Text == "Delete from both maps" && del.Danger && del.Rect.Top - Map.Side.Items[Map.Side.Items.Count - 2].Rect.Bottom >= 12;
            });
            lock (Sent) Sent.Clear();
            Tap(PanelButton("Delete from both maps").Rect);
            Check(area, "it asks first, and nothing is deleted or sent", () => Map.Popup != null && Map.Popup.Question && Map.Popup.Title == "Delete Ui cache for everyone?"
                && string.Join(",", Map.PopupButtons.Select(b => b.Button.Text)) == "Delete,Keep" && Get(mk.Uid) != null && SentCount("t-x-d-d") == 0);
            Pump(800);
            Check(area, "the question stays while the timer runs", () => Map.Popup != null && Map.Popup.Title.StartsWith("Delete Ui cache"));
            Tap(PopupButtonRect("Keep")); Pump(600);
            Check(area, "Keep takes the card away and keeps it", () => Map.Popup == null && Get(mk.Uid) != null && Page == "details" && SentCount("t-x-d-d") == 0);
            Tap(PanelButton("Delete from both maps").Rect);
            BackArrow();
            Check(area, "leaving the page closes the question", () => Map.Popup == null && Get(mk.Uid) != null);
            var other = Mark("Ui other", "b-m-p-s-m", -0.001);
            Select(mk.Uid); Tap(PanelButton("Delete from both maps").Rect);
            Map.Select(other.Uid); Pump(500); Repaint();
            Check(area, "selecting another item closes it too", () => Map.Popup == null && Map.SelectedUid == other.Uid);
            Select(mk.Uid); Tap(PanelButton("Delete from both maps").Rect);
            Store.Remove(mk.Uid); Pump(700); Repaint();
            Check(area, "and so does the item going away", () => Map.Popup == null);
            Call(Form, "PublishMarker", mk, false); Pump(100);
            Select(mk.Uid);
            Call(Form, "Ask", "First question?", "", "Yes", (Action)(() => { }));
            SetField(Form, "_notice", new MapPopup { Title = "A message", Text = "Wait.", Buttons = new[] { new PopupButton { Text = "OK", Run = () => { SetField(Form, "_notice", null); Map.Popup = null; } } } });
            Pump(600);
            Check(area, "a message waiting for OK comes before the question", () => Map.Popup != null && Map.Popup.Title == "A message");
            Tap(PopupButtonRect("OK")); Pump(600);
            Check(area, "and the question is back after it", () => Map.Popup != null && Map.Popup.Title == "First question?");
            Tap(PopupButtonRect("Keep")); Pump(300);

            foreach (var size in new[] { new Size(470, 183), new Size(700, 316), new Size(1282, 575) })
            {
                if (size.Width < 800) Docked(size.Width, size.Height); else Undocked(size.Width, size.Height);
                Select(mk.Uid);
                Tap(PanelButton("Delete from both maps").Rect);
                string at = size.Width + "x" + size.Height;
                Check(area, $"at {at} the question and both buttons are on screen", () => Map.Popup != null
                    && Map.ClientRectangle.Contains(Rectangle.Round(Map.PopupRect)) && Map.PopupButtons.Count == 2 && Map.PopupButtons.All(b => Map.PopupRect.Contains(b.Rect) && b.Rect.Height >= 30));
                Shot("ui-delete-ask-" + size.Width);
                Tap(PopupButtonRect("Keep")); Pump(300);
                Check(area, $"at {at} Keep can be tapped", () => Map.Popup == null && Get(mk.Uid) != null);
                Shot("ui-details-" + size.Width);
            }
            Undocked(1200, 760);
            Select(mk.Uid); Tap(PanelButton("Delete from both maps").Rect);
            lock (Sent) Sent.Clear();
            Confirm();
            Check(area, "Delete on the card deletes it for everyone", () => Get(mk.Uid) == null && SentCount("t-x-d-d") > 0 && Map.Popup == null && Page == null);

            var shape = Mark("Ui area", "u-d-r", 0.002);
            Select(shape.Uid);
            Check(area, "a shape's delete is red and asks too", () => Named("Delete from all maps")?.Danger == true && Map.Side.Items.Last() == Named("Delete from all maps"));
            Tap(PanelButton("Delete from all maps").Rect);
            Check(area, "with its own name", () => Get(shape.Uid) != null && Map.Popup?.Title == "Delete Ui area for everyone?");
            Confirm();

            Open("menu");
            int before = Store.Snapshot().Count;
            Tap(TileNamed("Clear contacts").Rect); Pump(300);
            Check(area, "Clear contacts asks first", () => Map.Popup?.Title == "Clear contacts?" && Get("UI-AI") != null && Store.Snapshot().Count == before);
            Tap(PopupButtonRect("Keep")); Pump(300);
            Check(area, "Keep keeps them", () => Map.Popup == null && Get("UI-AI") != null && Page == "menu");

            // ---- Message a player ----
            Open("chat");
            Check(area, "Message a player lists ArmaTAK players, ATAK and TAK Server users", () => Has("Ui Arma") && Has("Ui Atak") && Has("Ui Wintak"));
            Check(area, "and no AI unit", () => !Has("Ui Rifleman") && Get("UI-AI") != null);

            // ---- scroll buttons ----
            for (int i = 0; i < 12; i++) Store.Chat.AddOutgoing("UI-ARMA", "Ui Arma", "Me", "Line " + i, "ui-" + i);
            Docked(470, 183);
            Open("conv:UI-ARMA");
            var side = Map.Side;
            bool Apart() => side.UpButton.IsEmpty || side.DownButton.IsEmpty || !side.UpButton.IntersectsWith(side.DownButton);
            Check(area, "a tiny chat at the newest message shows only the up button", () => !side.UpButton.IsEmpty && side.DownButton.IsEmpty);
            Shot("ui-conv-bottom-470");
            side.Scroll = 0; Repaint();
            Check(area, "at the oldest only the down button", () => side.UpButton.IsEmpty && !side.DownButton.IsEmpty);
            side.Scroll = side.MaxScroll / 2; Repaint();
            Check(area, "in between both, beside each other", () => !side.UpButton.IsEmpty && !side.DownButton.IsEmpty && Apart()
                && side.ScrollArea.Contains(side.UpButton) && side.ScrollArea.Contains(side.DownButton));
            Shot("ui-conv-middle-470");
            Docked(700, 316); Open("conv:UI-ARMA"); Shot("ui-conv-700");
            Check(area, "they never lie on each other", () => Apart());
            Undocked(1282, 575); Open("conv:UI-ARMA"); Shot("ui-conv-1282");
            Check(area, "with room, both are at their ends", () => !side.UpButton.IsEmpty && !side.DownButton.IsEmpty && side.DownButton.Top > side.UpButton.Bottom);
            Undocked(1200, 760);

            // ---- the header arrow ----
            void Up(string from, string to)
            {
                Open(from); BackArrow();
                Check(area, $"the arrow on {from} goes to {to ?? "the map"}", () => Page == to);
            }
            // The sub-pages of a 9-line and a request need one to be in the making.
            SetField(Form, "_med", null);   // the request of an earlier check has casualties already
            Open("nineline"); Open("medevac"); Tap(PanelButton("Add casualty").Rect); Pump(200);
            Check(area, "the casualty page is open", () => Page == "medevac-zmist:0");
            Up("conv:UI-ARMA", "chat");
            Up("bearings", "set-map"); Up("imageryscaling", "set-map"); Up("symbols", "settings"); Up("iconpacks", "set-map"); Up("set-map", "settings"); Up("set-tablet", "settings"); Up("set-about", "settings");
            Up("plugins", "settings"); Up("whatsnew", "set-about"); Up("usage", "settings");
            Up("mapsadvanced", "basemap"); Up("mapsterrains", "basemap"); Up("mapsterrain:altis", "mapsterrains");
            Up("harris", "radios"); Up("harris-ch", "harris"); Up("waverelay", "radios"); Up("waverelay-mesh", "waverelay");
            Up("nineline-mark", "nineline"); Up("nineline-dest", "nineline"); Up("nineline-munition", "nineline");
            Up("medevac-zmist:0", "medevac"); Up("excheck-templates", "excheck"); Up("excheck-cl:x", "excheck");
            Up("excheck-tpl:x", "excheck-templates"); Up("excheck-task:x|y", "excheck-cl:x");
            Up("emergency-confirm:911", "emergency"); Up("import-choice", "packages"); Up("bugreport-done", "bugreport");
            Up("settings", null); Up("contacts", null);

            Call(Form, "ClosePanel"); Pump(100); TapButton("menu"); Pump(200);
            Tap(TileNamed("Settings").Rect); Pump(200); Tap(PanelButton("Map screen").Rect); Pump(200);
            Tap(PanelButton("Bearings:").Rect); Pump(200);
            Check(area, "no extra Back button on a sub-page", () => Page == "bearings" && !Buttons_().Any(b => b.Text.Contains("Back")));
            BackArrow(); Check(area, "menu, Settings, Map screen, Bearings: the arrow goes back to Map screen", () => Page == "set-map");
            BackArrow(); Check(area, "and then to Settings", () => Page == "settings");
            BackArrow(); Check(area, "and then to the menu", () => Page == "menu");
            BackArrow(); Check(area, "and then closes", () => Page == null);

            void FromContacts()
            {
                Open("contacts");
                var table = Map.Side.Items.OfType<TableItem>().First();
                int row = table.Rows.FindIndex(r => r.Cells[0] == "Ui Arma");
                Tap(new RectangleF(table.Rect.X + 20, table.Rect.Y + 28 * Map.DpiScale * (row + 1.5f), 1, 1)); Pump(300);
            }
            FromContacts();
            Check(area, "details opened from Contacts", () => Page == "details" && Map.SelectedUid == "UI-ARMA");
            BackArrow(); Check(area, "the arrow on those details goes back to Contacts", () => Page == "contacts");
            FromContacts(); Tap(PanelButton("Message Ui Arma").Rect); Pump(200);
            BackArrow(); Check(area, "the conversation goes to Chat", () => Page == "chat");
            Select("UI-ARMA"); BackArrow();
            Check(area, "details tapped on the map close the panel", () => Page == null && Map.SelectedUid == null);

            var tgt = Mark("Ui target", "a-h-G", 0.0015);
            Select(tgt.Uid);
            Tap(PanelButton("9-line on this").Rect); Pump(300);
            Check(area, "a 9-line from a details page", () => Page == "nineline");
            Tap(PanelButton("Munition").Rect); Pump(200);
            BackArrow(); Check(area, "munition goes back to the 9-line", () => Page == "nineline");
            BackArrow(); Check(area, "and the 9-line back to those details", () => Page == "details" && Map.SelectedUid == tgt.Uid);

            // Unsaved input is kept.
            Open("chat"); Tap(PanelButton("Ui Arma").Rect); Pump(200);
            Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("half a message"); BackArrow();
            Tap(PanelButton("Ui Arma").Rect); Pump(200);
            Check(area, "a half-typed message survives going back", () => Map.Side.Items.OfType<FieldItem>().First().Value == "half a message");
            Open("chat"); Tap(PanelButton("New group").Rect); Pump(200);
            Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("Ui group"); BackArrow();
            Check(area, "a new group's page goes back to Chat", () => Page == "chat");

            // ---- colours ----
            var cm = Mark("Ui colour", "b-m-p-s-m", -0.0005);
            Select(cm.Uid);
            Check(area, "colour buttons show the colour, the chosen one marked, not filled green", () =>
                Named("Red").Swatch?.ToArgb() == Color.Red.ToArgb() && Named("Red").Accent && !Named("Yellow").Accent && Named("Black").Swatch?.ToArgb() == Color.Black.ToArgb());
            PanelButton("Black");   // scrolled into view; Red is in the same group of rows
            var red = Named("Red"); var black = Named("Black");
            using (var bmp = Capture("ui-colours"))
            {
                Color At(ButtonItem b, float x, float y) => bmp.GetPixel((int)(b.Rect.X + x * Map.DpiScale), (int)(b.Rect.Y + y * Map.DpiScale));
                Check(area, "the swatches are painted, black as (0,0,0)", () => Same(At(red, 17, 20), Color.FromArgb(255, 0, 0)) && At(black, 17, 20).ToArgb() == Color.Black.ToArgb());
                Check(area, "the chosen colour has a white border and the usual fill", () => At(red, red.Rect.Width / Map.DpiScale - 3, 20).R > 30 && Same(At(red, 70, 5), SidePanel.TileBg)
                    // The button can start part-way through a pixel, so its border may be brightest a row off.
                    && new[] { -1f, 0, 1 }.Select(y => At(red, 60, y)).Any(c => c.R > 180 && c.B > 180));
            }
            foreach (var size in new[] { new Size(470, 183), new Size(700, 316), new Size(1282, 575) })
            {
                if (size.Width < 800) Docked(size.Width, size.Height); else Undocked(size.Width, size.Height);
                var cut = new List<string>();
                foreach (var page in new[] { "nineline", "medevac", "measure", "shapes", "symbols", "basemap", "chat", "settings", "set-map", "set-tablet", "set-ports", "set-about", "takserver", "usage", "emergency", "conv:UI-ARMA", "details" })
                {
                    if (page == "details") Select(cm.Uid); else Open(page);
                    using (var bmp = new Bitmap(10, 10)) using (var g = Graphics.FromImage(bmp))
                        cut.AddRange(Map.Side.Items.OfType<ButtonItem>().Where(b => b.Half && b.Rect.Width > 0 && !b.Fits(g, Map.Side, b.Rect.Width)).Select(b => page + ": " + b.Text));
                }
                Check(area, $"at {size.Width}x{size.Height} no half-width button has its words cut off" + (cut.Count > 0 ? " (" + string.Join("; ", cut) + ")" : ""), () => cut.Count == 0);
                Select(cm.Uid); PanelButton("Red"); Shot("ui-colours-" + size.Width);
                Open("nineline"); Shot("ui-nineline-" + size.Width);
                Open("symbols"); Shot("ui-symbols-" + size.Width);
                Open("basemap"); PanelButton("Black"); Shot("ui-grid-" + size.Width);
            }
            Undocked(1200, 760);
            Open("nineline");
            Check(area, "BOT (bomb on target) is shown whole", () =>
            {
                var bot = Buttons_().First(b => b.Text.StartsWith("BOT") || b.Text.StartsWith("BOC"));
                using (var bmp = new Bitmap(10, 10)) using (var g = Graphics.FromImage(bmp)) return bot.Fits(g, Map.Side, bot.Rect.Width);
            });

            // ---- the refresh of the page being left ----
            Open("chat");
            SetField(Form, "_refreshPage", (Action)(() => Call(Form, "ShowPageNow", "chat")));   // as when a message has just come in
            Call(Form, "ShowPage", "settings");
            ((Action)Field(Form, "_refreshPage"))?.Invoke();   // the timer, before the new page is built
            Pump(200);
            Check(area, "a page that refreshes as you leave it doesn't come back", () => Page == "settings");

            // ---- hints ----
            Open("set-tablet");
            var hint = Map.Side.Items.OfType<TextItem>().First(t => t.Color == Color.Gray);
            Repaint(); Map.Side.Scroll += hint.Rect.Top - 100; Repaint();
            using (var bmp = Capture("ui-hint"))
                Check(area, "hint text is drawn lighter than plain grey", () => Fraction(bmp, Rectangle.Round(hint.Rect), c => c.R >= 145 && c.R <= 175 && c.B >= 150) > 0.005);
        }
        finally
        {
            Call(Form, "DropAsk"); Call(Form, "ClosePanel"); Pump(100);
            SetField(Form, "_med", null); SetField(Form, "_nl", null);
            SetField(Form, "_groupDraft", null); ((System.Collections.Generic.Dictionary<string, string>)Field(Form, "_drafts")).Remove("UI-ARMA");
            Store.Chat.LeaveGroup("UI-ARMA");   // takes its messages off the chat list
            Undocked(sizeWas.Width, sizeWas.Height);
            Cfg.MyTeam = teamWas; Cfg.MyRole = roleWas; Cfg.GridColour = gridWas; Cfg.Save();
            foreach (var uid in made.Concat(new[] { "UI-ARMA", "UI-ATAK", "UI-SRV", "UI-AI" })) Store.Remove(uid);
            Call(Form, "SaveMarkers");
            Map.FollowSelf = followWas; Map.CenterOn(viewWas.CenterLat, viewWas.CenterLon); Map.View.Zoom = viewWas.Zoom; Map.Toast = null; Repaint();
        }
    }
}
