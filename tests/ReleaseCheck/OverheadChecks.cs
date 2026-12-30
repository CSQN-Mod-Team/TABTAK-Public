using System;
using System.Linq;
using ArmaTakMap;

/// <summary>The 9-line's two overhead choices: lines 1-3 From the overhead, and line 9 egress Overhead.</summary>
static partial class Program
{
    static void OverheadChecks()
    {
        const string area = "9-line overhead";
        const double lat0 = 39.866, lon0 = 25.232;
        bool Text(Func<string, bool> f) { Repaint(); return Map.Side.Items.OfType<TextItem>().Any(t => f(t.Text)); }

        Call(Form, "ClosePanel"); Pump(100);
        OpenTile("9-line");
        Tap(PanelButton("New 9-line").Rect); Pump(200);
        Map.CenterOn(lat0, lon0);
        Tap(PanelButton("Place target on map").Rect); Pump(100);
        TapAt(lat0, lon0); Pump(300);

        Tap(ExactButton("From the overhead").Rect); Pump(200);
        Check(area, "From the overhead sets lines 1-3, with no heading or distance", () => Text(t => t == "Lines 1-3: From the overhead") && !Text(t => t.StartsWith("2  Heading")));
        Tap(ExactButton("Egress Overhead").Rect); Pump(200);
        Check(area, "Egress Overhead sets line 9", () => Text(t => t == "Overhead"));
        Shot("nineline-overhead");

        lock (Sent) Sent.Clear();
        Tap(PanelButton("Send 9-line").Rect); Pump(500);
        string tgt = LastSent("a-h-G");
        Keep("marker-nineline-overhead", tgt);
        Check(area, "it sends with no IP or egress point", () => tgt != null && LastSent("b-m-p-c-ip") == null && LastSent("b-m-p-c-cp") == null);
        Check(area, "line_1 and line_9 carry the words, lines 2 and 3 are empty", () => Attr(tgt, "nineline", "line_1") == "From the overhead" && Attr(tgt, "nineline", "line_1_uid") == ""
              && Attr(tgt, "nineline", "line_2") == "" && Attr(tgt, "nineline", "line_3") == "" && Attr(tgt, "nineline", "line_9") == "Overhead" && Attr(tgt, "nineline", "line_9_uid") == "");
        Check(area, "the target's page reads out 1-3 and 9", () => Text(t => t.Contains("1-3  From the overhead") && t.Contains("9  Egress: Overhead")));

        Tap(PanelButton("Edit 9-line").Rect); Pump(300);
        Tap(ExactButton("From the overhead").Rect); Pump(200);
        Tap(ExactButton("Egress Overhead").Rect); Pump(200);
        Check(area, "tapping them again takes them off", () => !Text(t => t == "Lines 1-3: From the overhead") && !Text(t => t == "Overhead"));
        // Take the 9-line off the map again: the later checks count and name what is on it.
        var sent = tgt == null ? null : Get(Attr(tgt, "event", "uid"));
        if (sent != null) { Call(Form, "DeleteNineLine", sent.Event); Pump(300); }
        Call(Form, "ClosePanel"); Pump(100);
    }
}
