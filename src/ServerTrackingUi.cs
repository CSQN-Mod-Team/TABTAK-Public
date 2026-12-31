using System;

namespace ArmaTakMap
{
    /// <summary>Our position on the TAK Server, and what ArmaTAK is told of the link. See <see cref="ServerTracking"/>.</summary>
    public partial class MainForm
    {
        /// <summary>The Arma server sends our position, so we don't.</summary>
        bool _selfQuiet, _takLinkQuiet;

        /// <summary>Added where the TAK Server's state is shown, or "".</summary>
        string TakPositionNote => _selfQuiet && _tak.Connected ? "Position sent by the Arma server" : "";

        /// <summary>On the 250 ms timer.</summary>
        void TakPositionTick()
        {
            // On the TAK Server, our position goes there too, so TAK users and Zeus see us.
            // A new connection gets it at once: that is how the server learns who we are.
            var me = _store.Self?.Event;
            var (serverSends, age) = _store.ServerTrack(DateTime.UtcNow);
            var d = ServerTracking.Decide(serverSends, age, _store.ManualActive, _tak.Connected, _tak.RegisteredUid, me?.Uid,
                (DateTime.UtcNow - _takSelfSent).TotalSeconds, _selfQuiet);
            if (d.Send)
            {
                _takSelfSent = DateTime.UtcNow;
                _tak.SendSelf(me.Uid, TakFraming.SelfReport(me, MyName, Settings.AppVersion));
            }
            if (d.Quiet != _selfQuiet)
            {
                _selfQuiet = d.Quiet;
                if (_tak.Connected) AppLog.Info(d.Quiet ? "TAK Server: the Arma server sends our position, so TABTAK stops sending it."
                    : "TAK Server: TABTAK sends our position itself again.");
            }
            // Tell ArmaTAK when we are on the TAK Server (every 30 s, and at once when that changes), so its relays
            // stop doubling what the server already carries, and whether the Arma server is to send our position.
            if (_tak.Connected != _takLinkSent || _selfQuiet != _takLinkQuiet || (_tak.Connected && DateTime.UtcNow - _takLinkSentAt > TimeSpan.FromSeconds(30)))
            {
                _takLinkSent = _tak.Connected; _takLinkQuiet = _selfQuiet; _takLinkSentAt = DateTime.UtcNow;
                CotWriter.Send(_settings.ChatHost, _settings.ChatPort, CotWriter.TakLinkStatus(_takLinkSent, _store.GpsUid, _takLinkQuiet));
            }
        }
    }
}
