using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ArmaTakMap;

/// <summary>Our position on the TAK Server while the Arma server sends it: one report to each connection, then silence.</summary>
static partial class Program
{
    static void ServerTrackingChecks()
    {
        const string area = "server tracking", mark = "<__armatak_track by=\"server\"/>";
        var link = (TakServerLink)Field(Form, "_tak");
        bool takWas = Live.TakServer;
        // What the link would write: nothing runs it here, so the queue is read instead.
        var queue = (BlockingCollection<string>)Field(link, "_outbox");
        var reports = new List<string>();
        void Drain() { while (queue.TryTake(out var x)) if (x != null && x.Contains("platform=\"TABTAK\"") && x.Contains("uid=\"SELF-1\"")) reports.Add(x); }
        List<string> Told(int from) { lock (Sent) return Sent.Skip(from).Where(x => x.Contains("type=\"y-a-t-l\"")).ToList(); }
        int Mark() { lock (Sent) return Sent.Count; }
        void Report(string detail) => Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.853, 25.208, "Me", detail));
        // ArmaTAK's reports for so long (null: none), until done says so. Seconds it took.
        double Run(double seconds, string detail, Func<bool> done = null)
        {
            var clock = Stopwatch.StartNew(); double sentAt = -1;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (detail != null && clock.Elapsed.TotalSeconds - sentAt >= 0.5) { sentAt = clock.Elapsed.TotalSeconds; Report(detail); }
                Pump(50); Drain();
                if (done != null && done()) break;
            }
            return clock.Elapsed.TotalSeconds;
        }
        void NewConnection() { SetField(link, "_registeredUid", null); reports.Clear(); }

        try
        {
            Call(Form, "ClosePanel"); Map.Toast = null;
            SetField(Form, "_takChosenAt", DateTime.MaxValue);   // no account is chosen meanwhile
            link.Stop();
            Live.TakServer = true;
            SetField(link, "_connectedAt", DateTime.UtcNow.Ticks); SetField(link, "_heardAt", DateTime.UtcNow.Ticks);
            Report(""); Pump(300);
            link.Connected = true; reports.Clear();
            int from = Mark();
            Run(6.5, "");
            Check(area, "an ArmaTAK without the mark: a report at once and every 5 s, as before", () => reports.Count == 2
                && Told(from).Count > 0 && Told(from).All(x => !x.Contains("position=")));

            Run(1, mark); NewConnection(); from = Mark();
            Run(7, mark);
            Check(area, "with the mark: one report to a new connection, then silence", () => reports.Count == 1);
            Check(area, "and ArmaTAK is told the Arma server is to send us, after that report", () => Told(from).LastOrDefault()?.Contains("linked=\"true\" uid=\"SELF-1\" position=\"server\"") == true);
            ShowPageNow("takserver"); Pump(400); Repaint();
            Check(area, "the TAK Server page says so", () => Map.Side.Items.OfType<TextItem>().First().Text.Contains("Position sent by the Arma server"));
            Shot("server-tracking");
            Call(Form, "ClosePanel");

            reports.Clear(); from = Mark();
            double took = Run(3, "", () => reports.Count > 0);
            Check(area, "the mark goes away: we report within a second", () => reports.Count == 1 && took < 1.0);
            Check(area, "and ArmaTAK is told at once", () => WaitFor(() => Told(from).LastOrDefault()?.Contains("position=") == false, 1000));

            Run(1.5, mark); reports.Clear();
            took = Run(9, null, () => reports.Count > 0);
            Check(area, "ArmaTAK's reports stop: we report again after about 5 s", () => reports.Count == 1 && took > 3.5 && took < 6.5);

            Run(1.5, mark); NewConnection();
            Run(7, mark);
            Check(area, "connecting again while quiet: exactly one report", () => reports.Count == 1);

            Store.Apply(CotParser.Parse(Ev("ARMATAK-SERVER-BLUFOR-1", "a-f-G-U-C", 0, 0, "Arma server BLUFOR")).Single(), FeedRole.Team, true);
            Check(area, "the Arma server's own connection is no contact", () => Store.Snapshot().All(t => t.Event.Uid != "ARMATAK-SERVER-BLUFOR-1"));
        }
        finally
        {
            link.Connected = false; SetField(link, "_registeredUid", null); Drain();
            Live.TakServer = takWas; SetField(Form, "_takChosenAt", DateTime.MinValue);
            Call(Form, "ClosePanel"); Map.Toast = null; Pump(300);
        }
    }
}
