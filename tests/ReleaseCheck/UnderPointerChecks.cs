using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using ArmaTakMap;

/// <summary>
/// The map also moves while the mouse pointer stays where it is: it follows you, goes to a grid, zooms. What is shown
/// for the pointer must then be for the ground that is under it now.
/// </summary>
static partial class Program
{
    static void UnderPointerChecks()
    {
        const string area = "under pointer";
        if (Map.Side.Open) { Call(Form, "ClosePanel"); Pump(200); }
        bool follow = Map.FollowSelf, rb = Map.ShowRangeBearing;
        double zoom = Map.View.Zoom, viewLat = Map.View.CenterLat, viewLon = Map.View.CenterLon;
        var me = Store.Self?.Event;
        void Walk(double lat, double lon)
        {
            Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", lat, lon, "Me"));
            WaitFor(() => Store.Self != null && Math.Abs(Store.Self.Event.Lat - lat) < 1e-6 && Math.Abs(Store.Self.Event.Lon - lon) < 1e-6);
            Repaint();
        }
        string Grid(Point p) => Mgrs.FromLatLon(LatAt(p), LonAt(p));
        string Centre() => Mgrs.FromLatLon(Map.View.CenterLat, Map.View.CenterLon);
        bool Shows(string grid) => Map.Readout.StartsWith(grid, StringComparison.Ordinal);

        // The map follows you; the mouse stays where it is.
        const double lat0 = 39.8533, lon0 = 25.21;
        var at = new Point(Map.Width / 2 + 190, Map.Height / 2 - 130);
        Map.FollowSelf = true; Map.ShowRangeBearing = true; Map.View.Zoom = 15;
        Walk(lat0, lon0); Hover(at);
        string first = Grid(at);
        Check(area, "the box at the bottom left shows the grid under the pointer: " + Map.Readout, () => Shows(first));
        Walk(lat0 + 0.02, lon0 + 0.01);
        var shot = Capture("under-pointer");
        Check(area, $"you move on and the map with you: the box shows the ground that is under the pointer now ({Map.Readout}, wanted {Grid(at)}, was {first})",
            () => Grid(at) != first && Shows(Grid(at)));
        double range = GeoMath.Distance(Store.Self.Event.Lat, Store.Self.Event.Lon, LatAt(at), LonAt(at));
        Check(area, $"and the range and bearing line still ends at the pointer ({Map.RbNow}, wanted {range:0} m)",
            () => Math.Abs(Map.RbRange - range) < 1 && Painted(shot, at, MapView.RbColor));
        shot.Dispose();
        Map.ShowRangeBearing = false; Map.FollowSelf = false;

        // Everything else that moves the map without the mouse.
        foreach (var (what, move) in new (string, Action)[]
                 {
                     ("Go to", () => Map.CenterOn(lat0, lon0)),
                     ("a zoom button", () => Map.ZoomBy(1)),
                     ("a pan button", () => Map.Pan(300, 0)),
                 })
        {
            Hover(at); first = Grid(at);
            move(); Repaint();
            Check(area, $"{what}: the box shows the ground that is under the pointer now ({Map.Readout}, wanted {Grid(at)}, was {first})", () => Grid(at) != first && Shows(Grid(at)));
        }

        // The mouse drags the map.
        void Drag(Point from, params Point[] steps)
        {
            MouseEv("OnMouseDown", MouseButtons.Left, from);
            foreach (var p in steps) MouseEv("OnMouseMove", MouseButtons.Left, p);
            MouseEv("OnMouseUp", MouseButtons.Left, steps[steps.Length - 1]);
            Repaint();
        }
        Hover(at);
        Point half = new Point(at.X - 60, at.Y + 30), to = new Point(at.X - 160, at.Y + 90);
        Drag(at, half, to);
        Check(area, $"after a drag the box shows the ground under the pointer ({Map.Readout}, wanted {Grid(to)})", () => Shows(Grid(to)));

        // A shape that is being drawn goes on to the pointer.
        var tool = new ShapeTool(); tool.SetKind("rbline");
        Map.CenterOn(lat0, lon0); Repaint();
        tool.Tap(lat0, lon0, false, false); Map.Drawing = tool; Hover(at);
        string Leg() => MapView.RbLineText(tool.Build(new GeoPoint(LatAt(at), LonAt(at))));
        string leg = Leg();
        Check(area, "a line that is being drawn goes on to the pointer: " + leg, () => Map.MeasureLabels.Contains(leg));
        Map.CenterOn(lat0 + 0.004, lon0); Repaint();
        Check(area, $"also when the map has moved under it ({string.Join(" | ", Map.MeasureLabels)}, wanted {Leg()})", () => Leg() != leg && Map.MeasureLabels.Contains(Leg()));
        tool.SetKind("free"); Hover(at); tool.Tap(LatAt(at), LonAt(at), false, false);
        Drag(at, half, to);
        Check(area, $"dragging the map while drawing free-hand adds nothing to the line ({tool.Pts.Count} points)", () => tool.Following && tool.Pts.Count == 1);
        Map.Drawing = null;

        // The pointer is not over the map.
        var right = new Point(Map.Width - 60, 300);
        Hover(right); OpenMenu();
        Check(area, $"a panel opens over the pointer: the box shows the map's centre ({Map.Readout}, wanted {Centre()})", () => right.X >= Map.Width - Map.SideWidth && Shows(Centre()));
        Call(Form, "ClosePanel"); Pump(100); Repaint();
        Check(area, "the panel is gone: the ground under the pointer again", () => Shows(Grid(right)));
        Hover(at);
        typeof(Control).GetMethod("OnMouseLeave", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Map, new object[] { EventArgs.Empty }); Repaint();
        Check(area, "the pointer has left: the map's centre", () => Shows(Centre()));

        if (me != null) Walk(me.Lat, me.Lon);
        Map.ShowRangeBearing = rb; Map.FollowSelf = follow; Map.View.Zoom = zoom; Map.CenterOn(viewLat, viewLon); Repaint();
    }
}
