using System;
using System.Collections.Generic;

namespace ArmaTakMap
{
    /// <summary>
    /// When the next look at the Data Sync missions (list, subscribe, load) is due. A whole unit connects at once after
    /// a server restart and hears of every mission change at once, and the server's login service can't take that: each
    /// copy waits a random part of a time that grows with the number of others it hears, so a lone user hardly waits.
    /// Times are passed in, so it can be tried out with made-up ones.
    /// </summary>
    public sealed class MissionPace
    {
        /// <summary>The first look on a connection: at least this long after it, plus a random part of the spread.</summary>
        public const double FirstLookSeconds = 3;
        /// <summary>Spread of the first look when the missions were loaded before (they are still on the map).</summary>
        public const double ReloadSpreadPerOther = 3.5, ReloadSpreadMax = 240;
        /// <summary>Spread of the first look when there is nothing on the map yet: the player is waiting for it.</summary>
        public const double LoadSpreadPerOther = 0.5, LoadSpreadMax = 30;
        /// <summary>After "a mission changed": this long, plus a random part of the spread.</summary>
        public const double ChangeSeconds = 1, ChangeSpreadPerOther = 0.3, ChangeSpreadMax = 20;
        /// <summary>A change never brings a look sooner than this after the last one.</summary>
        public const double ChangeFloorSeconds = 30;
        /// <summary>Between looks when nothing happens.</summary>
        public const double RoutineSeconds = 60;
        /// <summary>After a failed look, doubled for each further failure up to the most.</summary>
        public const double FailSeconds = 30, FailMaxSeconds = 120;
        /// <summary>Most other users counted.</summary>
        public const int MaxHeard = 500;

        readonly object _lock = new object();
        readonly Func<double> _random;
        readonly HashSet<string> _heard = new HashSet<string>();
        int _heardBefore, _failures;
        bool _connected, _first, _loaded, _looking, _hurry, _changed;
        DateTime _since, _next, _ended;
        DateTime? _change;
        double _r;

        public MissionPace(Func<double> random = null)
        {
            // .NET Framework seeds Random by the clock: copies started together would all draw the same.
            _random = random ?? new Random(Guid.NewGuid().GetHashCode()).NextDouble;
        }

        /// <summary>A new connection: its first look is pending.</summary>
        public void Connected(DateTime now)
        {
            lock (_lock)
            {
                // One that dropped before its first look heard too few to go by: a restarting server does that.
                if (_connected) _heardBefore = _first ? Others : _heard.Count;
                _heard.Clear();
                _connected = true; _first = true; _since = now; _r = _random();
                _looking = _hurry = _changed = false; _change = null; _failures = 0; _ended = DateTime.MinValue;
            }
        }

        /// <summary>Another account, or stopped: nothing of this one counts any more.</summary>
        public void Reset()
        {
            lock (_lock)
            {
                _heard.Clear(); _heardBefore = 0; _failures = 0;
                _connected = _first = _loaded = _looking = _hurry = _changed = false; _change = null; _ended = DateTime.MinValue;
            }
        }

        /// <summary>Another TAK user's position report was received.</summary>
        public void Heard(string uid)
        {
            if (string.IsNullOrEmpty(uid) || ServerTracking.IsServerLink(uid)) return;
            lock (_lock) if (_heard.Count < MaxHeard) _heard.Add(uid);
        }

        int Others => Math.Max(_heard.Count, _heardBefore);

        /// <summary>No look has succeeded on this connection yet.</summary>
        public bool FirstPending { get { lock (_lock) return _first; } }

        public bool Due(DateTime now)
        {
            lock (_lock)
            {
                if (!_connected || _looking) return false;
                if (_hurry) return true;
                if (_failures > 0) return now >= _next;   // a change does not cut the back-off short
                if (_first)
                {
                    // Worked out each time: the others are only heard after the connection is made.
                    double spread = _loaded ? Math.Min(ReloadSpreadMax, ReloadSpreadPerOther * Others) : Math.Min(LoadSpreadMax, LoadSpreadPerOther * Others);
                    return now >= _since.AddSeconds(FirstLookSeconds + _r * spread);
                }
                return now >= _next || _change != null && now >= _change.Value;
            }
        }

        /// <summary>The server says a mission changed.</summary>
        public void Changed(DateTime now)
        {
            lock (_lock)
            {
                if (_looking) _changed = true;   // this look may have read it before the change: another follows
                else if (_connected && !_first) Schedule(now);
            }
        }

        void Schedule(DateTime now)
        {
            if (_change != null) return;   // the one already set covers this change too
            var at = now.AddSeconds(ChangeSeconds);
            var floor = _ended == DateTime.MinValue ? now : _ended.AddSeconds(ChangeFloorSeconds);
            if (at < floor) at = floor;
            // The random part goes on after the floor, so that everybody's floor does not line up.
            _change = at.AddSeconds(_random() * Math.Min(ChangeSpreadMax, ChangeSpreadPerOther * Others));
        }

        /// <summary>The user did something that needs a look: due at once.</summary>
        public void Hurry() { lock (_lock) _hurry = true; }

        public void LookStarted(DateTime now)
        {
            lock (_lock) { _looking = true; _hurry = _changed = false; _change = null; }
        }

        public void Looked(DateTime now, bool ok)
        {
            lock (_lock)
            {
                _looking = false; _ended = now;
                double jitter = 0.75 + 0.5 * _random();
                if (ok)
                {
                    _failures = 0; _first = false; _loaded = true;
                    _next = now.AddSeconds(RoutineSeconds * jitter);
                    if (_changed) Schedule(now);
                }
                else
                {
                    _failures++;
                    _next = now.AddSeconds(Math.Min(FailMaxSeconds, FailSeconds * Math.Pow(2, _failures - 1)) * jitter);
                }
                _changed = false;
            }
        }

        /// <summary>Seconds to wait before connecting again, spread out so that a whole unit does not come back at once.</summary>
        public static double RetryWait(int backoff, double r) => backoff / 2.0 + r * (backoff + 3);
    }
}
