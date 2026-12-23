using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>GARS grid: menu tile, Maps page, cell size by zoom, names, one grid at a time.</summary>
static partial class Program
{
    static void GarsChecks()
    {
        const string area = "gars grid";
        Check(area, "off by default, and not added to the top bar", () => !new Settings().GarsGrid && !new Settings().Toolbar.Contains("garsgrid"));
        if (Map.Side.Open) { Call(Form, "ClosePanel"); Pump(200); }
        Map.FollowSelf = false; Map.ShowRangeBearing = false; Map.GotoMark = null;
        if (Map.ShowMgrsGrid) Call(Form, "ToggleGrid");
        const double lat = 39.853, lon = 25.208;   // Altis: 411LV16
        Map.CenterOn(lat, lon); Map.View.Zoom = 11; Repaint();
        var before = Capture("gars-off");

        OpenTile("MGRS grid"); Pump(100);
        OpenTile("GARS grid");
        Check(area, "the GARS grid tile turns it on, turns the MGRS grid off, and saves both at once",
            () => Map.ShowGarsGrid && !Map.ShowMgrsGrid && Settings.LoadFrom(Cfg.Path).GarsGrid && !Settings.LoadFrom(Cfg.Path).MgrsGrid);
        Call(Form, "ClosePanel"); Pump(100); Repaint();
        var shot = Capture("gars-5min");

        // A line is really drawn: the meridian nearest the middle got lighter than the same view without the grid.
        var line = Map.LastGars.Lines.Where(l => l.Meridian).OrderBy(l => Math.Abs(l.Value - lon)).First();
        int x = (int)Math.Round(Map.View.ToScreen(lat, line.Value).X), hits = 0, tries = 0;
        for (int y = 130; y < shot.Height - 150; y += 10)
        {
            tries++;
            if (Enumerable.Range(-2, 5).Any(dx => { var c = shot.GetPixel(x + dx, y); var c0 = before.GetPixel(x + dx, y); return c.R + c.G + c.B - c0.R - c0.G - c0.B > 150; })) hits++;
        }
        Check(area, $"lines are drawn on the map ({hits} of {tries} samples on a meridian clearly lighter)", () => tries > 10 && hits >= tries * 0.6);
        before.Dispose(); shot.Dispose();

        foreach (var (zoom, step, name) in new[] { (8.2, 30, "411LV"), (9.2, 15, "411LV1"), (11.0, 5, "411LV16"), (16.0, 5, "411LV16") })
        {
            Map.View.Zoom = zoom; Repaint();
            var labels = Map.GridLabels.ToList();
            Check(area, $"zoom {zoom}: {step} minute cells (got {Map.LastGars?.Step}), {name} is named ({string.Join(" ", labels.Select(l => l.Text).Take(8))})",
                () => Map.LastGars.Step == step && labels.Any(l => l.Text == name));
            Check(area, $"zoom {zoom}: each name lies in its own cell, inside the map, none overlapping", () =>
                labels.All(l =>
                {
                    Map.View.FromScreen(l.Rect.X + l.Rect.Width / 2, l.Rect.Y + l.Rect.Height / 2, out double la, out double lo);
                    return GarsGrid.FromLatLon(la, lo, step) == l.Text && l.Rect.Left >= 0 && l.Rect.Right <= Map.Width - Map.SideWidth && l.Rect.Top >= 56 && l.Rect.Bottom <= Map.Height;
                }) && !labels.Where((r, i) => labels.Skip(i + 1).Any(q => q.Rect.IntersectsWith(r.Rect))).Any());
            Capture("gars-zoom-" + zoom.ToString(System.Globalization.CultureInfo.InvariantCulture)).Dispose();
        }
        Map.View.Zoom = 4; Repaint();
        Check(area, "far out: no lines, and a line of text says to zoom in", () => Map.LastGars.Lines.Count == 0 && Map.GridLabels.Count == 1 && Map.GridLabels[0].Text.Contains("zoom in"));
        Map.View.Zoom = 10.4; Directory.CreateDirectory(Path.Combine(Out, "guide")); Shot("gars-grid");

        OpenTile("Maps");
        Tap(PanelButton("● GARS grid").Rect); Pump(200);
        Check(area, "Maps > GARS grid lines turns it off", () => !Map.ShowGarsGrid && !Cfg.GarsGrid && Map.LastGars == null);
        Tap(PanelButton("○ GARS grid").Rect); Pump(200);
        Tap(PanelButton("○ MGRS grid lines").Rect); Pump(200); Repaint();
        Check(area, "turning MGRS grid lines on takes GARS off", () => Map.ShowMgrsGrid && !Map.ShowGarsGrid && Map.LastGars == null && Map.LastGrid != null);
        Capture("gars-maps-page").Dispose();
        Call(Form, "ToggleGrid"); Call(Form, "ClosePanel"); Pump(100);
        Map.View.Zoom = 15; Repaint();
    }
}
