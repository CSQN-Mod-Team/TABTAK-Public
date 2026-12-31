namespace ArmaTakMap
{
    /// <summary>The jumpmaster screen's tie to the planner: what it says is worked out from the HALO/HAHO plan.</summary>
    public partial class MainForm
    {
        int _jumpNext;
        string _jumpFor;

        /// <summary>The jump as the screen worn on the rig shows it. Guide me need not be on, and the window is left alone.</summary>
        JumpView JumpNow(int state)
        {
            var input = _haloLz == null ? null : HaloNow();
            var plan = input == null ? null : Halo.Plan(input);
            // A position that has stopped coming, or one typed in by hand, leads nobody.
            var self = _store.Self;
            var me = self == null || (System.DateTime.UtcNow - self.ReceivedUtc).TotalSeconds > 10
                     || _store.ManualActive && self.Event.Uid == _store.SelfUid ? null : self.Event;
            double above = double.NaN, ground = HaloLzHeight();
            if (me != null && !double.IsNaN(me.Hae) && !double.IsNaN(ground)) above = Geoid.MslFromHae(me.Hae, me.Lat, me.Lon) - ground;

            // The turn points are flown from the first again after another exit, or when the plan's points change.
            string points = input == null ? "" : System.FormattableString.Invariant($"{input.LzLat} {input.LzLon}");
            if (input != null)
                foreach (var t in input.Turns) points += System.FormattableString.Invariant($" {t.Lat} {t.Lon}");
            if (state == JumpState.NotOut || points != _jumpFor) _jumpNext = 0;
            _jumpFor = points;
            return JumpMaster.Make(input, plan, me, above, state, ref _jumpNext);
        }
    }
}
