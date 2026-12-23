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

        Map.Docked = true; Repaint();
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

        Map.Docked = false; Repaint();
        Check(area, "undocking goes back to the earlier place and zoom, not following", () => !Map.FollowSelf && At(farLat, farLon) && Map.View.Zoom == 15);

        Map.FollowSelf = true; Repaint();
        Map.Docked = true; Repaint(); Map.Docked = false; Me(lat, lon);
        Check(area, "if the map followed you before docking, it still does after undocking", () => Map.FollowSelf && At(lat, lon));
        Map.FollowSelf = false;
    }
}
