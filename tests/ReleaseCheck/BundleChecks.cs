using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ArmaTakMap;

/// <summary>The TABTAK that came with a mod: what it says when the mod has a new one. A stand-in mod folder, and
/// bundle-from.txt beside the running EXE (removed afterwards).</summary>
static partial class Program
{
    static void BundleChecks()
    {
        const string area = "mod's copy";
        string app = Settings.ExeDir, mod = Path.Combine(Out, "bundle-mod"), prev = Path.Combine(app, Bundle.PreviousName);
        var hostWas = DockWatch.HostOf; var titleWas = TabletHost.TitleOf;
        void Ship(string exe)
        {
            Directory.CreateDirectory(mod);
            File.Copy(exe, Path.Combine(mod, Bundle.ExeName), true);
            using (var sha = SHA256.Create())
                File.WriteAllText(Path.Combine(mod, Bundle.ListName),
                    string.Concat(sha.ComputeHash(File.ReadAllBytes(exe)).Select(b => b.ToString("x2"))) + "  " + Bundle.ExeName + "\n");
        }
        void HalfDownload() => File.WriteAllText(Path.Combine(mod, Bundle.ExeName), "half");
        // Asks at once instead of after 30 s, and waits for the answer.
        void Look()
        {
            SetField(Form, "_modLooked", DateTime.MinValue);
            WaitFor(() => (DateTime)Field(Form, "_modLooked") != DateTime.MinValue && !(bool)Field(Form, "_modLooking"), 10000);
            Pump(600);
        }
        bool Banner(string text) => Map.Toast == text && DateTime.UtcNow < Map.ToastUntil;
        void Forget() { SetField(Form, "_modId", null); SetField(Form, "_modOffer", null); ((HashSet<string>)Field(Form, "_modOffered")).Clear(); Map.Toast = null; }
        bool Says(string text) => Map.Side.Items.OfType<TextItem>().Any(t => t.Text == text);
        bool Has(string button) => Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text == button);
        void Open(string page) { Call(Form, "ShowPageNow", page); Pump(100); Repaint(); }

        Check(area, "the changelog inside the EXE has a section for this version",
            () => WhatsNew.Sections(WhatsNew.Text()).Any(s => s.Version == Settings.AppVersion && s.Bullets.Count > 0));
        try
        {
            Call(Form, "ClosePanel"); Map.Toast = null; Map.Popup = null; Pump(100);
            Open("set-about");
            Check(area, "without bundle-from.txt Settings > About says nothing of a mod", () => !Says("This TABTAK came with a mod and is updated with it."));

            string exe = string.IsNullOrEmpty(GateNext) ? Settings.ExePath : GateNext, version = Bundle.VersionOf(exe);
            bool newer = version != Settings.AppVersion;
            Ship(exe); HalfDownload();
            File.WriteAllText(Path.Combine(app, Bundle.FromName), mod);
            Look(); Open("set-about");
            Check(area, "a half downloaded bundle is not offered", () => Map.Toast == null && Says("This TABTAK came with a mod and is updated with it.") && !Has("Updates…") && Has("What's new"));

            string ready = newer ? "TABTAK " + version + " is ready. Tap here to restart." : "New plugins are ready. Tap here to restart.";
            Ship(exe); Look();
            Check(area, "a complete one is: " + ready, () => Banner(ready));
            Capture("bundle-ready").Dispose();
            Tap((RectangleF)Field(Map, "_toastRect"));
            Check(area, "tapping it opens the Updates page, with a restart button", () => Page == "modupdate" && Map.Side.Title == "Updates"
                && Says(newer ? "TABTAK " + version + " came with the mod and is ready." : "New plugins came with the mod and are ready.")
                && Says("This is TABTAK " + Settings.AppVersion + ".") && Has("Restart TABTAK now") && Says("Your settings, markers, maps and plugins are kept."));
            Capture("bundle-updates").Dispose();
            Look();
            Check(area, "the same bundle is not announced twice", () => Map.Toast == null);
            Open("set-about");
            Check(area, "Settings > About says it is ready", () => Has("Updates…") && Says(newer ? "TABTAK " + version + " from the mod is ready." : "New plugins from the mod are ready."));
            HalfDownload(); Look();
            Check(area, "while the mod's files are rewritten the offer is withdrawn", () => !Has("Updates…"));

            DockWatch.HostOf = _ => new IntPtr(4343); TabletHost.TitleOf = _ => "Field Tablet Overlay";
            Ship(exe); Forget(); Call(Form, "ClosePanel"); Look();
            string inTablet = newer ? "TABTAK " + version + " is ready. Close TABTAK and open it again to get it." : "New plugins are ready. Close TABTAK and open it again to get them.";
            Check(area, "in the Field Tablet: " + inTablet, () => Banner(inTablet));
            Open("modupdate");
            Check(area, "there the page has no restart button, and says to open it again from the tablet",
                () => !Has("Restart TABTAK now") && Says("Close TABTAK and open it again from the tablet."));

            string id = Bundle.Id(Bundle.Read(mod));
            Bundle.MarkBad(app, id); Bundle.MarkBad(app, id); Forget(); Look();
            string gave = (version == null ? "The mod's TABTAK" : "TABTAK " + version) + " from the mod did not start here";
            Open("modupdate");
            Check(area, "a bundle that did not start twice is not announced, and the page says why with Try it again",
                () => Map.Toast == null && Says(gave + ", so this version stays until the mod brings another one.") && Has("Try it again"));
            Capture("bundle-given-up").Dispose();
            Open("set-about");
            Check(area, "Settings > About says so too", () => Says(gave + ".") && Has("Updates…"));
            Open("modupdate");
            Tap(PanelButton("Try it again").Rect); Pump(300);
            Check(area, "Try it again forgets the failures, and in the tablet says to close and open", () => !Bundle.GivenUp(app, id) && Says("Close TABTAK and open it again from the tablet.") && !Has("Try it again"));
            DockWatch.HostOf = hostWas; TabletHost.TitleOf = titleWas;

            // After an update: the version before is in .previous.
            HalfDownload(); Look(); Forget(); Call(Form, "ClosePanel"); Pump(100);
            Directory.CreateDirectory(prev);
            File.Copy(Path.Combine(mod, Bundle.ListName), Path.Combine(app, Bundle.ListName), true);
            File.WriteAllText(Path.Combine(prev, Bundle.ListName), "");
            File.WriteAllLines(Path.Combine(prev, "files.txt"), new[] { "version 0.9.54", "knows yes", "old bundle.txt" });
            Map.Toast = "Another banner"; Map.ToastUntil = DateTime.UtcNow.AddSeconds(2);
            SetField(Form, "BundleTry", true); SetField(Form, "_bundleSaidUp", false); SetField(Form, "_bundleOpened", DateTime.UtcNow.AddSeconds(-10));
            Pump(600);
            Check(area, "after an update the copy says it is up, and leaves a banner that is showing", () => Bundle.IsUp(app, Bundle.Id(Bundle.Read(app))) && Banner("Another banner"));
            string now = "TABTAK is now " + Settings.AppVersion + ". Tap here to see what's new.";
            Check(area, "then: " + now, () => WaitFor(() => Banner(now), 4000));
            Repaint();
            Tap((RectangleF)Field(Map, "_toastRect"));
            var headings = Map.Side.Items.OfType<HeadingItem>().Select(h => h.Text).ToList();
            Check(area, "tapping it opens What's new, with every version since the one before: " + string.Join(", ", headings), () => Page == "whatsnew"
                && headings.Contains("TABTAK " + Settings.AppVersion) && headings.Contains("TABTAK 0.10.0") && !headings.Contains("TABTAK 0.9.54"));
            Capture("bundle-whats-new").Dispose();

            File.Delete(Path.Combine(prev, "files.txt")); Open("whatsnew");
            Check(area, "with nothing before, only this version's notes", () => Map.Side.Items.OfType<HeadingItem>().Count(h => h.Text.StartsWith("TABTAK ")) == 1);

            File.WriteAllLines(Path.Combine(prev, "files.txt"), new[] { "version " + Settings.AppVersion, "knows yes", "old bundle.txt" });
            Call(Form, "ClosePanel"); Map.Toast = null; SetField(Form, "_bundleSaidUp", false); Pump(600);
            Check(area, "the same version again: only the plugins changed", () => Banner("TABTAK's plugins were updated from the mod."));
        }
        finally
        {
            DockWatch.HostOf = hostWas; TabletHost.TitleOf = titleWas;
            foreach (var name in new[] { Bundle.FromName, Bundle.ListName, Bundle.UpName, Bundle.BadName }) File.Delete(Path.Combine(app, name));
            if (Directory.Exists(prev)) Directory.Delete(prev, true);
            SetField(Form, "BundleTry", false); Forget(); Call(Form, "ClosePanel"); Pump(100);
        }
    }
}
