using System;
using ArmaTakMap;

/// <summary>Whether a mission hands out a TAK Server account, with a clock that runs as fast as the test wants.</summary>
static class MissionAccountTests
{
    static DateTime _now;

    /// <summary>TABTAK looks every 2 seconds; ArmaTAK repeats what it says every minute.</summary>
    static void Run(MissionAccount m, double seconds, bool inArma, TakServerProfile offer = null)
    {
        for (int i = 0; i * 2 < seconds; i++)
        {
            if (offer != null && i % 30 == 0) m.Offer(offer, _now);
            _now = _now.AddSeconds(2);
            m.Update(_now, inArma);
        }
    }

    public static void Run(Action<bool, string> check)
    {
        _now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var opfor = new TakServerProfile { Host = "h", Username = "red", Role = "east" };
        var none = new TakServerProfile { Role = "east" };

        var m = new MissionAccount();
        Run(m, 600, false);
        check(!m.Silent, "mission account: outside Arma there is nothing to wait for");
        Run(m, 80, true);
        check(!m.Silent, "mission account: ArmaTAK gets time to hand one out");
        Run(m, 14, true);
        check(m.Silent, "mission account: after 90 seconds without a word, the mission has none");
        m.Offer(opfor, _now); m.Update(_now, true);
        check(!m.Silent && m.Profile == opfor, "mission account: one that comes late still counts");
        Run(m, 1200, true);
        check(!m.Silent && m.Profile == opfor, "mission account: it holds for the whole mission, also when ArmaTAK stops repeating it");

        Run(m, 60, true, opfor); Run(m, 40, false); Run(m, 40, true, opfor);
        check(!m.Silent && m.Profile == opfor, "mission account: a respawn doesn't lose it");
        Run(m, 60, true, opfor); Run(m, 80, false); Run(m, 200, true);
        check(m.Profile == null && m.Silent, "mission account: the last mission's is not carried into one that has none");

        m = new MissionAccount(); Run(m, 300, true, none);
        check(!m.Silent && m.Profile == none, "mission account: 'no account for your slot' is an answer, not silence");
        Run(m, 400, false);
        check(m.Profile == null && !m.Silent, "mission account: forgotten some time after leaving");
        Run(m, 80, true);
        check(!m.Silent, "mission account: the next mission gets its own 90 seconds");
    }
}
