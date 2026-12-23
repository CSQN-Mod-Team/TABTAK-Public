using System;
using ArmaTakMap;

/// <summary>When the TAK Server warning comes up and goes away, with a clock that runs as fast as the test wants.</summary>
static class TakHealthTests
{
    class Sim
    {
        public TakHealth H = new TakHealth();
        public DateTime Now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc), ConnectedAt, HeardAt;
        public bool Connected, Answers; public int Timeouts, Over; public string Account = "a"; public bool HeldBack;
        public void Connect() { Connected = true; ConnectedAt = Now; Timeouts = 0; }
        public Sim Run(double seconds)
        {
            for (int i = 0; i < seconds * 4; i++)
            {
                Now = Now.AddMilliseconds(250);
                if (Connected && Answers) HeardAt = Now;
                if (H.Update(Now, Account, Connected, ConnectedAt, HeardAt, Timeouts, HeldBack)) Over++;
            }
            return this;
        }
    }

    static Sim Working() { var s = new Sim { Answers = true }; s.Run(1); s.Connect(); return s.Run(60); }

    public static void Run(Action<bool, string> check)
    {
        var s = new Sim().Run(14);
        check(!s.H.Warn, "TAK warning: not in the first seconds of connecting");
        s.Run(2);
        check(s.H.Warn && s.H.Current == TakHealth.Fault.Down && s.H.Describe("tak.example", "timed out connecting").StartsWith("TABTAK can't connect to tak.example: timed out connecting.\n"), "TAK warning: a server that can't be reached");
        s.H.Dismiss(); s.Run(600);
        check(!s.H.Warn && s.H.Current == TakHealth.Fault.Down, "TAK warning: closed, it stays closed while the server is still away");
        s.Answers = true; s.Connect(); s.Run(12);
        check(s.H.Current == TakHealth.Fault.None && s.Over == 1, "TAK warning: over once the server answers, said once");
        s.Connected = false; s.Run(16);
        check(s.H.Warn && s.H.Describe("h", "").StartsWith("TABTAK lost the connection to h."), "TAK warning: the next outage warns again, as a lost connection");

        s = Working(); s.Connected = false; s.Run(8); s.Connect(); s.Run(120);
        check(!s.H.Warn && s.Over == 0, "TAK warning: a short drop says nothing");

        s = Working();
        for (int i = 0; i < 8; i++) { s.Connected = false; s.Run(2); s.Connect(); s.Run(2); }
        check(s.H.Current == TakHealth.Fault.Down, "TAK warning: a link that keeps dropping right after the login");

        s = new Sim(); s.Run(1); s.Connect(); s.Run(44);
        check(!s.H.Warn, "TAK warning: a quiet server gets time to answer");
        s.Run(2);
        check(s.H.Warn && s.H.Current == TakHealth.Fault.Silent, "TAK warning: logged in, but the server answers nothing");
        s.H.Dismiss(); s.Connected = false; s.Run(20); s.Connect(); s.Run(60);
        check(!s.H.Warn && s.Over == 0, "TAK warning: closed, it stays closed when the same silent server takes a new login");
        s.Answers = true; s.Run(1);
        check(s.H.Current == TakHealth.Fault.None && s.Over == 1, "TAK warning: over when the silent server answers");

        s = Working(); s.Answers = false; s.Run(46);
        check(s.H.Current == TakHealth.Fault.Silent, "TAK warning: a server that stops answering later");

        s = Working(); s.Timeouts = 2; s.Run(30);
        check(!s.H.Warn, "TAK warning: two Data Sync timeouts say nothing");
        s.Timeouts = 3; s.Run(1);
        check(s.H.Warn && s.H.Current == TakHealth.Fault.NoDataSync && s.H.Title.Contains("may not"), "TAK warning: Data Sync timing out again and again, although connected");
        s.Timeouts = 0; s.Run(1);
        check(!s.H.Warn && s.Over == 1, "TAK warning: over when Data Sync answers");

        s = new Sim(); s.Run(20); s.Account = null; s.Run(60);
        check(!s.H.Warn && s.H.Current == TakHealth.Fault.None, "TAK warning: none with the link off or no account");
        s.Account = "b"; s.Run(10);
        check(!s.H.Warn, "TAK warning: another account starts afresh");

        s = new Sim { Account = null }; s.Run(300); s.HeldBack = true; s.Run(89);
        check(!s.H.Warn, "TAK warning: ArmaTAK gets time to hand out the account");
        s.Run(2);
        check(s.H.Warn && s.H.Current == TakHealth.Fault.NoAccount && s.H.Describe("h", "").Contains("If you play BLUFOR"), "TAK warning: a mission that hands out no account");
        s.H.Dismiss(); s.Run(300);
        check(!s.H.Warn, "TAK warning: closed, it stays closed for that mission");
        s.HeldBack = false; s.Run(1); s.HeldBack = true; s.Run(91);
        check(s.H.Warn, "TAK warning: the next mission without an account warns again");
        s.Account = "b"; s.Run(5);
        check(!s.H.Warn && s.H.Current == TakHealth.Fault.None, "TAK warning: gone once an account arrives");

        s = Working(); s.Now = s.Now.AddHours(8); s.Connected = false; s.Run(10);
        check(!s.H.Warn, "TAK warning: not at once when the PC wakes from sleep");
    }
}
