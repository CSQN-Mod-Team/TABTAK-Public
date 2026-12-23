using System;
using System.Drawing;

namespace ArmaTakMap
{
    /// <summary>v0.9.37: tells you when a newer TABTAK is out. See UpdateCheck.cs.
    /// v0.9.45: and installs it when you press Update now. See Updater.cs.</summary>
    public partial class MainForm
    {
        UpdateInfo _update;                 // the last answer (null = none yet)
        string _updateErr;                  // why the last check failed
        bool _updateChecking, _updateToastShown;
        DateTime _updateLast = DateTime.MinValue, _updateCheckedAt = DateTime.MinValue;
        readonly DateTime _openedAt = DateTime.UtcNow;
        volatile int _installPercent; int _installShown;   // download progress
        bool _installing, _goBackAsked;
        string _installErr;                 // why the last install failed (nothing was changed)
        string _installed;                  // version that starts next time (an update, or the one you went back to)
        bool _wentBack;
        /// <summary>Set when TABTAK closes to start the installed version (Program.cs does that).</summary>
        public string RestartInto; public bool RestartWatch;
        /// <summary>This start follows an update: tell the old TABTAK, which waits to see that this one works.</summary>
        public bool JustUpdated;

        /// <summary>From the 250 ms tick: first check 5 s after start, then once a day.</summary>
        void UpdateTick()
        {
            if (_installing && _installPercent != _installShown) { _installShown = _installPercent; if (_page == "update") ShowPageNow("update"); }
            if (JustUpdated && DateTime.UtcNow - _openedAt > TimeSpan.FromSeconds(5))
            {
                JustUpdated = false; Updater.SayUp(Settings.ExePath);
                AppLog.Info("Updated to " + Settings.AppVersion + ".");
                Toast("TABTAK is now " + Settings.AppVersion + ". Your settings and plugins are as they were.");
            }
            if (!_settings.UpdateCheck || _updateChecking) return;
            if (DateTime.UtcNow - _openedAt < TimeSpan.FromSeconds(5)) return;
            if (DateTime.UtcNow - _updateLast < TimeSpan.FromHours(24)) return;
            CheckForUpdate(false);
        }

        void CheckForUpdate(bool manual)
        {
            if (_updateChecking) return;
            _updateChecking = true; _updateLast = DateTime.UtcNow;
            string url = _settings.UpdateUrl;
            new System.Threading.Thread(() =>
            {
                UpdateInfo got = null; string err = null;
                try { got = UpdateCheck.Fetch(url); }
                catch (Exception ex) { err = ex.Message; }
                try { BeginInvoke((Action)(() => UpdateArrived(got, err, manual))); }
                catch (InvalidOperationException) { }
            }) { IsBackground = true }.Start();
        }

        void UpdateArrived(UpdateInfo got, string err, bool manual)
        {
            _updateChecking = false; _updateCheckedAt = DateTime.Now;
            _updateErr = err;
            if (got != null) _update = got;
            if (err != null) AppLog.Add("Update check (" + _settings.UpdateUrl + "): " + err);
            else AppLog.Info("Update check: latest TABTAK is " + got.Version + ", this is " + Settings.AppVersion + ".");
            bool newer = UpdateCheck.IsNewer(_update, Settings.AppVersion);
            if (newer && _installed == null && !_installing && (manual || !_updateToastShown))
            {
                _updateToastShown = true;
                _map.Toast = _update.Signed ? "TABTAK " + _update.Version + " is out (you have " + Settings.AppVersion + "). Tap here to see it."
                    : "TABTAK " + _update.Version + " is listed but isn't signed. Tap here to see what that means.";
                if (!_update.Signed) AppLog.Add("Update check: TABTAK " + _update.Version + " is not signed with TABTAK's release key, so it is not offered.");
                _map.ToastUntil = DateTime.UtcNow.AddSeconds(manual ? 8 : 30);
                _map.ToastClicked = () => ShowPage("update");
                _map.Invalidate();
            }
            else if (manual && err == null) Toast("TABTAK " + Settings.AppVersion + " is the latest version.");
            if (_page == "update" || _page == "settings") ShowPageNow(_page);
        }

        /// <summary>Update now: download, check and unpack on a worker thread, then swap the files here in one go.</summary>
        void InstallUpdate()
        {
            if (_installing || _installed != null || _update == null || !_update.CanInstall || !UpdateCheck.IsNewer(_update, Settings.AppVersion)) return;
            var u = _update; string exe = Settings.ExePath;
            _installing = true; _installErr = null; _installPercent = _installShown = 0; _goBackAsked = false;
            _settings.Save();
            AppLog.Info("Update: installing TABTAK " + u.Version + " from " + u.Download);
            new System.Threading.Thread(() =>
            {
                System.Collections.Generic.List<string> files = null; string err = null;
                string zip = System.IO.Path.Combine(Settings.UserDir, "update.zip");
                try
                {
                    Updater.Download(u, zip, p => _installPercent = Math.Min(p, 99));
                    _installPercent = 100;
                    files = Updater.Stage(zip, exe, u.Version);
                }
                catch (UnauthorizedAccessException) { err = "TABTAK may not write to its own folder, " + Settings.ExeDir; }
                catch (Exception ex) { err = ex.Message; }
                try { System.IO.File.Delete(zip); } catch { }
                try { BeginInvoke((Action)(() => FinishInstall(u, exe, files, err))); }
                catch (InvalidOperationException) { }
            }) { IsBackground = true }.Start();
            ShowPageNow("update");
        }

        void FinishInstall(UpdateInfo u, string exe, System.Collections.Generic.List<string> files, string err)
        {
            _installing = false;
            if (err == null)
                try { Updater.CopySettings(_settings.Path, Settings.UserDir); Updater.Apply(exe, files, Settings.AppVersion); }
                catch (Exception ex) { err = ex.Message; }
            _installErr = err;
            if (err != null) { Updater.CleanUp(exe); AppLog.Error("Update: TABTAK " + u.Version + " was not installed: " + err); }
            else { _installed = u.Version; _wentBack = false; AppLog.Info("Update: TABTAK " + u.Version + " is in place and runs from the next start."); }
            _map.Toast = err != null ? "The update was not installed. Tap here to see why." : "TABTAK " + u.Version + " is installed. Tap here to restart.";
            _map.ToastUntil = DateTime.UtcNow.AddSeconds(30);
            _map.ToastClicked = () => ShowPage("update");
            _map.Invalidate();
            if (_page == "update" || _page == "settings") ShowPageNow(_page);
        }

        void GoBackAVersion(string version)
        {
            if (!_goBackAsked) { _goBackAsked = true; ShowPageNow("update"); return; }
            _goBackAsked = false;
            try { Updater.GoBack(Settings.ExePath); _installed = version; _wentBack = true; AppLog.Info("Update: went back to TABTAK " + version + " (from the next start)."); }
            catch (Exception ex) { AppLog.Error("Update: could not go back to " + version, ex); Toast("Could not go back: " + ex.Message); }
            ShowPageNow("update");
        }

        /// <summary>One line for Settings > About and the update page.</summary>
        string UpdateStatus()
        {
            if (_installed != null) return "TABTAK " + _installed + " is installed and runs from the next start.";
            if (_installing) return _installPercent < 100 ? "Downloading TABTAK " + _update.Version + "… " + _installPercent + "%" : "Checking the download…";
            if (_updateChecking) return "Checking for a newer version…";
            if (UpdateCheck.IsNewer(_update, Settings.AppVersion) && !_update.Signed) return "TABTAK " + _update.Version + " is listed, but it isn't signed (you have " + Settings.AppVersion + ").";
            if (UpdateCheck.IsNewer(_update, Settings.AppVersion)) return "TABTAK " + _update.Version + " is available (you have " + Settings.AppVersion + ").";
            if (_updateErr != null) return "Could not check for updates (" + _updateErr + ").";
            if (_update != null) return "This is the latest version (checked " + _updateCheckedAt.ToString("HH:mm") + ").";
            return _settings.UpdateCheck ? "Not checked yet." : "Automatic update checks are off.";
        }

        void BuildUpdatePage()
        {
            Side.Title = "Updates";
            Side.Text("This is TABTAK " + Settings.AppVersion + ".", Color.White, 13);
            bool newer = UpdateCheck.IsNewer(_update, Settings.AppVersion);
            Side.Text(UpdateStatus(), newer || _installed != null ? Color.Orange : _updateErr != null ? Color.Orange : Color.Gray, 12.5f);
            if (_installing)
            {
                Side.Text("You can keep using TABTAK. Nothing changes until the download is checked.", Color.Gray, 12);
                Side.Button("< Back to Settings", () => ShowPage("settings"));
                return;
            }
            if (_installed != null)
            {
                Side.Button("Restart TABTAK now", () => { RestartInto = _installed; RestartWatch = !_wentBack; Close(); }, accent: true);
                Side.Text("In the Rabbit Field Tablet, close TABTAK and open it again from the tablet instead. Your settings, markers, maps and plugins are kept.", Color.Gray, 12);
                Side.Button("< Back to Settings", () => ShowPage("settings"));
                return;
            }
            if (newer)
            {
                // Nothing in an unsigned answer is repeated here but its version: the notes and the address could be anybody's.
                bool signed = _update.Signed;
                if (!signed) Side.Text("TABTAK can't tell who made this version, so it won't install it. Don't install it by hand either until you have asked whoever gave you TABTAK. You can keep using this version.", Color.Orange, 12.5f);
                if (signed && !string.IsNullOrWhiteSpace(_update.Notes)) Side.Text("What's new: " + _update.ShortNotes, Color.Gainsboro, 12);
                string page = signed && UpdateCheck.SafePage(_update.Url) ? _update.Url : UpdateCheck.DefaultPage;
                if (_update.CanInstall)
                {
                    Side.Button("Update now (" + (_update.Size / 1048576.0).ToString("0.0") + " MB)", InstallUpdate, accent: true);
                    Side.Text("TABTAK downloads the release, checks it and puts it in place. Your settings, markers, maps and plugins are not touched.", Color.Gray, 12);
                }
                if (_installErr != null) Side.Text("The update was not installed: " + _installErr + ". This TABTAK was left as it was.", Color.Orange, 12);
                Side.Button("Open the download page", () =>
                {
                    try { System.Diagnostics.Process.Start(page); }
                    catch (Exception ex) { Toast("Could not open " + page + ": " + ex.Message); }
                }, accent: signed && !_update.CanInstall);
                Side.Text(page, Color.Gray, 11);
                if (signed && (!_update.CanInstall || _installErr != null)) Side.Text("By hand: close TABTAK, copy the files from the zip over the old ones, and start it again. Your settings, markers, maps and plugins are kept.", Color.Gray, 12);
            }
            Side.Button(_updateChecking ? "Checking…" : "Check now", () => { CheckForUpdate(true); ShowPageNow("update"); });
            Side.Button("Check automatically: " + (_settings.UpdateCheck ? "on" : "off"), () =>
            {
                _settings.UpdateCheck = !_settings.UpdateCheck; _settings.Save();
                AppLog.Info("UpdateCheck " + (_settings.UpdateCheck ? "on" : "off"));
                ShowPage("update");
            }, _settings.UpdateCheck);
            Side.Text("TABTAK looks for a newer version when it starts and once a day. It installs one only when you press Update now.", Color.Gray, 12);
            string before = Updater.PreviousVersion(Settings.ExePath);
            if (before != null)
            {
                Side.Button(_goBackAsked ? "Tap again to go back to " + before : "Go back to " + before, () => GoBackAVersion(before));
                Side.Text("Puts back the TABTAK you had before the last update. Your settings and plugins stay.", Color.Gray, 12);
            }
            Side.Button("< Back to Settings", () => ShowPage("settings"));
        }
    }
}
