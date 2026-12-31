using System;
using System.Linq;
using ArmaTakMap;

/// <summary>Who puts our position on the TAK Server, and what TABTAK makes of the Arma server's copies.</summary>
static class ServerTrackingTests
{
    public static void Run(Action<bool, string> check)
    {
        // serverSends, age, manual, connected, registered, own, since sent, was quiet
        ServerTracking.Decision D(bool flag = true, double age = 0.5, bool manual = false, bool connected = true,
                                  string registered = "me", string own = "me", double since = 1, bool quiet = false)
            => ServerTracking.Decide(flag, age, manual, connected, registered, own, since, quiet);
        bool Is(ServerTracking.Decision d, bool send, bool quiet) => d.Send == send && d.Quiet == quiet;

        check(Is(D(registered: null), true, false), "server tracking: a new connection gets one report, and is not quiet before it");
        check(Is(D(), false, true) && Is(D(since: 600, quiet: true), false, true), "server tracking: then silence, whatever the time since");
        check(Is(D(own: "other", since: 600, quiet: true), true, false) && Is(D(own: "other", since: 1), false, false),
            "server tracking: another uid than the server has is reported, and no faster than every 5 s");
        check(Is(D(flag: false, quiet: true), true, false), "server tracking: without the mark we report at once");
        check(Is(D(age: 5.1, quiet: true), true, false) && Is(D(age: 4.9, quiet: true), false, true), "server tracking: and when ArmaTAK's reports stop for 5 s");
        check(Is(D(manual: true, quiet: true), true, false), "server tracking: a manual position is ours to report");
        check(Is(D(flag: false, since: 4.9), false, false) && Is(D(flag: false, since: 5.1), true, false), "server tracking: an older ArmaTAK: every 5 s, as before");
        check(Is(D(connected: false, quiet: true), false, false) && Is(D(own: null), false, false), "server tracking: not connected, or no position: nothing, and not quiet");

        CotEvent Report(string uid, double lat, string detail, string type = "a-f-G-U-C-I") => CotParser.Parse(
            "<event version=\"2.0\" uid=\"" + uid + "\" type=\"" + type + "\" how=\"m-g\" time=\"2026-01-01T00:00:00Z\" start=\"2026-01-01T00:00:00Z\" stale=\"2026-01-01T00:00:30Z\">" +
            "<point lat=\"" + lat.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail>" + detail + "</detail></event>").Single();
        const string mark = "<__armatak_track by=\"server\"/>";
        const string reach = "<takv platform=\"ARMATAK\"/><contact callsign=\"B1\" endpoint=\"*:-1:stcp\"/>";

        var store = new TrackStore();
        store.Apply(Report("me", 1, mark), FeedRole.Self);
        check(store.ServerTrack(DateTime.UtcNow) is var now && now.ServerSends && now.Age < 2, "server tracking: the mark is read from our own report");
        store.Apply(Report("me", 1.5, reach), FeedRole.Team, fromServer: true);
        check(store.Self.Event.Lat == 1 && store.Self.Source == FeedRole.Self, "server tracking: the server's copy of our own position is left alone");
        store.Apply(Report("me", 1.1, ""), FeedRole.Self);
        check(!store.ServerTrack(DateTime.UtcNow).ServerSends, "server tracking: the next report without the mark takes it back");
        store.Apply(Report("other", 3, mark), FeedRole.Team);
        check(!store.ServerTrack(DateTime.UtcNow).ServerSends, "server tracking: only our own report counts");

        store.Apply(Report("ARMATAK-SERVER-BLUFOR-1", 0, "<contact callsign=\"Arma server BLUFOR\" endpoint=\"*:-1:stcp\"/>"), FeedRole.Team, fromServer: true);
        check(store.Snapshot().All(t => !ServerTracking.IsServerLink(t.Event.Uid)), "server tracking: the Arma server's own connection is not on the map");

        // A teammate who is quiet: the server's copy says they can be messaged, ArmaTAK's report here may not.
        store.Apply(Report("b1", 4, reach), FeedRole.Team, fromServer: true);
        store.Apply(Report("b1", 4.1, "<contact callsign=\"B1\"/>"), FeedRole.Team);
        check(store.Snapshot().Single(t => t.Event.Uid == "b1").Event is CotEvent b && b.Lat == 4.1 && b.Endpoint == TakFraming.StreamingEndpoint,
            "server tracking: a quiet player stays somebody to message");

        check(CotWriter.TakLinkStatus(true, "me", true).Contains("<__takserver linked=\"true\" uid=\"me\" position=\"server\"/>")
              && !CotWriter.TakLinkStatus(true, "me").Contains("position=") && !CotWriter.TakLinkStatus(false, "me", true).Contains("position="),
            "server tracking: ArmaTAK is told only while we are connected and quiet");
    }
}
