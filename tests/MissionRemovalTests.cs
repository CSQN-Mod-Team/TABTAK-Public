using System;
using System.Linq;
using ArmaTakMap;

/// <summary>Items removed from a Data Sync mission leave the map with the server's message, not with the next look.</summary>
static class MissionRemovalTests
{
    const string Mission = "Plan & BLUFOR";

    static CotEvent Mark(string uid, string type = "b-m-p-s-m", string how = "h-g-i-g-o") => CotParser.Parse(
        $"<event version=\"2.0\" uid=\"{uid}\" type=\"{type}\" how=\"{how}\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2036-12-06T04:00:00Z\">"
        + $"<point lat=\"39.8\" lon=\"25.2\" hae=\"0\"/><detail><contact callsign=\"{uid}\"/></detail></event>").Single();

    /// <summary>The message as TAK Server builds it, one MissionChange for each (type, uid).</summary>
    static CotEvent Change(string mission, params (string Type, string Uid)[] changes) => CotParser.Parse(
        "<event version=\"2.0\" uid=\"5f0c\" type=\"t-x-m-c\" how=\"h-g-i-g-o\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:00:20Z\">"
        + "<point lat=\"0\" lon=\"0\" hae=\"0\" ce=\"999999\" le=\"999999\"/><detail><mission type=\"CHANGE\" tool=\"public\" name=\"" + mission.Replace("&", "&amp;") + "\" authorUid=\"someone\"><MissionChanges>"
        + string.Concat(changes.Select(c => $"<MissionChange><contentUid>{c.Uid}</contentUid><creatorUid>someone</creatorUid><isFederatedChange>false</isFederatedChange><missionName>x</missionName>"
            + $"<timestamp>2026-12-06T04:00:00.000Z</timestamp><type>{c.Type}</type><details type=\"b-m-p-s-m\" callsign=\"x\"/></MissionChange>"))
        + "</MissionChanges></mission></detail></event>").Single();

    public static void Run(Action<bool, string> check)
    {
        var store = new TrackStore { OwnPackage = "own" };
        var removals = new MissionRemovals();
        bool On(string uid) => store.Snapshot().Any(t => t.Event.Uid == uid);
        void Look(params string[] uids) { removals.LookStarted(); removals.Apply(Mission, uids.Select(u => Mark(u)), store); }

        Look("a", "b", "c");
        removals.Changed(Change(Mission, ("REMOVE_CONTENT", "a")), store);
        check(!On("a") && On("b") && On("c"), "Mission removal: the item leaves the map with the server's message");
        removals.Changed(Change("Another", ("REMOVE_CONTENT", "b")), store);
        check(On("b"), "Mission removal: another mission's message leaves this one's items alone");
        removals.Changed(Change(Mission, ("REMOVE_CONTENT", "b"), ("REMOVE_CONTENT", "c")), store);
        check(!On("b") && !On("c"), "Mission removal: several in one message");

        // Added while connected, it came over the stream and no look has filed it under its mission yet.
        store.Apply(Mark("live"), FeedRole.Team, fromServer: true);
        removals.Changed(Change(Mission, ("ADD_CONTENT", "live")), store);
        check(On("live"), "Mission removal: an added item stays");
        removals.Changed(Change(Mission, ("REMOVE_CONTENT", "live")), store);
        check(!On("live"), "Mission removal: an item that no look has seen yet");

        // A look that read the mission just before the removal must not bring the item back.
        Look("a", "b");
        removals.LookStarted();
        removals.Changed(Change(Mission, ("REMOVE_CONTENT", "a")), store);
        removals.Apply(Mission, new[] { Mark("a"), Mark("b") }, store);
        check(!On("a") && On("b"), "Mission removal: a look under way does not bring it back");
        removals.LookStarted();
        removals.Changed(Change(Mission, ("REMOVE_CONTENT", "a")), store);
        removals.Changed(Change(Mission, ("ADD_CONTENT", "a")), store);
        removals.Apply(Mission, new[] { Mark("a"), Mark("b") }, store);
        check(On("a"), "Mission removal: put back meanwhile, it shows");
        Look("a", "b");
        check(On("a") && On("b"), "Mission removal: the next look shows what the mission holds");

        var odd = CotParser.Parse("<event version=\"2.0\" uid=\"x\" type=\"t-x-m-c\" how=\"h-g-i-g-o\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:00:20Z\"><point lat=\"0\" lon=\"0\" hae=\"0\"/><detail/></event>").Single();
        removals.Changed(odd, store);
        check(MissionRemovals.Read(odd).Mission == null && On("a"), "Mission removal: a message without items changes nothing");
    }
}
