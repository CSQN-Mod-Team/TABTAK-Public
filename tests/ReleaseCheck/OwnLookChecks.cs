using System;
using System.Linq;
using ArmaTakMap;

/// <summary>One player heard twice, from their own TABTAK and from ArmaTAK: the icon does not flip.</summary>
static partial class Program
{
    static void OwnLookChecks()
    {
        const string area = "own look";
        var store = new TrackStore();
        Func<string, string, string, string, string, double, CotEvent> report = (type, callsign, team, role, takv, lat) => CotParser.Parse(
            "<event version=\"2.0\" uid=\"OL-1\" type=\"" + type + "\" how=\"m-g\" time=\"2026-01-01T00:00:00Z\" start=\"2026-01-01T00:00:00Z\" stale=\"2026-01-01T00:00:30Z\">" +
            "<point lat=\"" + lat.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail>" + takv +
            "<contact callsign=\"" + callsign + "\"/>" + (team == "" ? "" : "<__group name=\"" + team + "\" role=\"" + role + "\"/>") + "</detail></event>").Single();
        const string tabtak = "<takv platform=\"TABTAK\"/>";
        Func<CotEvent> shown = () => store.Snapshot().Single().Event;
        Action<CotEvent> own = e => store.Apply(e, FeedRole.Team, fromServer: true), local = e => store.Apply(e, FeedRole.Team);

        local(report("a-f-G-U-C-I", "ZA1", "Green", "Team Lead", "", 1.0));
        own(report("a-f-F-G", "Picked", "Red", "Team Member", tabtak, 1.001));
        Check(area, "a role left on Automatic stays the mission's", () => shown().GroupRole == "Team Lead" && shown().Callsign == "Picked");
        local(report("a-f-G-U-C-I", "ZA1", "Green", "Team Lead", "", 1.002));
        Check(area, "the player's own symbol, colour and name stay; the position moves", () =>
            shown() is CotEvent e && e.Type == "a-f-F-G" && e.GroupName == "Red" && e.GroupRole == "Team Lead" && e.Callsign == "Picked" && Math.Abs(e.Lat - 1.002) < 1e-6);
        own(report("a-f-F-G", "Picked", "Red", "Medic", tabtak, 1.002));
        local(report("a-f-G-U-C-I", "ZA1", "Green", "Team Lead", "", 1.003));
        Check(area, "so does a picked role", () => shown().GroupRole == "Medic");

        local(report("a-f-A-M-H-C-H", "BIGWIN (CH47)", "", "", "", 1.004));
        Check(area, "getting into a vehicle shows the vehicle at once", () => shown().Type == "a-f-A-M-H-C-H" && shown().Callsign == "BIGWIN (CH47)");
        own(report("a-f-A-M-H-C-H", "Picked", "", "", tabtak, 1.004));
        Check(area, "in a vehicle, its name stays ArmaTAK's", () => shown().Callsign == "BIGWIN (CH47)");
        local(report("a-f-G-U-C-I", "ZA1", "Green", "Team Lead", "", 1.005));
        Check(area, "getting out is not held up by their last vehicle report", () => shown().Type == "a-f-G-U-C-I" && shown().Callsign == "ZA1");

        var alone = new TrackStore();
        alone.Apply(report("a-f-G-U-C-I", "ZA1", "Green", "Team Lead", "", 1.0), FeedRole.Team);
        Check(area, "a player without TABTAK on the server is drawn as ArmaTAK says", () => alone.Snapshot().Single().Event is CotEvent e && e.Callsign == "ZA1" && e.GroupName == "Green");
    }
}
