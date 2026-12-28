using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using ArmaTakMap;

/// <summary>Settings: the short first page and the pages below it.</summary>
static partial class Program
{
    static void SettingsPagesChecks()
    {
        const string area = "setpages";
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        var sizeWas = Form.ClientSize; var minWas = Form.MinimumSize; var hostWas = DockWatch.HostOf; var memoryWas = MainForm.ScreenMemory;
        var updateWas = Field(Form, "_update");
        var tabletWas = Directory.Exists(FieldTablet.ManifestDir) ? Snapshot(FieldTablet.ManifestDir) : new Dictionary<string, string>();
        string nameWas = Cfg.ChatName, soundWas = Cfg.MessageSound, readoutWas = Cfg.RangeBearingLabel, pointerWas = Cfg.Pointer, urlWas = Cfg.UpdateUrl;
        bool cleanWas = Cfg.DockedClean;
        string tapWas = Cfg.TapOpens;

        void Resize(int w, int h) { Form.ClientSize = new Size(w, h); Pump(1200); Repaint(); }
        void Docked(int w, int h) { Form.MinimumSize = Size.Empty; DockWatch.HostOf = _ => new IntPtr(4343); Resize(1200, 700); Resize(w, h); }
        void Undocked(int w, int h) { DockWatch.HostOf = hostWas; Resize(w, h); Form.MinimumSize = minWas; }
        void At(Size s) { if (s.Width < 800) Docked(s.Width, s.Height); else Undocked(s.Width, s.Height); }
        void Open(string page) { Call(Form, "ClosePanel"); Pump(100); Call(Form, "ShowPage", page); Pump(200); Repaint(); }
        List<SettingRow> Rows() => Map.Side.Items.OfType<SettingRow>().ToList();
        SettingRow The(string name) => Rows().First(r => r.Name == name);
        // Scrolled into view first, as a player would, then tapped.
        void Press(string start) { Tap(PanelButton(start).Rect); Pump(200); Repaint(); }
        var sizes = new[] { new Size(1200, 760), new Size(1282, 575), new Size(700, 316), new Size(470, 183) };
        const string longName = "Bartholomew Featherstonehaugh3";   // 30 letters

        try
        {
            Call(Form, "ClosePanel"); Map.Toast = null; Map.Popup = null; Pump(100);

            // ---- 1: the first page fits a full-size tablet and a desktop window
            foreach (var size in new[] { new Size(1282, 575), new Size(1200, 760) })
            {
                At(size); Open("settings"); Shot("settings-first-" + size.Width);
                Check(area, $"at {size.Width}x{size.Height} the first page's ten rows fit without scrolling", () => Rows().Count == 10 && Map.Side.MaxScroll == 0);
            }

            // ---- 2: the docked R25
            At(new Size(470, 183)); Open("settings"); Shot("settings-first-470");
            Check(area, "at 470x183 docked, Clear map when the R25 is docked is the first row and wholly visible", () =>
            {
                var first = Map.Side.Items.First() as SettingRow;
                return first != null && first.Name == "Clear map when the R25 is docked" && first.Rect.Top >= Map.Side.ScrollArea.Top && first.Rect.Bottom <= Map.Side.ScrollArea.Bottom;
            });

            // ---- 9 and 3: the longest values, and the orange ones
            Undocked(1200, 760);
            string entry = FieldTablet.Register(Settings.ExePath);
            File.WriteAllText(entry, File.ReadAllText(entry).Replace("\"reuseExisting\":true", "\"reuseExisting\":null"));
            SetField(Form, "_update", UpdateCheck.Parse("{\"version\":\"9.9.9\",\"url\":\"https://example.invalid\",\"notes\":\"x\"}"));
            Cfg.ChatName = longName;
            Open("settings");
            Check(area, "an old tablet entry shows as \"update the entry\" in orange on Settings", () => The("Tablet and R25").Value == "update the entry" && The("Tablet and R25").Alert);
            Check(area, "a newer version shows as \"update ready\" in orange", () => The("Help and about").Value == "update ready" && The("Help and about").Alert);
            foreach (var size in sizes)
            {
                At(size);
                var cut = new List<string>(); int seen = 0;
                foreach (var page in new[] { "settings", "set-map", "set-tablet", "takserver", "symbols", "iconpacks", "usage", "update" })
                {
                    Open(page);
                    using (var bmp = new Bitmap(10, 10)) using (var g = Graphics.FromImage(bmp))
                        foreach (var r in Rows()) { seen++; if (!r.NameWhole(g, Map.Side)) cut.Add(page + ": " + r.Name); }
                }
                Check(area, $"at {size.Width}x{size.Height} no row's name is cut off ({seen} rows)" + (cut.Count > 0 ? ": " + string.Join("; ", cut) : ""), () => seen >= 18 && cut.Count == 0);
            }
            Undocked(1200, 760);
            foreach (var f in Directory.GetFiles(FieldTablet.ManifestDir, "*.json")) File.Delete(f);
            foreach (var kv in tabletWas) File.WriteAllText(Path.Combine(FieldTablet.ManifestDir, kv.Key), kv.Value);
            SetField(Form, "_update", updateWas);
            Cfg.ChatName = nameWas;
            Open("settings");
            Check(area, "with nothing to update, neither row asks for attention", () => !The("Tablet and R25").Alert && !The("Help and about").Alert && The("Help and about").Value == Settings.AppVersion);

            // ---- 4: everything that was on the one long page is on exactly one page now
            var found = new Dictionary<string, List<string>>();
            foreach (var page in new[] { "settings", "symbols", "set-map", "set-tablet", "takserver", "set-ports", "set-about", "usage" })
            {
                Open(page);
                found[page] = Map.Side.Items.Select(i => i is SettingRow r ? r.Name : i is ButtonItem b ? b.Text : i is CheckItem c ? c.Text
                    : i is HeadingItem h ? "# " + h.Text : i is TextItem t ? "~ " + t.Text : "").ToList();
            }
            var wrong = new List<string>();
            var wanted = new[]
            {
                "# Own position port", "# Team and markers port", "# Extra ports", "Also listen to TAK SA multicast", "# Chat and markers go to",
                "# Your name on chat and markers", "Save name", "Apply ports", "Choose top-bar tools", "Pan buttons", "Range & bearing readout",
                "Bearings", "Map imagery scaling", "Name and symbols", "Icon packs", "Plugins", "Tablet pointer", "Message sound",
                "Stay on me when docked", "Clear map when the R25 is docked", "Screens inside Arma", "Tap opens", "Hold to point", "Auto-publish markers",
                "Anonymous usage data", "Share anonymous usage data", "Add to Field Tablet", "Check for updates…", "User manual",
                "Button guide", "Open the log folder", "Report a bug…", "~ " + Settings.AppTitle + " (TABTAK.exe version", "~ Program: ",
                "~ Settings file: ", "~ Log: ",
            };
            foreach (var w in wanted)
            {
                var where = found.SelectMany(kv => kv.Value.Where(s => s.StartsWith(w, StringComparison.Ordinal)).Select(s => kv.Key)).ToList();
                if (where.Count != 1) wrong.Add(w + " (" + (where.Count == 0 ? "nowhere" : string.Join(", ", where)) + ")");
            }
            Check(area, $"each of the {wanted.Length} items of the old Settings page is on exactly one page" + (wrong.Count > 0 ? ": " + string.Join("; ", wrong) : ""), () => wrong.Count == 0);

            // ---- 5: switches and choices act, save at once and stay on their page
            MainForm.ScreenMemory = () => new ArrayScreenMemory();
            Cfg.UpdateUrl = "http://127.0.0.1:9/latest.json";   // turning the automatic check on must not reach out
            bool Saved(string line) => File.ReadAllLines(Cfg.Path).Contains(line);
            string Bit(bool v) => v ? "true" : "false";
            void Switch(string page, string name, string key, Func<bool> value)
            {
                Open(page);
                bool was = value();
                Press(name + ":");
                Check(area, $"{name}: a tap turns it {(was ? "off" : "on")}, saves it and stays on the page", () => value() == !was && The(name).On == !was && Saved(key + "=" + Bit(!was)) && Page == page);
                Press(name + ":");
                Check(area, $"{name}: and back", () => value() == was && Saved(key + "=" + Bit(was)) && Page == page);
            }
            void Choice(string page, string name, int choices, Func<string> line)
            {
                Open(page);
                string was = line(); var seen = new List<string> { The(name).Value }; bool ok = true;
                for (int i = 0; i < choices; i++) { Press(name + ":"); seen.Add(The(name).Value); ok &= Saved(line()) && Page == page; }
                Check(area, $"{name}: taps move through {string.Join(", ", seen)}, each saved at once", () => ok && line() == was && seen.Distinct().Count() == choices);
            }
            Switch("settings", "Clear map when the R25 is docked", "DockedClean", () => Cfg.DockedClean);
            Choice("settings", "Message sound", 3, () => "MessageSound=" + Cfg.MessageSound);
            Choice("set-map", "Tap opens", 2, () => "TapOpens=" + Cfg.TapOpens);
            Open("set-map"); Shot("settings-map");
            Check(area, "Tap opens is the first row of Map screen, above Hold to point, with a line that says what it does", () =>
            {
                List<string> Texts() => Map.Side.Items.OfType<TextItem>().Select(t => t.Text).ToList();
                bool first = Rows()[0].Name == "Tap opens" && Rows()[1].Name == "Hold to point" && The("Tap opens").Value == Cfg.TapOpens;
                Press("Tap opens:"); bool menu = Cfg.TapOpens == "menu" && Texts().Contains("A tap on something on the map opens buttons around it.");
                Press("Tap opens:"); return first && menu && Cfg.TapOpens == "details" && Texts().Contains("A tap on something on the map opens its details page.");
            });
            Switch("set-map", "Hold to point", "HoldToPoint", () => Cfg.HoldToPoint && Map.HoldToPoint);
            Choice("set-map", "Range & bearing readout", 2, () => "RangeBearingLabel=" + Cfg.RangeBearingLabel);
            Switch("set-map", "Pan buttons", "PanPad", () => Map.ShowPanPad);
            Switch("set-tablet", "Stay on me when docked", "DockedFollow", () => Cfg.DockedFollow);
            Choice("set-tablet", "Tablet pointer", 3, () => "Pointer=" + Map.PointerMode);
            Switch("set-tablet", "Screens inside Arma", "GameScreen", () => Cfg.GameScreen);
            Switch("takserver", "Auto-publish markers", "AutoPublish", () => Cfg.AutoPublish);
            Switch("symbols", "Show my own 2525C symbol", "OwnSymbol", () => Cfg.OwnSymbol);
            Switch("iconpacks", "Draw 2525C symbols from the icon pack", "IconPackSymbols", () => Cfg.IconPackSymbols);
            Switch("update", "Check automatically", "UpdateCheck", () => Cfg.UpdateCheck);
            Open("usage"); Press("Share anonymous usage data:");
            Check(area, "Share anonymous usage data: a tap turns it on, saves it and stays on the page", () => Cfg.UsageData == "on" && Saved("UsageData=on") && Page == "usage" && The("Share anonymous usage data").On == true);
            Press("Share anonymous usage data:");
            Check(area, "Share anonymous usage data: and back", () => Cfg.UsageData == "off" && Saved("UsageData=off") && Page == "usage");
            bool pad = Map.ShowPanPad;
            OpenMenu(); Tap(TileNamed("Pan buttons").Rect); Pump(200);
            Check(area, "the Pan buttons tool saves at once too", () => Map.ShowPanPad != pad && Saved("PanPad=" + Bit(!pad)));
            Tap(TileNamed("Pan buttons").Rect); Pump(200);

            // ---- 6: the name and the ports are saved apart
            List<object> Feeds() => ((System.Collections.IEnumerable)Field(Form, "_feeds")).Cast<object>().ToList();
            var feeds = Feeds();
            Open("symbols");
            var box = Map.Side.Items.OfType<FieldItem>().First();
            Tap(box.Rect);
            for (int i = 0; i < 40; i++) Type("\b");
            Type("Gate Name");
            bool dots = Cfg.TeamDots;
            Press(dots ? "○ 2525C symbols" : "○ Team dots"); Press(dots ? "○ Team dots" : "○ 2525C symbols");
            Check(area, "a name typed and not saved yet survives the other taps on its page", () => Map.Side.Items.OfType<FieldItem>().First().Value == "Gate Name" && Cfg.ChatName == nameWas);
            Press("Save name");
            Check(area, "Save name saves the name and does not restart the listeners", () => Cfg.ChatName == "Gate Name" && Saved("ChatName=Gate Name") && Page == "symbols" && Feeds().SequenceEqual(feeds));
            Open("symbols"); Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type(" 2\r"); Pump(200);
            Check(area, "Enter in the name box saves too", () => Cfg.ChatName == "Gate Name 2" && Saved("ChatName=Gate Name 2"));
            Open("set-ports"); Press("Apply ports"); Pump(200);
            Check(area, "Apply ports restarts the listeners and leaves the name alone", () => Cfg.ChatName == "Gate Name 2" && Page == "network" && !Feeds().SequenceEqual(feeds));

            // ---- 7: the arrow, and the place it returns to
            foreach (var row in new[] { ("Map screen", "set-map"), ("Tablet and R25", "set-tablet"), ("Connection to Arma", "set-ports"), ("Help and about", "set-about") })
            {
                Open("settings"); Press(row.Item1);
                bool there = Page == row.Item2;
                BackArrow();
                Check(area, $"{row.Item1} opens its page, and the arrow goes back to Settings", () => there && Page == "settings");
            }
            Open("network"); Press("Change ports"); bool ports = Page == "set-ports";
            BackArrow();
            Check(area, "the ports opened from Network go back to Network", () => ports && Page == "network");
            At(new Size(470, 183));
            Open("settings");
            var low = PanelButton("Help and about"); float left = Map.Side.Scroll;
            Tap(low.Rect); Pump(200); BackArrow();
            Check(area, $"going back to Settings returns to the same place ({left:0} px down)", () => left > 0 && Page == "settings" && Math.Abs(Map.Side.Scroll - left) < 1);
            Press("Map screen"); PanelButton("Icon packs"); float deep = Map.Side.Scroll;
            Press("Icon packs"); BackArrow();
            Check(area, $"and to Map screen ({deep:0} px down)", () => deep > 0 && Page == "set-map" && Math.Abs(Map.Side.Scroll - deep) < 1);
            BackArrow(); Press("Map screen");
            Check(area, "a page opened afresh starts at the top", () => Page == "set-map" && Map.Side.Scroll == 0);
            Open("settings");
            Check(area, "and so does Settings after the panel was closed", () => Map.Side.Scroll == 0);
            Undocked(1200, 760);

            // ---- 8: what outside programs look up by name
            var flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
            Check(area, "BuildSettingsPage, BuildTakServerPage and BuildConversationPage keep their names",
                () => new[] { "BuildSettingsPage", "BuildTakServerPage", "BuildConversationPage" }.All(n => typeof(MainForm).GetMethods(flags).Any(m => m.Name == n)));
            Open("set-ports");
            var fields = Map.Side.Items.OfType<FieldItem>().ToList();
            Check(area, "the ports page has four boxes, the team port second", () => fields.Count == 4 && fields[1].Value == Cfg.TeamPort.ToString());
            Open("settings");
            Check(area, "and the first page has none", () => !Map.Side.Items.OfType<FieldItem>().Any());
        }
        finally
        {
            Call(Form, "ClosePanel"); Pump(100);
            SetField(Form, "_update", updateWas);
            if (Directory.Exists(FieldTablet.ManifestDir))
            {
                foreach (var f in Directory.GetFiles(FieldTablet.ManifestDir, "*.json")) File.Delete(f);
                foreach (var kv in tabletWas) File.WriteAllText(Path.Combine(FieldTablet.ManifestDir, kv.Key), kv.Value);
            }
            MainForm.ScreenMemory = memoryWas;
            Cfg.ChatName = nameWas; Cfg.MessageSound = soundWas; Cfg.RangeBearingLabel = Map.RbLabelPlace = readoutWas;
            Cfg.Pointer = Map.PointerMode = pointerWas; Cfg.DockedClean = cleanWas; Cfg.UpdateUrl = urlWas; Cfg.TapOpens = tapWas; Cfg.Save();
            Undocked(sizeWas.Width, sizeWas.Height); Map.Toast = null; Repaint();
        }
    }
}
