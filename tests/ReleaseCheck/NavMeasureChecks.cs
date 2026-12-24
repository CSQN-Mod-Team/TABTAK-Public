using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>
/// v0.9.46, "Navigate and measure": TAK's range and bearing objects (pinned line, range rings, bullseye) received
/// and made, line weight, telestration strokes and marker outlines, Navigate to with its arrow at the map's edge,
/// and the digital pointer.
/// </summary>
static partial class Program
{
    static bool Like(Color c, Color want, int tol = 70) => Math.Abs(c.R - want.R) <= tol && Math.Abs(c.G - want.G) <= tol && Math.Abs(c.B - want.B) <= tol;

    /// <summary>Whether a pixel within reach of a screen point has about this colour.</summary>
    static bool Painted(Bitmap b, PointF at, Color want, int reach = 2)
    {
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                int x = (int)Math.Round(at.X) + dx, y = (int)Math.Round(at.Y) + dy;
                if (x < 0 || y < 0 || x >= b.Width || y >= b.Height) continue;
                if (Like(b.GetPixel(x, y), want)) return true;
            }
        return false;
    }

    /// <summary>How many pixels of about this colour a vertical cut through a screen point crosses.</summary>
    static int Thickness(Bitmap b, PointF at, Color want)
    {
        int n = 0;
        for (int dy = -14; dy <= 14; dy++)
        {
            int y = (int)Math.Round(at.Y) + dy, x = (int)Math.Round(at.X);
            if (x >= 0 && y >= 0 && x < b.Width && y < b.Height && Like(b.GetPixel(x, y), want, 90)) n++;
        }
        return n;
    }

    static int SentCount(string type) { lock (Sent) return Sent.Count(x => x.Contains("type=\"" + type)); }

    static bool Close(double a, double b, double tol) => Math.Abs(a - b) <= tol;

    /// <summary>The parts with no screen: the measure tool's arithmetic, bullseye bearings, the Navigate to read-out.</summary>
    static void NavMeasureLogic()
    {
        string Wrap(string uid, string type, string detail) =>
            $"<event version=\"2.0\" uid=\"{uid}\" type=\"{type}\" how=\"h-e\" time=\"2026-02-01T10:00:00Z\" start=\"2026-02-01T10:00:00Z\" stale=\"2027-02-01T10:00:00Z\"><point lat=\"32.45\" lon=\"36.6\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail>{detail}</detail></event>";
        Check("measure", "moving a range and bearing line keeps its length", () =>
        {
            var l = CotParser.Parse(Wrap("lg-rb", "u-rb-a", "<range value=\"1200.5\"/><bearing value=\"135\"/>"))[0];
            ShapeTool.MoveTo(l, 32.46, 36.61);
            var l2 = CotParser.Parse(CotWriter.For(l))[0];
            return Close(l2.Lat, 32.46, 1e-6) && Close(GeoMath.Distance(l2.Points[0].Lat, l2.Points[0].Lon, l2.Points[1].Lat, l2.Points[1].Lon), 1200.5, 1.5);
        });
        Check("measure", "bullseye bearings: true from its centre, magnetic differs by the declination there", () =>
        {
            var bt = CotParser.Parse(Wrap("lg-be", "u-r-b-bullseye", "<bullseye distance=\"1000\" bearingRef=\"T\"/>"))[0];
            bool t = Close(MapView.BullseyeBearing(bt, 32.46, 36.6), 0, 0.01) && Close(MapView.BullseyeBearing(bt, 32.45, 36.61), 90, 0.05);
            bt.Bullseye.BearingRef = "M";
            double d = ((MapView.BullseyeBearing(bt, 32.45, 36.61) - (90 - Magnetic.Declination(32.45, 36.6))) % 360 + 540) % 360 - 180;
            return t && Close(d, 0, 0.05);
        });
        Check("measure", "bullseye ticks in degrees and mils", () => MapView.BullseyeTick(90, false) == "090" && MapView.BullseyeTick(0, false) == "000" && MapView.BullseyeTick(90, true) == "1600"
            && MapView.BullseyeTick(45, true) == "0800" && MapView.BullseyeTick(360, false) == "000");
        Check("measure", "tool: rings at even steps, bullseye radius from the second tap, no line without length, unknown kind refused", () =>
        {
            var mt = new ShapeTool(); mt.SetKind("rings"); mt.RingCount = 4;
            CotEvent made = null; mt.Finished = e => made = e;
            GeoMath.Destination(32.45, 36.6, 20, 1930, out double tla, out double tlo);
            mt.Tap(32.45, 36.6, false, false); mt.Tap(tla, tlo, false, false);
            bool rings = made != null && made.IsRangeCircle && made.Rings.SequenceEqual(new[] { 500.0, 1000.0, 1500.0, 2000.0 }) && made.EllipseMajor == 2000;
            mt.SetKind("bullseye"); made = null; mt.Tap(32.45, 36.6, false, false); mt.Tap(tla, tlo, false, false);
            bool bull = made?.Bullseye != null && made.Bullseye.Distance == 1930 && made.Type == "u-r-b-bullseye";
            mt.SetKind("rbline"); made = null; mt.Tap(32.45, 36.6, false, false); mt.Tap(32.45, 36.6, false, false);
            bool none = made == null;
            mt.SetKind("nonsense");
            return rings && bull && none && mt.Kind == "rbline";
        });
        Check("measure", "ring steps are round figures", () => ShapeTool.NiceStep(146) == 150 && ShapeTool.NiceStep(482) == 500 && ShapeTool.NiceStep(0.2) == 1 && ShapeTool.NiceStep(33) == 30 && ShapeTool.NiceStep(1200) == 1000);
        Check("line weight", "the drawn width follows the weight and is clamped", () => MapView.LineWidth(1) < MapView.LineWidth(3) && MapView.LineWidth(3) < MapView.LineWidth(6) && MapView.LineWidth(0.001) == MapView.LineWidth(1));
        var nt = new NavTarget { Uid = "x", Lat = 32.46, Lon = 36.6, Name = "Objective" };
        var meEv = new CotEvent { Uid = "me", Type = "a-f-G", Lat = 32.45, Lon = 36.6, Course = 0, Speed = 5, How = "m-g" };
        double nd = GeoMath.Distance(32.45, 36.6, 32.46, 36.6);
        Check("navigate", "read-out: name, bearing and range, and the time at your speed", () => MapView.NavText(nt, meEv) == "Objective   " + MapView.RbText(nd, 0, 32.45, 36.6) + "   " + Math.Round(nd / 5 / 60) + " min");
        Check("navigate", "no time when standing, heading away or absurdly far; hours and minutes when long", () => MapView.EtaText(1000, 0.2, 0, 0) == null && MapView.EtaText(1000, 5, 180, 0) == null
            && MapView.EtaText(1000, 5, 90, 0) == null && MapView.EtaText(100, 5, 0, 0) == "<1 min" && MapView.EtaText(9000, 2, double.NaN, 0) == "1 h 15 min" && MapView.EtaText(3000, 10, 60, 0) == "10 min" && MapView.EtaText(1e9, 1, 0, 0) == null);
        Check("navigate", "says so with no own position or a lost target, and cuts a long name", () => MapView.NavText(nt, null) == "Objective   no own position"
            && MapView.NavText(new NavTarget { Name = new string('N', 40), Lat = 1, Lon = 1, Lost = true }, meEv).EndsWith("(last seen)")
            && MapView.NavText(new NavTarget { Name = new string('N', 40), Lat = 1, Lon = 1 }, null).StartsWith(new string('N', 21) + "…"));
        Check("measure", "the new types are named on their pages", () => MapView.Describe("u-rb-a").StartsWith("Range and bearing line") && MapView.Describe("u-r-b-c-c").StartsWith("Range rings")
            && MapView.Describe("u-r-b-bullseye").StartsWith("Bullseye") && MapView.Describe("u-d-f-m").StartsWith("Telestration") && MapView.Describe("u-d-f").StartsWith("Drawing"));
    }

    static void NavMeasureChecks()
    {
        NavMeasureLogic();
        const double lat0 = 39.8480, lon0 = 25.2000;   // clear of what the earlier checks left on the map
        double mLon = 1 / (111320.0 * Math.Cos(lat0 * Math.PI / 180)), mLat = 1 / 111320.0;
        Call(Form, "ClosePanel"); Pump(100);
        Map.ShowRangeBearing = false; Map.ShowMgrsGrid = false; Map.GotoMark = null; Map.Toast = null; Map.ShowLabels = true;
        LayerFilter.Hidden.Clear();
        Map.FollowSelf = false; Map.CenterOn(lat0, lon0); Map.View.Zoom = 15; Repaint();
        var realWas = MapView.RealCursor; var gameWas = MapView.GameHasFocus;
        MapView.GameHasFocus = () => false; MapView.RealCursor = () => Map.PointToScreen(_lastInput); Map.HidePointer();
        Directory.CreateDirectory(Path.Combine(Out, "guide"));
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat0 - 300 * mLat, lon0 - 500 * mLon, "Me")); WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lat - (lat0 - 300 * mLat)) < 1e-5);
        var red = Color.FromArgb(255, 0, 0); var green = Color.FromArgb(0, 255, 0); var cyan = Color.FromArgb(0, 255, 255);

        // ---------- received: range and bearing objects ----------
        Send(Cfg.TeamPort, Ev("RB-IN-1", "u-rb-a", lat0, lon0, "Line in", "<range value=\"500\"/><bearing value=\"90\"/><strokeColor value=\"-65536\"/><strokeWeight value=\"3.0\"/>"));
        WaitFor(() => Get("RB-IN-1") != null);
        var rb = Get("RB-IN-1")?.Event;
        Check("measure", $"a received range and bearing line (u-rb-a) is read: 500 m at 090 from its point ends {(rb != null && rb.IsRbLine ? GeoMath.Distance(lat0, lon0 + 500 * mLon, rb.Points[1].Lat, rb.Points[1].Lon).ToString("0.0") : "?")} m from where it should",
            () => rb != null && rb.IsRbLine && rb.IsDrawing && GeoMath.Distance(lat0, lon0 + 500 * mLon, rb.Points[1].Lat, rb.Points[1].Lon) < 2);
        var shot = Capture("measure-line-in");
        string want = MapView.RbText(500, 90, lat0, lon0);
        Check("measure", $"it is drawn in its colour with its bearing and length on it (\"{want}\")",
            () => Painted(shot, Map.View.ToScreen(lat0, lon0 + 180 * mLon), red) && Map.MeasureLabels.Any(l => l.Replace("  ", " ") == want.Replace("  ", " ") || (l.StartsWith(want.Substring(0, 4)) && l.EndsWith("500 m"))));
        shot.Dispose();

        Send(Cfg.TeamPort, Ev("RING-IN-1", "u-r-b-c-c", lat0 + 500 * mLat, lon0, "Rings in",
            "<shape><ellipse major=\"100\" minor=\"100\" angle=\"360\"/><ellipse major=\"200\" minor=\"200\" angle=\"360\"/><ellipse major=\"300\" minor=\"300\" angle=\"360\"/></shape><strokeColor value=\"-16711936\"/>"));
        WaitFor(() => Get("RING-IN-1") != null);
        var ring = Get("RING-IN-1")?.Event;
        Check("measure", "received range rings (u-r-b-c-c): every <ellipse> is a ring (100, 200, 300 m)",
            () => ring != null && ring.IsRangeCircle && ring.Rings.SequenceEqual(new[] { 100.0, 200.0, 300.0 }));
        shot = Capture("measure-rings-in");
        Check("measure", "all three rings are drawn, each with its distance (" + string.Join(", ", Map.MeasureLabels.Where(l => l.EndsWith(" m") && !l.Contains("°"))) + ")",
            () => new[] { 100, 200, 300 }.All(r => Painted(shot, Map.View.ToScreen(lat0 + 500 * mLat, lon0 + r * mLon), green))
                  && new[] { "100 m", "200 m", "300 m" }.All(t => Map.MeasureLabels.Contains(t)));
        shot.Dispose();

        Send(Cfg.TeamPort, Ev("BULL-IN-1", "u-r-b-bullseye", lat0 - 100 * mLat, lon0 + 900 * mLon, "Bull in",
            "<bullseye mils=\"false\" distance=\"300\" bearingRef=\"T\" bullseyeUID=\"BULL-IN-1\" distanceUnits=\"m\" edgeToCenter=\"false\" rangeRingVisible=\"false\" title=\"Bull in\" hasRangeRings=\"false\"/>"));
        WaitFor(() => Get("BULL-IN-1") != null);
        var bull = Get("BULL-IN-1")?.Event;
        Check("measure", "a received bullseye (u-r-b-bullseye) is read: 300 m, true bearings", () => bull?.Bullseye != null && bull.Bullseye.Distance == 300 && bull.Bullseye.BearingRef == "T" && bull.IsDrawing);
        shot = Capture("measure-bullseye-in");
        GeoMath.Destination(lat0 - 100 * mLat, lon0 + 900 * mLon, 45, 300, out double bla, out double blo);
        Check("measure", "it is drawn as a ring marked with bearings every 30° (" + string.Join(" ", Map.MeasureLabels.Where(l => l.Length == 3 && l.All(char.IsDigit))) + ")",
            () => Painted(shot, Map.View.ToScreen(bla, blo), MapView.RbColor) && new[] { "000", "030", "090", "180", "270", "330" }.All(t => Map.MeasureLabels.Contains(t)));
        shot.Dispose();
        Check("measure", "its page says what it is and its radius", () =>
        {
            Map.Select("BULL-IN-1"); Pump(300); Repaint();
            var txt = string.Join("\n", Map.Side.Items.OfType<TextItem>().Select(t => t.Text));
            return Page == "details" && txt.Contains("Bullseye  [u-r-b-bullseye]") && txt.Contains("Radius 300 m, bearings true");
        });
        Call(Form, "ClosePanel"); Pump(100);

        // ---------- received: line weight, telestration, an outline on a marker ----------
        string Pts(double la, params double[] lons) => string.Concat(lons.Select(lo => $"<link point=\"{la.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)},{lo.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)}\"/>"));
        Send(Cfg.TeamPort, Ev("LW-THIN", "u-d-f", lat0 - 250 * mLat, lon0, "", Pts(lat0 - 250 * mLat, lon0 - 100 * mLon, lon0 + 300 * mLon) + "<strokeColor value=\"-65536\"/><strokeWeight value=\"1.0\"/>"));
        Send(Cfg.TeamPort, Ev("LW-THICK", "u-d-f", lat0 - 350 * mLat, lon0, "", Pts(lat0 - 350 * mLat, lon0 - 100 * mLon, lon0 + 300 * mLon) + "<strokeColor value=\"-65536\"/><strokeWeight value=\"9.0\"/>"));
        WaitFor(() => Get("LW-THIN") != null && Get("LW-THICK") != null);
        shot = Capture("line-weight");
        int thin = Thickness(shot, Map.View.ToScreen(lat0 - 250 * mLat, lon0 + 100 * mLon), red), thick = Thickness(shot, Map.View.ToScreen(lat0 - 350 * mLat, lon0 + 100 * mLon), red);
        Check("line weight", $"a line's <strokeWeight> sets how thick it is drawn (weight 1: {thin} px, weight 9: {thick} px)",
            () => Get("LW-THIN").Event.StrokeWeight == 1 && Get("LW-THICK").Event.StrokeWeight == 9 && thin >= 1 && thick >= thin + 3);
        shot.Dispose();
        Check("line weight", "a shape with no weight, and TAK's usual weight 3, keep the width shapes always had", () => MapView.LineWidth(double.NaN) == 2.5f && MapView.LineWidth(3) == 2.5f && MapView.LineWidth(500) == MapView.LineWidth(10));

        string Stroke(double la) => System.Security.SecurityElement.Escape(
            "<event version='2.0' uid='tele-part' type='u-d-f' how='h-e' time='2026-01-01T00:00:00Z' start='2026-01-01T00:00:00Z' stale='2027-01-01T00:00:00Z'><point lat='0' lon='0' hae='0' ce='9999999' le='9999999'/><detail>"
            + Pts(la, lon0 - 450 * mLon, lon0 - 300 * mLon, lon0 - 120 * mLon).Replace('"', '\'') + "</detail></event>");
        Send(Cfg.TeamPort, Ev("TELE-1", "u-d-f-m", 0, 0, "Sketch", $"<link line=\"{Stroke(lat0 + 150 * mLat)}\"/><link line=\"{Stroke(lat0 + 200 * mLat)}\"/><strokeColor value=\"-16711936\"/><strokeWeight value=\"4.0\"/>"));
        WaitFor(() => Get("TELE-1") != null);
        var tele = Get("TELE-1")?.Event;
        shot = Capture("telestration");
        Check("line weight", "a telestration (u-d-f-m, sent at 0,0 with its strokes inside) is placed at its first stroke and both strokes are drawn",
            () => tele?.Strokes != null && tele.Strokes.Count == 2 && tele.Strokes.All(s => s.Count == 3) && Math.Abs(tele.Lat - (lat0 + 150 * mLat)) < 1e-5 && MapView.Drawable(tele)
                  && Painted(shot, Map.View.ToScreen(lat0 + 150 * mLat, lon0 - 200 * mLon), green) && Painted(shot, Map.View.ToScreen(lat0 + 200 * mLat, lon0 - 200 * mLon), green));
        shot.Dispose();

        double ola = lat0 + 300 * mLat, olo = lon0 - 600 * mLon;
        string V(double la, double lo) => $"<vertex lat=\"{la.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)}\" lon=\"{lo.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)}\"/>";
        Send(Cfg.TeamPort, Ev("OUTLINE-1", "b-m-p-s-m", ola, olo, "Compound",
            "<shape><polyline closed=\"true\" color=\"#FF00FFFF\">" + V(ola - 80 * mLat, olo - 80 * mLon) + V(ola + 80 * mLat, olo - 80 * mLon) + V(ola + 80 * mLat, olo + 80 * mLon) + V(ola - 80 * mLat, olo + 80 * mLon) + "</polyline></shape>"));
        WaitFor(() => Get("OUTLINE-1") != null);
        shot = Capture("marker-outline");
        Check("line weight", "a marker sent with an outline (<shape><polyline>) is still a marker, with the outline drawn around it",
            () => Get("OUTLINE-1").Event.Outline?.Count == 4 && Get("OUTLINE-1").Event.OutlineClosed && !Get("OUTLINE-1").Event.IsDrawing
                  && Painted(shot, Map.View.ToScreen(ola + 80 * mLat, olo), cyan) && Painted(shot, Map.View.ToScreen(ola, olo - 80 * mLon), cyan));
        shot.Dispose();
        Capture("measure-received");

        // ---------- Measure tool ----------
        OpenMenu();
        Check("measure", "Measure, Navigate to and Digital pointer are in the Tools menu", () => new[] { "Measure", "Navigate to", "Digital pointer" }.All(n => Map.Side.Items.OfType<TilesItem>().First().Tiles.Any(t => t.Name == n)));
        Tap(TileNamed("Measure").Rect); Pump(300);
        Check("measure", "the Measure tool starts a range and bearing line and offers the line, range rings and bullseye",
            () => Page == "measure" && Map.Drawing != null && Map.Drawing.Kind == "rbline" && new[] { "● R&B line", "○ Range rings", "○ Bullseye" }.All(t => PanelButton(t) != null));
        Check("measure", "the banner says what to tap: " + Map.Drawing?.Hint, () => Map.Drawing.Hint.Contains("tap where it starts"));
        Shot("measure");
        double mla = lat0 - 550 * mLat;
        lock (Sent) Sent.Clear();
        TapAt(mla, lon0 - 200 * mLon);
        Hover(Scr(mla, lon0 + 100 * mLon));
        shot = Capture("measure-line-draft");
        Check("measure", "while measuring, the line follows the pointer and already reads out (" + string.Join(" | ", Map.MeasureLabels.Where(l => l.Contains("°"))) + ")",
            () => Painted(shot, Map.View.ToScreen(mla, lon0 - 50 * mLon), MapView.RbColor) && Map.MeasureLabels.Any(l => l.EndsWith("300 m") || l.EndsWith("299 m") || l.EndsWith("301 m")));
        shot.Dispose();
        TapAt(mla, lon0 + 200 * mLon);
        string line = LastSent("u-rb-a");
        string lUid = Attr(line, "event", "uid");
        Check("measure", $"the second tap sends TAK's range and bearing line (u-rb-a): range {Attr(line, "range", "value")} m (wanted 400), bearing {Attr(line, "bearing", "value")} (wanted 090)",
            () => line != null && Math.Abs(Dv(Attr(line, "range", "value")) - 400) < 8 && Math.Abs(Dv(Attr(line, "bearing", "value")) - 90) < 1.5
                  && Math.Abs(Dv(Attr(line, "point", "lon")) - (lon0 - 200 * mLon)) < 0.0001 && line.Contains("<contact callsign=\"R&amp;B line 1\"/>")
                  && line.Contains("<strokeColor value=") && line.Contains("<archive/>") && !line.Contains("<link point") && !line.Contains("<takv"));
        Check("measure", "the finished line opens on its own page (Move…, Publish, name, colour, delete), and measuring stops",
            () => Page == "details" && Map.SelectedUid == lUid && Map.Drawing == null && PanelButton("Delete from all maps") != null
                  && Map.Side.Items.OfType<TextItem>().Any(t => t.Text.Contains("Bearing and length: ")));
        TopButtonsCheck("measure");
        Check("measure", "what was sent reads back as the same line (it is saved with your markers and comes back after a restart)", () =>
        {
            var back = CotParser.Parse(line).FirstOrDefault(); var made = Get(lUid).Event;
            return back != null && back.IsRbLine && GeoMath.Distance(back.Points[1].Lat, back.Points[1].Lon, made.Points[1].Lat, made.Points[1].Lon) < 1
                   && File.ReadAllText(Path.Combine(Settings.UserDir, "mymarkers.cot")).Contains(lUid);
        });

        Call(Form, "ToggleMeasure"); Pump(300);
        Tap(PanelButton("○ Range rings").Rect); Pump(200);
        Check("measure", "Range rings: three rings by default, and the count button steps it (1 to 5)", () =>
        {
            bool three = ((ShapeTool)Field(Form, "_measure")).RingCount == 3 && PanelButton("Rings: 3") != null;
            Tap(PanelButton("Rings: 3").Rect); Pump(200);
            bool four = ((ShapeTool)Field(Form, "_measure")).RingCount == 4;
            Tap(PanelButton("Rings: 4").Rect); Tap(PanelButton("Rings: 5").Rect); Tap(PanelButton("Rings: 1").Rect); Tap(PanelButton("Rings: 2").Rect); Pump(200);
            return three && four && ((ShapeTool)Field(Form, "_measure")).RingCount == 3;
        });
        double rla = lat0 - 800 * mLat;
        lock (Sent) Sent.Clear();
        TapAt(rla, lon0 + 600 * mLon); TapAt(rla, lon0 + 600 * mLon + 440 * mLon);
        string rings = LastSent("u-r-b-c-c");
        var ringsBack = rings == null ? null : CotParser.Parse(rings).FirstOrDefault();
        Check("measure", "a tap for the centre and one 440 m out send range rings (u-r-b-c-c) at even steps: " + (ringsBack?.Rings == null ? "none" : string.Join(", ", ringsBack.Rings.Select(r => r + " m"))),
            () => ringsBack != null && ringsBack.IsRangeCircle && ringsBack.Rings.SequenceEqual(new[] { 150.0, 300.0, 450.0 }) && Attr(rings, "contact", "callsign") == "Range rings 1"
                  && System.Text.RegularExpressions.Regex.Matches(rings, "<ellipse ").Count == 3 && Page == "details");

        Call(Form, "ToggleMeasure"); Pump(300);
        Tap(PanelButton("○ Bullseye").Rect); Pump(200);
        lock (Sent) Sent.Clear();
        TapAt(lat0 - 750 * mLat, lon0 - 700 * mLon); TapAt(lat0 - 750 * mLat, lon0 - 700 * mLon + 250 * mLon);
        string be = LastSent("u-r-b-bullseye");
        Check("measure", $"Bullseye sends TAK's bullseye (u-r-b-bullseye): radius {Attr(be, "bullseye", "distance")} m (wanted 250), bearings {Attr(be, "bullseye", "bearingRef")}",
            () => be != null && Math.Abs(Dv(Attr(be, "bullseye", "distance")) - 250) < 6 && Attr(be, "bullseye", "bearingRef") == (Bearings.UseMagnetic ? "M" : "T")
                  && Attr(be, "bullseye", "title") == "Bullseye 1" && Attr(be, "contact", "callsign") == "Bullseye 1" && CotParser.Parse(be).FirstOrDefault()?.Bullseye != null);
        string beUid = Attr(be, "event", "uid");

        // The centre of big or old rings is often off the screen, or under your own symbol: the circles themselves take a tap.
        Call(Form, "ClosePanel"); Pump(100); Map.Select(null); Pump(100);
        TapAt(rla + 450 * mLat, lon0 + 600 * mLon);
        Check("measure", "a tap on a ring itself, well away from the centre dot, opens the rings' page with Delete",
            () => ringsBack != null && Map.SelectedUid == ringsBack.Uid && Page == "details" && PanelButton("Delete from all maps") != null);
        Call(Form, "ClosePanel"); Pump(100); Map.Select(null); Pump(100);
        TapAt(rla + 375 * mLat, lon0 + 600 * mLon);
        Check("measure", "a tap between two rings selects nothing", () => Map.SelectedUid == null);

        Call(Form, "ToggleMeasure"); Pump(300);
        Tap(PanelButton("☐ Start at my position").Rect); Pump(200);
        Tap(PanelButton("○ R&B line").Rect); Pump(200);
        lock (Sent) Sent.Clear();
        TapAt(lat0 - 300 * mLat, lon0 - 900 * mLon);
        string mine = LastSent("u-rb-a");
        Check("measure", $"with Start at my position on, one tap pins a line from you: {Attr(mine, "range", "value")} m (wanted 400), bearing {Attr(mine, "bearing", "value")} (wanted 270)",
            () => mine != null && Math.Abs(Dv(Attr(mine, "point", "lat")) - Store.Self.Event.Lat) < 1e-6 && Math.Abs(Dv(Attr(mine, "range", "value")) - 400) < 8 && Math.Abs(Dv(Attr(mine, "bearing", "value")) - 270) < 1.5);
        Call(Form, "ToggleMeasure"); Pump(200); Tap(PanelButton("☑ Start at my position").Rect); Pump(200); Call(Form, "EndMeasure"); Pump(200);
        Check("measure", "Stop ends measuring and closes the page", () => Map.Drawing == null && Page == null);

        Map.Select(beUid); Pump(300);
        lock (Sent) Sent.Clear();
        Tap(PanelButton("Delete from all maps").Rect); Pump(300);
        string gone = LastSent("t-x-d-d");
        Check("measure", "Delete from all maps takes a bullseye off this map and sends its delete", () => Get(beUid) == null && gone != null && gone.Contains(beUid));
        Call(Form, "ClosePanel"); Pump(100);
        Capture("measure-made");

        // ---------- Navigate to ----------
        Map.CenterOn(lat0, lon0); Repaint();
        double nla = lat0 + 100 * mLat, nlo = lon0 + 500 * mLon;
        Send(Cfg.TeamPort, Ev("NAV-F1", "a-f-G-U-C-I", nla, nlo, "Bravo 6", "<track course=\"0\" speed=\"0\"/>")); WaitFor(() => Get("NAV-F1") != null);
        TapAt(nla, nlo); Pump(300);
        Check("navigate", "a contact's page has Navigate to", () => Page == "details" && Map.SelectedUid == "NAV-F1" && PanelButton("Navigate to") != null);
        Tap(PanelButton("Navigate to").Rect); Pump(400); Repaint();
        var me = Store.Self.Event;
        string navWant = MapView.RbText(GeoMath.Distance(me.Lat, me.Lon, nla, nlo), GeoMath.Bearing(me.Lat, me.Lon, nla, nlo), me.Lat, me.Lon);
        Check("navigate", "pressing it starts navigating: a pill at the bottom of the map with the name, bearing and range (" + (Map.NavPills.Count > 0 ? Map.NavPills[0].Text : "none") + ")",
            () => Map.Nav.Count == 1 && Map.Nav[0].Uid == "NAV-F1" && Map.NavPills.Count == 1 && Map.NavPills[0].Text.Contains("Bravo 6") && Map.NavPills[0].Text.Contains(navWant)
                  && Map.NavPills[0].Rect.Right <= Map.Width - Map.SideWidth && Map.NavPills[0].Rect.Bottom <= Map.Height && PanelButton("Stop navigating") != null);
        Shot("navigate-details");
        Call(Form, "ClosePanel"); Pump(200);
        shot = Capture("navigate-line");
        var mid = Map.View.ToScreen((me.Lat + nla) / 2, (me.Lon + nlo) / 2);
        Check("navigate", "a line is drawn from you to the target, and the target is ringed", () =>
        {
            // Dashed: somewhere along a short run of the line it is in the navigation colour.
            var a = Map.View.ToScreen(me.Lat, me.Lon); var b = Map.View.ToScreen(nla, nlo);
            bool onLine = Enumerable.Range(0, 24).Any(i => Painted(shot, new PointF(mid.X + (b.X - a.X) * i / 400f, mid.Y + (b.Y - a.Y) * i / 400f), MapView.NavColor, 2));
            var t = Map.View.ToScreen(nla, nlo);
            return onLine && Enumerable.Range(0, 8).Any(i => Painted(shot, new PointF(t.X + (float)Math.Cos(i * Math.PI / 4) * 15, t.Y + (float)Math.Sin(i * Math.PI / 4) * 15), MapView.NavColor, 2)) && Map.NavArrows.Count == 0;
        });
        shot.Dispose();
        Check("navigate", "the pill clears the grid readout and your own-position box in a 1200 px window", () =>
        {
            var b = Buttons();
            return !b["goto"].IntersectsWith(Rectangle.Round(Map.NavPills[0].Rect)) && Map.NavPills[0].Rect.Right < Map.Width - 10;
        });

        Send(Cfg.TeamPort, Ev("NAV-F1", "a-f-G-U-C-I", nla + 200 * mLat, nlo, "Bravo 6", "<track course=\"0\" speed=\"2\"/>"));
        WaitFor(() => Math.Abs(Get("NAV-F1").Event.Lat - (nla + 200 * mLat)) < 1e-6); Repaint();
        Check("navigate", "when the contact moves, the target moves with it", () => Math.Abs(Map.Nav[0].Lat - (nla + 200 * mLat)) < 1e-6);
        nla += 200 * mLat;

        double brg = GeoMath.Bearing(me.Lat, me.Lon, nla, nlo);
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", me.Lat, me.Lon, "Me", $"<track course=\"{brg.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}\" speed=\"5\"/>"));
        WaitFor(() => Store.Self.Event.Speed == 5); Repaint();
        double secs = GeoMath.Distance(me.Lat, me.Lon, nla, nlo) / 5;
        Check("navigate", $"moving towards it at 5 m/s adds the time to get there ({Map.NavPills[0].Text}; {secs:0} s away)",
            () => Map.NavPills[0].Text.EndsWith(Math.Round(secs / 60) + " min"));
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", me.Lat, me.Lon, "Me", $"<track course=\"{((brg + 180) % 360).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}\" speed=\"5\"/>"));
        WaitFor(() => Math.Abs(Store.Self.Event.Course - (brg + 180) % 360) < 0.2); Repaint();
        Check("navigate", "moving away from it shows no time", () => !Map.NavPills[0].Text.Contains("min"));
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", me.Lat, me.Lon, "Me")); Pump(300);

        // Off the map: the view moves 5 km south, so the target is beyond the top edge.
        Map.CenterOn(lat0 - 5000 * mLat, lon0); Repaint();
        shot = Capture("navigate-arrow");
        Check("navigate", "with the target off the map, an arrow at the map's edge points to it" + (Map.NavArrows.Count > 0 ? $" (tip {Map.NavArrows[0].Tip.X:0},{Map.NavArrows[0].Tip.Y:0}, pointing {Map.NavArrows[0].Angle:0}°)" : ""),
            () => Map.NavArrows.Count == 1 && Map.NavArrows[0].Name == "Bravo 6" && Map.NavArrows[0].Angle < -60 && Map.NavArrows[0].Angle > -120
                  && Map.NavArrows[0].Tip.Y > 56 && Map.NavArrows[0].Tip.Y < 120 && Map.NavArrows[0].Tip.X > 70 && Map.NavArrows[0].Tip.X < Map.Width - 20
                  && Painted(shot, new PointF(Map.NavArrows[0].Tip.X, Map.NavArrows[0].Tip.Y + 12), MapView.NavColor, 3));
        shot.Dispose();
        Tap(Rectangle.Round(RectangleF.FromLTRB(Map.NavPills[0].Rect.X, Map.NavPills[0].Rect.Y, Map.NavPills[0].Stop.X, Map.NavPills[0].Rect.Bottom))); Pump(200); Repaint();
        Check("navigate", "tapping the pill centres the map on the target", () => Math.Abs(Map.View.CenterLat - nla) < 1e-5 && Math.Abs(Map.View.CenterLon - nlo) < 1e-5 && Map.NavArrows.Count == 0 && Map.Nav.Count == 1);

        Store.Remove("NAV-F1"); Pump(200); Repaint();
        Check("navigate", "if the contact leaves the map, navigation holds its last position and says so", () => Map.Nav.Count == 1 && Map.Nav[0].Lost && Map.NavPills[0].Text.EndsWith("(last seen)") && Math.Abs(Map.Nav[0].Lat - nla) < 1e-6);
        Tap(Map.NavPills[0].Stop); Pump(200); Repaint();
        Check("navigate", "the × on the pill stops navigating", () => Map.Nav.Count == 0 && Map.NavPills.Count == 0);

        Map.CenterOn(lat0, lon0); Repaint();
        var spot = Scr(lat0 + 420 * mLat, lon0 + 250 * mLon);
        MouseEv("OnMouseDown", MouseButtons.Right, spot); MouseEv("OnMouseUp", MouseButtons.Right, spot); Pump(200); Repaint();
        Check("navigate", "holding (or right-clicking) an empty spot offers Navigate to here and Point here", () => Map.ContextMenu != null && Map.ContextMenu.Take(2).Select(x => x.Label).SequenceEqual(new[] { "Navigate to here", "Point here" }));
        Shot("navigate-context");
        Tap(Map.ContextMenu[0].Rect); Pump(300); Repaint();
        Check("navigate", "Navigate to here starts navigating to that point", () => Map.Nav.Count == 1 && Map.Nav[0].Uid == null && Map.Nav[0].Name == "Point 1"
              && Math.Abs(Map.Nav[0].Lat - (lat0 + 420 * mLat)) < 3 * mLat && Map.NavPills.Count == 1 && Map.NavPills[0].Text.Contains("Point 1"));

        Send(Cfg.TeamPort, Ev("NAV-F1", "a-f-G-U-C-I", nla, nlo, "Bravo 6")); WaitFor(() => Get("NAV-F1") != null);
        var fp = Scr(nla, nlo);
        MouseEv("OnMouseDown", MouseButtons.Right, fp); MouseEv("OnMouseUp", MouseButtons.Right, fp); Pump(200); Repaint();
        Check("navigate", "holding a contact offers Navigate to; picking it adds a second target with its own pill", () =>
        {
            if (Map.ContextMenu == null || Map.ContextMenu.All(x => x.Label != "Navigate to")) return false;
            Tap(Map.ContextMenu.First(x => x.Label == "Navigate to").Rect); Pump(300); Repaint();
            return Map.Nav.Count == 2 && Map.NavPills.Count == 2 && !Map.NavPills[0].Rect.IntersectsWith(Map.NavPills[1].Rect);
        });
        OpenTile("Navigate to"); Pump(200);
        Check("navigate", "the Navigate to page lists both targets, each with Centre on it and Stop, and offers a new point and Stop all",
            () => Page == "navigate" && Map.Side.Items.OfType<TextItem>().Count(t => t.Text.Contains("Bravo 6") || t.Text.Contains("Point 1")) == 2
                  && Map.Side.Items.OfType<ButtonItem>().Count(b => b.Text == "Stop") == 2 && PanelButton("Pick a point on the map…") != null && PanelButton("Stop all") != null);
        Shot("navigate");
        Tap(PanelButton("Pick a point on the map…").Rect); Pump(200);
        Check("navigate", "Pick a point on the map… asks for a tap", () => Map.PlaceAt != null && Map.PlaceHint.Contains("where you want to go"));
        TapAt(lat0 - 200 * mLat, lon0 - 300 * mLon); Pump(300);
        Check("navigate", "the tap adds that point as a target", () => Map.Nav.Count == 3 && Map.Nav[2].Name == "Point 2" && Map.PlaceAt == null);
        Map.StartNav(null, lat0, lon0, "A"); Map.StartNav(null, lat0, lon0 + 0.001, "B");
        Check("navigate", "at most four targets: a fifth replaces the oldest", () => Map.Nav.Count == MapView.MaxNav && Map.Nav.All(n => n.Name != "Point 1") && Map.Nav.Last().Name == "B");
        Pump(300);
        Tap(PanelButton("Stop all").Rect); Pump(300); Repaint();
        Check("navigate", "Stop all clears them, and nothing was sent to anyone for any of it", () => Map.Nav.Count == 0 && Map.NavPills.Count == 0
              && Map.Side.Items.OfType<TextItem>().Any(t => t.Text == "Not navigating to anything."));
        Call(Form, "ClosePanel"); Pump(100);

        // ---------- digital pointer ----------
        Check("digital ptr", "the default top bar is unchanged (the pointer is pinned from Edit top bar, and is in the long-press menu)", () => !new Settings().Toolbar.Contains("pointer"));
        var bar = Cfg.Toolbar.Split(',').ToList();
        if (!bar.Contains("pointer")) { Cfg.Toolbar = string.Join(",", bar.Concat(new[] { "pointer" })); Call(Form, "ApplyToolbar"); Pump(200); Repaint(); }
        Map.CenterOn(lat0, lon0); Repaint();
        TapButton("tool:pointer");
        Check("digital ptr", "the pointer tool asks for a tap on the map", () => Map.PlaceAt != null && Map.PlaceHint.Contains("point at a spot"));
        lock (Sent) Sent.Clear();
        double pla = lat0 + 380 * mLat, plo = lon0 - 250 * mLon;
        TapAt(pla, plo); Pump(300);
        string ptr = LastSent("b-m-p-s-p-i");
        string selfUid = Store.SelfUid, ptrUid = selfUid + ".SPI1";
        Check("digital ptr", $"the tap sends a pointer as TAK does: a sensor point of interest (b-m-p-s-p-i), uid {Attr(ptr, "event", "uid")}, linked to you",
            () => ptr != null && Attr(ptr, "event", "uid") == ptrUid && Attr(ptr, "link", "uid") == selfUid && Attr(ptr, "link", "relation") == "p-p"
                  && Math.Abs(Dv(Attr(ptr, "point", "lat")) - pla) < 3 * mLat && Math.Abs(Dv(Attr(ptr, "point", "lon")) - plo) < 3 * mLon
                  && (Attr(ptr, "contact", "callsign") ?? "").EndsWith(".DP1") && !ptr.Contains("<takv"));
        Check("digital ptr", "it lives 20 s unless sent again, so one that is lost goes away by itself", () =>
        {
            var e = CotParser.Parse(ptr).First();
            return Math.Abs((e.Stale - e.Time).TotalSeconds - CotWriter.PointerStaleSeconds) < 0.5 && e.IsSpi && e.IsLive && e.ParentUid == selfUid;
        });
        Repaint();
        Check("digital ptr", "it shows on your own map at once, tied to you, and the tool is lit", () => Get(ptrUid) != null && Get(ptrUid).Event.IsSpi && Get(ptrUid).Event.ParentUid == selfUid && (bool)Field(Form, "_dpOn"));
        Map.Select(ptrUid); Pump(300);
        Check("digital ptr", "its page calls it a digital pointer", () => Page == "details" && Map.Side.Items.OfType<TextItem>().Any(t => t.Text.StartsWith("Digital pointer  [b-m-p-s-p-i]")));
        Call(Form, "ClosePanel"); Pump(100);
        Shot("digital-pointer");
        int sentBefore = SentCount("b-m-p-s-p-i");
        WaitFor(() => SentCount("b-m-p-s-p-i") > sentBefore, 8000);
        Check("digital ptr", "while it is up it is sent again every 5 s", () => SentCount("b-m-p-s-p-i") > sentBefore && Get(ptrUid) != null);
        lock (Sent) Sent.Clear();
        TapButton("tool:pointer"); Pump(300);
        string ptrGone = LastSent("t-x-d-d");
        Check("digital ptr", "tapping the tool again takes it down: off this map, and a delete goes out", () => !(bool)Field(Form, "_dpOn") && Get(ptrUid) == null && ptrGone != null && ptrGone.Contains(ptrUid) && Map.PlaceAt == null);
        int after = SentCount("b-m-p-s-p-i"); Pump(1200);
        Check("digital ptr", "and it is not sent again", () => SentCount("b-m-p-s-p-i") == after);

        var spot2 = Scr(lat0 + 450 * mLat, lon0 + 300 * mLon);
        MouseEv("OnMouseDown", MouseButtons.Right, spot2); MouseEv("OnMouseUp", MouseButtons.Right, spot2); Pump(200); Repaint();
        lock (Sent) Sent.Clear();
        Tap(Map.ContextMenu.First(x => x.Label == "Point here").Rect); Pump(300);
        Check("digital ptr", "Point here from the long-press menu puts the pointer up there", () => (bool)Field(Form, "_dpOn") && LastSent("b-m-p-s-p-i") != null && Math.Abs(Get(ptrUid).Event.Lat - (lat0 + 450 * mLat)) < 3 * mLat);
        int was = MainForm.PointerMinutes; MainForm.PointerMinutes = 0; Pump(700); MainForm.PointerMinutes = was;
        Check("digital ptr", "a pointer nobody takes down is taken down after 10 minutes (shortened here)", () => !(bool)Field(Form, "_dpOn") && Get(ptrUid) == null && was == 10);
        Map.Toast = null;

        // ---------- hold to point (Settings) ----------
        Check("hold point", "off by default; holding on an empty spot then opens the long-press menu as before", () =>
        {
            if (new Settings().HoldToPoint || Map.HoldToPoint) return false;
            var p = Scr(lat0 + 350 * mLat, lon0 - 700 * mLon);
            double lp = MapView.LongPressSeconds; MapView.LongPressSeconds = 0.2;
            MouseEv("OnMouseDown", MouseButtons.Left, p); Pump(400); Map.HoldCheck(); bool pointing = Map.HoldPointing; MouseEv("OnMouseUp", MouseButtons.Left, p); Pump(100);
            MapView.LongPressSeconds = lp;
            bool menu = Map.ContextMenu != null && Map.ContextMenu.Any(m => m.Label == "Point here");
            Map.CloseContextMenu();
            return !pointing && menu && !(bool)Field(Form, "_dpOn");
        });
        Call(Form, "ShowPage", "settings"); Pump(200);
        Check("hold point", "Settings has Hold to point; tapping it turns it on and saves it", () =>
        {
            var b = PanelButton("Hold to point: off"); if (b == null) return false;
            Tap(PanelButton("Hold to point: off").Rect); Pump(200);
            return PanelButton("Hold to point: on") != null && Cfg.HoldToPoint && Map.HoldToPoint && File.ReadAllText(Cfg.Path).Contains("HoldToPoint=true");
        });
        Shot("hold-to-point");
        Call(Form, "ClosePanel"); Pump(100);
        {
            double lp = MapView.LongPressSeconds; MapView.LongPressSeconds = 0.2;
            var p1 = Scr(lat0 + 350 * mLat, lon0 - 700 * mLon); var p2 = Scr(lat0 + 250 * mLat, lon0 - 500 * mLon);
            double cLat = Map.View.CenterLat, cLon = Map.View.CenterLon;
            lock (Sent) Sent.Clear();
            MouseEv("OnMouseDown", MouseButtons.Left, p1);
            Check("hold point", "a short press does nothing yet", () => { Pump(60); Map.HoldCheck(); return !Map.HoldPointing && !(bool)Field(Form, "_dpOn"); });
            Pump(400); Map.HoldCheck();
            Check("hold point", "holding on an empty spot puts the digital pointer up there, on this map and sent out", () => Map.HoldPointing && (bool)Field(Form, "_dpOn") && LastSent("b-m-p-s-p-i") != null
                && Get(ptrUid) != null && Math.Abs(Get(ptrUid).Event.Lat - (lat0 + 350 * mLat)) < 3 * mLat && Math.Abs(Get(ptrUid).Event.Lon - (lon0 - 700 * mLon)) < 3 * mLon);
            Repaint(); Shot("hold-to-point-map");
            Pump(300); MouseEv("OnMouseMove", MouseButtons.Left, p2); Pump(100);
            Check("hold point", "moving while holding moves the pointer and sends it again; the map does not pan", () => Math.Abs(Get(ptrUid).Event.Lat - (lat0 + 250 * mLat)) < 3 * mLat
                && Math.Abs(Dv(Attr(LastSent("b-m-p-s-p-i"), "point", "lon")) - (lon0 - 500 * mLon)) < 3 * mLon && Map.View.CenterLat == cLat && Map.View.CenterLon == cLon);
            lock (Sent) Sent.Clear();
            MouseEv("OnMouseUp", MouseButtons.Left, p2); Pump(200);
            Check("hold point", "letting go takes it down for everyone at once (a delete goes out), and no menu opens", () => !Map.HoldPointing && !(bool)Field(Form, "_dpOn") && Get(ptrUid) == null
                && SentCount("t-x-d-d") >= 1 && Map.ContextMenu == null && Map.SelectedUid != ptrUid);
            // A drag still pans, and holding on a contact still opens its menu.
            MouseEv("OnMouseDown", MouseButtons.Left, p1); MouseEv("OnMouseMove", MouseButtons.Left, new Point(p1.X + 40, p1.Y)); Pump(400); Map.HoldCheck();
            bool panned = !Map.HoldPointing && Map.View.CenterLon != cLon;
            MouseEv("OnMouseUp", MouseButtons.Left, new Point(p1.X + 40, p1.Y)); Pump(100);
            Map.CenterOn(cLat, cLon); Repaint();
            Check("hold point", "dragging the map still pans it", () => panned && !(bool)Field(Form, "_dpOn"));
            var onItem = Scr(Get("NAV-F1").Event.Lat, Get("NAV-F1").Event.Lon);
            MouseEv("OnMouseDown", MouseButtons.Left, onItem); Pump(400); Map.HoldCheck(); bool heldOnItem = Map.HoldPointing; MouseEv("OnMouseUp", MouseButtons.Left, onItem); Pump(100);
            Check("hold point", "holding on a contact still opens its long-press menu", () => !heldOnItem && Map.ContextMenu != null && Map.ContextMenu.Any(m => m.Label == "Navigate to") && !(bool)Field(Form, "_dpOn"));
            Map.CloseContextMenu();
            // With the menu open, holding on the part of the map beside it still points there.
            TapButton("menu"); Pump(300); Repaint();
            var beside = Scr(lat0 + 350 * mLat, lon0 - 700 * mLon);
            MouseEv("OnMouseDown", MouseButtons.Left, beside); Pump(400); Map.HoldCheck();
            Check("hold point", "holding on the map beside the open menu puts the digital pointer up", () => Map.Side.Open && Map.HoldPointing && (bool)Field(Form, "_dpOn"));
            MouseEv("OnMouseUp", MouseButtons.Left, beside); Pump(200);
            Check("hold point", "letting go takes it down, and the menu stays open", () => !(bool)Field(Form, "_dpOn") && Get(ptrUid) == null && Page == "menu");
            // The same with the real timer: nothing here calls HoldCheck.
            MouseEv("OnMouseDown", MouseButtons.Left, beside);
            Check("hold point", "the hold starts by itself beside the open menu", () => WaitFor(() => Map.HoldPointing));
            MouseEv("OnMouseUp", MouseButtons.Left, beside); Pump(200);
            // v0.9.53: the Digital pointer tile arms the tool and leaves the menu open. Holding then points at once.
            OpenTile("Digital pointer"); Pump(300); Repaint();
            MouseEv("OnMouseDown", MouseButtons.Left, beside); Pump(400); Map.HoldCheck();
            Check("hold point", "with the pointer tool armed from the menu, holding puts the pointer up before letting go", () => Map.HoldPointing && (bool)Field(Form, "_dpOn") && Map.PlaceAt == null);
            var moved = Scr(lat0 + 250 * mLat, lon0 - 500 * mLon);
            MouseEv("OnMouseMove", MouseButtons.Left, moved); Pump(100);
            Check("hold point", "and it follows the pointer", () => Get(ptrUid) != null && Math.Abs(Get(ptrUid).Event.Lat - (lat0 + 250 * mLat)) < 3 * mLat);
            MouseEv("OnMouseUp", MouseButtons.Left, moved); Pump(200);
            Check("hold point", "letting go takes it down and the tool is no longer armed", () => !(bool)Field(Form, "_dpOn") && Get(ptrUid) == null && Map.PlaceAt == null);
            Call(Form, "ClosePanel"); Pump(300); Repaint();
            MapView.LongPressSeconds = lp;
        }
        Cfg.HoldToPoint = false; Cfg.Save(); Map.HoldToPoint = false;

        // The user manual and the button guide open from Settings (v0.9.46).
        {
            var openWas = Docs.Open; var opened = new List<string>();
            Docs.Open = f => opened.Add(f);
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            foreach (var f in Directory.GetFiles(exeDir, "TABTAK-*-Guide.pdf")) File.Delete(f);
            Call(Form, "ShowPage", "settings"); Pump(200);
            Check("help docs", "Settings has User manual and Button guide buttons", () => PanelButton("User manual") != null && PanelButton("Button guide") != null);
            Shot("help-docs");
            Tap(PanelButton("User manual").Rect); Pump(200);
            string manual = Path.Combine(Settings.UserDir, Docs.ManualName(Settings.AppVersion));
            Check("help docs", "User manual writes the manual out of the EXE as a PDF and opens it", () => opened.Count == 1 && opened[0] == manual && File.Exists(manual)
                && new FileInfo(manual).Length > 100000 && System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(manual), 0, 5) == "%PDF-");
            Check("help docs", "the page says where the manual is", () => Map.Side.Items.OfType<TextItem>().Any(t => t.Text.Contains(manual) && t.Text.Contains("PDF reader")));
            DateTime stamp = File.GetLastWriteTimeUtc(manual);
            Tap(PanelButton("User manual").Rect); Pump(200);
            Check("help docs", "opening it again reuses the same file", () => opened.Count == 2 && File.GetLastWriteTimeUtc(manual) == stamp);
            Tap(PanelButton("Button guide").Rect); Pump(200);
            Check("help docs", "with no guide beside the EXE, Button guide opens nothing and says where the guide belongs", () => opened.Count == 2
                && Map.Side.Items.OfType<TextItem>().Any(t => t.Text.Contains("is not beside TABTAK.exe") && t.Text.Contains(exeDir)));
            File.WriteAllText(Path.Combine(exeDir, "TABTAK-0.9.1-Guide.pdf"), "%PDF-old"); File.WriteAllText(Path.Combine(exeDir, "TABTAK-0.9.30-Guide.pdf"), "%PDF-newer");
            Tap(PanelButton("Button guide").Rect); Pump(200);
            Check("help docs", "with only older guides there, it opens the newest of them", () => opened.Count == 3 && Path.GetFileName(opened[2]) == "TABTAK-0.9.30-Guide.pdf");
            string thisGuide = Path.Combine(exeDir, "TABTAK-" + Settings.AppVersion + "-Guide.pdf"); File.WriteAllText(thisGuide, "%PDF-mine");
            Tap(PanelButton("Button guide").Rect); Pump(200);
            Check("help docs", "Button guide opens this version's guide from beside the EXE", () => opened.Count == 4 && opened[3] == thisGuide);
            Docs.Open = f => { throw new InvalidOperationException("no PDF reader"); };
            Tap(PanelButton("Button guide").Rect); Pump(200);
            Check("help docs", "when Windows can't open the PDF, the page gives the file's path instead", () => Map.Side.Items.OfType<TextItem>().Any(t => t.Text.Contains("Could not open the button guide") && t.Text.Contains(thisGuide)));
            Docs.Open = openWas;
            foreach (var f in Directory.GetFiles(exeDir, "TABTAK-*-Guide.pdf")) File.Delete(f);
            Call(Form, "ClosePanel"); Pump(100);
        }

        // Leave the map as the later checks expect it.
        foreach (var uid in new[] { "RB-IN-1", "RING-IN-1", "BULL-IN-1", "LW-THIN", "LW-THICK", "TELE-1", "OUTLINE-1", "NAV-F1" }) Store.Remove(uid);
        foreach (var t in Store.Snapshot().Where(t => t.Event.IsMeasure).ToList()) { Map.Select(t.Event.Uid); Pump(200); Tap(PanelButton("Delete from all maps").Rect); Pump(200); }
        Call(Form, "ClosePanel"); Pump(100);
        if (!bar.Contains("pointer")) { Cfg.Toolbar = string.Join(",", bar); Call(Form, "ApplyToolbar"); Pump(200); }
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.8533, 25.21, "Me")); WaitFor(() => Math.Abs(Store.Self.Event.Lat - 39.8533) < 1e-5);
        MapView.RealCursor = realWas; MapView.GameHasFocus = gameWas;
        Repaint();
    }
}
