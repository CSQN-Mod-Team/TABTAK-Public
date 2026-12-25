using System;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// ATAK's team colours and roles, as carried in a position report's &lt;__group name role&gt;. TABTAK can draw
    /// players as ATAK does, a dot of the team colour with the role's letters in it, and the player can pick both.
    /// The dots are drawn by TABTAK (MapView.DrawTeamDot); no ATAK artwork is used.
    /// </summary>
    public static class TeamDots
    {
        /// <summary>ATAK's team colours, by the names it sends, with their 0xRRGGBB value.</summary>
        public static readonly (string Name, int Rgb)[] Colours =
        {
            ("White", 0xFFFFFF), ("Yellow", 0xFFFF00), ("Orange", 0xFF7700), ("Magenta", 0xFF00FF), ("Red", 0xFF0000),
            ("Maroon", 0x7F0000), ("Purple", 0x7F007F), ("Dark Blue", 0x00007F), ("Blue", 0x0000FF), ("Cyan", 0x00FFFF),
            ("Teal", 0x007F7F), ("Green", 0x00FF00), ("Dark Green", 0x007F00), ("Brown", 0xA0714F),
        };

        /// <summary>ATAK's roles and the letters in the dot. A team member's dot is plain.</summary>
        public static readonly (string Name, string Letters)[] Roles =
        {
            ("Team Member", ""), ("Team Lead", "TL"), ("HQ", "HQ"), ("Sniper", "S"), ("Medic", "+"),
            ("Forward Observer", "FO"), ("RTO", "R"), ("K9", "K9"),
        };

        /// <summary>ATAK's own default, for a role picked without a colour.</summary>
        public const string DefaultColour = "Cyan";

        // ArmaTAK writes "DarkBlue" where ATAK writes "Dark Blue": spaces and capitals don't count.
        static bool Same(string a, string b) => string.Equals((a ?? "").Replace(" ", ""), b.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

        /// <summary>The colour's name as ATAK writes it, or "" when it isn't one of them.</summary>
        public static string Colour(string name) => Colours.FirstOrDefault(c => Same(name, c.Name)).Name ?? "";

        /// <summary>The role's name as ATAK writes it, or "" when it isn't one of them.</summary>
        public static string Role(string name) => Roles.FirstOrDefault(r => Same(name, r.Name)).Name ?? "";

        public static bool TryRgb(string name, out int rgb)
        {
            foreach (var c in Colours) if (Same(name, c.Name)) { rgb = c.Rgb; return true; }
            rgb = 0; return false;
        }

        public static string Letters(string role) => Roles.FirstOrDefault(r => Same(role, r.Name)).Letters ?? "";
    }
}
