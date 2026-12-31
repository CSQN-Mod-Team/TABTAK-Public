using System;
using System.Drawing;
using System.Linq;
using ArmaTakMap;

/// <summary>The layer filter's TrackFusion switch: the server plugin's markers, ellipses and lines, and nothing else.</summary>
static partial class Program
{
    static void FusionLayerChecks()
    {
        const string area = "fusion layer";
        const double lat = 39.8500, lon = 25.2900;
        Call(Form, "ClosePanel"); Pump(100);
        LayerFilter.ShowAll();
        const string tag = "<__trackfusion id=\"T1\" status=\"new\"/>";
        string[] fusion = { "trackfusion.T1", "trackfusion.T1.ellipse", "trackfusion.T2.line", "trackfusion-GRP.T3.ellipse" };
        Send(TeamPort, Ev(fusion[0], "a-u-G", lat, lon, "K1 CUT", tag));
        Send(TeamPort, Ev(fusion[1], "u-d-c-e", lat, lon, "", "<shape><ellipse major=\"300\" minor=\"120\" angle=\"40\"/></shape>"));
        Send(TeamPort, Ev(fusion[2], "u-d-f", lat + 0.002, lon, "K2 LOB",
            $"<link point=\"{lat + 0.002:0.000000},{lon:0.000000}\"/><link point=\"{lat + 0.004:0.000000},{lon + 0.003:0.000000}\"/>" + tag));
        Send(TeamPort, Ev(fusion[3], "u-d-c-e", lat + 0.001, lon, "", "<shape><ellipse major=\"200\" minor=\"90\" angle=\"10\"/></shape>"));
        Send(TeamPort, Ev("FL-OTHER", "a-u-G", lat - 0.002, lon, "FL Unknown"));
        var all = fusion.Concat(new[] { "FL-OTHER" }).ToArray();
        Check(area, "a TrackFusion marker, ellipse and line arrive beside an ordinary unknown", () => WaitFor(() => all.All(u => Get(u) != null)));
        bool Hidden(string uid) => !Map.Visible(Store.Snapshot()).Any(t => t.Event.Uid == uid);
        Check(area, "all four count as TrackFusion, the ordinary one does not",
            () => fusion.All(u => LayerFilter.KindOf(Get(u), Store.OwnPackage) == "fusion") && LayerFilter.KindOf(Get("FL-OTHER"), Store.OwnPackage) != "fusion");

        OpenTile("Layer filter"); Pump(200); Repaint();
        var sw = Map.Side.Items.OfType<SwitchItem>().FirstOrDefault(i => i.Text.TrimStart().StartsWith("TrackFusion"));
        Check(area, "the Layer filter page has the switch, ticked, with a count of 4 (" + sw?.Text + ")",
            () => sw != null && sw.Value && sw.Text.EndsWith("(4)"));
        sw?.Click(Point.Empty, Map.Side)(); Pump(300); Repaint();
        Check(area, "unticking it hides the markers, ellipses and line, and nothing else", () => fusion.All(Hidden) && !Hidden("FL-OTHER"));
        Check(area, "it is remembered (HiddenLayers=fusion)", () => Settings.LoadFrom(Cfg.Path).HiddenLayers == "fusion");

        Send(TeamPort, Ev("tfobs.FL-1", "b-x-tf-obs", lat, lon + 0.002, ""));
        Check(area, "a bearing sent to TrackFusion is not drawn on the map", () => WaitFor(() => Get("tfobs.FL-1") != null) && !MapView.Drawable(Get("tfobs.FL-1").Event));
        Store.Remove("tfobs.FL-1");

        LayerFilter.ShowAll(); Call(Form, "ApplyLayerFilter");
        Call(Form, "ClosePanel"); Pump(100);
        foreach (var uid in all) Store.Remove(uid);
    }
}
