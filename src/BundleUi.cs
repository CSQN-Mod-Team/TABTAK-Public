using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace ArmaTakMap
{
    /// <summary>The TABTAK that came with a mod (Bundle.cs): says when the mod has a new one, and what changed.
    /// Nothing here goes online. It does nothing in any other copy.</summary>
    public partial class MainForm
    {
        /// <summary>This start is watched by the one before it: say it is up (Program.cs does that too at a normal close).</summary>
        public bool BundleTry;
        /// <summary>Set when TABTAK closes to take on what the mod holds now (Program.cs starts it again).</summary>
        public bool RestartFromMod;

        readonly DateTime _bundleOpened = DateTime.UtcNow;
        DateTime _modLooked = DateTime.UtcNow;
        bool _bundleSaidUp, _modLooking;
        string _whatsNewToast;              // waiting for the screen to be free
        string _modId, _modVersion;         // what the mod holds, ready to install (null = nothing)
        string _modOffer;                   // its toast, once shown
        readonly HashSet<string> _modOffered = new HashSet<string>();

        /// <summary>From the 250 ms tick.</summary>
        void BundleTick()
        {
            string source = Bundle.From(Settings.ExeDir);
            if (source == null) return;
            var now = DateTime.UtcNow;
            if (!_bundleSaidUp && now - _bundleOpened > TimeSpan.FromSeconds(5))
            {
                _bundleSaidUp = true;
                if (!BundleTry) Bundle.MarkUp(Settings.ExeDir);
                else
                {
                    Bundle.SayUp(Settings.ExeDir);
                    string before = Bundle.Previous(Settings.ExeDir);
                    if (before != null)
                        _whatsNewToast = before == Settings.AppVersion ? "TABTAK's plugins were updated from the mod."
                            : "TABTAK is now " + Settings.AppVersion + ". Tap here to see what's new.";
                }
            }
            LookAtMod(source, now);
            // One banner at a time: a startup note, an error or anything else being read is not covered.
            if (_map.Toast != null && now < _map.ToastUntil) return;
            if (_whatsNewToast != null)
            {
                Banner(_whatsNewToast, _whatsNewToast.EndsWith("plugins were updated from the mod.") ? (Action)null : () => ShowPage("whatsnew"));
                _whatsNewToast = null;
            }
            else if (_modId != null && _modOffered.Add(_modId))
            {
                bool tablet = TabletHost.Around(this) != TabletHost.Kind.None, plugins = _modVersion == Settings.AppVersion;
                _modOffer = plugins ? "New plugins are ready. " + (tablet ? "Close TABTAK and open it again to get them." : "Tap here to restart.")
                    : ModName + " is ready. " + (tablet ? "Close TABTAK and open it again to get it." : "Tap here to restart.");
                Banner(_modOffer, () => ShowPage("modupdate"));
            }
        }

        string ModName => _modVersion == null ? "A new TABTAK" : "TABTAK " + _modVersion;

        void Banner(string text, Action tapped)
        {
            AppLog.Add(text);
            _map.Toast = text; _map.ToastUntil = DateTime.UtcNow.AddSeconds(30); _map.ToastClicked = tapped;
            _map.Invalidate();
        }

        /// <summary>Every 30 s, on a thread of its own: the mod's files may be large or still downloading.</summary>
        void LookAtMod(string source, DateTime now)
        {
            if (_modLooking || now - _modLooked < TimeSpan.FromSeconds(30)) return;
            _modLooking = true; _modLooked = now;
            string app = Settings.ExeDir;
            new System.Threading.Thread(() =>
            {
                string id = Bundle.Ready(app, source);
                string version = id == null ? null : Bundle.VersionOf(Path.Combine(source, Bundle.ExeName));
                try { BeginInvoke((Action)(() => ModLooked(id, version))); }
                catch (InvalidOperationException) { }
            }) { IsBackground = true }.Start();
        }

        void ModLooked(string id, string version)
        {
            _modLooking = false;
            if (id == _modId) return;
            // Gone or being rewritten: the offer is withdrawn until it is complete again.
            if (_modOffer != null && _map.Toast == _modOffer) { _map.Toast = null; _map.Invalidate(); }
            _modId = id; _modVersion = version; _modOffer = null;
            if (id != null) AppLog.Info("Mod: " + ModName + " is in the mod's folder and is ready.");
            if (_page == "modupdate" || _page == "settings") ShowPageNow(_page);
        }

        /// <summary>True when the mod's bundle crashed here twice and is not tried again. version is that bundle's.</summary>
        bool ModGivenUp(out string version)
        {
            version = null;
            string source = Bundle.From(Settings.ExeDir), id = source == null ? null : Bundle.Id(Bundle.Read(source));
            if (id == null || id == Bundle.Id(Bundle.Read(Settings.ExeDir)) || !Bundle.GivenUp(Settings.ExeDir, id)) return false;
            version = Bundle.VersionOf(Path.Combine(source, Bundle.ExeName));
            return true;
        }

        void RestartForMod() { RestartFromMod = true; Close(); }

        /// <summary>Settings > About, in the copy that came with a mod.</summary>
        void BundleAbout()
        {
            Side.Text("This TABTAK came with a mod and is updated with it.", Color.Gray, 12);
            bool givenUp = ModGivenUp(out string bad);
            if (givenUp) Side.Text((bad == null ? "The mod's TABTAK" : "TABTAK " + bad) + " from the mod did not start here.", Color.Orange, 12);
            else if (_modId != null) Side.Text(_modVersion == Settings.AppVersion ? "New plugins from the mod are ready." : ModName + " from the mod is ready.", Color.Orange, 12);
            if (givenUp || _modId != null) Side.Button("Updates…", () => ShowPage("modupdate"));
            Side.Button("What's new", () => ShowPage("whatsnew"));
        }

        void BuildModUpdatePage()
        {
            Side.Title = "Updates";
            Side.Text("This is TABTAK " + Settings.AppVersion + ".", Color.White, 13);
            bool tablet = TabletHost.Around(this) != TabletHost.Kind.None;
            const string reopen = "Close TABTAK and open it again from the tablet.";
            if (ModGivenUp(out string bad))
            {
                Side.Text((bad == null ? "The mod's TABTAK" : "TABTAK " + bad) + " from the mod did not start here, so this version stays until the mod brings another one.", Color.Orange, 12.5f);
                Side.Button("Try it again", () =>
                {
                    string id = Bundle.Id(Bundle.Read(Bundle.From(Settings.ExeDir)));
                    Bundle.ForgetBad(Settings.ExeDir);
                    if (!tablet) { RestartForMod(); return; }
                    _modId = id; _modVersion = bad; if (id != null) _modOffered.Add(id);
                    ShowPage("modupdate");
                });
            }
            else if (_modId != null)
            {
                Side.Text(_modVersion == Settings.AppVersion ? "New plugins came with the mod and are ready." : ModName + " came with the mod and is ready.", Color.Orange, 12.5f);
                if (tablet) Side.Text(reopen, Color.Gainsboro, 12);
                else Side.Button("Restart TABTAK now", RestartForMod, accent: true);
                Side.Text("Your settings, markers, maps and plugins are kept.", Color.Gray, 12);
            }
            else Side.Text("Nothing newer from the mod is ready.", Color.Gray, 12.5f);
            Side.Button("< Back to Settings", () => ShowPage("settings"));
        }

        void BuildWhatsNewPage()
        {
            Side.Title = "What's new";
            var sections = WhatsNew.Page(WhatsNew.Text(), Bundle.Previous(Settings.ExeDir), Settings.AppVersion);
            foreach (var s in sections)
            {
                Side.Heading("TABTAK " + s.Version);
                foreach (var b in s.Bullets) Side.Text(b, Color.Gainsboro, 12);
            }
            if (sections.Count == 0) Side.Text("There are no notes for TABTAK " + Settings.AppVersion + ".", Color.Gray, 12);
            Side.Button("< Back to Settings", () => ShowPage("settings"));
        }
    }
}
