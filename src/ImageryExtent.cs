using System;
using System.Linq;

namespace ArmaTakMap
{
    public partial class MainForm
    {
        /// <summary>
        /// Where "Zoom to imagery" goes on an online map, which states no extent of its own: the terrain the map was
        /// made for (by its file name, or the terrain in Arma when the map covers it), as listed in an elevation
        /// folder's index.json. North, south, east, west; null when unknown, as for a whole-theatre map.
        /// </summary>
        double[] ImageryTerrainExtent()
        {
            var map = AllMaps().FirstOrDefault(IsCurrent);
            if (map == null) return null;
            // The same folders, in the same order, as the elevation that follows the terrain.
            var terrains = new[] { TerrainElevation.Root(_settings) }
                .Concat(Plugins.PluginPacks.ElevationRoots)
                .Concat(new[] { Bundle.Elevation(Settings.ExeDir) })
                .SelectMany(TerrainElevation.Index).Where(t => t.HasBounds).ToList();
            var e = TerrainElevation.ForWorld(terrains, map.World)
                    ?? (Terrain.IsFor(map, CurrentWorld) ? TerrainElevation.ForWorld(terrains, CurrentWorld) : null);
            return e == null ? null : new[] { e.North, e.South, e.East, e.West };
        }
    }
}
