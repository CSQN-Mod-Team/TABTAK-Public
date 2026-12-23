using System;

namespace ArmaTakMap
{
    /// <summary>
    /// Whether the TAK Server link works, judged from what actually happens on it. "Connected" alone is not enough: a
    /// server that has run out of memory still accepts the login, then passes nothing on. Kept apart from the link and
    /// the window so the unit tests can run it with made-up times.
    /// </summary>
    public class TakHealth
    {
        public enum Fault
        {
            None,
            /// <summary>No lasting connection: it can't be made, or it keeps dropping.</summary>
            Down,
            /// <summary>Logged in, but the server sends nothing, not even answers to our pings.</summary>
            Silent,
            /// <summary>Logged in, but Data Sync times out again and again.</summary>
            NoDataSync,
            /// <summary>In a mission whose ArmaTAK hands out no account, so the ready-made one is held back and nothing connects.</summary>
            NoAccount,
        }

        /// <summary>A short drop mends itself: no warning before this many seconds without a connection.</summary>
        public const int DownAfter = 15;
        /// <summary>A connection counts once it has lasted this long (one that drops at once does not).</summary>
        public const int SteadyAfter = 10;
        /// <summary>Pings go out every 15 s, so by now at least two went unanswered.</summary>
        public const int SilentAfter = 45;
        /// <summary>Data Sync timeouts in a row. One or two happen while a server is still starting.</summary>
        public const int DataSyncTimeouts = 3;

        /// <summary>ArmaTAK repeats a slot's account every minute, so by now it would have come.</summary>
        public const int NoAccountAfter = 90;

        public Fault Current { get; private set; }
        /// <summary>The link has worked with this account, so a fault means it was lost.</summary>
        public bool Worked { get; private set; }
        /// <summary>There is a fault and the user has not closed the warning.</summary>
        public bool Warn => Current != Fault.None && !_dismissed;

        string _account;
        bool _dismissed, _raised;
        DateTime _good, _last;

        /// <summary>The user closed the warning: quiet until the link has worked again.</summary>
        public void Dismiss() { _dismissed = true; }

        /// <summary>
        /// Call a few times a second. <paramref name="account"/>: which account the link uses, null for none;
        /// <paramref name="heldBack"/>: with none, there is a ready-made one that waits for ArmaTAK's. Returns true once
        /// when a fault that was reported is over.
        /// </summary>
        public bool Update(DateTime now, string account, bool connected, DateTime connectedAt, DateTime heardAt, int dataSyncTimeouts, bool heldBack = false)
        {
            // Another account, or the PC slept: the time before now says nothing about this link.
            bool slept = Current == Fault.None && (now - _last).TotalSeconds > 5;
            _last = now;
            if (account != _account)
            {
                _account = account; Current = Fault.None; Worked = _dismissed = _raised = false; _good = now;
            }
            else if (slept) _good = now;
            if (account == null)
            {
                if (!heldBack) { Current = Fault.None; _dismissed = false; _good = now; }
                else if ((now - _good).TotalSeconds >= NoAccountAfter) Current = Fault.NoAccount;
                return false;
            }

            bool heard = connected && heardAt >= connectedAt;
            double quiet = (now - (heard ? heardAt : connectedAt)).TotalSeconds;
            if (connected && quiet >= SilentAfter) Current = Fault.Silent;
            else if (connected && (now - connectedAt).TotalSeconds >= SteadyAfter)
            {
                _good = now;
                Current = dataSyncTimeouts >= DataSyncTimeouts ? Fault.NoDataSync : Fault.None;
                if (heard && dataSyncTimeouts == 0)
                {
                    bool over = _raised;
                    Worked = true; _dismissed = _raised = false;
                    return over;
                }
            }
            // A connection just made gets its chance; one that keeps dropping is caught while it is down.
            else if (!connected && (now - _good).TotalSeconds >= DownAfter) Current = Fault.Down;
            if (Current != Fault.None) _raised = true;
            return false;
        }

        public string Title => Current == Fault.Down ? "TAK Server not connected"
            : Current == Fault.NoAccount ? "No TAK Server account in this mission"
            : Current == Fault.Silent ? "TAK Server not answering" : "TAK Server may not be working";

        /// <summary>What is wrong and what it means, for the warning and the TAK Server page.</summary>
        public string Describe(string host, string reason)
        {
            if (reason != null && reason.Length > 160) reason = reason.Substring(0, 160) + "…";
            switch (Current)
            {
                case Fault.Down:
                    return (Worked ? "TABTAK lost the connection to " : "TABTAK can't connect to ") + host
                        + (string.IsNullOrEmpty(reason) ? "." : ": " + reason.TrimEnd('.') + ".")
                        + "\nThe TAK Server isn't getting your position, markers or chat. TABTAK keeps trying by itself.";
                case Fault.Silent:
                    return $"TABTAK is logged in to {host}, but the server has sent nothing for {SilentAfter} seconds or more."
                        + "\nYour position, markers and chat may not reach anyone. The server may need a restart: tell whoever runs it.";
                case Fault.NoDataSync:
                    return $"TABTAK is logged in to {host}, but Data Sync on the server isn't answering."
                        + "\nMarkers and drawings kept on the server may be missing. If others have it too, tell whoever runs the server.";
                case Fault.NoAccount:
                    return $"ArmaTAK hasn't given TABTAK an account for your slot, so it isn't connecting to {host}."
                        + "\nIf you play BLUFOR: open the TAK Server page and set 'Use it' to 'always'. On another side, ask whoever runs the mission.";
                default: return "";
            }
        }
    }
}
