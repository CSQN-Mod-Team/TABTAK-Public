using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using ArmaTakMap;

/// <summary>The jumpmaster view of the screens inside Arma, from the plan in the real window and your own position.</summary>
static partial class Program
{
    static void JumpScreenChecks()
    {
        const string area = "jumpscreen";
        const int Hidden = 82;   // pixels of 1024 the rig's screen does not show, at each side
        const double lat0 = 39.8500, lon0 = 25.2050;
        Call(Form, "ClosePanel"); Pump(100);
        Call(Form, "ClearHalo");
        string imageryWas = Cfg.Imagery;
        var heightsWere = Map.Elevation; var alertsWere = Map.AlertBanners;
        double viewLat = Map.View.CenterLat, viewLon = Map.View.CenterLon, viewZoom = Map.View.Zoom; bool follows = Map.FollowSelf, grid = Map.ShowMgrsGrid;
        object Get(string name) => typeof(MainForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(Form);
        void Set(string name, object value) => typeof(MainForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(Form, value);
        var hahoWas = Get("_haloHaho"); var windWas = Get("_haloWindSpeed"); var windFromWas = Get("_haloWindFrom");

        Store.Clear();
        var kept = Store.Snapshot().Where(t => t.Package != null).ToList();
        foreach (var t in kept) Store.Remove(t.Event.Uid);
        Call(Form, "TryLoadImagery", Path.Combine(Repo, "tests", "data", "img", "demo.png"), true);
        Map.Elevation = new FlatGround(); Map.ShowMgrsGrid = false; Map.AlertBanners = new List<AlertBanner>();
        Set("_haloHaho", false); Set("_haloWindSpeed", null); Set("_haloWindFrom", null);

        // Metres north and east of the landing point.
        double latM = 1 / 111132.0, lonM = 1 / (111320.0 * Math.Cos(lat0 * Math.PI / 180));
        void Me(double north, double east, double above, double course = 0, double speed = 0)
        {
            double lat = lat0 + north * latM, lon = lon0 + east * lonM, hae = 100 + above + Geoid.Undulation(lat, lon);
            var was = Store.Self?.ReceivedUtc ?? DateTime.MinValue;
            Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", lat, lon, "Viper 1-1", FormattableString.Invariant(
                    $"<environment windSpeed=\"3\" windDirection=\"270\"/><track course=\"{course}\" speed=\"{speed}\"/>"))
                .Replace("hae=\"100\"", FormattableString.Invariant($"hae=\"{hae:0.0}\"")));
            WaitFor(() => Store.Self != null && Store.Self.ReceivedUtc != was && Math.Abs(Store.Self.Event.Lat - lat) < 2e-6 && Math.Abs(Store.Self.Event.Lon - lon) < 2e-6);
        }

        var mem = new ArrayScreenMemory();
        var screen = new GameScreen(Map, mem, false) { JumpOf = state => (JumpView)Call(Form, "JumpNow", state) };
        MapView V() => screen.View;
        uint Frame() => mem.Read(GameScreen.FrameAt);
        void Look() { mem.Now += 300; mem.Write(GameScreen.LookTickAt, mem.Now); screen.Step(); }
        void View(int state) { mem.Write(GameScreen.ViewAt, (uint)state); Look(); Look(); }
        int Front() => (int)mem.Read(GameScreen.FrontAt);
        Bitmap Picture()
        {
            var s = new Size((int)mem.Read(GameScreen.SizesAt + Front() * 8), (int)mem.Read(GameScreen.SizesAt + Front() * 8 + 4));
            var b = new Bitmap(s.Width, s.Height, PixelFormat.Format32bppRgb);
            var d = b.LockBits(new Rectangle(Point.Empty, s), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            for (int y = 0; y < s.Height; y++) Marshal.Copy(mem.Data, GameScreen.HeaderSize + Front() * GameScreen.SlotSize + y * s.Width * 4, d.Scan0 + y * d.Stride, s.Width * 4);
            b.UnlockBits(d);
            return b;
        }
        void Save(string name)
        {
            using (var b = Picture())
            {
                b.Save(Path.Combine(Out, "gamescreen-jump-" + name + ".png"), ImageFormat.Png);
                using (var small = new Bitmap(300, b.Height * 300 / b.Width))
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(b, new Rectangle(Point.Empty, small.Size));
                    small.Save(Path.Combine(Out, "gamescreen-jump-" + name + "-300.png"), ImageFormat.Png);
                }
            }
        }
        bool Is(string status, JumpTone tone) => V().JumpStatus == status && V().Jump?.Tone == tone;
        bool Says(string text) => string.Join(" ", V().JumpTexts.Select(t => t.Text)).Contains(text);   // a long line may be in two
        // Every text and name where the rig's screen shows it, none over another, the panel's inside the panel.
        bool Tidy()
        {
            var texts = V().JumpTexts; var all = RectangleF.FromLTRB(Hidden, 0, 1024 - Hidden, 512);
            return texts.Count > 0 && texts.All(t => all.Contains(t.Rect)) && V().PaintErrors == 0
                && texts.All(a => texts.Count(b => a.Rect.IntersectsWith(b.Rect)) == 1)
                && texts.All(t => t.Rect.Left >= V().JumpPanelRect.Right || t.Rect.Right <= V().JumpPanelRect.Right)
                && V().ScreenNames.All(n => all.Contains(n.Rect) && !n.Rect.IntersectsWith(V().JumpPanelRect))
                && V().ScreenButtons.Count == 0 && V().ScreenStrip.Count == 0;
        }
        bool InMap(double lat, double lon)
        {
            var p = V().View.ToScreen(lat, lon);
            return p.X > V().JumpPanelRect.Right && p.X < 1024 - Hidden && p.Y > 0 && p.Y < 512;
        }
        bool Fits() => V().Jump.Fit.All(p => InMap(p.Lat, p.Lon)) && InMap(Store.Self.Event.Lat, Store.Self.Event.Lon);
        float Capital() => V().JumpTexts[0].Rect.Height / (512f / 220);
        bool Green(Bitmap b, int x, int y) { var c = b.GetPixel(x, y); return c.G > 150 && c.R < 80 && c.B < 130; }
        void State(string name, string what, Func<bool> test)
        {
            Check(area, what + ": " + string.Join(" / ", V().JumpTexts.Select(t => t.Text)), () => test() && Tidy());
            Save(name);
        }

        try
        {
            mem.Write(GameScreen.WidthAt, 1024); mem.Write(GameScreen.HeightAt, 512);
            Me(-1500, -5000, 0);
            Look(); Look();
            var usual = (V().View.CenterLat, V().View.CenterLon, V().View.Zoom, V().FollowSelf);
            View(1);
            State("noplan", "no jump planned", () => Is("NO JUMP PLANNED", JumpTone.Neutral) && Says("Plan it in HALO/HAHO") && V().Jump.Halo == null);

            Set("_haloLz", (GeoPoint?)new GeoPoint(lat0, lon0));
            Call(Form, "HaloTick");
            var plan = (HaloPlan)Get("_haloPlan");
            double releaseEast = (plan.Release.Lon - lon0) / lonM;
            var windowView = (Map.View.CenterLat, Map.View.CenterLon, Map.View.Zoom);
            Look();
            State("ready", "on the ground", () => Is("READY", JumpTone.Neutral) && Says("km") && Says("Exit 20,000 ft") && Says("Run in 090°") && Fits() && Capital() >= 24);
            Check(area, "the plan is worked out without Guide me, and the window is left alone", () => Map.HaloLabel == "" && !(bool)Get("_haloGuiding")
                && (Map.View.CenterLat, Map.View.CenterLon, Map.View.Zoom) == windowView);
            Check(area, "the panel is the left 42 % of what the rig shows", () => Math.Abs(V().JumpPanelRect.Width - (Hidden + 0.42f * (1024 - 2 * Hidden))) <= 1 && V().JumpPanelRect.Height == 512);

            Me(120, releaseEast - 6000, 6096, 87, 80);
            Look();
            State("runin", "run in, with distance and countdown", () => Is("RUN IN", JumpTone.Neutral) && (Says("5.99 km") || Says("6.00 km")) && Says("75 s") && Says("right") && Says("Track 087°\u2192090°") && Says("At 20,000 ft") && Fits());

            Me(0, releaseEast - 1500, 6096, 90, 80);
            Look();
            State("standby", "stand by", () => Is("STAND BY", JumpTone.Wait) && Says("19 s") && Says("On line") && Fits());

            Me(100, releaseEast, 6096, 90, 80);
            Look();
            State("go", "GO at the release point", () => Is("GO", JumpTone.Go) && Says("At release") && Says("Hold 09") && Fits() && Capital() >= 24);
            Check(area, "GO has a green border round the whole picture", () =>
            {
                using (var b = Picture())
                    return new[] { new Point(2, 256), new Point(Hidden + 8, 300), new Point(1021, 256), new Point(1023 - Hidden - 8, 256), new Point(700, 2), new Point(700, 509) }.All(p => Green(b, p.X, p.Y));
            });
            uint ring = mem.Read(GameScreen.WriteAt); var seen = (V().View.CenterLat, V().View.CenterLon, V().View.Zoom);
            foreach (var (kind, a, b) in new[] { (1, 50000, 30000), (2, 4, 0), (1, 3000, 9000) })
            {
                uint w = mem.Read(GameScreen.WriteAt); int at = GameScreen.RingAt + (int)(w % 32) * 16;
                mem.Write(at, (uint)kind); mem.Write(at + 4, (uint)a); mem.Write(at + 8, (uint)b); mem.Write(GameScreen.WriteAt, w + 1);
            }
            mem.Write(GameScreen.LookAt, 1); mem.Write(GameScreen.LookXAt, 40000); mem.Write(GameScreen.LookYAt, 30000);
            Look();
            Check(area, "presses, zooms and the pointer do nothing, and are taken from the ring", () => mem.Read(GameScreen.ReadAt) == ring + 3
                && (V().View.CenterLat, V().View.CenterLon, V().View.Zoom) == seen && V().Gaze == null && V().SelectedUid == null);
            mem.Write(GameScreen.LookAt, 0);

            Me(0, releaseEast + 300, 6096, 90, 80);
            Look();
            State("past", "past the release point, still in reach", () => Is("GO", JumpTone.Go) && Says("Past by 30") && Fits());

            Me(0, releaseEast + 4000, 6096, 90, 80);
            Look();
            State("nogo", "too far past", () => Is("NO GO", JumpTone.Bad) && Says("Go round") && Says("Past by 4") && Fits() && Capital() >= 24);

            Me(0, releaseEast - 3000, 6096, 270, 80);
            Look();
            State("torelease", "flying away", () => Is("TO RELEASE", JumpTone.Neutral) && Says("3.00 km") && Says("090°") && Fits());

            View(2);
            Me(0, -1000, 2000);
            Look();
            State("freefall", "falling", () => Is("FREEFALL", JumpTone.Neutral) && Says("6,562 ft") && Says("Open at 3,000 ft") && Fits() && Capital() >= 24);
            Me(0, -1000, 900);
            Look();
            State("opennow", "at the opening height", () => Is("OPEN NOW", JumpTone.Go) && Says("2,953 ft") && Fits());

            View(3);
            Me(0, -900, 600);
            Look();
            State("canopy", "under canopy, with height in hand", () => Is("HOLD 090°T", JumpTone.Go) && Says("+3") && Says("Makes it") && Says("To LZ") && Says("1,968 ft") && !Says("Wind") && Fits() && Capital() >= 20);
            Me(100, 800, 600);
            Look();
            State("short", "under canopy, short", () => V().JumpStatus.StartsWith("HOLD ") && V().Jump.Tone == JumpTone.Bad && Says("SHORT") && Fits());
            Me(20, 20, 80);
            Look();
            State("landing", "over the landing point", () => Is("LAND INTO WIND", JumpTone.Wait) && Says("270°T") && Fits() && V().View.Zoom <= 17);

            Set("_haloWindSpeed", (double?)8); Set("_haloWindFrom", (double?)270);
            Me(0, 800, 600);
            Look();
            State("wind", "a wind the canopy can't fly against", () => Is("WIND TOO STRONG", JumpTone.Bad));
            Set("_haloWindSpeed", null); Set("_haloWindFrom", null);

            Me(0, -900, 600);
            Map.AlertBanners = new List<AlertBanner> { new AlertBanner { Text = "911 ALERT from Viper 1-2, a long way off the screen", Title = "911 ALERT Viper 1-2" } };
            Look();
            State("alert", "an alert is one line along the bottom of the map", () => Says("911 ALERT") && V().JumpTexts.Any(t => t.Text.StartsWith("911") && t.Rect.Top > 450 && t.Rect.Left > V().JumpPanelRect.Right));
            Map.AlertBanners = new List<AlertBanner>();

            mem.Write(GameScreen.LightAt, 2); Look();
            State("night", "at night", () => Says("Makes it"));
            mem.Write(GameScreen.LightAt, 0);

            Set("_haloOpenFt", 30000.0); View(1);
            State("badplan", "a plan with a problem", () => Is("NO PLAN", JumpTone.Bad) && Says("canopy"));
            Set("_haloOpenFt", 3000.0);

            Store.Remove("SELF-1"); Look();
            State("nogps", "no own position", () => Is("NO GPS", JumpTone.Wait));

            Me(-1500, -5000, 0);
            uint frames = Frame(); View(0);
            Check(area, "back to the map: the usual screen, with its zoom, place and lock as before", () => Frame() > frames && V().Jump == null
                && V().ScreenButtons.Count == 4 && V().ScreenStrip.Count > 0 && V().View.Zoom == usual.Zoom && V().FollowSelf == usual.FollowSelf && V().PaintErrors == 0);
            Call(Form, "HaloTick"); V().FollowSelf = false; V().CenterOn(lat0, lon0 - 0.012); V().View.Zoom = 14; Look();
            Check(area, "the plan shows on the ordinary screen too", () => V().Halo != null && V().Halo == Map.Halo && !V().Halo.Quiet);
            Save("map");
            var place = (V().View.CenterLat, V().View.CenterLon, V().View.Zoom);
            View(99);
            Check(area, "an unknown view number is the map", () => V().Jump == null && V().ScreenButtons.Count == 4);
            View(3); View(0);
            Check(area, "and a place you had moved to is there again after the jump view", () => !V().FollowSelf
                && (V().View.CenterLat, V().View.CenterLon, V().View.Zoom) == place);
        }
        finally
        {
            screen.Dispose();
            Call(Form, "ClearHalo"); Set("_haloHaho", hahoWas); Set("_haloWindSpeed", windWas); Set("_haloWindFrom", windFromWas); Set("_haloOpenFt", 3000.0);
            Map.Elevation = heightsWere; Map.AlertBanners = alertsWere; Map.ShowMgrsGrid = grid;
            Map.Layers.RemoveAll(l => { if (l is ReliefLayer) return false; l.Dispose(); return true; });
            if (!string.IsNullOrEmpty(imageryWas)) Call(Form, "TryLoadImagery", imageryWas, true);
            Map.FollowSelf = follows; Map.View.CenterLat = viewLat; Map.View.CenterLon = viewLon; Map.View.Zoom = viewZoom;
            foreach (var p in kept.GroupBy(t => t.Package)) Store.ApplyPackage(p.Key, p.Select(t => t.Event));
        }
    }
}
