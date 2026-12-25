using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArmaTakMap
{
    /// <summary>
    /// TABTAK shipped inside something else that keeps it up to date, such as a Steam Workshop mod. A bundle.txt
    /// beside TABTAK.exe lists every file of the bundle. TABTAK does not run from there, so that the files can be
    /// replaced while it is open: it copies itself to app\ in its data folder and runs from there, and at every start
    /// takes on whatever the bundle folder holds by then. Only the edition without the updater does this (tools/bundle.py).
    /// The files an install replaces stay in .previous, and are put back when the new TABTAK.exe crashes at start.
    /// </summary>
    public static class Bundle
    {
        public const string ListName = "bundle.txt", FromName = "bundle-from.txt", ExeName = "TABTAK.exe";
        public const string PreviousName = ".previous", UpName = "bundle-up.txt", BadName = "bundle-bad.txt";
        /// <summary>In app: lines for the log from a start that had no log open.</summary>
        public const string NotesName = "bundle-notes.txt";
        /// <summary>Command line words: a start that is watched, and a start that leaves the bundle alone.</summary>
        public const string TryWord = "--bundle-try", SkipWord = "--bundle-skip";
        const string Staging = ".new", Aside = ".old", LockName = "TABTAK.SingleInstance.Bundle";
        /// <summary>In .previous: what an install replaced. It is files.tmp until the install is complete.</summary>
        const string PreviousList = "files.txt", PlanList = "files.tmp";

        /// <summary>The bundle itself is not whole: a file is missing or differs from the list, or the list is unusable.</summary>
        public sealed class IncompleteException : IOException
        {
            public IncompleteException(string message) : base(message) { }
        }

        /// <summary>Copies one of the bundle's files.</summary>
        static void Take(string from, string to)
        {
            try { Copy(from, to); }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException) { throw new IncompleteException(from + " is missing"); }
        }

        public static string AppDir => Path.Combine(Settings.UserDir, "app");

        public static bool SameFolder(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        /// <summary>Is the copy in this folder the installed one? Also by the note an install leaves there, so that the
        /// same folder spelled another way (a short name, a linked AppData) never starts itself over and over.</summary>
        public static bool IsInstalled(string here, string app) => SameFolder(here, app) || File.Exists(Path.Combine(here, FromName));

        /// <summary>The files of the bundle in a folder (relative path with '/', SHA-256), or null without a usable list.</summary>
        public static Dictionary<string, string> Read(string dir)
        {
            try
            {
                string file = Path.Combine(dir, ListName);
                if (!File.Exists(file)) return null;
                var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in Lines(file))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    var m = Regex.Match(line, "^([0-9a-fA-F]{64})\\s+(.+)$");
                    if (!m.Success || !Safe(m.Groups[2].Value)) return null;
                    files[m.Groups[2].Value] = m.Groups[1].Value.ToLowerInvariant();
                }
                return files.ContainsKey(ExeName) ? files : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary>A path that stays inside its folder.</summary>
        static bool Safe(string rel) =>
            rel.IndexOfAny(new[] { '\\', ':' }) < 0 && rel[0] != '/' &&
            rel.Split('/').All(part => part.Length > 0 && part != "." && part != ".." && !part.Equals(Staging, StringComparison.OrdinalIgnoreCase)
                && !part.Equals(Aside, StringComparison.OrdinalIgnoreCase) && !part.Equals(PreviousName, StringComparison.OrdinalIgnoreCase));

        /// <summary>True when the folder to run from already holds this bundle.</summary>
        public static bool Holds(string dir, Dictionary<string, string> bundle)
        {
            var have = Read(dir);
            return have != null && have.Count == bundle.Count &&
                   bundle.All(f => have.TryGetValue(f.Key, out var h) && h == f.Value && File.Exists(Full(dir, f.Key)));
        }

        static string Full(string dir, string rel) => Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>Reading the mod's files must never stand in Steam's way: it may write, replace or delete them.</summary>
        static FileStream Open(string file) => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        static List<string> Lines(string file)
        {
            var lines = new List<string>();
            using (var r = new StreamReader(Open(file), Encoding.UTF8))
                for (var line = r.ReadLine(); line != null; line = r.ReadLine()) lines.Add(line);
            return lines;
        }

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            using (var i = Open(from))
            using (var o = File.Create(to))
                i.CopyTo(o);
        }

        static string Hex(byte[] bytes) => string.Concat(bytes.Select(b => b.ToString("x2")));

        static string Hash(string file)
        {
            using (var sha = SHA256.Create())
            using (var s = Open(file))
                return Hex(sha.ComputeHash(s));
        }

        /// <summary>One fingerprint for a whole bundle, or null without one.</summary>
        public static string Id(Dictionary<string, string> files)
        {
            if (files == null) return null;
            var lines = files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase).Select(f => f.Value + "  " + f.Key.ToLowerInvariant() + "\n");
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Concat(lines))));
        }

        /// <summary>The program goes after all other files.</summary>
        static IEnumerable<string> ProgramLast(IEnumerable<string> rels) =>
            rels.OrderBy(r => r.Equals(ExeName, StringComparison.OrdinalIgnoreCase) ? 1 : 0).ThenBy(r => r, StringComparer.OrdinalIgnoreCase);

        /// <summary>Moves files and remembers each move, so all of them can be undone.</summary>
        sealed class Moves
        {
            readonly List<(string From, string To)> _done = new List<(string From, string To)>();
            public void Move(string from, string to)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Move(from, to);
                _done.Add((from, to));
            }
            /// <summary>False when a file could not be moved back.</summary>
            public bool Undo()
            {
                bool all = true;
                for (int i = _done.Count - 1; i >= 0; i--)
                    try { File.Move(_done[i].To, _done[i].From); } catch { all = false; }
                return all;
            }
        }

        static string AsideDir(string dst) => Path.Combine(dst, Aside, DateTime.UtcNow.Ticks.ToString());

        /// <summary>
        /// Makes dst hold the bundle in src. Every file is copied aside and checked first, so a bundle that is only
        /// half downloaded changes nothing. Files in use (a running TABTAK.exe) are moved out of the way, not written
        /// over; if a step fails, what was moved is put back. A plugin folder of the bundle ends up with the bundle's
        /// files only. Other files in dst (settings, a plugin the player added) stay. What was replaced or dropped is
        /// kept in .previous, with oldVersion, for GoBack. bundle.txt changes last, so a cut-short install is noticed.
        /// </summary>
        public static void Install(string src, string dst, string oldVersion = null)
        {
            Directory.CreateDirectory(dst);
            CleanUp(dst);
            Recover(dst);
            string staging = Path.Combine(dst, Staging), aside = AsideDir(dst), prev = Path.Combine(dst, PreviousName);

            // The list is copied first and read from the copy, so one list is installed even if the mod changes meanwhile.
            Take(Path.Combine(src, ListName), Path.Combine(staging, ListName));
            var bundle = Read(staging) ?? throw new IncompleteException("no usable " + ListName + " in " + src);
            var old = Read(dst);

            var changed = new List<string>();
            foreach (var f in bundle)
            {
                string target = Full(dst, f.Key);
                if (File.Exists(target) && Hash(target) == f.Value) continue;
                string staged = Full(staging, f.Key);
                Take(Full(src, f.Key), staged);
                if (Hash(staged) != f.Value) throw new IncompleteException(f.Key + " does not match the bundle's list: is it still downloading?");
                changed.Add(f.Key);
            }

            var gone = new HashSet<string>(old == null ? Enumerable.Empty<string>() : old.Keys.Where(k => !bundle.ContainsKey(k) && Safe(k)), StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in bundle.Keys.Where(k => k.StartsWith("Plugins/", StringComparison.OrdinalIgnoreCase))
                         .Select(k => k.Split('/')).Where(p => p.Length > 2).Select(p => p[1]).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string folder = Path.Combine(dst, "Plugins", plugin);
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(dst.TrimEnd('\\', '/').Length + 1).Replace('\\', '/');
                    if (!bundle.ContainsKey(rel)) gone.Add(rel);
                }
            }

            // The same list again (a file went missing) is a repair: the version before it stays the one to go back to.
            bool keep = old != null && Id(old) != Id(bundle);
            if (keep || old == null) Forget(prev);
            var rels = ProgramLast(changed.Concat(gone)).ToList();
            var moves = new Moves();
            try
            {
                if (keep)
                {
                    // Written before the first move, so that an install the PC cut short can be taken back.
                    Directory.CreateDirectory(prev);
                    File.WriteAllLines(Path.Combine(prev, PlanList), new[] { "version " + oldVersion, "knows " + (File.Exists(Path.Combine(dst, UpName)) ? "yes" : "no") }
                        .Concat(rels.Concat(new[] { ListName }).Select(r => (File.Exists(Full(dst, r)) ? "old " : "new ") + r)), new UTF8Encoding(false));
                }
                string put = keep ? prev : aside;
                foreach (var rel in rels)
                {
                    if (File.Exists(Full(dst, rel))) moves.Move(Full(dst, rel), Full(put, rel));
                    if (changed.Contains(rel)) moves.Move(Full(staging, rel), Full(dst, rel));
                }
                if (File.Exists(Path.Combine(dst, ListName))) moves.Move(Path.Combine(dst, ListName), Path.Combine(put, ListName));
                moves.Move(Path.Combine(staging, ListName), Path.Combine(dst, ListName));
                if (keep) File.Move(Path.Combine(prev, PlanList), Path.Combine(prev, PreviousList));
            }
            catch
            {
                // A file that would not move back stays listed in files.tmp, and the next install tries again.
                if (moves.Undo() && keep) try { Forget(prev); } catch { }
                throw;
            }
            File.WriteAllText(Path.Combine(dst, FromName), Path.GetFullPath(src), Encoding.UTF8);
            CleanUp(dst);
        }

        // ---------- the version before ----------

        /// <summary>Removes .previous. The lists go first: what is left of it is never taken for a version to go back to.</summary>
        static void Forget(string prev)
        {
            if (!Directory.Exists(prev)) return;
            File.Delete(Path.Combine(prev, PreviousList));
            File.Delete(Path.Combine(prev, PlanList));
            Directory.Delete(prev, true);
        }

        static List<string> ReadList(string file)
        {
            try { return File.Exists(file) ? Lines(file) : new List<string>(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new List<string>(); }
        }

        static List<(bool Old, string Rel)> Entries(List<string> lines) =>
            lines.Where(l => l.Length > 4 && (l.StartsWith("old ", StringComparison.Ordinal) || l.StartsWith("new ", StringComparison.Ordinal)))
                .Select(l => (Old: l[0] == 'o', Rel: l.Substring(4))).Where(e => Safe(e.Rel)).ToList();

        /// <summary>The version GoBack would put back, or null when there is nothing complete to go back to.</summary>
        public static string Previous(string app)
        {
            string prev = Path.Combine(app, PreviousName);
            var lines = ReadList(Path.Combine(prev, PreviousList));
            if (lines.Count < 2 || !lines[0].StartsWith("version ", StringComparison.Ordinal)) return null;
            var files = Entries(lines);
            if (!files.Any(f => f.Old && f.Rel == ListName) || files.Any(f => !f.Old && f.Rel == ExeName)
                || files.Any(f => f.Old && !File.Exists(Full(prev, f.Rel)))) return null;
            return lines[0].Substring(8);
        }

        /// <summary>Puts back the listed files from .previous; what was there instead goes to .old. All or nothing. A file
        /// of an install that was cut short may not have been moved yet: it is left as it is.</summary>
        static void Restore(string app, List<(bool Old, string Rel)> files)
        {
            string prev = Path.Combine(app, PreviousName), aside = AsideDir(app), list = Path.Combine(app, ListName);
            var moves = new Moves();
            try
            {
                bool listMoved = files.Any(f => f.Old && f.Rel == ListName) && File.Exists(Path.Combine(prev, ListName));
                if (listMoved && File.Exists(list)) moves.Move(list, Path.Combine(aside, ListName));
                foreach (var rel in ProgramLast(files.Select(f => f.Rel).Where(r => r != ListName)))
                {
                    bool old = files.First(f => f.Rel == rel).Old;
                    if (old && !File.Exists(Full(prev, rel))) continue;
                    if (File.Exists(Full(app, rel))) moves.Move(Full(app, rel), Full(aside, rel));
                    if (old) moves.Move(Full(prev, rel), Full(app, rel));
                }
                if (listMoved) moves.Move(Path.Combine(prev, ListName), list);
            }
            catch { moves.Undo(); throw; }
            // A plugin folder that only the other version had goes too.
            foreach (var f in files.Where(f => !f.Old))
                try
                {
                    for (var d = Path.GetDirectoryName(Full(app, f.Rel)); d.Length > app.TrimEnd('\\', '/').Length && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d))
                        Directory.Delete(d);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Takes back an install that never finished, so that the folder holds one version again.</summary>
        static void Recover(string dst)
        {
            string prev = Path.Combine(dst, PreviousName), plan = Path.Combine(prev, PlanList);
            if (!File.Exists(plan) || File.Exists(Path.Combine(prev, PreviousList))) return;
            Restore(dst, Entries(ReadList(plan)));
            Forget(prev);
        }

        /// <summary>Puts the version before the last install back. All or nothing.</summary>
        public static void GoBack(string app)
        {
            if (Previous(app) == null) throw new InvalidOperationException("there is no earlier version to go back to");
            string prev = Path.Combine(app, PreviousName);
            var lines = ReadList(Path.Combine(prev, PreviousList));
            bool knows = lines[1] == "knows yes";
            Restore(app, Entries(lines));
            // A version from before this code would install the broken bundle again at its next start.
            if (!knows) File.Delete(Path.Combine(app, FromName));
            else MarkUp(app);
            try { Forget(prev); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        // ---------- what has been seen to start, and what has not ----------

        /// <summary>Writes down that the bundle in app has been seen to start.</summary>
        public static void MarkUp(string app)
        {
            string id = Id(Read(app));
            if (id == null) return;
            try { File.WriteAllText(Path.Combine(app, UpName), id); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>The same from a watched start, which also clears what was counted against a bundle.</summary>
        public static void SayUp(string app) { MarkUp(app); ForgetBad(app); }

        public static bool IsUp(string app, string id) => ReadList(Path.Combine(app, UpName)).FirstOrDefault() == id;

        static int BadCount(string app, string id)
        {
            var words = (ReadList(Path.Combine(app, BadName)).FirstOrDefault() ?? "").Split(' ');
            return words.Length == 2 && words[0] == id && int.TryParse(words[1], out int n) ? n : 0;
        }

        public static void MarkBad(string app, string id)
        {
            try { File.WriteAllText(Path.Combine(app, BadName), id + " " + (BadCount(app, id) + 1)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Two tries, so that a TABTAK that was only killed in its first seconds is not refused for good.</summary>
        public static bool GivenUp(string app, string id) => BadCount(app, id) >= 2;

        public static void ForgetBad(string app)
        {
            try { File.Delete(Path.Combine(app, BadName)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        // ---------- starting ----------

        /// <summary>For the running copy: the Id of another bundle in source that is wholly there and worth a restart,
        /// or null. Never throws.</summary>
        public static string Ready(string app, string source)
        {
            try
            {
                var bundle = Read(source);
                if (bundle == null) return null;
                var have = Read(app) ?? new Dictionary<string, string>();
                string id = Id(bundle);
                // Not the one that just failed here either: the next start tries it once more without being asked.
                if (id == Id(have) || BadCount(app, id) > 0) return null;
                foreach (var f in bundle)
                {
                    string from = Full(source, f.Key);
                    if (!File.Exists(from) || ((!have.TryGetValue(f.Key, out var h) || h != f.Value) && Hash(from) != f.Value)) return null;
                }
                return id;
            }
            catch { return null; }
        }

        /// <summary>The version of a TABTAK.exe, in the form of Settings.AppVersion, or null.</summary>
        public static string VersionOf(string exe)
        {
            try { var v = FileVersionInfo.GetVersionInfo(exe).ProductVersion; return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
            catch { return null; }
        }

        /// <summary>Command line words back into one string, quoted the way Windows splits them.</summary>
        public static string Quote(IEnumerable<string> args) =>
            string.Join(" ", args.Select(a => a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 ? a
                : "\"" + Regex.Replace(Regex.Replace(a, @"(\\*)""", "$1$1\\\""), @"(\\+)\z", "$1$1") + "\""));

        // ---------- where the bundle is now ----------

        /// <summary>Puts one file in another's place. The tests make it fail.</summary>
        internal static Action<string, string> Swap = (from, to) => File.Replace(from, to, null);

        /// <summary>Has bundle-from.txt name this folder. Only replaces the file: without one, app is not following a bundle
        /// (GoBack removes it on purpose) and none is made. Whole or not at all, as other starts may be reading it.</summary>
        static void Follow(string app, string folder)
        {
            string file = Path.Combine(app, FromName), was = From(app), temp = file + "." + Guid.NewGuid().ToString("N");
            if (was == null) return;
            try
            {
                if (was.Length > 0 && SameFolder(was, folder)) return;
                File.WriteAllText(temp, Path.GetFullPath(folder), Encoding.UTF8);
                Swap(temp, file);
                Note(app, "TABTAK now follows the mod's folder " + Path.GetFullPath(folder) + " (before: " + was + ")");
            }
            catch (Exception ex) { Note(app, "Could not note the mod's folder " + folder + ": " + ex.Message); }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
        }

        static void Note(string app, string line)
        {
            AppLog.Info(line);
            try { File.AppendAllText(Path.Combine(app, NotesName), line.Replace('\r', ' ').Replace('\n', ' ') + "\n"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>The lines waiting for the log. Each is handed out once.</summary>
        public static List<string> TakeNotes(string app)
        {
            string file = Path.Combine(app, NotesName);
            var lines = ReadList(file);
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return lines;
        }

        /// <summary>The library folders named by Steam's steamapps\libraryfolders.vdf, in its order. Today each library has
        /// its "path"; older files list only the further ones, as "1" "D:\\SteamLibrary".</summary>
        public static List<string> SteamLibraries(string vdf)
        {
            const string value = @"\s+""((?:\\.|[^""\\])*)""";
            var found = Regex.Matches(vdf ?? "", @"""path""" + value, RegexOptions.IgnoreCase).Cast<Match>().ToList();
            if (found.Count == 0)
                found = Regex.Matches(vdf ?? "", @"""\d+""" + value).Cast<Match>().Where(m => m.Groups[1].Value.IndexOfAny(new[] { '\\', '/' }) >= 0).ToList();
            return found.Select(m => Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")).ToList();
        }

        /// <summary>A Steam library that moved keeps its layout: the same path from "steamapps" on, in one of the libraries
        /// Steam has now. The first that holds a bundle, or null.</summary>
        static string Moved(string old, Func<IEnumerable<string>> libraries)
        {
            var parts = old.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            int at = Array.FindLastIndex(parts, p => p.Equals("steamapps", StringComparison.OrdinalIgnoreCase));
            if (at < 0) return null;
            string rest = string.Join(Path.DirectorySeparatorChar.ToString(), parts.Skip(at));
            try
            {
                foreach (var library in libraries())
                    try
                    {
                        string there = Path.Combine(library, rest);
                        if (Read(there) != null) return there;
                    }
                    catch (ArgumentException) { }   // not a path
            }
            catch (Exception ex) { AppLog.Warn("Steam's libraries could not be read: " + ex.Message); }
            return null;
        }

        /// <summary>
        /// What a start does before the window opens. Null to carry on starting here; otherwise the exit code, after
        /// another copy was started. here is this copy's folder, app the folder to run from. A copy that was just
        /// installed, or has not been seen to start, is watched: when it ends without saying it is up, the version
        /// before is put back and started.
        /// </summary>
        public static int? Start(string here, string app, string[] args, Func<bool> running, Func<string, string, Process> launch,
            Func<string, string> versionOf, int waitMs = 60000, Action askToClose = null, Func<IEnumerable<string>> libraries = null)
        {
            if (args.Contains(TryWord) || args.Contains(SkipWord)) return null;
            bool installed = IsInstalled(here, app);
            if (installed) app = here;
            string source = installed ? From(app) : here;
            // The mod's folder is gone, as after Steam moved its library: look for it where Steam's libraries are now.
            if (installed && libraries != null && !string.IsNullOrEmpty(source) && !Directory.Exists(source) && Moved(source, libraries) is string moved)
            {
                Follow(app, moved);
                source = moved;
            }
            var bundle = source == null ? null : Read(source);
            if (bundle == null) return null;   // not a bundle, or the mod is gone: run what is here
            // Not while another start is installing: what it has staged is not a leftover.
            if (installed)
                using (var free = new Mutex(false, LockName))
                {
                    bool got;
                    try { got = free.WaitOne(0); } catch (AbandonedMutexException) { got = true; }
                    if (got) try { CleanUp(app); } finally { free.ReleaseMutex(); }
                }
            string id = Id(bundle), exe = Path.Combine(app, ExeName), line = Quote(args);
            bool register = args.Contains("--register");

            bool Usable() { var have = Read(app); return have != null && Holds(app, have); }
            int StartApp(string words)
            {
                using (var copy = launch(exe, words))
                {
                    if (!register) return 0;
                    copy.WaitForExit();
                    return copy.ExitCode;
                }
            }
            // Opened from the mod's folder, and there is nothing to install from it: it may be a new folder for the same mod.
            if (!installed && (Holds(app, bundle) || GivenUp(app, id))) Follow(app, here);
            if (GivenUp(app, id)) return !installed && Usable() ? StartApp(line) : (int?)null;

            if (!Holds(app, bundle) && running())
            {
                // Files are not swapped under a TABTAK that is running.
                if (!installed) askToClose?.Invoke();
                return null;   // the usual start wakes the running window
            }

            bool changed = false, watch = false, busy = false;
            Exception failed = null;
            bool waited = false;
            string why = null, restart = null, gaveUp = null;
            // Held while the new copy is watched too, so that a second start waits for the answer.
            using (var one = new Mutex(false, LockName))
            {
                try
                {
                    waited = !one.WaitOne(0);
                    if (waited && !one.WaitOne(waitMs + 60000)) return null;
                }
                catch (AbandonedMutexException) { }
                try
                {
                    // Another start tried this bundle while this one waited, and it did not start: two at once are one try.
                    if (waited && BadCount(app, id) > 0)
                        return !installed && Usable() ? StartApp((SkipWord + " " + line).Trim()) : (int?)null;
                    // Asked again: a TABTAK may have opened while this start waited.
                    if (!Holds(app, bundle) && !(busy = running()))
                        try { Install(source, app, File.Exists(exe) ? versionOf(exe) : null); changed = true; }
                        catch (Exception ex) { failed = ex; }
                    // --register and --bench end by themselves without opening a window: not watched.
                    watch = !busy && failed == null && !register && !args.Contains("--bench")
                        && (changed || (Previous(app) != null && !IsUp(app, id) && !running()));
                    if (watch) why = Watch(app, id, exe, (TryWord + " " + line).Trim(), launch, waitMs);
                    string before = why == null ? null : Previous(app);
                    if (before != null)
                    {
                        // Read in the bundle: for the path a program was started from, Windows gives that program's own version,
                        // also after the file there was replaced.
                        string newVersion = versionOf(Path.Combine(source, ExeName));
                        string broken = newVersion == null ? "The new TABTAK" : "TABTAK " + newVersion;
                        string old = before.Length == 0 ? "the version before" : "TABTAK " + before;
                        bool knows = ReadList(Path.Combine(app, PreviousName, PreviousList)).Contains("knows yes");
                        MarkBad(app, id);
                        try
                        {
                            GoBack(app);
                            Settings.AddStartupNote(broken + " did not start (" + why + "), so " + old + " was put back. Your settings and plugins are as they were. "
                                + (GivenUp(app, id) ? "It stays this way until the mod brings another version." : "The next start tries it once more.")
                                + (knows ? "" : " To get later versions, open TABTAK from the mod's folder."));
                            restart = (SkipWord + " " + line).Trim();
                        }
                        catch (Exception ex)
                        {
                            gaveUp = broken + " did not start (" + why + "), and " + old + " could not be put back (" + ex.Message + "). Its files are in "
                                + Path.Combine(app, PreviousName) + ".";
                            Settings.AddStartupNote(gaveUp);
                        }
                    }
                }
                finally { one.ReleaseMutex(); }
            }

            if (busy)
            {
                if (!installed) askToClose?.Invoke();
                return null;
            }
            if (failed != null)
            {
                AppLog.Warn("Update from the bundle failed: " + failed.Message);
                bool usable = Usable();
                string version = versionOf(usable ? exe : Path.Combine(here, ExeName));
                string still = ", so this is still " + (version ?? "the one before") + ".";
                Settings.AddStartupNote(failed is IncompleteException
                    ? "The mod's new TABTAK is not complete yet" + still + " Close TABTAK and open it again in a few minutes."
                    : "The mod's new TABTAK could not be installed (" + failed.Message + ")" + still);
                return !installed && usable ? StartApp((SkipWord + " " + line).Trim()) : (int?)null;
            }
            if (restart != null)
            {
                using (launch(exe, restart)) { }
                return 0;
            }
            if (gaveUp != null) { AppLog.Warn(gaveUp); return installed ? (int?)null : 1; }
            if (watch) return why == null ? 0 : 1;
            if (installed && !changed) return null;
            return StartApp(line);
        }

        /// <summary>Starts exe and waits until it says it is up. Null when it did, ended normally, or still runs after waitMs;
        /// otherwise why it did not start.</summary>
        static string Watch(string app, string id, string exe, string args, Func<string, string, Process> launch, int waitMs)
        {
            try { File.Delete(Path.Combine(app, UpName)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            try
            {
                using (var p = launch(exe, args))
                {
                    var until = DateTime.UtcNow.AddMilliseconds(waitMs);
                    while (DateTime.UtcNow < until)
                    {
                        bool ended = p.WaitForExit(200);
                        if (IsUp(app, id)) return null;
                        // A crash never ends with 0, and a TABTAK from before this code never says it is up.
                        if (ended) return p.ExitCode == 0 ? null : "it closed with code " + p.ExitCode;
                    }
                    return null;   // still running, only slow to open
                }
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Deletes what earlier installs left behind; a file still in use waits for a later start.</summary>
        public static void CleanUp(string dst)
        {
            foreach (var name in new[] { Staging, Aside })
                try { var d = Path.Combine(dst, name); if (Directory.Exists(d)) Directory.Delete(d, true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>
        /// The Elevation folder a bundle carries, read where it is: too large to copy, so it is not in bundle.txt.
        /// Null when the running copy did not come from a bundle, or the bundle has none.
        /// </summary>
        public static string Elevation(string appDir)
        {
            var from = From(appDir);
            if (string.IsNullOrEmpty(from)) return null;
            string dir = Path.Combine(from, "Elevation");
            return Directory.Exists(dir) ? dir : null;
        }

        /// <summary>Where the running copy's bundle came from, or null.</summary>
        public static string From(string appDir)
        {
            try { var f = Path.Combine(appDir, FromName); return File.Exists(f) ? File.ReadAllText(f, Encoding.UTF8).Trim() : null; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }
    }
}
