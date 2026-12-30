using System;
using System.Drawing;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>Settings: a short first page, and what is set once or seldom on pages below it.</summary>
    public partial class MainForm
    {
        SettingRow Row(string name, string value, bool? on, bool opens, Action tap)
            => Side.Add(new SettingRow { Name = name, Value = value, On = on, Opens = opens, OnClick = tap, Text = SettingRow.Words(name, value, on, opens) });

        /// <summary>On/off. Saved at once.</summary>
        void SwitchRow(string name, bool on, Action<bool> set)
            => Row(name, null, on, false, () => { set(!on); _settings.Save(); AppLog.Info("Setting: " + name + (on ? " off" : " on")); _dirty = true; ShowPage(_page); });
        /// <summary>A few values: a tap moves to the next. Saved at once.</summary>
        void ChoiceRow(string name, string value, Action next)
            => Row(name, value, null, false, () => { next(); _settings.Save(); _dirty = true; ShowPage(_page); });
        SettingRow LinkRow(string name, string value, string page) => Row(name, value, null, true, () => ShowPage(page));
        void Hint(string text) => Side.Text(text, Color.Gray, 12);

        string TakSummary => !_settings.TakServer ? "off" : _tak.Connected ? "connected" : "not connected";
        string PortsSummary
        {
            get
            {
                var d = new Settings();
                return _settings.SelfPort == d.SelfPort && _settings.TeamPort == d.TeamPort && _settings.ChatPort == d.ChatPort
                    && string.IsNullOrWhiteSpace(_settings.ExtraPorts) && !_settings.ListenSaMulticast ? "usual ports" : "own ports";
            }
        }

        /// <summary>The first page. Rabbit Field Tablet's tests look this method up by name.</summary>
        void BuildSettingsPage()
        {
            Side.Title = "Settings";
            SwitchRow("Clear map when the R25 is docked", _settings.DockedClean, v => _settings.DockedClean = v);
            if (_settings.Chat) ChoiceRow("Message sound", MessageSound.Label(_settings.MessageSound), () =>
            {
                _settings.MessageSound = MessageSound.Next(_settings.MessageSound);
                MessageSound.Play(_settings.MessageSound);
            });
            LinkRow("Name and symbols", MyName, "symbols");
            LinkRow("Map screen", null, "set-map");
            var tablet = LinkRow("Tablet and R25", FieldTablet.EntryIsOld(Settings.ExePath) ? "update the entry" : null, "set-tablet");
            tablet.Alert = tablet.Value != null;
            LinkRow("Plugins", PluginsSummary(), "plugins");
            var tak = LinkRow("TAK Server", TakSummary, "takserver");
            LinkRow("Connection to Arma", PortsSummary, "set-ports");
            if (Usage.Url.Length > 0) LinkRow("Anonymous usage data", _settings.UsageData == "on" ? "on" : "off", "usage");
            bool newer = false;
#if !NO_UPDATER
            newer = UpdateCheck.IsNewer(_update, Settings.AppVersion);
#endif
            var about = LinkRow("Help and about", newer ? "update ready" : Settings.AppVersion, "set-about");
            about.Alert = newer;
            _refreshPage = () => { if (tak.Value != TakSummary) { tak.Value = TakSummary; tak.Text = SettingRow.Words(tak.Name, tak.Value, null, true); _map.Invalidate(); } };
        }

        void BuildMapScreenPage()
        {
            Side.Title = "Map screen";
            ChoiceRow("Tap opens", _settings.TapOpens == "details" ? "details" : "menu", () =>
                _settings.TapOpens = _settings.TapOpens == "details" ? "menu" : "details");
            Hint(_settings.TapOpens == "details"
                ? "A tap on something on the map opens its details page."
                : "A tap on something on the map opens buttons around it.");
            SwitchRow("Hold to point", _settings.HoldToPoint, v => _settings.HoldToPoint = _map.HoldToPoint = v);
            Hint(_settings.HoldToPoint
                ? "Hold on an empty spot: everyone sees a pointer there until you let go. Right-click opens the menu for that spot."
                : "On: holding on an empty spot shows everyone a pointer there, instead of opening the menu.");
            ChoiceRow("Range & bearing readout", _map.RbLabelPlace == "cursor" ? "by the cursor" : "bottom left", () =>
                _settings.RangeBearingLabel = _map.RbLabelPlace = _map.RbLabelPlace == "cursor" ? "corner" : "cursor");
            SwitchRow("Pan buttons", _map.ShowPanPad, v => _settings.PanPad = _map.ShowPanPad = v);
            AddZoomKeyRows();
            LinkRow("Bearings", (Bearings.UseMagnetic ? "magnetic" : "true") + (Bearings.UseMils ? " (mils " : " (°") + Bearings.Suffix + ")", "bearings");
            LinkRow("Map imagery scaling", ImageryScaling.Current + "x", "imageryscaling");
            LinkRow("Icon packs", IconPacksSummary(), "iconpacks");
            Row("Choose top-bar tools", null, null, true, () => { _editToolbar = true; _hideTools = false; ShowPage("menu"); });
            LinkRow("Maps, grids and elevation", null, "basemap");
        }

        void BuildTabletPage()
        {
            Side.Title = "Tablet and R25";
            SwitchRow("Stay on me when docked", _settings.DockedFollow, v => _settings.DockedFollow = v);
            Hint("While the tablet is small over the game, the map stays on you. At full size it goes back to where you were looking.");
            ChoiceRow("Tablet pointer", PointerLabel(_map.PointerMode), () =>
            {
                _settings.Pointer = _map.PointerMode = _map.PointerMode == "auto" ? "on" : _map.PointerMode == "on" ? "off" : "auto";
                if (_map.PointerMode == "off") _map.HidePointer();
            });
            Hint("The pointer TABTAK draws itself. Auto shows it only where you can't see the Windows pointer.");
            SwitchRow("Screens inside Arma", _settings.GameScreen, v => { _settings.GameScreen = v; ApplyGameScreen(); });
            Hint("Shows your map on tablet screens inside the game. Needs an ArmaTAK version that shows them.");
            Side.Button("Add to Field Tablet", () => { RegisterTablet(); ShowPage(_page); });
            if (FieldTablet.EntryIsOld(Settings.ExePath))
                Side.Text("TABTAK's entry in the tablet is an old one. Press the button to update it.", Color.Orange, 12);
            Hint("Puts TABTAK on the home screens of the tablet and the R25 phone, as the app " + FieldTablet.HomeName + ".");
            Hint("Clear map when the R25 is docked is on the first Settings page.");
        }

        void BuildPortsPage()
        {
            Side.Title = "Connection to Arma";
            Hint("Leave these alone unless ArmaTAK was set to other ports.");
            Side.Heading("Own position port (Network GNSS Port)");
            var self = Side.Add(new FieldItem { Value = _settings.SelfPort.ToString(), Numeric = true, WidthFraction = 0.45f });
            Side.Heading("Team and markers port (CoT Port)");
            var team = Side.Add(new FieldItem { Value = _settings.TeamPort.ToString(), Numeric = true, WidthFraction = 0.45f });
            Side.Heading("Extra ports, comma separated");
            var extra = Side.Add(new FieldItem { Value = _settings.ExtraPorts ?? "" });
            var sa = Side.Add(new CheckItem { Text = "Also listen to TAK SA multicast 239.2.3.1:6969", Value = _settings.ListenSaMulticast });
            Side.Heading((_settings.Chat ? "Chat and markers" : "Markers") + " go to (ArmaTAK's TAK chat input port)");
            var chatPort = Side.Add(new FieldItem { Value = _settings.ChatPort.ToString(), Numeric = true, WidthFraction = 0.45f });
            Side.Button("Apply ports", () =>
            {
                if (int.TryParse(chatPort.Value, out int cp) && cp > 0 && cp < 65536) _settings.ChatPort = cp;
                if (int.TryParse(self.Value, out int sp) && sp > 0 && sp < 65536) _settings.SelfPort = sp;
                if (int.TryParse(team.Value, out int tp) && tp > 0 && tp < 65536) _settings.TeamPort = tp;
                _settings.ExtraPorts = extra.Value.Trim(); _settings.ListenSaMulticast = sa.Value;
                _settings.Save();
                StartFeeds();
                ShowPage("network");
            }, true);
            Hint(TypingHint);
            LinkRow("What arrives (Network)", null, "network");
        }

        void BuildAboutPage()
        {
            Side.Title = "Help and about";
            Side.Button("User manual", () => OpenDoc(true), half: true);
            Side.Button("Button guide", () => OpenDoc(false), half: true);
            Side.Text(_docNote ?? "Both are PDFs. In the tablet over the game they open on the tablet's desktop.", _docNoteBad ? Color.Orange : Color.Gray, 12);
            Side.Button("Report a bug…", OpenBugReport, half: true);
            Side.Button("Open the log folder", () =>
            {
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + AppLog.Dir + "\""); }
                catch (Exception ex) { Toast("Could not open the folder: " + ex.Message); }
            }, half: true);
            Side.Heading("Updates");
            if (Bundle.From(Settings.ExeDir) != null) BundleAbout();
            else
            {
#if NO_UPDATER
                Hint("This edition has no updater: it never looks for a newer TABTAK and can't install one.");
#else
                Side.Text(UpdateStatus(), UpdateCheck.IsNewer(_update, Settings.AppVersion) ? Color.Orange : Color.Gray, 12);
                Side.Button("Check for updates…", () => ShowPage("update"));
#endif
            }
            Side.Heading("About");
            Side.Text(Settings.AppTitle + " (TABTAK.exe version " + Settings.AppVersion + ")", Color.White, 13);
            Hint("Program: " + Application.ExecutablePath);
            Hint("Settings file: " + _settings.Path);
            Hint("Log: " + (AppLog.FilePath ?? "(not started)"));
        }

        /// <summary>What is typed in the name box and not saved yet: the other taps on its page rebuild the page.</summary>
        string _nameDraft;

        /// <summary>First on the Name and symbols page.</summary>
        void AddNameSetting()
        {
            Side.Heading("Your name on " + (_settings.Chat ? "chat and markers" : "markers") + " (empty = your callsign)");
            var name = Side.Add(new FieldItem { Value = _nameDraft ?? _settings.ChatName ?? "", FreeText = true });
            name.Changed = () => _nameDraft = name.Value;
            Action save = () =>
            {
                _settings.ChatName = name.Value.Trim(); _settings.Save(); _nameDraft = null;
                Toast("Your name is now " + MyName + ".", "Own name changed.");
                ShowPage("symbols");
            };
            name.OnEnter = save;
            Side.Button("Save name", save, true);
        }

        /// <summary>Last on the TAK Server page.</summary>
        void AddMissionSetting()
        {
            Side.Heading("TAK Server mission");
            SwitchRow("Auto-publish markers", _settings.AutoPublish, v => _settings.AutoPublish = v);
            Hint(_settings.AutoPublish
                ? "On: every marker and shape you place also goes into your side's Data Sync mission on the TAK Server, so people who join later get it."
                : "Off: markers and shapes you place go out live only. Press Publish on one to put it into your side's Data Sync mission.");
        }
    }
}
