using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>A task row: tap the box to tick it off or reopen it, tap the words to open it.</summary>
    public class ExTaskItem : PanelItem
    {
        public string Text = "", Sub = "";
        public bool Done, Late;
        public Action Tick, Open;
        public RectangleF Box { get; protected set; }

        protected static float BoxColumn(SidePanel p) => p.S(36);

        public override float Measure(Graphics g, SidePanel p, float width)
        {
            float w = width - BoxColumn(p) - p.S(6);
            using (var f = F(p, 13)) using (var fs = F(p, 11.5f))
                return Math.Max(p.S(40), g.MeasureString(Text, f, (int)w).Height + (Sub.Length > 0 ? g.MeasureString(Sub, fs, (int)w).Height : 0) + p.S(8));
        }

        public override void Draw(Graphics g, SidePanel p)
        {
            using (var path = SidePanel.RoundRect(Rect, p.S(4)))
            using (var bg = new SolidBrush(SidePanel.TileBg)) g.FillPath(bg, path);
            float bs = p.S(22);
            Box = new RectangleF(Rect.X + p.S(7), Rect.Y + (Rect.Height - bs) / 2, bs, bs);
            using (var b = new SolidBrush(Done ? SidePanel.AccentBg : Color.FromArgb(14, 16, 18))) g.FillRectangle(b, Box);
            using (var pen = new Pen(Done ? SidePanel.Accent : Late ? Color.FromArgb(255, 90, 90) : SidePanel.Border, p.S(1.5f))) g.DrawRectangle(pen, Box.X, Box.Y, Box.Width, Box.Height);
            if (Done)
                using (var pen = new Pen(Color.White, p.S(2.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(pen, new[] { new PointF(Box.X + bs * 0.22f, Box.Y + bs * 0.52f), new PointF(Box.X + bs * 0.42f, Box.Y + bs * 0.74f), new PointF(Box.X + bs * 0.8f, Box.Y + bs * 0.28f) });
            float x = Rect.X + BoxColumn(p), w = Rect.Width - BoxColumn(p) - p.S(6);
            using (var f = F(p, 13)) using (var fs = F(p, 11.5f))
            using (var tb = new SolidBrush(Done ? Color.Silver : Color.White))
            using (var sb = new SolidBrush(Late ? Color.FromArgb(255, 120, 120) : Color.Gray))
            {
                float th = g.MeasureString(Text, f, (int)w).Height, sh = Sub.Length > 0 ? g.MeasureString(Sub, fs, (int)w).Height : 0;
                float y = Rect.Y + (Rect.Height - th - sh) / 2;
                g.DrawString(Text, f, tb, new RectangleF(x, y, w, th + 1));
                if (sh > 0) g.DrawString(Sub, fs, sb, new RectangleF(x, y + th, w, sh + 1));
            }
        }

        public override Action Click(Point pt, SidePanel p) => pt.X < Rect.X + BoxColumn(p) ? Tick ?? Open : Open;
    }

    /// <summary>
    /// ExCheck: the checklists on the TAK Server, shared with everyone on it who is in the same groups (ATAK's ExCheck
    /// plugin, WinTAK, CloudTAK). The server keeps them; TABTAK reads them while the page is open and writes one task at
    /// a time. A Zeus account only reads: what it started or ticked would go into every side's groups.
    /// </summary>
    public partial class MainForm
    {
        /// <summary>Seconds between two looks at the server while a checklist page is open.</summary>
        const double ExEvery = 10;

        IExCheckServer _exStandIn;       // the feature checks' stand-in for the server
        string _exStandInRole = "west";

        List<ExChecklist> _exList, _exTemplates;
        readonly Dictionary<string, ExChecklist> _exOpen = new Dictionary<string, ExChecklist>();
        readonly Dictionary<string, float> _exScroll = new Dictionary<string, float>();
        readonly Dictionary<string, string> _exDraft = new Dictionary<string, string>();
        readonly HashSet<string> _exSaving = new HashSet<string>();
        string _exAccount, _exError;
        DateTime _exAsked;
        bool _exBusy;
        int _exVersion;
        string _exArmed;                 // the delete button that has been tapped once

        IExCheckServer ExServer => _exStandIn ?? (IExCheckServer)_tak;
        bool ExReady => _exStandIn != null || (_settings.TakServer && _tak.Connected);
        bool ExReadOnly => (_exStandIn != null ? _exStandInRole : _tak.Profile?.Role) == "zeus";

        static bool IsExCheckPage(string page) => page != null && page.StartsWith("excheck", StringComparison.Ordinal);

        /// <summary>Nothing read with one account is ever shown to the next: its side may be another.</summary>
        void ExCheckAccount()
        {
            string account = _exStandIn != null ? "stand-in " + _exStandInRole : _tak.Profile?.Key ?? "";
            if (account == _exAccount) return;
            _exAccount = account;
            _exList = null; _exTemplates = null; _exOpen.Clear(); _exScroll.Clear(); _exDraft.Clear(); _exSaving.Clear();
            _exError = null; _exBusy = false; _exAsked = DateTime.MinValue; _exVersion++;
        }

        /// <summary>Runs one call to the server off the window's thread; what it returns is applied back on it.</summary>
        void ExRun(Func<IExCheckServer, Action> call, Action failed = null)
        {
            var server = ExServer;
            string account = _exAccount;
            new Thread(() =>
            {
                Action apply = null;
                string error = null;
                try { apply = call(server); }
                catch (Exception ex) { error = ex.Message; AppLog.Info("ExCheck: " + error); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (account != _exAccount) return;   // another account by now
                        if (error == null) apply?.Invoke();
                        else { _exError = error; failed?.Invoke(); }
                        _exVersion++;
                        if (IsExCheckPage(_page) && Side.Focused == null) ShowPageNow(_page);
                    }));
                }
                catch (InvalidOperationException) { }   // the window has closed
            }) { IsBackground = true, Name = "excheck" }.Start();
        }

        /// <summary>Reads what the page shows, again.</summary>
        void ExLoad(string page)
        {
            ExCheckAccount();
            if (!ExReady || _exBusy) return;
            _exBusy = true; _exAsked = DateTime.UtcNow;
            string open = page.StartsWith("excheck-cl:", StringComparison.Ordinal) ? page.Substring(11)
                : page.StartsWith("excheck-task:", StringComparison.Ordinal) ? page.Substring(13).Split('|')[0] : null;
            bool templates = page == "excheck-templates" || page.StartsWith("excheck-tpl:", StringComparison.Ordinal);
            ExRun(server =>
            {
                if (open != null)
                {
                    var list = server.ExCheckGet(open);
                    return () => { _exBusy = false; _exError = null; if (!_exSaving.Any(k => k.StartsWith(open + "|", StringComparison.Ordinal))) _exOpen[open] = list; };
                }
                if (templates)
                {
                    var t = server.ExCheckTemplates();
                    return () => { _exBusy = false; _exError = null; _exTemplates = t; };
                }
                var running = server.ExCheckActive();
                var full = new Dictionary<string, ExChecklist>();
                foreach (var c in running.Take(30))   // for the progress under each name
                    try { full[c.Uid] = server.ExCheckGet(c.Uid); }
                    catch (IOException) { }
                return () => { _exBusy = false; _exError = null; _exList = running; foreach (var pair in full) _exOpen[pair.Key] = pair.Value; };
            }, () => _exBusy = false);
        }

        void ExOpen(string page)
        {
            _exAsked = DateTime.MinValue; _exBusy = false; _exError = null; _exArmed = null;
            ShowPage(page);
        }

        void BuildExCheckPage(string page)
        {
            ExCheckAccount();
            if ((DateTime.UtcNow - _exAsked).TotalSeconds >= ExEvery) ExLoad(page);
            Side.Title = "Checklists";
            Side.Half = true;   // the map keeps the left half
            if (!ExReady)
                Side.Text("Checklists are kept on the TAK Server. Connect to one to use them.", Color.Orange);
            if (ExReady && _exError != null) Side.Text(_exError, Color.Orange, 12);

            if (page == "excheck") ExListPage();
            else if (page == "excheck-templates") ExTemplatesPage();
            else if (page.StartsWith("excheck-tpl:", StringComparison.Ordinal)) ExTemplatePage(page.Substring(12));
            else if (page.StartsWith("excheck-cl:", StringComparison.Ordinal)) ExChecklistPage(page.Substring(11));
            else if (page.StartsWith("excheck-task:", StringComparison.Ordinal))
            {
                var parts = page.Substring(13).Split('|');
                ExTaskPage(parts[0], parts[1]);
            }

            int shown = _exVersion;
            _refreshPage = () =>
            {
                ExCheckAccount();
                if ((DateTime.UtcNow - _exAsked).TotalSeconds >= ExEvery) ExLoad(page);
                if (_exVersion != shown && Side.Focused == null) ShowPageNow(page);
            };
        }

        static string ExProgress(ExChecklist c)
        {
            int late = c.Overdue(DateTime.UtcNow);
            return $"{c.DoneCount} of {c.Total} done" + (late > 0 ? $", {late} late" : "");
        }

        void ExListPage()
        {
            if (_exList == null) { if (ExReady && _exError == null) Side.Text("Reading the checklists…", Color.Gray); }
            else if (_exList.Count == 0) Side.Text("No checklist is running.");
            foreach (var c in _exList ?? new List<ExChecklist>())
            {
                string uid = c.Uid;
                Side.Button(c.Title, () => ExOpen("excheck-cl:" + uid), true);
                _exOpen.TryGetValue(uid, out var full);
                Side.Text((full != null ? ExProgress(full) : "") + (c.Creator.Length > 0 ? (full != null ? " · " : "") + "started by " + c.Creator : ""), Color.Gray, 12);
            }
            if (!ExReady) return;
            if (ExReadOnly) Side.Text("A Zeus account only reads checklists: what it started or ticked would reach every side.", Color.Gray, 12);
            Side.Button(ExReadOnly ? "Templates…" : "Start a checklist…", () => ExOpen("excheck-templates"));
        }

        void ExTemplatesPage()
        {
            Side.Title = "Checklist templates";
            if (_exTemplates == null) { if (ExReady && _exError == null) Side.Text("Reading the templates…", Color.Gray); }
            else if (_exTemplates.Count == 0) Side.Text("The server has no templates for your groups. Add one from a file below, or make one with ATAK's ExCheck plugin.");
            foreach (var t in _exTemplates ?? new List<ExChecklist>())
            {
                string uid = t.Uid;
                Side.Button(t.Title, () => { _exDraft.Remove("start"); ExOpen("excheck-tpl:" + uid); });
            }
            if (ExReady && !ExReadOnly)
            {
                Side.Button("Add a template from a file…", ExAddTemplate);
                Side.Text("A spreadsheet saved as CSV, its first row naming the columns (such as Condition, Time (L) NLT, HH, Originator, Net), or a text file with one task on each line. Everyone in your groups can use it.", Color.Gray, 12);
            }
            Side.Button("◀ Checklists", () => ExOpen("excheck"));
        }

        void ExTemplatePage(string uid)
        {
            var t = _exTemplates?.FirstOrDefault(x => x.Uid == uid);
            if (t == null)
            {
                Side.Text(_exTemplates == null ? "Reading the template…" : "That template is gone.", Color.Gray);
                Side.Button("◀ Templates", () => ExOpen("excheck-templates"));
                return;
            }
            Side.Title = t.Title;
            if (t.Description.Length > 0) Side.Text(t.Description);
            if (ExReady && !ExReadOnly)
            {
                Side.Text("Name of the checklist", Color.Silver, 12);
                var name = Side.Add(new FieldItem { Value = _exDraft.TryGetValue("start", out var d) ? d : t.Title, FreeText = true, MaxLength = 80 });
                name.Changed = () => _exDraft["start"] = name.Value;
                Side.Button("Start checklist", () => ExStart(uid, name.Value.Trim().Length > 0 ? name.Value.Trim() : t.Title, t.Description), true);
            }
            Side.Heading("Tasks");
            var table = ExTable.For(t, tick: false);
            if (table != null) { Side.Wide = ExTable.PanelWidth; Side.Add(new ExHeaderItem { Table = table }); }
            foreach (var task in t.Tasks)
                if (table != null)
                    Side.Add(task.IsHeading ? new ExBandItem { Text = task.HeadingText } : (PanelItem)new ExRowItem { Table = table, Cells = task.Values, Text = task.Title });
                else if (task.IsHeading) Side.Text(task.HeadingText, Color.White);
                else Side.Text("• " + task.Title, Color.Silver, 12);
            if (ExReady && !ExReadOnly)
            {
                string key = "tpl " + uid;
                Side.Button(_exArmed == key ? "Tap again to delete it for everyone" : "Delete template…", () =>
                {
                    if (_exArmed != key) { _exArmed = key; ShowPage("excheck-tpl:" + uid); return; }
                    ExRun(server => { server.ExCheckDeleteTemplate(uid); return () => { _exTemplates = null; ExOpen("excheck-templates"); }; });
                });
            }
            Side.Button("◀ Templates", () => ExOpen("excheck-templates"));
        }

        void ExChecklistPage(string uid)
        {
            if (!_exOpen.TryGetValue(uid, out var c))
            {
                if (ExReady && _exError == null) Side.Text("Reading the checklist…", Color.Gray);
                Side.Button("◀ Checklists", () => ExOpen("excheck"));
                return;
            }
            Side.Title = c.Title;
            if (c.Description.Length > 0) Side.Text(c.Description, Color.Silver, 12);
            Side.Text(ExProgress(c), Color.White);
            var now = DateTime.UtcNow;
            var table = ExTable.For(c, tick: true);
            if (table != null) { Side.Wide = ExTable.PanelWidth; Side.Add(new ExHeaderItem { Table = table }); }
            foreach (var task in c.Tasks)
            {
                if (task.IsHeading) { if (table != null) Side.Add(new ExBandItem { Text = task.HeadingText }); else Side.Heading(task.HeadingText); continue; }
                var t = task;
                bool saving = _exSaving.Contains(uid + "|" + t.Uid);
                var row = table != null ? new ExRowItem { Table = table, Cells = t.Values } : new ExTaskItem();
                Side.Add(row);
                row.Text = t.Title; row.Done = t.Done; row.Late = t.Overdue(now) || t.Status == ExTask.CompleteLate;
                row.Sub = saving ? "Saving…" : ExTaskNote(t, now, ExTimes.Uses(c));
                row.Tick = ExReadOnly || !ExReady ? (Action)null : () => ExSave(uid, t, x => x.Done ? x.Reopened() : x.Completed(MyName, DateTime.UtcNow));
                row.Open = () =>
                    {
                        _exScroll[uid] = Side.Scroll;
                        foreach (var k in _exDraft.Keys.Where(k => k.StartsWith(t.Uid + "|", StringComparison.Ordinal)).ToList()) _exDraft.Remove(k);
                        ExOpen("excheck-task:" + uid + "|" + t.Uid);
                };
            }
            if (ExReady && !ExReadOnly)
            {
                string key = "cl " + uid;
                Side.Button(_exArmed == key ? "Tap again to end it for everyone" : "End this checklist…", () =>
                {
                    if (_exArmed != key) { _exArmed = key; _exScroll[uid] = Side.Scroll; ShowPageNow("excheck-cl:" + uid); Side.ToEnd(); return; }
                    ExRun(server => { server.ExCheckStop(uid); return () => { _exList = null; _exOpen.Remove(uid); ExOpen("excheck"); }; });
                });
                if (_exArmed == key) Side.Text("The server deletes the checklist and its ticks. It keeps no copy.", Color.Orange, 12);
            }
            Side.Button("◀ Checklists", () => ExOpen("excheck"));
            if (_exScroll.TryGetValue(uid, out float scroll)) { Side.Scroll = scroll; _exScroll.Remove(uid); }
        }

        static string ExTime(string dtg, bool eastern = false) => !DateTime.TryParse(dtg, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? dtg
            : eastern && ExTimes.Clock(t) is string clock ? clock + " ET" : t.ToString("HH:mm'Z'", CultureInfo.InvariantCulture);

        static string ExTaskNote(ExTask t, DateTime now, bool eastern = false)
        {
            var parts = new List<string>();
            if (t.Done) parts.Add("Done" + (t.CompleteDTG.Length > 0 ? " " + ExTime(t.CompleteDTG, eastern) : "") + (t.CompleteBy.Length > 0 ? " by " + t.CompleteBy : "") + (t.Status == ExTask.CompleteLate ? " (late)" : ""));
            else
            {
                if (t.DueDTG.Length > 0) parts.Add("Due " + ExTime(t.DueDTG));
                if (t.Overdue(now)) parts.Add("Late");
            }
            if (t.Notes.Trim().Length > 0) parts.Add(t.Notes.Trim().Replace('\n', ' '));
            return string.Join(" · ", parts);
        }

        void ExTaskPage(string uid, string taskUid)
        {
            ExChecklist c = _exOpen.TryGetValue(uid, out var found) ? found : null;
            var t = c?.Tasks.FirstOrDefault(x => x.Uid == taskUid);
            if (t == null)
            {
                Side.Text("That task is gone.", Color.Gray);
                Side.Button("◀ Checklist", () => ExOpen("excheck-cl:" + uid));
                return;
            }
            Side.Title = "Task";
            bool canWrite = ExReady && !ExReadOnly, saving = _exSaving.Contains(uid + "|" + taskUid);
            Side.Text(t.Title, Color.White, 15);
            Side.Text(saving ? "Saving…" : t.Done ? ExTaskNote(t.WithNotes(null), DateTime.UtcNow, ExTimes.Uses(c)) : t.Overdue(DateTime.UtcNow) ? "Late" : "Not done", t.Overdue(DateTime.UtcNow) ? Color.FromArgb(255, 120, 120) : Color.Silver, 12);

            var values = t.Values;
            var fields = new Dictionary<int, FieldItem>();
            for (int i = 0; i < values.Count && i < c.Columns.Count; i++)
            {
                var col = c.Columns[i];
                if (values[i].Trim() == t.Title && !col.Editable) continue;
                int index = i;
                string draft = taskUid + "|" + i;
                if (col.Editable && canWrite)
                {
                    Side.Text(col.Name, Color.Silver, 12);
                    if (col.Type == "List" && col.Items.Count > 0)
                        foreach (var item in col.Items)
                        {
                            string choice = item;
                            Side.Button((values[i] == choice ? "● " : "○ ") + choice, () => ExSave(uid, t, x => x.WithValue(index, choice)));
                        }
                    else
                    {
                        var f = Side.Add(new FieldItem { Value = _exDraft.TryGetValue(draft, out var d) ? d : values[i].Trim(), FreeText = true });
                        f.Changed = () => _exDraft[draft] = f.Value;
                        fields[i] = f;
                    }
                }
                else if (values[i].Trim().Length > 0) Side.Text(col.Name + ": " + values[i].Trim());
            }

            if (canWrite)
            {
                Side.Text("Notes", Color.Silver, 12);
                var notes = Side.Add(new FieldItem { Value = _exDraft.TryGetValue(taskUid + "|notes", out var d) ? d : t.Notes, FreeText = true });
                notes.Changed = () => _exDraft[taskUid + "|notes"] = notes.Value;
                Side.Button("Save", () => ExSave(uid, t, x =>
                {
                    foreach (var pair in fields) if (pair.Value.Value != x.Values[pair.Key].Trim()) x = x.WithValue(pair.Key, pair.Value.Value);
                    return notes.Value != x.Notes ? x.WithNotes(notes.Value) : x;
                }));
                Side.Button(t.Done ? "Mark not done" : "Mark done", () => ExSave(uid, t, x => x.Done ? x.Reopened() : x.Completed(MyName, DateTime.UtcNow)), true);
            }
            else if (t.Notes.Length > 0) Side.Text("Notes: " + t.Notes);
            Side.Button("◀ Checklist", () => ExOpen("excheck-cl:" + uid));
        }

        /// <summary>
        /// Writes one task. The server keeps whatever is sent last, so it is read first: when someone else has changed it
        /// since it was shown, nothing is written and their version is shown.
        /// </summary>
        void ExSave(string checklist, ExTask shown, Func<ExTask, ExTask> change)
        {
            string key = checklist + "|" + shown.Uid;
            if (!ExReady || ExReadOnly || !_exOpen.TryGetValue(checklist, out var c) || !_exSaving.Add(key)) return;
            _exError = null;
            void Put(ExTask task)
            {
                if (!_exOpen.TryGetValue(checklist, out var list)) return;
                int i = list.Tasks.FindIndex(x => x.Uid == task.Uid);
                if (i >= 0) { task.Nlt = task.Nlt ?? list.Tasks[i].Nlt; list.Tasks[i] = task; }
            }
            var wanted = change(shown);
            Put(wanted);
            ShowPage(_page);
            ExRun(server =>
            {
                var fresh = server.ExCheckTask(checklist, shown.Uid);
                if (!fresh.SameAs(shown))
                    return () => { _exSaving.Remove(key); Put(fresh); Toast("Someone else changed that task. Yours was not saved: check it and try again.", "Checklist: task changed by someone else."); };
                try { server.ExCheckSave(checklist, wanted); }
                catch (IOException)
                {
                    // The server can answer with an error after it has saved (seen with a checklist linked to a Data Sync).
                    var after = server.ExCheckTask(checklist, shown.Uid);
                    if (!after.SameAs(wanted)) throw;
                }
                return () =>
                {
                    _exSaving.Remove(key); Put(wanted); CountUse("checklists");
                    foreach (var k in _exDraft.Keys.Where(k => k.StartsWith(shown.Uid + "|", StringComparison.Ordinal)).ToList()) _exDraft.Remove(k);
                };
            }, () => { _exSaving.Remove(key); Put(shown); Toast("Not saved: " + _exError, "Checklist: not saved."); });
        }

        void ExStart(string template, string name, string description)
        {
            if (!ExReady || ExReadOnly || !_exSaving.Add("start")) return;
            string me = MyName;
            ExRun(server =>
            {
                var c = server.ExCheckStart(template, name, description, me);
                return () => { _exSaving.Remove("start"); _exDraft.Remove("start"); _exOpen[c.Uid] = c; _exList = null; ExOpen("excheck-cl:" + c.Uid); };
            }, () => _exSaving.Remove("start"));
        }

        void ExAddTemplate()
        {
            using (var dlg = new OpenFileDialog { Title = "Add a checklist template", Filter = "Checklists (CSV or text)|*.csv;*.tsv;*.txt|All files|*.*" })
                if (dlg.ShowDialog(this) == DialogResult.OK) ExAddTemplate(dlg.FileName);
        }

        void ExAddTemplate(string file)
        {
            if (!ExReady || ExReadOnly) return;
            string csv, name = Path.GetFileNameWithoutExtension(file), me = MyName;
            try
            {
                if (new FileInfo(file).Length > 1 << 20) throw new FormatException("The file is too large for a checklist.");
                string ext = Path.GetExtension(file).ToLowerInvariant();
                csv = ExCsv.ToServer(File.ReadAllText(file), ext == ".csv" || ext == ".tsv");
            }
            catch (Exception ex) { Toast("Not added: " + ex.Message, "Checklist template not added."); return; }
            ExRun(server =>
            {
                server.ExCheckUpload(csv, name, "", me);
                return () => { _exTemplates = null; Toast("Template added: " + name, "Checklist template added."); ExOpen("excheck-templates"); };
            }, () => Toast("Not added: " + _exError, "Checklist template not added."));
        }
    }
}
