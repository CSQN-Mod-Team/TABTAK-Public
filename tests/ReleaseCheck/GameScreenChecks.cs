using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ArmaTakMap;

/// <summary>Screens inside Arma: the second map drawn off screen into shared memory (an array here), and its presses.</summary>
static partial class Program
{
    static void GameScreenChecks()
    {
        const string area = "gamescreen";
        const double lat = 39.8500, lon = 25.2050;
        Call(Form, "ClosePanel"); Pump(100);
        var factoryWas = MainForm.ScreenMemory; string imageryWas = Cfg.Imagery;
        Store.Clear();
        // Clear contacts keeps what is saved on the tablet, so shapes drawn by earlier checks are still on the map. A shape
        // has no symbol and its name starts at its first point, so the checks below, which count every item's point, start
        // without them. Drawn shapes get checks of their own further down, and these are put back at the end.
        var kept = Store.Snapshot().Where(t => t.Package != null).ToList();
        foreach (var t in kept) Store.Remove(t.Event.Uid);
        Call(Form, "TryLoadImagery", Path.Combine(Repo, "tests", "data", "img", "demo.png"), true);
        Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat, lon, "Viper 1-1", "<track course=\"72\" speed=\"1\"/>"));
        WaitFor(() => Store.Self != null);
        Map.FollowSelf = true; Map.View.Zoom = 15; Repaint(); Pump(1500);

        var mem = new ArrayScreenMemory();
        Bitmap Shown() { var b = new Bitmap(Form.ClientSize.Width, Form.ClientSize.Height); Map.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); return b; }
        var before = Shown();
        var screen = new GameScreen(Map, mem, false);
        MapView V() => screen.View;
        uint Frame() => mem.Read(GameScreen.FrameAt);
        void Step(int ms = 300) { mem.Now += (uint)ms; screen.Step(); }
        void Look() { mem.Now += 300; mem.Write(GameScreen.LookTickAt, mem.Now); screen.Step(); }
        void Ask(int w, int h) { mem.Write(GameScreen.WidthAt, unchecked((uint)w)); mem.Write(GameScreen.HeightAt, unchecked((uint)h)); Look(); }
        int Front() => (int)mem.Read(GameScreen.FrontAt);
        Size Got() => new Size((int)mem.Read(GameScreen.SizesAt + Front() * 8), (int)mem.Read(GameScreen.SizesAt + Front() * 8 + 4));
        Bitmap Picture()
        {
            var s = Got(); var b = new Bitmap(s.Width, s.Height, PixelFormat.Format32bppRgb);
            var d = b.LockBits(new Rectangle(Point.Empty, s), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            for (int y = 0; y < s.Height; y++) Marshal.Copy(mem.Data, GameScreen.HeaderSize + Front() * GameScreen.SlotSize + y * s.Width * 4, d.Scan0 + y * d.Stride, s.Width * 4);
            b.UnlockBits(d);
            return b;
        }
        void Save(string name)
        {
            using (var b = Picture())
            {
                b.Save(Path.Combine(Out, "gamescreen-" + name + ".png"), ImageFormat.Png);
                using (var small = new Bitmap(400, b.Height * 400 / b.Width))
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(b, new Rectangle(Point.Empty, small.Size));
                    small.Save(Path.Combine(Out, "gamescreen-" + name + "-400.png"), ImageFormat.Png);
                }
            }
        }
        void Input(int kind, int a, int b = 0)
        {
            uint w = mem.Read(GameScreen.WriteAt); int at = GameScreen.RingAt + (int)(w % 32) * 16;
            mem.Write(at, (uint)kind); mem.Write(at + 4, unchecked((uint)a)); mem.Write(at + 8, unchecked((uint)b)); mem.Write(at + 12, 0);
            mem.Write(GameScreen.WriteAt, w + 1);
            Look();
        }
        void Press(PointF p) => Input(1, (int)Math.Ceiling((int)p.X * 65535.0 / (Got().Width - 1)), (int)Math.Ceiling((int)p.Y * 65535.0 / (Got().Height - 1)));
        PointF Mid(RectangleF r) => new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);
        void Button(string id) => Press(Mid(V().ScreenButtons.First(b => b.Id == id).Rect));
        double Bright() { using (var b = Picture()) { double sum = 0; int n = 0; for (int y = 0; y < b.Height; y += 5) for (int x = 0; x < b.Width; x += 5) { var c = b.GetPixel(x, y); sum += c.R + c.G + c.B; n++; } return sum / n / 3; } }
        bool Own(double la, double lo)   // you are a little above the middle
        {
            var p = V().View.ToScreen(la, lo);
            return Math.Abs(p.X - Got().Width / 2f) < 1.5f && Math.Abs(p.Y - Got().Height * MapView.ScreenSelfAt) < 1.5f;
        }
        bool Centre(double la, double lo) => Math.Abs(V().View.CenterLat - la) < 2e-5 && Math.Abs(V().View.CenterLon - lo) < 2e-5;

        try
        {
            Check(area, "setting up: magic TTSC, version, sizes and process id, no picture yet", () => mem.Read(0) == 0x43535454 && mem.Data[0] == 'T' && mem.Data[3] == 'C'
                && mem.Read(4) == 1 && mem.Read(8) == 4096 && mem.Read(12) == 4194304 && mem.Read(32) == (uint)Process.GetCurrentProcess().Id && Frame() == 0);
            for (int i = 0; i < 5; i++) Step();
            Check(area, "nobody looking: nothing is drawn and no second map is made", () => Frame() == 0 && screen.View == null && mem.Data.Skip(4096).All(x => x == 0));
            Check(area, "nobody looking: TABTAK's tick still goes on", () => mem.Read(GameScreen.TickAt) == mem.Now);

            Ask(0, 0);
            Check(area, "asked for a picture: 1024 x 827 when no size is given", () => Frame() == 1 && Got() == new Size(1024, 827));
            Check(area, "the picture goes into the slot that was not in front, then front switches", () => Front() == 1);
            Check(area, "the screen starts locked to yourself at the window map's zoom", () => V().FollowSelf && Own(lat, lon) && V().View.Zoom == Map.View.Zoom);
            Look();
            Check(area, "the next picture uses the other slot and the counter goes up", () => Front() == 0 && Frame() == 2);
            Step(100);
            Check(area, "nothing new: no picture before a quarter second", () => Frame() == 2);
            mem.Write(GameScreen.LookAt, 1); mem.Write(GameScreen.LookXAt, 30000); mem.Write(GameScreen.LookYAt, 30000); Step(60);
            Check(area, "the pointer moved: a picture sooner", () => Frame() == 3);
            mem.Write(GameScreen.LookAt, 0); Look();
            uint frames = Frame(); Step(5000);
            Check(area, "no longer looked at: no more pictures", () => Frame() == frames);
            Look();
            var after = Shown();
            Check(area, "the window's map is the same, pixel for pixel, with the screen on", () =>
            {
                for (int y = 0; y < before.Height; y++) for (int x = 0; x < before.Width; x++) if (before.GetPixel(x, y) != after.GetPixel(x, y)) return false;
                return true;
            });

            Ask(5, 100000);
            Check(area, "silly sizes are clamped to 256 and 1024", () => Got() == new Size(256, 1024));
            Ask(-1, 256);
            Check(area, "a negative width is clamped, a wide low picture draws", () => Got() == new Size(1024, 256) && V().PaintErrors == 0);
            Ask(600, 0);
            Check(area, "width given, height left at its usual 827", () => Got() == new Size(600, 827));
            Ask(1024, 827);
            mem.Write(GameScreen.LightAt, 99); mem.Write(GameScreen.LookAt, 1); mem.Write(GameScreen.LookXAt, uint.MaxValue); mem.Write(GameScreen.LookYAt, 5000000);
            mem.Write(GameScreen.FrontAt, 77); uint f0 = Frame(); Look();
            Check(area, "silly light, pointer and slot numbers do no harm", () => Frame() == f0 + 1 && Front() <= 1 && V().Light == 2 && V().PaintErrors == 0);
            mem.Write(GameScreen.LightAt, 0); mem.Write(GameScreen.LookAt, 0);
            mem.Write(GameScreen.WriteAt, mem.Read(GameScreen.WriteAt) + 100000); Look();
            Check(area, "an input index far ahead: only the last 32 entries are taken", () => mem.Read(GameScreen.ReadAt) == mem.Read(GameScreen.WriteAt) && V().PaintErrors == 0);
            V().FollowSelf = true; V().View.Zoom = 15; V().SelectedUid = null; V().LightChoice = 0; Look();

            var rest = V().ScreenButtons.Select(b => b.Rect).ToList();
            RectangleF Of(string id) => V().ScreenButtons.First(b => b.Id == id).Rect;
            Check(area, "the strip is along the top, the full width", () => V().ScreenStripRect.Top == 0 && V().ScreenStripRect.Left == 0
                && Math.Abs(V().ScreenStripRect.Width - Got().Width) < 1);
            Check(area, "every button is below the strip and above the lowest quarter; locate, + and - at the left, day/night at the right",
                () => rest.All(r => r.Top > V().ScreenStripRect.Bottom && r.Bottom < Got().Height * 0.75f)
                    && new[] { "self", "in", "out" }.All(i => Of(i).Right < 160) && Of("light").Right > Got().Width - 40);
            Check(area, "the scale bar is at the right, below the middle and above the lowest quarter", () => V().ScreenScaleRect.Top > Got().Height * 0.5f
                && V().ScreenScaleRect.Bottom < Got().Height * 0.75f && V().ScreenScaleRect.Right >= Got().Width - 2);
            Console.WriteLine("button centres at 1024 x 827: " + string.Join(", ", V().ScreenButtons.Select(b =>
                $"{b.Id} {(b.Rect.X + b.Rect.Width / 2) / 1024:0.000} {(b.Rect.Y + b.Rect.Height / 2) / 827:0.000}")));

            // ---- buttons ----
            Check(area, "buttons on the screen: locate, +, -, day/night and nothing else", () => string.Join(",", V().ScreenButtons.Select(b => b.Id)) == "self,in,out,light"
                && V().ScreenButtons.All(b => b.Rect.Width >= 90 && b.Rect.Height >= 90) && V().ScreenButtons[3].Rect.Right > 980);
            double z = V().View.Zoom; Button("in");
            Check(area, "+ zooms in, still on yourself", () => V().View.Zoom == z + 1 && V().FollowSelf && Own(lat, lon));
            Button("out");
            Check(area, "- zooms out", () => V().View.Zoom == z);
            Input(2, 3);
            Check(area, "the game's zoom: three half steps in, still on yourself", () => V().View.Zoom == z + 1.5 && Own(lat, lon));
            Input(2, -3);
            Input(2, int.MaxValue); Input(2, int.MaxValue); Input(2, int.MaxValue); Input(2, int.MaxValue);
            Check(area, "zoom stays within the window map's range", () => V().View.Zoom <= 22);
            for (int i = 0; i < 8; i++) Input(2, int.MinValue);
            Check(area, "and at the far end", () => V().View.Zoom >= 1);
            V().View.Zoom = 15; Look();
            Check(area, "zooming the screen leaves the window map alone", () => Map.View.Zoom == 15 && Map.FollowSelf);
            Button("light");
            Check(area, "day/night: first press holds day", () => V().LightChoice == 1 && V().Light == 0);
            Button("light");
            Check(area, "second press holds night, whatever the game says", () => V().LightChoice == 2 && V().Light == 2);
            Button("light");
            Check(area, "third press follows the game again", () => V().LightChoice == 0 && V().Light == 0);
            double day = Bright(); Save("day");
            mem.Write(GameScreen.LightAt, 1); Look(); double dusk = Bright(); Save("dusk");
            mem.Write(GameScreen.LightAt, 2); Look(); double night = Bright(); Save("night");
            mem.Write(GameScreen.LightAt, 0); Look();
            Check(area, $"night is darker than dusk, dusk darker than day ({day:0} / {dusk:0} / {night:0})", () => night < dusk * 0.85 && dusk < day * 0.85);
            Check(area, "your name is beside your position", () => V().ScreenNames.Any(n => n.Text == "Viper 1-1"));
            Check(area, "own grid and heading on the strip", () => V().ScreenStrip.Count == 1 && V().ScreenStrip[0].Contains(Mgrs.FromLatLon(lat, lon)) && V().ScreenStrip[0].Contains("072°"));

            // ---- a crowd around yourself ----
            var at = V().View.ToScreen(lat, lon);
            var crowd = new[] { (70, 0), (-75, 10), (0, 80), (5, -85), (90, 90), (-95, 85), (100, -80), (-90, -95), (180, 30), (-170, -40), (40, 170), (-60, 180), (150, -160),
                                (-200, 120), (230, 130), (60, 30), (95, 35), (-250, -10), (270, -60), (20, -200) };
            for (int i = 0; i < crowd.Length; i++)
            {
                V().View.FromScreen(at.X + crowd[i].Item1 * 1.2, at.Y + crowd[i].Item2 * 1.2, out double la, out double lo);
                string type = i % 7 == 3 ? "a-h-G-U-C-I" : i % 9 == 5 ? "b-m-p-s-m" : i % 4 == 0 ? "a-f-G-E-V-A-A" : "a-f-G-U-C-I";
                Send(Cfg.TeamPort, Ev("GS-" + i, type, la, lo, i == 5 ? "Reconnaissance Platoon Leader" : type[2] == 'h' ? "Enemy " + i : type[0] == 'b' ? "OBJ " + i : "Alpha 1-" + i));
            }
            WaitFor(() => Get("GS-19") != null && Get("GS-0") != null); Look();
            Check(area, $"20 around yourself: {V().ScreenNames.Count} names shown", () => V().ScreenNames.Count >= 10);
            bool Clear()
            {
                var names = V().ScreenNames.Select(n => n.Rect).ToList();
                var others = V().ScreenButtons.Select(b => b.Rect).Concat(new[] { V().ScreenStripRect, V().ScreenScaleRect }).Concat(V().ScreenSymbols.Select(s => s.Rect)).ToList();
                var area2 = new RectangleF(0, 0, Got().Width, Got().Height);
                return !names.Where((r, i) => names.Skip(i + 1).Any(q => q.IntersectsWith(r))).Any() && !names.Any(r => others.Any(o => o.IntersectsWith(r)) || !area2.Contains(r))
                    && !names.Any(r => Store.Snapshot().Any(t => r.Contains(V().View.ToScreen(t.Event.Lat, t.Event.Lon))));
            }
            Check(area, "no name covers another name, a symbol, your position, a button or the strip", Clear);
            Save("crowd");
            Check(area, "every name's pill has the same height", () => V().ScreenNames.Select(n => Math.Round(n.Rect.Height, 1)).Distinct().Count() == 1);
            Check(area, "capital letters and figures sit in the middle of their pill", () =>
            {
                var r = V().ScreenNames.First(n => n.Text.StartsWith("OBJ ")).Rect;   // no letter below the line
                using (var b = Picture())
                {
                    int top = int.MaxValue, bottom = 0;
                    for (int y = (int)r.Top + 1; y < r.Bottom - 1; y++)
                        for (int x = (int)r.Left + 6; x < r.Right - 6; x++) { var c = b.GetPixel(x, y); if (c.R > 180 && c.G > 180 && c.B > 180) { top = Math.Min(top, y); bottom = y; } }
                    return top < bottom && Math.Abs((top - r.Top) - (r.Bottom - 1 - bottom)) <= 3;
                }
            });
            mem.Write(GameScreen.LightAt, 1); Look(); Save("crowd-dusk");
            mem.Write(GameScreen.LightAt, 2); Look(); Save("crowd-night");
            mem.Write(GameScreen.LightAt, 0); Look();
            Ask(400, 323);
            Check(area, "nor at 400 pixels wide", Clear);
            Ask(1024, 827);

            // ---- select and centre ----
            var pick = V().View.ToScreen(Get("GS-8").Event.Lat, Get("GS-8").Event.Lon);
            Press(new PointF(pick.X + 30, pick.Y + 20));
            Check(area, "a press near a contact selects it (15 units off)", () => V().SelectedUid == "GS-8" && Map.SelectedUid == null);
            var me = Store.Self.Event; var t8 = Get("GS-8").Event;
            Check(area, "the strip shows its name, grid, range and bearing", () => V().ScreenStrip.Count == 2 && V().ScreenStrip[1].StartsWith(t8.Callsign)
                && V().ScreenStrip[1].Contains(Mgrs.FromLatLon(t8.Lat, t8.Lon))
                && V().ScreenStrip[1].Contains(GeoMath.FormatDistance(GeoMath.Distance(me.Lat, me.Lon, t8.Lat, t8.Lon)))
                && V().ScreenStrip[1].Contains(Bearings.Format(GeoMath.Bearing(me.Lat, me.Lon, t8.Lat, t8.Lon), me.Lat, me.Lon)));
            Check(area, "the selected one always has its name", () => V().ScreenNames.Any(n => n.Text == t8.Callsign));
            Check(area, "the strip's second line moves no button", () => V().ScreenButtons.Select(b => b.Rect).SequenceEqual(rest)
                && V().ScreenStripRect.Bottom < rest.Min(r => r.Top));
            Save("selected");
            Press(pick);
            Check(area, "a press on the selected one lets it go", () => V().SelectedUid == null && V().ScreenStrip.Count == 1);
            Press(pick); Press(Mid(V().ScreenStripRect));
            Check(area, "so does a press on the strip", () => V().SelectedUid == null);

            var spot = new PointF(900, 450);
            V().View.FromScreen((int)spot.X, (int)spot.Y, out double wantLat, out double wantLon);
            Press(spot);
            Check(area, "a press on empty map centres there and unlocks", () => !V().FollowSelf && Centre(wantLat, wantLon) && V().SelectedUid == null);
            Check(area, "the window map stays where it was", () => Map.FollowSelf);
            Button("self");
            Check(area, "locate locks on yourself again", () => V().FollowSelf && Own(lat, lon));
            Button("self");
            Check(area, "a second press keeps it locked", () => V().FollowSelf);

            // ---- where he looks ----
            var plus = Mid(V().ScreenButtons.First(b => b.Id == "in").Rect);
            mem.Write(GameScreen.LookAt, 1);
            mem.Write(GameScreen.LookXAt, (uint)(plus.X * 65535 / 1023)); mem.Write(GameScreen.LookYAt, (uint)(plus.Y * 65535 / 826)); Look();
            Check(area, "looking at a button lights it up", () => { using (var b = Picture()) { var r = V().ScreenButtons.First(x => x.Id == "in").Rect; return Fraction(b, Rectangle.Round(RectangleF.Inflate(r, 10, 10)), c => c.R > 200 && c.G > 190 && c.B < 90) > 0.05; } });
            Save("look-button");
            mem.Write(GameScreen.LookXAt, 45000); mem.Write(GameScreen.LookYAt, 45000); Look();
            Check(area, "looking at the map draws a ring there", () => { using (var b = Picture()) return Fraction(b, new Rectangle(45000 * 1023 / 65535 - 30, 45000 * 826 / 65535 - 30, 60, 60), c => c.R > 200 && c.G > 190 && c.B < 90) > 0.03; });
            mem.Write(GameScreen.LookAt, 0);

            // ---- alerts, maps and elevation ----
            // As the window makes them: the text of its own banner, and what, who and where for the screen.
            AlertBanner Alert(string who, double la, double lo) => new AlertBanner { Text = "TROOPS IN CONTACT: " + who + " · 090°T  450 m", Title = "TROOPS IN CONTACT: " + who, Lat = la, Lon = lo };
            var buttonsBefore = V().ScreenButtons.Select(b => b.Rect).ToList();
            bool WhereShown(double la, double lo)
            {
                var me0 = Store.Self.Event; var lines = V().ScreenBannerLines;
                return lines.Count == 2 && lines[1].Text == Mgrs.FromLatLon(la, lo) + "  " + GeoMath.FormatDistance(GeoMath.Distance(me0.Lat, me0.Lon, la, lo))
                    + "  " + Bearings.Format(GeoMath.Bearing(me0.Lat, me0.Lon, la, lo), me0.Lat, me0.Lon)
                    && lines.All(l => V().ScreenBannerRect.Contains(l.Rect)) && lines[0].Rect.Bottom <= lines[1].Rect.Top + 1;
            }
            bool Between() => V().ScreenBannerRect.Top > V().ScreenStripRect.Bottom && !V().ScreenButtons.Any(b => b.Rect.IntersectsWith(V().ScreenBannerRect));
            Map.AlertBanners = new List<AlertBanner> { Alert("Alpha 1-2", 39.8535, 25.2095) };
            Look();
            Check(area, "an emergency alert shows what and who, then grid, range and bearing on a second line", () => V().ScreenBannerLines[0].Text == "TROOPS IN CONTACT: Alpha 1-2"
                && WhereShown(39.8535, 25.2095));
            Check(area, "the alert is between the buttons, names keep clear of it and no button moved", () => Between() && Clear()
                && V().ScreenButtons.Select(b => b.Rect).SequenceEqual(buttonsBefore));
            Save("alert");
            var on = Mid(V().ScreenBannerRect); bool locked = V().FollowSelf; double cla = V().View.CenterLat, clo = V().View.CenterLon;
            Press(on);
            Check(area, "a press on the alert does nothing to the map", () => V().FollowSelf == locked && V().View.CenterLat == cla && V().View.CenterLon == clo && V().SelectedUid == null);
            // The longest of each: a long call sign, a grid of wide letters on the other side of the world, two alerts.
            Map.AlertBanners = new List<AlertBanner> { Alert("Reconnaissance Platoon Leader Whiskey", -33.8568, 151.2153), Alert("Alpha 1-3", 39.85, 25.2) };
            foreach (var width in new[] { 1024, 400 })
            {
                Ask(width, width * 827 / 1024);
                Check(area, $"at {width} wide: a long call sign is shortened, the count stays, grid, range and bearing are whole", () => V().ScreenBannerLines[0].Text.StartsWith("(2) TROOPS IN CONTACT")
                    && V().ScreenBannerLines[0].Text.EndsWith("…") && WhereShown(-33.8568, 151.2153) && Between() && Clear());
                Save("alert-long");
            }
            Ask(1024, 827);
            Map.AlertBanners = new List<AlertBanner> { new AlertBanner { Own = true, Text = "YOUR TROOPS IN CONTACT ALERT IS OUT · sent every 5 s · tap to cancel it · NOT SENT: no network" } };
            Look();
            Check(area, "your own alert that was not sent says so in full", () => V().ScreenBannerLines.Last().Text.EndsWith("NOT SENT")
                && V().ScreenBannerLines.All(l => V().ScreenBannerRect.Contains(l.Rect)));
            Map.AlertBanners = new List<AlertBanner>();
            var relief = new ReliefLayer(Path.Combine(Repo, "tests", "data", "demo_dem.asc"));
            Call(Form, "SetRelief", relief); Look();
            Check(area, "new elevation on the window map is on the screen too", () => V().Layers.Contains(relief) && V().Elevation == relief.Grid);
            Call(Form, "SetRelief", new object[] { null }); Look();
            Check(area, "and goes when it goes", () => V().Layers.SequenceEqual(Map.Layers) && V().Elevation == null);
            Call(Form, "TryLoadImagery", Path.Combine(Repo, "tests", "data", "tiles"), true); Look();
            Check(area, "another map is followed, the old one let go", () => V().Layers.SequenceEqual(Map.Layers) && V().Layers.OfType<TileFolderLayer>().Any() && V().PaintErrors == 0);
            Call(Form, "TryLoadImagery", Path.Combine(Repo, "tests", "data", "img", "demo.png"), true);
            Map.ShowMgrsGrid = true; Look();
            Check(area, "grid lines as on the window map", () => V().LastGrid != null && V().LastGrid.Lines.Count > 0);
            Save("grid");
            Map.ShowMgrsGrid = false;

            // ---- shapes drawn on the tablet ----
            var shapes = kept.Where(t => t.Event.IsDrawing).Select(t => t.Event).ToList();
            {   // and two more in the middle of the crowd: a line under the names around you, and a box
                CotEvent Shape(string uid, string name, params (double, double)[] points)
                {
                    var e = new CotEvent { Uid = uid, Type = "u-d-f", Callsign = name };
                    foreach (var (x, y) in points) { V().View.FromScreen(x, y, out double la, out double lo); e.Points.Add(new GeoPoint(la, lo)); }
                    e.Lat = e.Points[0].Lat; e.Lon = e.Points[0].Lon;
                    return e;
                }
                shapes.Add(Shape("GS-LINE", "Phase line", (460, 640), (620, 470), (900, 420)));
                shapes.Add(Shape("GS-BOX", "Box", (200, 450), (330, 450), (330, 560), (200, 560), (200, 450)));
            }
            Store.ApplyPackage("gamescreen-shapes", shapes); Look();
            Check(area, $"with {shapes.Count} drawn shapes: no name covers a name, a symbol, a contact's point, a button, the scale bar or the strip", () =>
            {
                var names = V().ScreenNames.Select(n => n.Rect).ToList();
                var others = V().ScreenButtons.Select(b => b.Rect).Concat(new[] { V().ScreenStripRect, V().ScreenScaleRect }).Concat(V().ScreenSymbols.Select(x => x.Rect)).ToList();
                return names.Count >= 10 && !names.Where((r, i) => names.Skip(i + 1).Any(q => q.IntersectsWith(r))).Any() && !names.Any(r => others.Any(o => o.IntersectsWith(r)))
                    && !names.Any(r => Store.Snapshot().Any(t => !t.Event.IsDrawing && r.Contains(V().View.ToScreen(t.Event.Lat, t.Event.Lon))));
            });
            Save("shapes");
            Store.RemovePackage("gamescreen-shapes");

            V().FollowSelf = true; Look();
            var times = new List<double>();
            for (int i = 0; i < 20; i++) { Look(); times.Add(screen.LastDrawMs); }
            times.Sort();
            Check(area, $"time per picture at 1024 x 827: {times[10]:0.0} ms (middle of 20, longest {times[19]:0.0} ms)", () => times[10] < 250);
            Check(area, "no drawing errors", () => V().PaintErrors == 0);

            Store.Clear(); Look();
            Check(area, "without a position the strip says NO GPS", () => V().ScreenStrip.Count == 1 && V().ScreenStrip[0] == "NO GPS");
            Save("no-gps");

            screen.Dispose();
            Check(area, "switched off: the magic is cleared and the memory let go", () => mem.Read(0) == 0 && mem.Disposed);

            // ---- the setting ----
            Check(area, "the screens are off by default", () => !new Settings().GameScreen);
            var made = new List<ArrayScreenMemory>();
            MainForm.ScreenMemory = () => { var m = new ArrayScreenMemory(); made.Add(m); return m; };
            OpenSettings("set-tablet");
            Tap(PanelButton("Screens inside Arma: off").Rect);
            Check(area, "Settings turns it on: the memory is made and marked", () => Cfg.GameScreen && made.Count == 1 && made[0].Read(0) == 0x43535454
                && File.ReadAllText(Cfg.Path).Contains("GameScreen=true") && Settings.LoadFrom(Cfg.Path).GameScreen);
            made[0].Write(GameScreen.LookTickAt, made[0].Now);
            Check(area, "and its timer draws while the game looks", () => WaitFor(() => made[0].Read(GameScreen.FrameAt) > 0));
            Shot("settings-gamescreen");
            Tap(PanelButton("Screens inside Arma: on").Rect);
            Check(area, "Settings turns it off again: magic cleared", () => !Cfg.GameScreen && made[0].Read(0) == 0 && made[0].Disposed);
        }
        finally
        {
            screen.Dispose();
            MainForm.ScreenMemory = factoryWas; Cfg.GameScreen = false; Map.AlertBanners = new List<AlertBanner>(); Map.ShowMgrsGrid = false;
            Call(Form, "ClosePanel"); Pump(100);
            Map.Layers.RemoveAll(l => { if (l is ReliefLayer) return false; l.Dispose(); return true; });
            if (!string.IsNullOrEmpty(imageryWas)) Call(Form, "TryLoadImagery", imageryWas, true);
            Map.FollowSelf = false;
            foreach (var p in kept.GroupBy(t => t.Package)) Store.ApplyPackage(p.Key, p.Select(t => t.Event));
        }
    }
}
