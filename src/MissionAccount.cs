using System;

namespace ArmaTakMap
{
    /// <summary>
    /// What this mission's ArmaTAK said about a TAK Server account: one for our slot, "none for your slot" (an empty
    /// one), or nothing at all. Kept apart from the window so the unit tests can run it with made-up times.
    /// </summary>
    public class MissionAccount
    {
        /// <summary>ArmaTAK says it at once and repeats it every minute, so by now it would have come.</summary>
        public const int WaitSeconds = 90;
        /// <summary>Two repeats missed: what it said is no longer news.</summary>
        public const int FreshSeconds = 150;

        /// <summary>What ArmaTAK handed out last, or null.</summary>
        public TakServerProfile Profile { get; private set; }
        /// <summary>In a mission that has had its time and said nothing: it hands out no accounts.</summary>
        public bool Silent { get; private set; }
        /// <summary>In a mission that has said nothing yet and still has time to.</summary>
        public bool Waiting => _since != null && Profile == null && !Silent;

        DateTime _offered = DateTime.MinValue, _left = DateTime.MinValue;
        DateTime? _since;

        public void Offer(TakServerProfile profile, DateTime now) { Profile = profile; _offered = now; Silent = false; }

        public bool Fresh(DateTime now) => (now - _offered).TotalSeconds < FreshSeconds;

        /// <summary>Call every few seconds.</summary>
        public void Update(DateTime now, bool inArma)
        {
            if (inArma) _since = _since ?? now;
            else if (_since != null) { _since = null; _left = now; }
            // From before we last left a mission, and not repeated since: it was that mission's.
            if (Profile != null && !Fresh(now) && _offered <= _left) Profile = null;
            Silent = inArma && Profile == null && (now - _since.Value).TotalSeconds >= WaitSeconds;
        }
    }
}
