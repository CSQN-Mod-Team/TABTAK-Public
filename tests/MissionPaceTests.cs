using System;
using System.Collections.Generic;
using System.Linq;
using ArmaTakMap;

/// <summary>When the next look at the Data Sync missions is due, with made-up times and made-up chance.</summary>
static class MissionPaceTests
{
    static readonly DateTime T0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static DateTime At(double s) => T0.AddSeconds(s);
    static bool Near(double a, double b) => Math.Abs(a - b) <= 0.11;

    /// <summary>The first tenth of a second from <paramref name="from"/> at which a look is due (-1: not in 1000 s).</summary>
    static double DueAt(MissionPace p, double from = 0)
    {
        for (int i = 0; i <= 10000; i++) if (p.Due(At(from + i / 10.0))) return from + i / 10.0;
        return -1;
    }

    static void Hear(MissionPace p, int others) { for (int i = 0; i < others; i++) p.Heard("u" + i); }
    static void Look(MissionPace p, double at, bool ok = true) { p.LookStarted(At(at)); p.Looked(At(at), ok); }

    /// <summary>A pace with a fixed draw, connected at 0 with its first look done at 10 s, hearing so many others.</summary>
    static MissionPace Loaded(int others, double r = 0.5)
    {
        var p = new MissionPace(() => r);
        p.Connected(T0); Hear(p, others); Look(p, 10);
        return p;
    }

    public static void Run(Action<bool, string> check)
    {
        var lone = new MissionPace(() => 0.99);
        check(!lone.Due(At(100)), "Mission pace: nothing is due without a connection");
        lone.Connected(T0);
        check(lone.FirstPending && !lone.Due(At(2.9)) && Near(DueAt(lone), 3), "Mission pace: a lone player loads 3 s after connecting");

        // 70 others after a reconnect (the missions were loaded before).
        var times = new List<double>();
        for (int i = 0; i < 70; i++)
        {
            double r = i / 70.0;
            var p = new MissionPace(() => r);
            p.Connected(T0); Look(p, 3);
            p.Connected(At(1000)); Hear(p, 70);
            times.Add(DueAt(p, 1000) - 1000);
        }
        check(Near(times.Min(), 3) && times.Max() > 230 && times.Max() <= 243.1, $"Mission pace: a unit reloads over about 4 minutes ({times.Min()} to {times.Max()} s)");
        check(times.Zip(times.Skip(1), (a, b) => b - a).All(d => d > 3 && d < 4), "Mission pace: evenly spread");

        var many = new MissionPace(() => 1); many.Connected(T0); Hear(many, 600);
        check(Near(DueAt(many), 33), "Mission pace: on a first connection nobody waits longer than 33 s");

        var late = new MissionPace(() => 1); late.Connected(T0);
        check(!late.Due(At(2)), "Mission pace: not yet");
        Hear(late, 40); Hear(late, 40);
        check(!late.Due(At(3)) && Near(DueAt(late), 23), "Mission pace: others heard later push the first look back, each counted once");

        var prev = Loaded(20, 1); prev.Connected(At(100));
        check(Near(DueAt(prev, 100), 173), "Mission pace: the others heard on the last connection count until more are heard");

        // Routine and changes. 0.3 * 40 others = 12 s of spread; a draw of 0.5 is 6 s of it.
        check(Near(DueAt(Loaded(0), 10), 70), "Mission pace: a routine look a minute after the last");
        var c = Loaded(40); c.Changed(At(100));
        check(Near(DueAt(Loaded(40), 10), 70) && !Loaded(40).Due(At(60)), "Mission pace: no change, no early look");
        c = Loaded(40); c.Changed(At(50)); c.Changed(At(55));
        check(Near(DueAt(c, 50), 57), "Mission pace: changes are taken together and don't put the look off (" + DueAt(c, 50) + ")");
        c = Loaded(40); c.Changed(At(12));
        check(Near(DueAt(c, 12), 46), "Mission pace: not sooner than 30 s after the last look, the spread on top (" + DueAt(c, 12) + ")");
        c = Loaded(0); c.Changed(At(12));
        check(Near(DueAt(c, 12), 40), "Mission pace: alone, a change is read 30 s after the last look");
        var pending = new MissionPace(() => 0.5); pending.Connected(T0); pending.Changed(At(1));
        check(Near(DueAt(pending), 3), "Mission pace: a change before the first look changes nothing");

        var busy = new MissionPace(() => 0.5); busy.Connected(T0);
        busy.LookStarted(At(3)); busy.Changed(At(4));
        check(!busy.Due(At(100)), "Mission pace: one look at a time");
        busy.Looked(At(5), true);
        check(Near(DueAt(busy, 5), 35), "Mission pace: a change while looking brings another look (" + DueAt(busy, 5) + ")");

        busy = Loaded(40); busy.LookStarted(At(70)); busy.Hurry(); busy.Looked(At(72), true);
        check(busy.Due(At(72)), "Mission pace: a hurry while looking brings another look at once");
        Look(busy, 72);
        check(!busy.Due(At(73)), "Mission pace: and only one");
        var hurried = new MissionPace(() => 1); hurried.Connected(T0); Hear(hurried, 70); hurried.Hurry();
        check(hurried.Due(At(0)) && hurried.FirstPending, "Mission pace: hurried, the first look is due at once");

        // Failures: 30, 60, 120, 120 s (a draw of 0.5 is no jitter).
        var f = new MissionPace(() => 0.5); f.Connected(T0);
        double now = 3;
        foreach (var wait in new[] { 30.0, 60, 120, 120 })
        {
            Look(f, now, false);
            double due = DueAt(f, now);
            check(f.FirstPending && Near(due - now, wait), $"Mission pace: after a failure wait {wait} s ({due - now})");
            now = due;
        }
        f = Loaded(40); Look(f, 70, false); f.Changed(At(71));
        check(Near(DueAt(f, 71), 100), "Mission pace: a change does not cut the wait after a failure short");
        f.Hurry();
        check(f.Due(At(72)), "Mission pace: a hurry does");
        Look(f, 72);
        check(Near(DueAt(f, 72), 132), "Mission pace: a success ends the wait");

        // The server comes back, drops everybody at once and comes back again.
        var flap = Loaded(70, 1); flap.Connected(At(100)); flap.Connected(At(105)); flap.Connected(At(110));
        check(Near(DueAt(flap, 110), 110 + 243), "Mission pace: a connection that drops before its first look does not make the unit seem small");

        var reset = Loaded(70, 1); reset.Connected(At(100)); reset.Reset();
        check(!reset.Due(At(1000)), "Mission pace: nothing is due once reset");
        reset.Connected(At(1000));
        check(reset.FirstPending && Near(DueAt(reset, 1000), 1003), "Mission pace: another account starts from nothing");
        reset.Hurry(); Hear(reset, 10);
        var fresh = Loaded(10, 1); fresh.Reset(); fresh.Connected(T0); Hear(fresh, 10);
        check(Near(DueAt(fresh), 8), "Mission pace: and counts as never loaded");

        bool inRange = true;
        foreach (int backoff in new[] { 2, 4, 8, 16, 32, 60 })
            inRange &= MissionPace.RetryWait(backoff, 0) == backoff / 2.0 && MissionPace.RetryWait(backoff, 1) == backoff * 1.5 + 3;
        check(inRange, "Mission pace: the wait before connecting again is spread around the old one");

        var one = new MissionPace(); var two = new MissionPace();
        one.Connected(T0); two.Connected(T0); Hear(one, 500); Hear(two, 500);
        bool differ = false;
        for (double s = 3; s <= 34 && !differ; s += 0.001) differ = one.Due(At(s)) != two.Due(At(s));
        check(differ, "Mission pace: two copies started together draw differently");
    }
}
