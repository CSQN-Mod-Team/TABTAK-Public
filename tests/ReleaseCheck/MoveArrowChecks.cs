using System;
using System.Drawing;
using System.Drawing.Imaging;
using ArmaTakMap;

/// <summary>The arrow beside the icon of a moving unit (src/MoveArrow.cs).</summary>
static partial class Program
{
    static void MoveArrowChecks()
    {
        const string area = "move arrows";
        if (Map.Side.Open) { Call(Form, "ClosePanel"); Pump(200); }
        Map.FollowSelf = false;
        Map.Store.Clear();
        const double lat = 38.36, lon = 24.21;   // open sea, clear of what earlier checks left
        Map.CenterOn(lat, lon); Map.View.Zoom = 16;
        Action<double, double, string> Unit = (speed, course, team) => Map.Store.Apply(new CotEvent
        {
            Uid = "MOVE-1", Type = "a-f-G-U-C-I", Callsign = "Mover", HideLabel = true, Lat = lat, Lon = lon, Speed = speed, Course = course,
            GroupName = team, GroupRole = team == "" ? "" : "Team Member", Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5)
        }, FeedRole.Team);
        Func<Bitmap> Shoot = () => { Repaint(); return Capture("move-arrow"); };
        // How many pixels differ from the picture of it standing, just beyond the icon to the right (+1) or left (-1).
        Func<Bitmap, Bitmap, int, int> Changed = (a, b, side) =>
        {
            var p = Map.View.ToScreen(lat, lon);
            float k = Form.DeviceDpi / 96f;
            int n = 0;
            for (int dx = (int)(17 * k); dx <= (int)(30 * k); dx++)
                for (int dy = (int)(-5 * k); dy <= (int)(5 * k); dy++)
                    if (a.GetPixel((int)Math.Round(p.X) + side * dx, (int)Math.Round(p.Y) + dy) != b.GetPixel((int)Math.Round(p.X) + side * dx, (int)Math.Round(p.Y) + dy)) n++;
            return n;
        };

        Unit(0, 90, "");
        using (var standing = Shoot())
        {
            Unit(3, 90, "");
            using (var east = Shoot())
                Check(area, $"a unit moving east has an arrow on its right ({Changed(standing, east, 1)} pixels, {Changed(standing, east, -1)} on the left)",
                    () => Changed(standing, east, 1) > 20 && Changed(standing, east, -1) == 0);
            Unit(3, 270, "");
            using (var west = Shoot())
                Check(area, "the arrow turns with the course", () => Changed(standing, west, -1) > 20 && Changed(standing, west, 1) == 0);
            Unit(0.1, 270, "");
            using (var still = Shoot())
                Check(area, "a unit standing still has no arrow", () => Changed(standing, still, -1) == 0 && Changed(standing, still, 1) == 0);
        }

        bool dots = Map.ShowTeamDots;
        Map.ShowTeamDots = true;
        Unit(0, 90, "Cyan");
        using (var standing = Shoot())
        {
            Unit(3, 90, "Cyan");
            using (var east = Shoot())
                Check(area, "a moving team dot has an arrow too", () => Changed(standing, east, 1) > 10);
        }
        Map.ShowTeamDots = dots;

        Map.Store.Apply(new CotEvent { Uid = "MOVE-X", Type = "t-x-d-d", DeleteTarget = "MOVE-1" }, FeedRole.Team);
        Map.View.Zoom = 15; Repaint();
    }
}
