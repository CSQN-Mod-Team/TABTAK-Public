using System;

namespace ArmaTakMap
{
    /// <summary>
    /// Who puts our position on the TAK Server. ArmaTAK marks its own-position reports with
    /// &lt;__armatak_track by="server"/&gt; while the Arma server covers this player; TABTAK then stops sending its own,
    /// and starts again by itself when the mark or the reports stop. Kept apart from the window so the unit tests can
    /// run it with made-up times.
    /// </summary>
    public static class ServerTracking
    {
        /// <summary>Older than this, ArmaTAK's last report says nothing any more. They come every 0.5 s.</summary>
        public const double FreshSeconds = 5;
        /// <summary>Between our own position reports.</summary>
        public const double ReportSeconds = 5;
        /// <summary>The Arma server's own connection to the TAK Server: not a user, and never shown.</summary>
        public const string ServerUidPrefix = "ARMATAK-SERVER-";

        public static bool IsServerLink(string uid) => uid != null && uid.StartsWith(ServerUidPrefix, StringComparison.Ordinal);

        public struct Decision
        {
            /// <summary>Send our position report now.</summary>
            public bool Send;
            /// <summary>We have stopped our reports: the Arma server sends our position. ArmaTAK is told.</summary>
            public bool Quiet;
        }

        /// <param name="serverSends">ArmaTAK's latest own-position report carries the mark.</param>
        /// <param name="reportAge">Seconds since that report came.</param>
        /// <param name="manual">Our position is one entered by hand.</param>
        /// <param name="registeredUid">The uid the TAK Server has for this connection, null before our first report.</param>
        /// <param name="ownUid">The uid of our position, null when we have none.</param>
        /// <param name="sinceSent">Seconds since our last report.</param>
        public static Decision Decide(bool serverSends, double reportAge, bool manual, bool connected, string registeredUid, string ownUid, double sinceSent, bool wasQuiet)
        {
            var d = new Decision();
            if (!connected || ownUid == null) return d;
            // The server learns who a connection is from our report: one for each connection and uid, whatever covers us.
            bool covered = serverSends && reportAge <= FreshSeconds && !manual;
            if (covered && registeredUid == ownUid) d.Quiet = true;
            else d.Send = registeredUid == null || wasQuiet || sinceSent > ReportSeconds;
            return d;
        }
    }
}
