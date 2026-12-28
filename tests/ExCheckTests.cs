using System;
using System.Linq;
using ArmaTakMap;

/// <summary>ExCheck checklists: reading the server's XML, what a tick rewrites, and the template CSV.</summary>
static class ExCheckTests
{
    const string Sample = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><checklist><checklistDetails><uid>cl-1</uid><name>Alpha run</name><templateName>Pre mission</templateName><creatorCallsign>CS-1</creatorCallsign></checklistDetails>"
        + "<checklistColumns><checklistColumn><columnName>Task</columnName><columnType>ShortString</columnType><columnEditable>false</columnEditable></checklistColumn></checklistColumns>"
        + "<checklistTasks><checklistTask><lineBreak>false</lineBreak><number>1</number><uid>t1</uid><value>Radios checked</value><dueDTG>2026-01-01T10:00:00.000Z</dueDTG><extra>kept</extra></checklistTask>"
        + "<checklistTask><lineBreak>true</lineBreak><number>0</number><uid>h1</uid><value>Before we go</value></checklistTask></checklistTasks></checklist>";

    public static void Run(Action<bool, string> check)
    {
        var c = ExChecklist.Parse(Sample);
        check(c.Uid == "cl-1" && c.Title == "Alpha run" && c.Creator == "CS-1" && c.Columns.Count == 1, "checklists: the server's checklist is read");
        check(c.Tasks.Count == 2 && c.Tasks[0].IsHeading && c.Tasks[0].HeadingText == "Before we go" && c.Total == 1 && c.DoneCount == 0, "checklists: headings are in place and not counted");
        check(ExChecklist.ParseList("<checklists><checklist><checklistDetails><uid>a</uid></checklistDetails></checklist></checklists>").Single().Uid == "a", "checklists: the running list");

        var t = c.Tasks[1];
        var early = new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);
        check(!t.Overdue(early) && t.Overdue(early.AddHours(2)), "checklists: a task past its due time is late");
        var done = t.Completed("CS-2", early);
        check(done.Status == ExTask.Complete && done.CompleteBy == "CS-2" && done.CompleteDTG == "2026-01-01T09:00:00.000Z" && !t.Done, "checklists: a tick records who and when, on a copy");
        check(t.Completed("x", early.AddHours(2)).Status == ExTask.CompleteLate, "checklists: ticked after it was due, it is complete (late)");
        check(string.Join(",", done.Xml.Elements().Select(e => e.Name.LocalName)) == "lineBreak,number,uid,value,status,completeBy,completeDTG,dueDTG,extra", "checklists: new fields go in the server's order, and others are kept");
        var back = done.Reopened();
        check(back.Status == ExTask.Pending && back.CompleteBy == "" && back.CompleteDTG == "", "checklists: reopening takes who and when off");
        var noted = t.WithNotes("a <b> & c\u0001");
        check(ExTask.Parse(noted.ToXml()).Notes == "a <b> & c" && noted.SameAs(ExTask.Parse(noted.ToXml())) && !noted.SameAs(t), "checklists: notes survive the trip, without characters XML cannot carry");
        check(t.WithValue(0, "new").Values[0] == "new" && t.WithValue(9, "x").SameAs(t), "checklists: a value is changed in its column");

        bool refused = false;
        try { ExChecklist.Parse("<html/>"); } catch (FormatException) { refused = true; }
        check(refused, "checklists: something else than a checklist is refused");

        var uids = ExChecklist.TemplateUids("{\"data\":[{\"contents\":[{\"data\":{\"uid\":\"u1\"}},{\"data\":{\"uid\":\"u2\"}},{\"data\":{\"uid\":\"u1\"}}]}]}");
        check(uids.SequenceEqual(new[] { "u1", "u2" }), "checklists: the template list, each once");

        var csv = ExCsv.ToServer("\uFEFFBefore we go:\r\nRadios, both nets\r\nSay \"ready\"\r\n\r\n").Split('\n');
        check(csv[0] == ",Task" && csv[1].StartsWith(",type=ShortString|") && csv[2] == "break=true|bgcolor=#2C3E50,Before we go" && csv[3] == ",Radios; both nets" && csv[4] == ",Say 'ready'", "checklists: a plain list becomes the server's CSV");
        const string own = ",Task,Who\n,type=ShortString,type=ShortString|editable=true\n,a,b\n";
        check(ExCsv.ToServer(own) == own, "checklists: a CSV already in the server's form is left alone");
        // A spreadsheet of the execution-table kind: "Condition" over two columns, wrapped and quoted cells.
        var sheet = ExCsv.ToServer("CONDITION,,TIME (L) NLT,HH,ORIGINATOR,NET,\r\nAMBER,\"Vehicles loaded,\nall of them\",19:05,-00:15,A1,MAIN,\r\nPhase two:,,,,,,\r\nBRONZE,Move,19:20,H,A2,MAIN,\r\n", true).Split('\n');
        check(sheet[0] == ",Code word,CONDITION,TIME (L) NLT,HH,ORIGINATOR,NET", "checklists: the spreadsheet's columns, the merged one split (" + sheet[0] + ")");
        check(sheet[2] == ",AMBER,Vehicles loaded; all of them,19:05,-00:15,A1,MAIN" && sheet[3] == "break=true|bgcolor=#2C3E50,Phase two,,,,," && sheet[4] == ",BRONZE,Move,19:20,H,A2,MAIN", "checklists: its rows");
        check(ExCsv.ToServer("Condition\tTime\nReady\t19:00\n").StartsWith(",Condition,Time\n"), "checklists: rows pasted from a spreadsheet, told by the Condition column");

        // "NLT" times are Eastern clock times, on the day the checklist was started.
        var started = new DateTime(2026, 1, 15, 23, 0, 0, DateTimeKind.Utc);   // 18:00 Eastern
        check(ExTimes.Due("21:05", started) == new DateTime(2026, 1, 16, 2, 5, 0, DateTimeKind.Utc), "checklists: an NLT time is Eastern (" + ExTimes.Due("21:05", started) + ")");
        check(ExTimes.Due("00:30", started) == new DateTime(2026, 1, 16, 5, 30, 0, DateTimeKind.Utc) && ExTimes.Due("17:00", started) == new DateTime(2026, 1, 15, 22, 0, 0, DateTimeKind.Utc), "checklists: past midnight is the next day; an hour before the start is that day");
        check(ExTimes.Due("2105", new DateTime(2026, 7, 15, 23, 0, 0, DateTimeKind.Utc)) == new DateTime(2026, 7, 16, 1, 5, 0, DateTimeKind.Utc) && ExTimes.Due("H", started) == null, "checklists: summer time is followed; other words are not times");
        var timed = ExChecklist.Parse("<checklist><checklistDetails><uid>x</uid><startTime>2026-01-15T23:00:00.000Z</startTime></checklistDetails><checklistColumns><checklistColumn><columnName>Condition</columnName></checklistColumn><checklistColumn><columnName>TIME (L) NLT</columnName></checklistColumn></checklistColumns>"
            + "<checklistTasks><checklistTask><number>0</number><uid>a</uid><value>Ready</value><value>21:05</value></checklistTask></checklistTasks></checklist>").Tasks[0];
        check(!timed.Overdue(started) && timed.Overdue(started.AddHours(4)) && timed.Completed("x", started.AddHours(4)).Status == ExTask.CompleteLate && !timed.ToXml().Contains("Nlt"), "checklists: a row past its NLT is late, and ticked then it is complete (late)");

        int bad = 0;
        foreach (var s in new[] { "", "Only a heading:", ",Task\n,type=ShortString" })
            try { ExCsv.ToServer(s); } catch (FormatException) { bad++; }
        check(bad == 3, "checklists: an empty list is refused");
    }
}
