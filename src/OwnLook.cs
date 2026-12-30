using System;
using System.Collections.Generic;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// One player, two senders: their own TABTAK through the TAK Server, and ArmaTAK on this PC (or a relay) with the
    /// mission's defaults. Taken in turn, the icon flips between the two. On foot, the symbol, colour, role and name
    /// the player sends themselves stay, and only the rest (the position) comes from the other report. In a vehicle the
    /// game knows better: its name and label come from ArmaTAK.
    /// </summary>
    sealed class OwnLook
    {
        sealed class Seen
        {
            public string Type, Callsign, GroupName, GroupRole, DotColour, SymbolWords, VehicleLabel, Endpoint;
            public bool Vehicle;
            public DateTime Until;
        }
        readonly Dictionary<string, Seen> _own = new Dictionary<string, Seen>(), _local = new Dictionary<string, Seen>();
        // Players whose TABTAK is quiet and whom the Arma server sends: its copies say they can be messaged.
        readonly Dictionary<string, Seen> _reach = new Dictionary<string, Seen>();
        const string NoRole = "Team Member";   // what a TABTAK sends for a player who picked no role

        static bool Vehicle(CotEvent e) => e.InVehicle || e.VehicleLabel != ""
            || e.Type.StartsWith("a-f-A", StringComparison.Ordinal) || e.Type.StartsWith("a-f-S", StringComparison.Ordinal) || e.Type.StartsWith("a-f-G-E", StringComparison.Ordinal);

        static Seen Look(CotEvent e, DateTime until) => new Seen
        {
            Type = e.Type, Callsign = e.Callsign, GroupName = e.GroupName, GroupRole = e.GroupRole, DotColour = e.DotColour,
            SymbolWords = e.SymbolWords, VehicleLabel = e.VehicleLabel, Endpoint = e.Endpoint, Vehicle = Vehicle(e), Until = until,
        };

        static Seen Fresh(Dictionary<string, Seen> from, string uid, DateTime now) => from.TryGetValue(uid, out var s) && s.Until > now ? s : null;

        static void Keep(Dictionary<string, Seen> into, string uid, Seen look, DateTime now, int most)
        {
            if (into.Count >= most && !into.ContainsKey(uid))
                foreach (var k in into.Where(kv => kv.Value.Until <= now).Select(kv => kv.Key).ToList()) into.Remove(k);
            if (into.Count < most || into.ContainsKey(uid)) into[uid] = look;
        }

        /// <summary>Gives a report of somebody else the look it should be drawn with. Changes <paramref name="ev"/>.</summary>
        public void Apply(CotEvent ev, bool fromServer, DateTime now, TimeSpan life, int most)
        {
            if (ev.ManualFix || !ev.Type.StartsWith("a-f-", StringComparison.Ordinal)) return;
            if (ev.FromTabtak)
            {
                if (!fromServer) return;
                Keep(_own, ev.Uid, Look(ev, now + life), now, most);
                var local = Fresh(_local, ev.Uid, now);
                if (local == null) return;
                if (Vehicle(ev) && local.Vehicle) { ev.Callsign = local.Callsign; ev.VehicleLabel = local.VehicleLabel; }
                else if (ev.GroupRole == NoRole && local.GroupRole != "") ev.GroupRole = local.GroupRole;
                return;
            }
            if (fromServer && ev.FromArmaTak && ev.Endpoint == TakFraming.StreamingEndpoint) Keep(_reach, ev.Uid, Look(ev, now + life), now, most);
            else if (!fromServer && string.IsNullOrEmpty(ev.Endpoint)) ev.Endpoint = Fresh(_reach, ev.Uid, now)?.Endpoint ?? ev.Endpoint;
            var mine = Fresh(_local, ev.Uid, now);
            if (!fromServer) Keep(_local, ev.Uid, Look(ev, now + life), now, most);
            var own = Fresh(_own, ev.Uid, now);
            if (own == null) return;
            // Getting in or out, one of the two is a few seconds behind: the report that just came counts.
            if (Vehicle(ev))
            {
                if (own.Vehicle) ev.Type = own.Type;
                return;
            }
            if (own.Vehicle) return;
            ev.Type = own.Type; ev.SymbolWords = own.SymbolWords;
            if (own.Callsign != "") ev.Callsign = own.Callsign;
            ev.Endpoint = ev.Endpoint ?? own.Endpoint;
            ev.FromTabtak = true;   // still somebody to message
            // Neither a team nor a dot colour from them (an older TABTAK with a symbol): the dot colour stays.
            if (own.GroupName == "" && own.DotColour == "") { if (ev.DotColour == "") ev.DotColour = ev.GroupName; }
            else ev.DotColour = own.DotColour;
            if (own.GroupRole != NoRole || ev.GroupRole == "") ev.GroupRole = own.GroupRole;
            ev.GroupName = own.GroupName;
        }
    }
}
