using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>ExCheck checklists: the pages, against a stand-in for the TAK Server.</summary>
static partial class Program
{
    class ExStandIn : IExCheckServer
    {
        readonly object _gate = new object();
        readonly Dictionary<string, string> _lists = new Dictionary<string, string>(), _templates = new Dictionary<string, string>();
        public bool Refuse;
        public int Saves;
        public DateTime StartAt = DateTime.UtcNow;

        static string Xml(string uid, string name, string template, string tasks) =>
            $"<checklist><checklistDetails><uid>{uid}</uid><name>{name}</name><templateName>{template}</templateName><creatorCallsign>VIPER</creatorCallsign></checklistDetails>"
            + "<checklistColumns><checklistColumn><columnName>Task</columnName><columnType>ShortString</columnType></checklistColumn></checklistColumns>"
            + $"<checklistTasks>{tasks}</checklistTasks></checklist>";

        static string TaskXml(int n, string uid, string text, bool heading = false) =>
            $"<checklistTask><lineBreak>{(heading ? "true" : "false")}</lineBreak><number>{n}</number><uid>{uid}</uid><value>{text}</value></checklistTask>";

        public ExStandIn()
        {
            _templates["tpl"] = Xml("tpl", "", "Before moving", TaskXml(0, "h", "Vehicles", true) + TaskXml(1, "a", "Radios checked on both nets") + TaskXml(2, "b", "Fuel and ammunition counted"));
        }

        public ExChecklist Running(string uid) { lock (_gate) return _lists.ContainsKey(uid) ? ExChecklist.Parse(_lists[uid]) : null; }
        public void Change(string list, ExTask task)
        {
            lock (_gate)
            {
                var c = System.Xml.Linq.XElement.Parse(_lists[list]);
                c.Element("checklistTasks").Elements("checklistTask").First(t => (string)t.Element("uid") == task.Uid).ReplaceWith(task.Xml);
                _lists[list] = c.ToString();
            }
        }

        public List<ExChecklist> ExCheckActive() { lock (_gate) return _lists.Values.Select(ExChecklist.Parse).ToList(); }
        public ExChecklist ExCheckGet(string checklist) => Running(checklist) ?? throw new IOException("GET failed (404 )");
        public ExTask ExCheckTask(string checklist, string task) => ExCheckGet(checklist).Tasks.First(t => t.Uid == task);
        public void ExCheckSave(string checklist, ExTask task) { if (Refuse) throw new IOException("PUT failed (403 )"); Saves++; Change(checklist, task); }
        public List<ExChecklist> ExCheckTemplates() { lock (_gate) return _templates.Select(p => { var t = ExChecklist.Parse(p.Value); t.Uid = p.Key; return t; }).ToList(); }
        public ExChecklist ExCheckStart(string template, string name, string description, string callsign)
        {
            lock (_gate)
            {
                var c = System.Xml.Linq.XElement.Parse(_templates[template]);
                string uid = "run" + _lists.Count;
                c.Element("checklistDetails").Element("uid").Value = uid;
                c.Element("checklistDetails").Element("name").Value = name;
                c.Element("checklistDetails").Add(new System.Xml.Linq.XElement("startTime", ExChecklist.Time(StartAt)));
                _lists[uid] = c.ToString();
                return ExChecklist.Parse(_lists[uid]);
            }
        }
        public void ExCheckStop(string checklist) { lock (_gate) _lists.Remove(checklist); }
        /// <summary>As the server reads it: a row of column names, a row of their types, then the tasks.</summary>
        public void ExCheckUpload(string csv, string name, string description, string callsign)
        {
            var rows = csv.Split('\n').Where(r => r.Length > 0).Select(r => r.Split(',')).ToList();
            var columns = string.Concat(rows[0].Skip(1).Select(c => $"<checklistColumn><columnName>{c}</columnName><columnType>ShortString</columnType></checklistColumn>"));
            var tasks = string.Concat(rows.Skip(2).Select((r, i) =>
                $"<checklistTask><lineBreak>{(r[0].StartsWith("break=") ? "true" : "false")}</lineBreak><number>{i}</number><uid>u{i}</uid>"
                + string.Concat(r.Skip(1).Select(v => new System.Xml.Linq.XElement("value", v).ToString())) + "</checklistTask>"));
            lock (_gate) _templates["up" + _templates.Count] = $"<checklist><checklistDetails><uid></uid><name></name><templateName>{name}</templateName></checklistDetails><checklistColumns>{columns}</checklistColumns><checklistTasks>{tasks}</checklistTasks></checklist>";
        }
        public void ExCheckDeleteTemplate(string template) { lock (_gate) _templates.Remove(template); }
    }

    static void ExCheckChecks()
    {
        const string area = "checklists";
        if (Map.Side.Open) { Call(Form, "ClosePanel"); Pump(200); }
        bool Says(string text) => Map.Side.Items.Any(i => i is TextItem t && t.Text.Contains(text));
        bool HasButton(string start) => Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text.StartsWith(start));
        bool Shows(Func<bool> what) => WaitFor(() => { Repaint(); return what(); }, 5000);
        ExTaskItem Row(string start) => Map.Side.Items.OfType<ExTaskItem>().First(r => r.Text.StartsWith(start));
        void TapBox(string start) { Repaint(); Tap(Row(start).Box); }
        void TapRow(string start) { Repaint(); var r = Row(start).Rect; Tap(new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2))); }

        OpenTile("Checklists"); Pump(200);
        Check(area, "without a TAK Server the page says what is needed", () => Page == "excheck" && Says("Connect to one") && !HasButton("Start a checklist"));

        var server = new ExStandIn();
        SetField(Form, "_exStandIn", server);
        try
        {
            Call(Form, "ExOpen", "excheck");
            Check(area, "no checklist running, said so", () => Shows(() => Says("No checklist is running.")) && HasButton("Start a checklist"));
            Tap(PanelButton("Start a checklist").Rect);
            Check(area, "the templates are listed", () => Shows(() => HasButton("Before moving")));
            Tap(PanelButton("Before moving").Rect);
            Check(area, "a template shows its tasks and a name to start it under", () => Shows(() => HasButton("Start checklist") && Says("Radios checked")));
            Tap(PanelButton("Start checklist").Rect);
            Check(area, "starting it opens the new checklist", () => Shows(() => Page == "excheck-cl:run0" && Map.Side.Items.OfType<ExTaskItem>().Count() == 2 && Says("0 of 2 done")));

            TapBox("Radios");
            Check(area, "a tap on the box ticks the task and saves who and when", () => Shows(() => Row("Radios").Done && Row("Radios").Sub.StartsWith("Done "))
                && server.Running("run0").Tasks.First(t => t.Uid == "a").CompleteBy.Length > 0);
            Capture("excheck-checklist").Dispose();
            Directory.CreateDirectory(Path.Combine(Out, "guide")); Shot("checklists");
            TapBox("Radios");
            Check(area, "and a second tap reopens it", () => Shows(() => !Row("Radios").Done) && server.Running("run0").Tasks.First(t => t.Uid == "a").Status == ExTask.Pending);

            // Someone else changes a task this page still shows as it was.
            server.Change("run0", server.ExCheckTask("run0", "b").Completed("OTHER", DateTime.UtcNow));
            int saves = server.Saves;
            TapBox("Fuel");
            Check(area, "a task someone else changed meanwhile is not written over, and theirs is shown", () => Shows(() => Row("Fuel").Sub.Contains("by OTHER")) && server.Saves == saves);

            server.Refuse = true;
            TapBox("Radios");
            Check(area, "a save the server refuses is undone and said", () => Shows(() => !Row("Radios").Done && Says("403")));
            server.Refuse = false;

            TapRow("Radios"); Pump(200);
            Check(area, "tapping the words opens the task", () => Page == "excheck-task:run0|a" && HasButton("Mark done"));
            TypeInto(FieldAfter("Notes"), "net 2 weak");
            Tap(PanelButton("Save").Rect);
            Check(area, "a note is saved", () => Shows(() => server.Running("run0").Tasks.First(t => t.Uid == "a").Notes == "net 2 weak"));
            Capture("excheck-task").Dispose();
            Tap(PanelButton("◀ Checklist").Rect);
            Check(area, "back on the checklist, the note is under the task", () => Shows(() => Row("Radios").Sub.Contains("net 2 weak")));

            SetField(Form, "_exStandInRole", "zeus");
            Call(Form, "ExOpen", "excheck");
            Check(area, "a Zeus account sees the list, and is told it only reads", () => Shows(() => HasButton("Before moving") && Says("only reads") && !HasButton("Start a checklist")));
            Tap(PanelButton("Before moving").Rect);
            Shows(() => Map.Side.Items.OfType<ExTaskItem>().Any());
            saves = server.Saves;
            TapBox("Fuel"); Pump(300);
            Check(area, "a Zeus account can neither tick nor end a checklist", () => server.Saves == saves && !HasButton("End this checklist"));
            SetField(Form, "_exStandInRole", "west");

            Call(Form, "ExOpen", "excheck-cl:run0");
            Shows(() => HasButton("End this checklist"));
            Tap(PanelButton("End this checklist").Rect);
            Check(area, "ending a checklist asks a second tap", () => server.Running("run0") != null && HasButton("Tap again to end it"));
            Tap(PanelButton("Tap again to end it").Rect);
            Check(area, "the second tap ends it", () => Shows(() => Page == "excheck" && Says("No checklist is running.")) && server.Running("run0") == null);

            string file = Path.Combine(Out, "Vehicle halt.txt");
            File.WriteAllText(file, "All round defence:\nSentries out\nDrivers check vehicles, all of them\n");
            Call(Form, "ExOpen", "excheck-templates");
            Shows(() => HasButton("Add a template from a file"));
            Call(Form, "ExAddTemplate", file);
            Check(area, "a text file becomes a template", () => Shows(() => HasButton("Vehicle halt")));
            Capture("excheck-templates").Dispose();
            Tap(PanelButton("Vehicle halt").Rect);
            Shows(() => HasButton("Delete template"));   // the template is read from the server first
            Tap(PanelButton("Delete template").Rect);
            Tap(PanelButton("Tap again to delete it").Rect);
            Check(area, "and can be deleted again, after two taps", () => Shows(() => Page == "excheck-templates" && HasButton("Before moving") && !HasButton("Vehicle halt")));

            // A spreadsheet with the columns of an execution table is shown as that table, in a wider panel.
            int usual = Map.SideWidth;
            string sheet = Path.Combine(Out, "Night move.csv");
            File.WriteAllText(sheet, "CONDITION,,TIME (L) NLT,HH,ORIGINATOR,NET\nAMBER,Vehicles loaded and accounted for,19:05,-00:15,A1,MAIN\n"
                + "BRONZE,\"Lead vehicle departs, lights off\",19:20,H,A2,MAIN\nCOBALT,Far side of the crossing secured,19:45,+00:25,A2,MAIN\n");
            Call(Form, "ExAddTemplate", sheet);
            Shows(() => HasButton("Night move"));
            Tap(PanelButton("Night move").Rect);
            Check(area, "a template with columns is shown as a table, with no boxes to tick", () => Shows(() => Map.Side.Items.OfType<ExRowItem>().Count() == 3) && Map.SideWidth > usual);
            // Started long enough ago that every time in the sheet has passed.
            server.StartAt = DateTime.UtcNow.AddDays(-3);
            Tap(PanelButton("Start checklist").Rect);
            Check(area, "started, the table has its column names and a row for each line", () => Shows(() => Map.Side.Items.OfType<ExHeaderItem>().Count() == 1 && Map.Side.Items.OfType<ExRowItem>().Count() == 3 && Says("0 of 3 done")));
            Check(area, "rows past their NLT time are red", () => Map.Side.Items.OfType<ExRowItem>().All(r => r.Late && !r.Done));
            TapBox("BRONZE");
            Check(area, "a tap in the box at the left of a row ticks it", () => Shows(() => Row("BRONZE").Done && Row("BRONZE").Sub.StartsWith("Done ") && Row("BRONZE").Sub.Contains(" ET") && Row("BRONZE").Sub.Contains("(late)")));
            Capture("excheck-table").Dispose(); Shot("checklists-table");
            {
                // The panel keeps to the right half, on the phone as on the tablet; docked, the table has fewer columns.
                var was = Form.ClientSize; var min = Form.MinimumSize; Form.MinimumSize = Size.Empty;
                try
                {
                    foreach (var size in new[] { new Size(1306, 536), new Size(470, 183) })
                    {
                        Form.ClientSize = size; Pump(1200); Repaint();
                        Check(area, $"at {size.Width}x{size.Height} the checklist takes the right half and no more", () => Map.SideWidth == Map.Width / 2 && Map.Side.Items.OfType<ExRowItem>().Count() == 3);
                        Capture(size.Width > 500 ? "excheck-phone" : "excheck-docked").Dispose();
                    }
                }
                finally { Form.ClientSize = was; Form.MinimumSize = min; Pump(1200); Repaint(); }
            }
            TapRow("COBALT"); Pump(200);
            Check(area, "tapping the rest of a row opens it, with each column under its name", () => Page.StartsWith("excheck-task:") && Says("TIME (L) NLT: 19:45") && Says("ORIGINATOR: A2") && Map.SideWidth == usual);
        }
        finally
        {
            SetField(Form, "_exStandIn", null);
            SetField(Form, "_exStandInRole", "west");
            Call(Form, "ClosePanel"); Pump(200);
        }
    }
}
