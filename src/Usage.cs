using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.52: the anonymous usage summary. Off until the user says Yes. It counts, per day, how long TABTAK was open,
    /// which tools were used, which terrain was up, how fast the map draws and whether it crashed. A finished day is sent
    /// once and then deleted here. There is no name, callsign, position, chat text or install number in it, and nothing
    /// that ties one day's summary to another.
    /// </summary>
    public sealed class Usage
    {
        public const string DefaultUrl = "https://usage.clearedhot.ca/v1/day";
        /// <summary>Where summaries go. Empty = the question is never asked and nothing is counted. Tests set it.</summary>
        public static string Url = DefaultUrl;
        public static string DefaultDir => Path.Combine(Settings.UserDir, "usage");
        /// <summary>A day that could not be sent for this long is deleted.</summary>
        public const int KeepDays = 30;

        /// <summary>Everything that can be counted. Anything else is left out, so no free text can get in.</summary>
        public static readonly string[] Features =
        {
            "basemap", "contacts", "chat", "marker", "shapes", "routes", "measure", "navigate", "halo", "pointer", "nineline", "medevac",
            "rangebearing", "mgrsgrid", "garsgrid", "goto", "labels", "trails", "layers", "import", "elevation", "fit",
            "network", "takserver", "settings", "bugreport", "radios", "harris", "waverelay", "emergency", "tablet", "clear",
            "pan", "plugins", "plugin", "iconpacks", "bearings", "manualpos", "update", "details", "video", "videos", "checklists", "los", "viewshed",
        };

        /// <summary>Everything about the TAK Server link that can be counted: seconds connected per kind of account, connections
        /// made, lost and tried in vain (each with a kind of reason), and times the server stopped answering. Never which server.</summary>
        public static readonly string[] TakKeys = new[] { "on.mission", "on.ready", "on.typed", "connects", "silent" }
            .Concat(TakServerLink.Kinds.Select(k => "drop." + k)).Concat(TakServerLink.Kinds.Select(k => "fail." + k)).ToArray();

        /// <summary>The feature a side-panel page belongs to, or null. Only this name is counted, never what follows it in
        /// the page's own name (a contact, a group, a plugin).</summary>
        public static string PageFeature(string page)
        {
            page = page ?? "";
            string head = page.Split(':')[0];
            if (head == "conv" || head.StartsWith("group", StringComparison.Ordinal)) return "chat";
            if (head.StartsWith("maps", StringComparison.Ordinal)) return "basemap";
            if (head == "packages" || head == "import-choice") return "import";
            if (head == "menu" || head == "usage") return null;
            if (head.StartsWith("set-", StringComparison.Ordinal)) return "settings";
            foreach (var f in new[] { "nineline", "medevac", "bugreport", "harris", "waverelay", "emergency" })
                if (head.StartsWith(f, StringComparison.Ordinal)) return f;
            if (head.StartsWith("excheck", StringComparison.Ordinal)) return "checklists";
            if (head == "plugins") return "plugins";
            if (head.StartsWith("plugin", StringComparison.Ordinal)) return "plugin";
            return Features.Contains(head) ? head : null;
        }

        public static bool SafeUrl(string url)
            => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.UserInfo.Length == 0
               && (u.Scheme == "https" || (u.Scheme == "http" && u.IsLoopback));

        // ---------- one day ----------

        /// <summary>Upper edges of the drawing-time steps, in milliseconds.</summary>
        static readonly int[] DrawSteps = { 5, 10, 20, 35, 50, 75, 100, 150, 250, 500, 1000, 5000 };

        public class Day
        {
            public string Date, Version;
            public double Seconds;
            public int Starts, Crashes;
            public readonly SortedDictionary<string, double> Terrains = new SortedDictionary<string, double>(StringComparer.Ordinal);
            public readonly SortedDictionary<string, int> Used = new SortedDictionary<string, int>(StringComparer.Ordinal);
            public readonly SortedDictionary<string, double> Tak = new SortedDictionary<string, double>(StringComparer.Ordinal);
            readonly int[] _draws = new int[DrawSteps.Length];

            public string FileName => Date + "_" + Version + ".txt";
            public bool Empty => Seconds < 1 && Starts == 0 && Crashes == 0 && Used.Count == 0 && Tak.Count == 0;

            public void Drew(double ms)
            {
                int i = Array.FindIndex(DrawSteps, s => ms <= s);
                _draws[i < 0 ? DrawSteps.Length - 1 : i]++;
            }

            /// <summary>The step that this share of the drawings stayed under, or 0 when there were too few to say.</summary>
            int DrawAt(double share)
            {
                long all = _draws.Sum(n => (long)n), sum = 0;
                if (all < 50) return 0;
                for (int i = 0; i < _draws.Length; i++) if ((sum += _draws[i]) >= all * share) return DrawSteps[i];
                return DrawSteps[DrawSteps.Length - 1];
            }

            /// <summary>To the nearest five minutes, and never nothing for a day that was used.</summary>
            static int Minutes(double seconds) => Math.Max(5, (int)Math.Round(seconds / 300, MidpointRounding.AwayFromZero) * 5);

            /// <summary>Exactly what is sent. Every part is a number, or a name from a fixed list or a strict pattern.</summary>
            public string Json()
            {
                string Map(IEnumerable<KeyValuePair<string, int>> m) => "{" + string.Join(",", m.Select(kv => "\"" + kv.Key + "\":" + kv.Value.ToString(CultureInfo.InvariantCulture))) + "}";
                int Tk(string key) => Tak.TryGetValue(key, out double n) ? (int)n : 0;
                string TakMap(string part, Func<double, int> value) => Map(Tak.Where(kv => kv.Key.StartsWith(part, StringComparison.Ordinal))
                    .Select(kv => new KeyValuePair<string, int>(kv.Key.Substring(part.Length), value(kv.Value))));
                return "{\"v\":1,\"day\":\"" + Date + "\",\"version\":\"" + Version + "\",\"minutes\":" + Minutes(Seconds)
                    + ",\"starts\":" + Starts + ",\"crashes\":" + Crashes
                    + ",\"terrains\":" + Map(Terrains.Select(kv => new KeyValuePair<string, int>(kv.Key, Minutes(kv.Value))))
                    + ",\"features\":" + Map(Used)
                    + ",\"takserver\":{\"minutes\":" + TakMap("on.", Minutes) + ",\"connects\":" + Tk("connects") + ",\"drops\":" + TakMap("drop.", n => (int)n)
                    + ",\"failed\":" + TakMap("fail.", n => (int)n) + ",\"silent\":" + Tk("silent") + "}"
                    + ",\"draw_ms\":{\"typical\":" + DrawAt(0.5) + ",\"slow\":" + DrawAt(0.95) + "}}";
            }

            public string Text()
            {
                var inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder("# TABTAK usage summary of one day (Settings > Anonymous usage data)\r\n");
                sb.Append("day=" + Date + "\r\nversion=" + Version + "\r\nseconds=" + Seconds.ToString("0", inv) + "\r\nstarts=" + Starts + "\r\ncrashes=" + Crashes + "\r\n");
                foreach (var t in Terrains) sb.Append("terrain." + t.Key + "=" + t.Value.ToString("0", inv) + "\r\n");
                foreach (var f in Used) sb.Append("feature." + f.Key + "=" + f.Value + "\r\n");
                foreach (var t in Tak) sb.Append("tak." + t.Key + "=" + t.Value.ToString("0", inv) + "\r\n");
                for (int i = 0; i < _draws.Length; i++) if (_draws[i] > 0) sb.Append("draw." + DrawSteps[i] + "=" + _draws[i] + "\r\n");
                return sb.ToString();
            }

            /// <summary>Reads a file back, or null when it is not one. Anything that isn't on the lists is dropped, so a
            /// changed file can't make TABTAK send something else.</summary>
            public static Day Read(string text)
            {
                var d = new Day();
                foreach (var line in (text ?? "").Split('\n'))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 1 || line[0] == '#') continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "day") { d.Date = v; continue; }
                    if (k == "version") { d.Version = v; continue; }
                    if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) continue;
                    if (k == "seconds") d.Seconds = Math.Min(n, 86400);
                    else if (k == "starts") d.Starts = n;
                    else if (k == "crashes") d.Crashes = n;
                    else if (k.StartsWith("terrain.", StringComparison.Ordinal)) { if (Terrain(k.Substring(8)) is string t) d.Terrains[t] = Math.Min(n, 86400); }
                    else if (k.StartsWith("feature.", StringComparison.Ordinal)) { if (Features.Contains(k.Substring(8))) d.Used[k.Substring(8)] = n; }
                    else if (k.StartsWith("tak.", StringComparison.Ordinal)) { if (TakKeys.Contains(k.Substring(4))) d.Tak[k.Substring(4)] = Math.Min(n, 86400); }
                    else if (k.StartsWith("draw.", StringComparison.Ordinal) && int.TryParse(k.Substring(5), out int step) && Array.IndexOf(DrawSteps, step) is int i && i >= 0) d._draws[i] = n;
                }
                return DateOf(d.Date) != null && Regex.IsMatch(d.Version ?? "", @"^[0-9]{1,4}(\.[0-9]{1,4}){1,3}$") ? d : null;
            }
        }

        /// <summary>An Arma worldName as it is counted, or null when it doesn't look like one.</summary>
        public static string Terrain(string world)
        {
            world = (world ?? "").Trim().ToLowerInvariant();
            return Regex.IsMatch(world, @"\A[a-z0-9_]{1,40}\z") ? world : null;
        }

        static DateTime? DateOf(string s)
            => DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : (DateTime?)null;

        // ---------- counting (the window's thread) ----------

        readonly string _dir, _version;
        Day _day;
        DateTime _last, _saved;

        public Usage(string dir, string version) { _dir = dir; _version = version; }

        /// <summary>True while it counts. False until the user says Yes.</summary>
        public bool On => _day != null;
        public Day Today => _day;

        /// <summary>Starts counting. <paramref name="crashed"/>: the last run closed with an error.</summary>
        public void Start(DateTime utc, bool crashed = false)
        {
            if (On) return;
            _last = _saved = utc;
            _day = Open(utc);
            _day.Starts++;
            if (crashed) _day.Crashes++;
            Save();
        }

        /// <summary>Stops counting and deletes everything that was counted and not sent yet.</summary>
        public void Stop()
        {
            _day = null;
            DeleteAll(_dir);
        }

        public static void DeleteAll(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

        Day Open(DateTime utc)
        {
            var fresh = new Day { Date = utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Version = _version };
            try
            {
                string file = Path.Combine(_dir, fresh.FileName);
                if (File.Exists(file) && Day.Read(File.ReadAllText(file)) is Day d && d.Date == fresh.Date && d.Version == fresh.Version) return d;
            }
            catch { }
            return fresh;
        }

        public void Count(string feature)
        {
            if (!On || feature == null || !Features.Contains(feature)) return;
            _day.Used.TryGetValue(feature, out int n); _day.Used[feature] = n + 1;
        }

        public void Drew(double ms) { _day?.Drew(ms); }

        /// <summary>Something that happened on the TAK Server link: one of <see cref="TakKeys"/>.</summary>
        public void CountTak(string key) { AddTak(key, 1); }

        void AddTak(string key, double n)
        {
            if (!On || !TakKeys.Contains(key)) return;
            _day.Tak.TryGetValue(key, out double had); _day.Tak[key] = had + n;
        }

        /// <summary>On the window's timer. Saves every five minutes, because Arma can take TABTAK down with it.
        /// <paramref name="takAccount"/>: the kind of account while connected to a TAK Server, else null.</summary>
        public void Tick(DateTime utc, string world, string takAccount = null)
        {
            if (!On) return;
            // A PC that slept, or a clock that was set, doesn't count as time in TABTAK.
            double s = Math.Max(0, Math.Min(5, (utc - _last).TotalSeconds));
            _last = utc;
            if (_day.Date != utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) { Save(); _day = Open(utc); _saved = utc; }
            _day.Seconds += s;
            if (Terrain(world) is string t) { _day.Terrains.TryGetValue(t, out double had); if (had > 0 || _day.Terrains.Count < 20) _day.Terrains[t] = had + s; }
            if (takAccount != null) AddTak("on." + takAccount, s);
            if (Math.Abs((utc - _saved).TotalMinutes) >= 5) { _saved = utc; Save(); }
        }

        public void Save()
        {
            if (!On || _day.Empty) return;
            try
            {
                Directory.CreateDirectory(_dir);
                string file = Path.Combine(_dir, _day.FileName), tmp = file + ".new";
                File.WriteAllText(tmp, _day.Text(), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
            }
            catch { /* a full or read-only disk: counting is never worth an error */ }
        }

        // ---------- sending (a worker thread) ----------

        /// <summary>
        /// Sends the finished days, oldest first, and deletes each one the server took or refused for good. Days that can't
        /// be sent stay for the next try, up to KeepDays. <paramref name="on"/> is asked before every one, so turning the
        /// switch off stops it. Returns how many were taken; <paramref name="error"/> says why it stopped early.
        /// </summary>
        public static int SendWaiting(string dir, string url, DateTime utc, Func<bool> on, out string error)
        {
            error = null; int sent = 0;
            if (!SafeUrl(url) || !Directory.Exists(dir)) return 0;
            foreach (var file in Directory.GetFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
            {
                try
                {
                    var day = Day.Read(File.ReadAllText(file));
                    var date = DateOf(day?.Date);
                    if (day == null || (utc.Date - date.Value).TotalDays > KeepDays || (date.Value - utc.Date).TotalDays > 1) { File.Delete(file); continue; }
                    if (date.Value >= utc.Date) continue;   // still being counted
                    if (!on()) return sent;
                    int status = Post(url, day.Json());
                    if (status >= 200 && status < 300) sent++;
                    else if (status < 400 || status >= 500 || status == 408 || status == 429) { error = "the server answered " + status; return sent; }
                    File.Delete(file);
                }
                catch (Exception ex) { error = ex.Message; return sent; }
            }
            return sent;
        }

        /// <summary>One POST with nothing in it but the summary: no cookies, no account, no name, no following of redirects.</summary>
        static int Post(string url, string json)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.UserAgent = "TABTAK";
            req.ContentType = "application/json";
            req.AllowAutoRedirect = false;
            req.KeepAlive = false;
            req.ServicePoint.Expect100Continue = false;
            req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            var body = Encoding.UTF8.GetBytes(json);
            req.ContentLength = body.Length;
            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            try { using (var resp = (HttpWebResponse)req.GetResponse()) return (int)resp.StatusCode; }
            catch (WebException ex) when (ex.Response is HttpWebResponse r) { using (r) return (int)r.StatusCode; }
        }
    }
}
