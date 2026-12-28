using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using ArmaTakMap.Plugins;

namespace ArmaTakMap
{
    /// <summary>A column of an ExCheck checklist.</summary>
    public class ExColumn
    {
        public string Name = "", Type = "";
        public bool Editable;
        public List<string> Items = new List<string>();
    }

    /// <summary>
    /// One row of an ExCheck checklist: a task or a heading. The XML is kept as the server sent it and only what the
    /// user changes is rewritten, so nothing another program put there is lost when the task is saved.
    /// </summary>
    public class ExTask
    {
        public const string Pending = "Pending", Complete = "Complete", CompleteLate = "Complete (late)", Late = "Late";
        static readonly string[] Order = { "lineBreak", "bgColor", "number", "uid", "value", "status", "customStatus", "completeBy", "completeDTG", "notes", "dueRelativeTime", "dueDTG", "lineBreakText" };

        public XElement Xml { get; private set; }
        public ExTask(XElement xml) { Xml = xml; }

        /// <summary>When a running checklist's "NLT" column says this task is due (not part of the task's XML).</summary>
        public DateTime? Nlt { get; set; }

        public static ExTask Parse(string xml) => new ExTask(ExChecklist.Root(xml, "checklistTask"));

        string Get(string name) => (string)Xml.Element(name) ?? "";

        public string Uid => Get("uid");
        public int Number => int.TryParse(Get("number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
        public bool IsHeading => Get("lineBreak") == "true";
        public List<string> Values => Xml.Elements("value").Select(e => e.Value).ToList();
        public string Status => Get("status");
        public string CompleteBy => Get("completeBy");
        public string CompleteDTG => Get("completeDTG");
        public string Notes => Get("notes");
        public string DueDTG => Get("dueDTG");
        public bool Done => Status == Complete || Status == CompleteLate;

        /// <summary>The task's own words: its first value that says something.</summary>
        public string Title => Values.Select(v => v.Trim()).FirstOrDefault(v => v.Length > 0) ?? "(no text)";
        public string HeadingText => Get("lineBreakText").Trim().Length > 0 ? Get("lineBreakText").Trim() : Title;

        static bool TryTime(string s, out DateTime utc) => DateTime.TryParse(s, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);

        public bool Overdue(DateTime nowUtc) => !IsHeading && !Done && (Status == Late || (TryTime(DueDTG, out var due) && due < nowUtc) || Nlt < nowUtc);

        void Set(string name, string value)
        {
            var el = Xml.Element(name);
            if (value == null) { el?.Remove(); return; }
            if (el != null) { el.Value = value; return; }
            // In the order of the server's schema.
            var after = Order.Take(Array.IndexOf(Order, name)).Reverse().Select(n => Xml.Elements(n).LastOrDefault()).FirstOrDefault(e => e != null);
            if (after != null) after.AddAfterSelf(new XElement(name, value)); else Xml.AddFirst(new XElement(name, value));
        }

        ExTask Copy() => new ExTask(new XElement(Xml)) { Nlt = Nlt };

        public ExTask Completed(string callsign, DateTime nowUtc)
        {
            var t = Copy();
            t.Set("status", Overdue(nowUtc) ? CompleteLate : Complete);
            t.Set("completeBy", callsign ?? "");
            t.Set("completeDTG", ExChecklist.Time(nowUtc));
            return t;
        }

        public ExTask Reopened()
        {
            var t = Copy();
            t.Set("status", Pending);
            t.Set("completeBy", null);
            t.Set("completeDTG", null);
            return t;
        }

        public ExTask WithNotes(string notes)
        {
            var t = Copy();
            t.Set("notes", string.IsNullOrEmpty(notes) ? null : ExChecklist.Clean(notes));
            return t;
        }

        public ExTask WithValue(int column, string value)
        {
            var t = Copy();
            var values = t.Xml.Elements("value").ToList();
            if (column >= 0 && column < values.Count) values[column].Value = ExChecklist.Clean(value ?? "");
            return t;
        }

        /// <summary>The same content, however it was laid out.</summary>
        public bool SameAs(ExTask other) => other != null && XNode.DeepEquals(Trimmed(Xml), Trimmed(other.Xml));
        static XElement Trimmed(XElement e) => new XElement(e.Name, e.Elements().Select(c => new XElement(c.Name, c.Value)));

        public string ToXml() => "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + Xml.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>A TAK Server ExCheck checklist or template.</summary>
    public class ExChecklist
    {
        public string Uid = "", Name = "", Description = "", TemplateName = "", StartTime = "", Creator = "";
        public List<ExColumn> Columns = new List<ExColumn>();
        public List<ExTask> Tasks = new List<ExTask>();

        public string Title => Name.Length > 0 ? Name : TemplateName.Length > 0 ? TemplateName : "(no name)";
        public int Total => Tasks.Count(t => !t.IsHeading);
        public int DoneCount => Tasks.Count(t => !t.IsHeading && t.Done);
        public int Overdue(DateTime nowUtc) => Tasks.Count(t => t.Overdue(nowUtc));

        public static string Time(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

        /// <summary>Without the characters XML cannot carry.</summary>
        public static string Clean(string s) => new string((s ?? "").Where(c => c >= ' ' || c == '\n' || c == '\t').Where(c => c != '\uFFFE' && c != '\uFFFF').ToArray());

        internal static XElement Root(string xml, string name)
        {
            // XDocument.Parse reads no external entities (DTDs are refused by default in XElement.Load too).
            var root = XDocument.Parse((xml ?? "").Trim().TrimStart('\uFEFF')).Root;
            if (root == null || root.Name.LocalName != name) throw new FormatException("The server's answer is not a " + name + ".");
            return root;
        }

        static ExChecklist From(XElement e)
        {
            var d = e.Element("checklistDetails");
            string D(string n) => ((string)d?.Element(n) ?? "").Trim();
            var list = new ExChecklist
            {
                Uid = D("uid"), Name = D("name"), Description = D("description"), TemplateName = D("templateName"),
                StartTime = D("startTime"), Creator = D("creatorCallsign"),
            };
            foreach (var c in e.Element("checklistColumns")?.Elements("checklistColumn") ?? Enumerable.Empty<XElement>())
                list.Columns.Add(new ExColumn
                {
                    Name = ((string)c.Element("columnName") ?? "").Trim(), Type = (string)c.Element("columnType") ?? "",
                    Editable = (string)c.Element("columnEditable") == "true",
                    Items = c.Elements("columnItems").Select(i => i.Value).ToList(),
                });
            foreach (var t in e.Element("checklistTasks")?.Elements("checklistTask") ?? Enumerable.Empty<XElement>())
                list.Tasks.Add(new ExTask(new XElement(t)));
            list.Tasks = list.Tasks.OrderBy(t => t.Number).ToList();
            ExTimes.Apply(list);
            return list;
        }

        public static ExChecklist Parse(string xml) => From(Root(xml, "checklist"));

        /// <summary>The list of running checklists (details only).</summary>
        public static List<ExChecklist> ParseList(string xml) => Root(xml, "checklists").Elements("checklist").Select(From).Where(c => c.Uid.Length > 0).ToList();

        /// <summary>The uids of what the server's template list (the mission "exchecktemplates") holds.</summary>
        public static List<string> TemplateUids(string json)
        {
            var uids = new List<string>();
            var root = Json.Parse(json) as Dictionary<string, object>;
            var data = root != null && root.TryGetValue("data", out var d) ? d as List<object> : null;
            foreach (var mission in data?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>())
                if (mission.TryGetValue("contents", out var c) && c is List<object> contents)
                    foreach (var item in contents.OfType<Dictionary<string, object>>())
                        if (item.TryGetValue("data", out var res) && res is Dictionary<string, object> r
                            && r.TryGetValue("uid", out var uid) && uid is string s && s.Length > 0 && !uids.Contains(s))
                            uids.Add(s);
            return uids;
        }
    }

    /// <summary>
    /// A "NLT" column (no later than) holds clock times in US Eastern time. In a running checklist each is the first
    /// such time from six hours before the checklist was started, so an operation that runs past midnight stays in order.
    /// </summary>
    public static class ExTimes
    {
        static readonly TimeZoneInfo Zone = FindZone();
        static TimeZoneInfo FindZone()
        {
            foreach (var id in new[] { "Eastern Standard Time", "America/New_York" })
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (Exception) { }
            return null;   // no such zone on this computer: nothing is marked late by the clock
        }

        static DateTime? ToUtc(DateTime local)
        {
            // The hour that the spring change skips does not exist: the one after it is meant.
            if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
        }

        public static DateTime? Due(string clock, DateTime startUtc)
        {
            if (Zone == null || !DateTime.TryParseExact((clock ?? "").Trim(), new[] { "H:mm", "HH:mm", "HHmm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
            var earliest = startUtc.AddHours(-6);
            var day = TimeZoneInfo.ConvertTimeFromUtc(earliest, Zone).Date;
            var due = ToUtc(DateTime.SpecifyKind(day + t.TimeOfDay, DateTimeKind.Unspecified));
            if (due < earliest) due = ToUtc(DateTime.SpecifyKind(day.AddDays(1) + t.TimeOfDay, DateTimeKind.Unspecified));
            return due;
        }

        /// <summary>A moment as Eastern clock time, or null where the computer doesn't know the zone.</summary>
        public static string Clock(DateTime utc) => Zone == null ? null : TimeZoneInfo.ConvertTimeFromUtc(utc, Zone).ToString("HH:mm", CultureInfo.InvariantCulture);

        public static bool Uses(ExChecklist c) => c.Columns.Any(x => x.Name.IndexOf("NLT", StringComparison.OrdinalIgnoreCase) >= 0);

        public static void Apply(ExChecklist c)
        {
            int column = c.Columns.FindIndex(x => x.Name.IndexOf("NLT", StringComparison.OrdinalIgnoreCase) >= 0);
            if (column < 0 || !DateTime.TryParse(c.StartTime, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var start)) return;
            foreach (var task in c.Tasks)
                if (!task.IsHeading && column < task.Values.Count) task.Nlt = Due(task.Values[column], start);
        }
    }

    /// <summary>The TAK Server's ExCheck API, as far as the checklist pages use it. Calls block: not for the window's thread.</summary>
    public interface IExCheckServer
    {
        List<ExChecklist> ExCheckActive();
        ExChecklist ExCheckGet(string checklist);
        ExTask ExCheckTask(string checklist, string task);
        void ExCheckSave(string checklist, ExTask task);
        List<ExChecklist> ExCheckTemplates();
        ExChecklist ExCheckStart(string template, string name, string description, string callsign);
        void ExCheckStop(string checklist);
        void ExCheckUpload(string csv, string name, string description, string callsign);
        void ExCheckDeleteTemplate(string template);
    }

    public partial class TakServerLink : IExCheckServer
    {
        /// <summary>Templates don't change once made (only deleted), so each is read once per account.</summary>
        readonly Dictionary<string, ExChecklist> _exTemplates = new Dictionary<string, ExChecklist>();

        string ExCall(string method, string path, byte[] body = null, string contentType = null)
        {
            var p = Profile;
            if (!Connected || p == null) throw new IOException("Not connected to the TAK Server.");
            return MartiBytes(method, $"https://{p.Host}:{p.MissionPort}/Marti/api/{path}", body, contentType);
        }

        static string E(string s) => Uri.EscapeDataString(s ?? "");
        string Me => "clientUid=" + E(_registeredUid ?? ClientUid());

        public List<ExChecklist> ExCheckActive() => ExChecklist.ParseList(ExCall("GET", "excheck/checklist/active?" + Me));

        public ExChecklist ExCheckGet(string checklist) => ExChecklist.Parse(ExCall("GET", $"excheck/checklist/{E(checklist)}?{Me}"));

        public ExTask ExCheckTask(string checklist, string task) => ExTask.Parse(ExCall("GET", $"excheck/checklist/{E(checklist)}/task/{E(task)}?{Me}"));

        public void ExCheckSave(string checklist, ExTask task) =>
            ExCall("PUT", $"excheck/checklist/{E(checklist)}/task/{E(task.Uid)}?{Me}", Encoding.UTF8.GetBytes(task.ToXml()), "application/xml");

        /// <summary>
        /// The templates this account can read. The server's list holds every side's, but it gives a template only to
        /// the groups it was made in, so those it refuses are left out.
        /// </summary>
        public List<ExChecklist> ExCheckTemplates()
        {
            string account = Profile?.Key;
            var list = new List<ExChecklist>();
            foreach (var uid in ExChecklist.TemplateUids(ExCall("GET", "missions/exchecktemplates")))
            {
                ExChecklist t;
                lock (_exTemplates) _exTemplates.TryGetValue(account + "|" + uid, out t);
                if (t == null)
                {
                    try { t = ExChecklist.Parse(ExCall("GET", $"excheck/template/{E(uid)}?{Me}")); }
                    catch (IOException) when (Connected) { continue; }
                    catch (System.Xml.XmlException) { continue; }
                    catch (FormatException) { continue; }
                    t.Uid = uid;
                    lock (_exTemplates) _exTemplates[account + "|" + uid] = t;
                }
                list.Add(t);
            }
            return list.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public ExChecklist ExCheckStart(string template, string name, string description, string callsign) =>
            ExChecklist.Parse(ExCall("POST", $"excheck/{E(template)}/start?{Me}&callsign={E(callsign)}&name={E(name)}&description={E(description)}&startTime={E(ExChecklist.Time(DateTime.UtcNow))}",
                new byte[0], "application/xml"));

        public void ExCheckStop(string checklist) => ExCall("POST", $"excheck/{E(checklist)}/stop?{Me}", new byte[0], "application/xml");

        public void ExCheckUpload(string csv, string name, string description, string callsign) =>
            ExCall("POST", $"excheck/template?{Me}&callsign={E(callsign)}&name={E(name)}&description={E(description)}", Encoding.UTF8.GetBytes(csv), "text/csv");

        public void ExCheckDeleteTemplate(string template) => ExCall("DELETE", $"excheck/template/{E(template)}?{Me}");
    }

    /// <summary>Checklist templates as CSV, the form the TAK Server's template upload reads.</summary>
    public static class ExCsv
    {
        /// <summary>
        /// Takes a plain list (one task per line; a line ending in ":" is a heading) or a CSV already in the server's
        /// form (row 2 starts each column with "type="), and returns the server's form. Throws FormatException with a
        /// message for the user.
        /// </summary>
        public static string ToServer(string text, bool spreadsheet = false)
        {
            var lines = (text ?? "").TrimStart('\uFEFF').Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
            if (lines.Count == 0) throw new FormatException("The file is empty.");
            if (lines.Count > 1 && lines[1].Split(',').Skip(1).Any(c => c.TrimStart().StartsWith("type=", StringComparison.OrdinalIgnoreCase)))
            {
                if (lines.Count < 3) throw new FormatException("The file has no tasks under its two header rows.");
                return string.Join("\n", lines) + "\n";
            }
            var table = Table(text, spreadsheet);
            if (table != null) return table;
            var sb = new StringBuilder(",Task\n,type=ShortString|width=300|bgcolor=#FFFFFF|textcolor=#000000|editable=false\n");
            int tasks = 0;
            foreach (var line in lines)
            {
                string t = line.Trim();
                bool heading = t.EndsWith(":", StringComparison.Ordinal);
                if (heading) t = t.TrimEnd(':').Trim(); else tasks++;
                sb.Append(heading ? "break=true|bgcolor=#2C3E50," : ",").Append(Cell(t)).Append('\n');
            }
            if (tasks == 0) throw new FormatException("The file has no tasks.");
            return sb.ToString();
        }

        /// <summary>The server splits rows on commas outside quotes and keeps the quotes, so a comma goes as a
        /// semicolon (not a look-alike character: a server running without a UTF-8 locale loses those).</summary>
        static string Cell(string s) => ExChecklist.Clean(s).Replace('\n', ' ').Replace('\t', ' ').Trim().Replace("\"", "'").Replace(',', ';');

        /// <summary>
        /// A spreadsheet whose first row names the columns, in the server's form; null when the text is not one. It is
        /// one when it came as a CSV or names a "Condition" column, and has at least two columns.
        /// </summary>
        static string Table(string text, bool spreadsheet)
        {
            text = (text ?? "").TrimStart('\uFEFF', '\r', '\n');
            string first = text.Split('\n')[0];
            char split = first.Contains('\t') ? '\t' : first.Contains(',') ? ',' : ';';
            var rows = Rows(text, split).Where(r => r.Any(c => c.Trim().Length > 0)).ToList();
            if (rows.Count == 0) return null;
            var names = rows[0].Select(c => Cell(c)).ToList();
            if (!spreadsheet && !names.Any(n => n.Equals("condition", StringComparison.OrdinalIgnoreCase))) return null;
            int width = rows.Max(r => r.Count);
            while (names.Count < width) names.Add("");
            // Columns with no name and nothing in them are left over from the spreadsheet.
            var keep = Enumerable.Range(0, width).Where(i => rows.Any(r => i < r.Count && r[i].Trim().Length > 0)
                || (i > 0 && names[i - 1].Equals("condition", StringComparison.OrdinalIgnoreCase))).ToList();
            if (keep.Count < 2) return null;
            if (rows.Count < 2) throw new FormatException("The file has column names but no rows under them.");
            // "Condition" over two columns (a merged cell): the code word, then the condition itself.
            for (int i = 1; i < width; i++)
                if (names[i].Length == 0 && names[i - 1].Equals("condition", StringComparison.OrdinalIgnoreCase))
                { names[i] = names[i - 1]; names[i - 1] = "Code word"; }
            var sb = new StringBuilder();
            foreach (var i in keep) sb.Append(',').Append(names[i].Length > 0 ? names[i] : "Column " + (i + 1));
            sb.Append('\n');
            foreach (var i in keep) sb.Append(",type=ShortString|width=").Append(names[i].Equals("condition", StringComparison.OrdinalIgnoreCase) ? 300 : 100).Append("|bgcolor=#FFFFFF|textcolor=#000000|editable=false");
            sb.Append('\n');
            foreach (var row in rows.Skip(1))
            {
                var cells = keep.Select(i => i < row.Count ? Cell(row[i]) : "").ToList();
                bool heading = cells[0].EndsWith(":", StringComparison.Ordinal) && cells.Skip(1).All(c => c.Length == 0);
                if (heading) cells[0] = cells[0].TrimEnd(':').Trim();
                sb.Append(heading ? "break=true|bgcolor=#2C3E50," : ",").Append(string.Join(",", cells)).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>CSV rows: a quoted cell may hold the separator, quotes (doubled) and line breaks.</summary>
        static List<List<string>> Rows(string text, char split)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c != '"') cell.Append(c == '\r' ? ' ' : c);
                    else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == split) { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>(); }
                else if (c != '\r') cell.Append(c);
            }
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
            return rows;
        }
    }
}
