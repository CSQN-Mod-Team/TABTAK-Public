using System;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>The docked tablet: the map stays on yourself, and undocking brings the earlier view back.</summary>
static partial class Program
{
    static void DockedChecks()
    {
        const string area = "docked";
        const double lat = 39.8500, lon = 25.2050, farLat = 39.9000, farLon = 25.3000;
        bool Near(double a, double b, double la, double lo) => Math.Abs(a - la) < 1e-6 && Math.Abs(b - lo) < 1e-6;
        bool At(double la, double lo) => Near(Map.View.CenterLat, Map.View.CenterLon, la, lo);
        void Me(double la, double lo) { Send(Cfg.SelfPort, Ev("SELF-1", "a-f-G-U-C", la, lo, "Me")); WaitFor(() => Store.Self != null && Near(Store.Self.Event.Lat, Store.Self.Event.Lon, la, lo)); Repaint(); }

        Call(Form, "ClosePanel"); Pump(100);
        Me(lat, lon);
        Map.FollowSelf = false; Map.CenterOn(farLat, farLon); Map.View.Zoom = 15; Repaint();
        Check(area, "undocked, the map stays where it was moved to", () => !Map.FollowSelf && At(farLat, farLon));

        // The top bar's buttons are 56 design px apart, drawn at 0.9 of that, and at 0.81 while docked.
        float BarStep()
        {
            var xs = ((System.Collections.Generic.List<(Rectangle rect, string id)>)Field(Map, "_buttons"))
                .Where(b => b.id == "menu" || b.id.StartsWith("tool:")).Select(b => b.rect.X).OrderBy(x => x).ToList();
            return (xs[xs.Count - 1] - xs[0]) / (float)(xs.Count - 1) / Map.DpiScale;
        }
        bool NoneShareATap()
        {
            var r = ((System.Collections.Generic.List<(Rectangle rect, string id)>)Field(Map, "_buttons")).Select(b => b.rect).ToList();
            return !r.Where((x, i) => r.Skip(i + 1).Any(y => { var o = Rectangle.Intersect(x, y); return o.Width > 1 && o.Height > 1; })).Any();
        }

        // The tablet's host window is a stand-in: only its handle and TABTAK's size matter.
        var hostWas = DockWatch.HostOf; var sizeWas = Form.ClientSize;
        var host = new IntPtr(4242);
        void Resize(int w, int h) { Form.ClientSize = new Size(w, h); Pump(1200); Repaint(); }
        try
        {
        Resize(500, 300);
        Check(area, "a small window on the desktop is not docked", () => !Map.Docked && At(farLat, farLon));
        DockWatch.HostOf = _ => host; Resize(1200, 700);
        Check(area, "in the tablet at full size it is not docked", () => !Map.Docked && At(farLat, farLon));
        Check(area, "in the tablet at full size the buttons are their usual size", () => !Map.SmallButtons && Math.Abs(BarStep() - 50.4f) <= 1);
        Resize(1100, 640);
        Check(area, "a slightly smaller tablet is not docked", () => !Map.Docked);
        Resize(500, 300);
        Check(area, "the small tablet is noticed as docked", () => Map.Docked);
        bool pad = Cfg.PanPad; Cfg.PanPad = true; Map.ShowPanPad = true; Resize(700, 520);
        Check(area, "docked, the buttons are 10% smaller, and no two share a tap", () => Map.SmallButtons && Math.Abs(BarStep() - 45.36f) <= 1 && NoneShareATap());
        Shot("docked-buttons");
        Cfg.PanPad = pad; Map.ShowPanPad = pad; Resize(500, 300);
        Check(area, "docking centres the map on yourself, at the same zoom", () => Map.FollowSelf && At(lat, lon) && Map.View.Zoom == 15);
        Me(lat + 0.001, lon + 0.001);
        Check(area, "docked, the map moves with you", () => At(lat + 0.001, lon + 0.001));
        Map.FollowSelf = false; Map.Pan(200, 150); Repaint();
        Check(area, "docked, dragging doesn't move the map off you", () => Map.FollowSelf && At(lat + 0.001, lon + 0.001));
        TapButton("self"); Repaint();
        Check(area, "docked, the locate button doesn't unlock it", () => Map.FollowSelf && At(lat + 0.001, lon + 0.001));
        Map.FollowSelf = false; Map.CenterOn(farLat, farLon); Repaint();
        Check(area, "docked, Centre on map for something else doesn't move it off you", () => At(lat + 0.001, lon + 0.001));
        Map.ZoomBy(-2); Repaint();
        Check(area, "docked, zoom works and stays centred on you", () => Map.View.Zoom == 13 && At(lat + 0.001, lon + 0.001));
        Shot("docked");

        // The R25 phone, docked: the tablet leaves TABTAK about 470 x 183. Hosted, the window's smallest size doesn't count.
        var minWas = Form.MinimumSize; Form.MinimumSize = Size.Empty;
        try
        {
            Rectangle Button(string id) => ((System.Collections.Generic.List<(Rectangle, string)>)Field(Map, "_buttons")).Where(b => b.Item2 == id).Select(b => b.Item1).FirstOrDefault();
            bool Apart(params string[] ids) => ids.All(a => !Button(a).IsEmpty && Map.ClientRectangle.Contains(Button(a)) && ids.All(b => a == b || !Button(a).IntersectsWith(Button(b))));
            foreach (var size in new[] { new Size(470, 183), new Size(620, 250) })
            {
                Resize(size.Width, size.Height);
                Check(area, $"on the docked phone ({size.Width}x{size.Height}) the map is clear: zoom, the grid and the menu, none over another, no north, locate or tools",
                    () => Map.Height == size.Height && Map.CleanDocked && Apart("in", "out", "goto", "menu") && Button("north").IsEmpty && Button("self").IsEmpty && !Buttons().Keys.Any(k => k.StartsWith("tool:")));
                Shot("r25-docked-" + size.Width);
                ShowPageNow("menu"); Repaint();
                Check(area, "with a panel open they still fit", () => Apart("in", "out", "menu"));
                Shot("r25-docked-" + size.Width + "-menu");
                Call(Form, "ClosePanel"); Pump(200);

                // With "Clear map" off the phone keeps the buttons it had.
                Cfg.DockedClean = false; Pump(600); Repaint();
                Check(area, $"clear map off ({size.Width}x{size.Height}): north, locate, zoom, the grid and the menu all fit, none over another",
                    () => !Map.CleanDocked && Apart("north", "self", "in", "out", "goto", "menu"));
                ShowPageNow("menu"); Repaint();
                Check(area, "and with a panel open they still fit", () => Apart("north", "self", "in", "out", "menu"));
                Call(Form, "ClosePanel"); Pump(200);
                Cfg.DockedClean = true; Pump(600); Repaint();
            }
            Resize(1306, 536);
            Check(area, "on the phone at full size the zoom buttons are under the others", () => Button("in").Top >= Button("self").Bottom);
            Shot("r25-full");
        }
        finally { Form.MinimumSize = minWas; }
        Resize(1200, 700);
        Check(area, "the full size tablet is noticed as undocked", () => !Map.Docked);
        Check(area, "undocking goes back to the earlier place and zoom, not following", () => !Map.FollowSelf && At(farLat, farLon) && Map.View.Zoom == 15);

        Map.FollowSelf = true; Repaint();
        Resize(500, 300); Resize(1200, 700); Me(lat, lon);
        Check(area, "if the map followed you before docking, it still does after undocking", () => Map.FollowSelf && At(lat, lon));
        Map.FollowSelf = false;

        Map.CenterOn(farLat, farLon); Repaint();
        Resize(500, 300); Map.ForgetUndockedView(); Resize(1200, 700); Me(lat, lon);
        Check(area, "when the terrain changed while docked, undocking stays on yourself, not the old terrain", () => !Map.Docked && Map.FollowSelf && At(lat, lon));
        Map.FollowSelf = false;

        Resize(500, 300); DockWatch.HostOf = _ => new IntPtr(77); Resize(501, 300);
        Check(area, "moved to another tablet window, the size of the first one doesn't count", () => !Map.Docked);
        DockWatch.HostOf = _ => host; Resize(500, 300);
        Check(area, "back in the first one, small, it is docked again", () => Map.Docked);
        Cfg.DockedFollow = false; Pump(600);
        Check(area, "turned off in Settings, the small tablet can be moved about", () => !Map.Docked && !Map.FollowSelf);
        Check(area, "its buttons are still the smaller ones", () => Map.SmallButtons);
        }
        finally { DockWatch.HostOf = hostWas; Cfg.DockedFollow = true; Cfg.DockedClean = true; Form.ClientSize = sizeWas; Pump(1200); Map.FollowSelf = false; }
        Check(area, "taken out to the desktop it is not docked", () => !Map.Docked && !Map.SmallButtons);
    }
}
