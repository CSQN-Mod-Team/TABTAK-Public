using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>What every start does before the window opens. It never touches Field Tablet entries:
    /// those are written only on request (Add to Field Tablet, or --register).</summary>
    public static class Startup
    {
        /// <summary>Numbers read the same on every PC: a decimal point, whatever the Windows region says.
        /// Players read coordinates and ranges to each other, so one format avoids mix-ups.</summary>
        public static void UseDecimalPoint()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = inv;
            Thread.CurrentThread.CurrentCulture = inv;
        }

        public static string BeforeWindow() { var note = Settings.MigrateFromOldName(); BuiltInMaps.Install(); return note; }
    }

    static class Program
    {
        const string MutexName = "TABTAK.SingleInstance";
        const string WakeName = "TABTAK.Wake";

#if NO_UPDATER
        /// <summary>Null to carry on starting here; otherwise the exit code, after another copy was started.</summary>
        static int? BundleStart(string[] args)
        {
            try
            {
                string here = Settings.ExeDir, app = Bundle.AppDir;
                bool installed = Bundle.IsInstalled(here, app);
                if (installed) app = here;
                string source = installed ? Bundle.From(app) : here;
                var bundle = source == null ? null : Bundle.Read(source);
                if (bundle == null) return null;   // not a bundle, or the mod is gone: run what is here
                if (installed) Bundle.CleanUp(app);
                bool changed = false;
                if (!Bundle.Holds(app, bundle))
                {
                    // Files are not swapped under a TABTAK that is running.
                    if (Mutex.TryOpenExisting(MutexName, out var running))
                    {
                        running.Dispose();
                        if (!installed)
                            MessageBox.Show("Close TABTAK, then open this one again to update it.", "TABTAK", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return null;   // the usual start wakes the running window
                    }
                    using (var one = new Mutex(false, MutexName + ".Bundle"))
                    {
                        try { if (!one.WaitOne(60000)) return null; } catch (AbandonedMutexException) { }
                        try { if (!Bundle.Holds(app, bundle)) { Bundle.Install(source, app); changed = true; } }
                        finally { one.ReleaseMutex(); }
                    }
                }
                if (installed && !changed) return null;
                var start = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(app, Bundle.ExeName))
                    { UseShellExecute = false, WorkingDirectory = app, Arguments = string.Join(" ", args.Select(Quote)) };
                using (var copy = System.Diagnostics.Process.Start(start))
                {
                    if (!args.Contains("--register")) return 0;
                    copy.WaitForExit();
                    return copy.ExitCode;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Update from the bundle failed: " + ex.Message);
                MessageBox.Show("TABTAK could not be updated from the mod, so it starts as it is.\n\n" + ex.Message,
                    "TABTAK", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
        }

        static string Quote(string a) => a.IndexOf(' ') < 0 && a.IndexOf('"') < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\"";
#endif

        [STAThread]
        static int Main(string[] args)
        {
#if !NO_UPDATER
            // v0.9.45: the updater tries a new TABTAK.exe before it installs it. Nothing is read or written.
            if (args.Length == 2 && args[0] == "--version-check") return UpdateCheck.Compare(args[1], Settings.AppVersion) == 0 ? 0 : 3;
            bool updated = args.Contains("--updated");
            args = args.Where(a => a != "--updated").ToArray();
#endif
            Startup.UseDecimalPoint();
#if NO_UPDATER
            // Shipped inside a mod: run from the data folder, and take on what the mod holds by now.
            if (BundleStart(args) is int code) return code;
#endif
            Startup.BeforeWindow();
            var settings = Settings.Load();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--register")
                {
                    try { Console.WriteLine(FieldTablet.Register()); return 0; }
                    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
                }
                if (a == "--bench") return Bench.Cli(settings);
                if (a == "--self-port" && i + 1 < args.Length && int.TryParse(args[++i], out int sp)) settings.SelfPort = sp;
                else if (a == "--team-port" && i + 1 < args.Length && int.TryParse(args[++i], out int tp)) settings.TeamPort = tp;
                else if (a == "--imagery" && i + 1 < args.Length) settings.Imagery = args[++i];
                else if (a == "--elevation" && i + 1 < args.Length) settings.Elevation = args[++i];
            }

            // Started from one of TABTAK's entries in the tablet (FieldTablet.LetGo).
            string entry = args.FirstOrDefault(a => a.StartsWith(FieldTablet.FromTablet, StringComparison.Ordinal))?.Substring(FieldTablet.FromTablet.Length);

            // One copy owns the UDP ports. A second launch (e.g. from the tablet) wakes the first instead.
#if !NO_UPDATER
            string restartInto = null; bool restartWatch = false;
#endif
            using (var mutex = new Mutex(true, MutexName, out bool first))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, WakeName))
            {
                // Not woken as well: coming to the front would take the keyboard from Arma.
                if (!first && entry != null && FieldTablet.LetGo(Settings.ExePath, entry)) return 0;
#if NO_UPDATER
                if (!first) { wake.Set(); return 0; }
#else
                if (!first) { wake.Set(); if (updated) Updater.SayUp(Settings.ExePath); return 0; }
#endif
                // v0.9.24: the log file (logs\tabtak.log; the last run's is kept as tabtak.1.log). Report a bug attaches both.
                AppLog.Start();
#if NO_UPDATER
                AppLog.Info("No-updater edition.");
#else
                Updater.CleanUp(Settings.ExePath);
#endif
                AppLog.Info("Program " + System.Reflection.Assembly.GetExecutingAssembly().Location + (args.Length > 0 ? ", arguments: " + string.Join(" ", args) : ""));

                // v0.9.24: an error that would close TABTAK is written to last-crash.txt, and the next start offers a bug report.
                // An error on the window's thread no longer shows .NET's error box: TABTAK keeps running and offers the report.
                AppDomain.CurrentDomain.UnhandledException += (o, e) => { if (e.ExceptionObject is Exception ex) AppLog.Crash(ex); };
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // Tablet entries are only written on request (Add to Field Tablet or --register), never at start.
                var form = new MainForm(settings);
#if !NO_UPDATER
                form.JustUpdated = updated;
#endif
                form.StartupNote = Settings.TakeStartupNote();
                Application.ThreadException += (o, e) => form.OnAppError(e.Exception);
                var waiter = new Thread(() =>
                {
                    while (wake.WaitOne())
                    {
                        try { form.BeginInvoke((Action)form.BringToFront2); } catch { return; }
                    }
                }) { IsBackground = true };
                waiter.Start();
                Application.Run(form);
#if !NO_UPDATER
                if (updated) Updater.SayUp(Settings.ExePath);
                restartInto = form.RestartInto; restartWatch = form.RestartWatch;
#endif
                AppLog.Stop();
            }
#if !NO_UPDATER
            // The window is closed, the settings are saved and the ports are free: start the installed version.
            if (restartInto != null) Updater.Restart(Settings.ExePath, Updater.Quote(args), restartInto, Settings.AppVersion, restartWatch);
#endif
            return 0;
        }
    }
}
