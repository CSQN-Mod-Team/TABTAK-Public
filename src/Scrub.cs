using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.52: takes names out of a bug report before it is saved. Log lines mark the names in them (AppLog.Name and
    /// AppLog.Uid), so they are found even when nobody by that name is on the map any more. The same name becomes the same
    /// stand-in all through one report, so a developer can still follow who did what.
    /// </summary>
    public sealed class Scrub
    {
        // A long line is cut, so the closing mark can be missing.
        static readonly Regex Marked = new Regex("«([^»\\r\\n]*)»?"), MarkedId = new Regex("‹([^›\\r\\n]*)›?");
        static readonly Regex UserPath = new Regex(@"(?<=[\\/](?:Users|Documents and Settings|home)[\\/]+)[^\\/""'<>|:*?\r\n]+", RegexOptions.IgnoreCase);
        static readonly Regex SteamId = new Regex(@"(?<!\d)7656119\d{10}(?!\d)");
        static readonly string[] KnownIds = { "ANDROID", "TABTAK", "ARMATAK", "WINTAK" };

        readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, string> _ids = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly List<KeyValuePair<Regex, string>> _pc = new List<KeyValuePair<Regex, string>>();

        public Scrub(string windowsUser = null, string computer = null)
        {
            void Pc(string name, string standIn)
            {
                if ((name ?? "").Trim().Length < 3) return;   // too short to tell from ordinary text; paths are caught anyway
                _pc.Add(new KeyValuePair<Regex, string>(new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(name.Trim()) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase), standIn));
            }
            Pc(windowsUser, "(user)"); Pc(computer, "(PC)");
        }

        public static Scrub ForThisPc() => new Scrub(Environment.UserName, Environment.MachineName);

        public void AddName(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > 0 && !_names.ContainsKey(name)) _names[name] = "(name " + (_names.Count + 1) + ")";
        }

        public void AddId(string id)
        {
            id = (id ?? "").Trim();
            if (id.Length == 0 || _ids.ContainsKey(id)) return;
            string kind = KnownIds.FirstOrDefault(k => id.StartsWith(k + "-", StringComparison.OrdinalIgnoreCase)) ?? "id";
            _ids[id] = "(" + kind + " " + (_ids.Count + 1) + ")";
        }

        /// <summary>Learns the marked names in a text, so that they are also found where they are not marked.</summary>
        public void Learn(string text)
        {
            foreach (Match m in Marked.Matches(text ?? "")) AddName(m.Groups[1].Value);
            foreach (Match m in MarkedId.Matches(text ?? "")) AddId(m.Groups[1].Value);
            _bare = null;
        }

        /// <summary>Not taken out where they are unmarked: TABTAK's own name is what you are called without a callsign.</summary>
        static readonly HashSet<string> Common = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TABTAK", "ArmaTAK", "Arma", "Tablet", "Me", "Unknown", "TAK Server" };

        Regex _bare;
        /// <summary>Unmarked names: at least three characters with a letter in them, so that a contact named "12" doesn't
        /// take the numbers out of every line.</summary>
        Regex Bare()
        {
            if (_bare != null) return _bare;
            var words = _names.Keys.Concat(_ids.Keys).Where(n => n.Length >= 3 && n.Any(char.IsLetter) && !Common.Contains(n)).Distinct()
                .OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
            return _bare = new Regex(words.Count == 0 ? "(?!)" : @"(?<![\p{L}\p{N}])(?:" + string.Join("|", words) + @")(?![\p{L}\p{N}])");
        }

        public string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            Learn(text);
            text = Marked.Replace(text, m => m.Groups[1].Value.Trim().Length == 0 ? "" : _names[m.Groups[1].Value.Trim()]);
            text = MarkedId.Replace(text, m => m.Groups[1].Value.Trim().Length == 0 ? "" : _ids[m.Groups[1].Value.Trim()]);
            text = Bare().Replace(text, m => _names.TryGetValue(m.Value, out var n) ? n : _ids[m.Value]);
            text = UserPath.Replace(text, "(user)");
            foreach (var p in _pc) text = p.Key.Replace(text, p.Value);
            return SteamId.Replace(text, "(Steam id)");
        }

        /// <summary>A log file without its names, or null when it is from before names were marked.</summary>
        public byte[] CleanLog(byte[] file)
        {
            string text = Encoding.UTF8.GetString(file ?? new byte[0]);
            return text.TrimStart('\uFEFF').StartsWith(AppLog.Header, StringComparison.Ordinal) ? new UTF8Encoding(false).GetBytes(Clean(text)) : null;
        }

        /// <summary>A crash note: one from an older TABTAK keeps its error but loses the log lines after it.</summary>
        public string CleanCrash(string crash)
        {
            if (crash == null) return null;
            int at = crash.IndexOf("Recent log:", StringComparison.Ordinal);
            if (at >= 0 && crash.IndexOf(AppLog.Header, StringComparison.Ordinal) < 0) crash = crash.Substring(0, at).TrimEnd();
            return Clean(crash);
        }

        /// <summary>Everything TABTAK adds to a report by itself. What the user typed stays as it is.</summary>
        public void Clean(BugReport b)
        {
            // Learn from all of it first: a name marked in the log can also be in an error message.
            foreach (var l in b.State.Concat(b.Log)) Learn(l);
            foreach (var f in b.LogFiles) Learn(Encoding.UTF8.GetString(f.Value));
            b.State = b.State.Select(Clean).ToList();
            b.Log = b.Log.Select(Clean).ToArray();
            b.LogFiles = b.LogFiles.Select(f => new KeyValuePair<string, byte[]>(f.Key, CleanLog(f.Value))).Where(f => f.Value != null).ToList();
            b.SettingsText = CleanSettings(b.SettingsText);
            b.Crash = CleanCrash(b.Crash);
        }

        static readonly Regex NameLines = new Regex(@"^(\s*(?:ChatName|TakUser)\s*=)[^\r\n]*\S[^\r\n]*", RegexOptions.IgnoreCase | RegexOptions.Multiline);

        /// <summary>The settings, without passwords, without your name and account, and without the Windows name in paths.</summary>
        public string CleanSettings(string ini) => Clean(NameLines.Replace(BugReport.Redact(ini), "$1(removed)"));
    }
}
