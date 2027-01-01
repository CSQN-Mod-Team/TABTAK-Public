using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ArmaTakMap
{
    public enum FeedRole { Self, Team }

    /// <summary>Listens on one UDP port (optionally a multicast group) and hands parsed events to the store.</summary>
    public class UdpFeed : IDisposable
    {
        public int Port { get; }
        public FeedRole Role { get; }
        public string Multicast { get; }
        public long Packets;
        public long Events;
        public long Rejected;
        public string Error { get; private set; }
        public DateTime LastPacketUtc = DateTime.MinValue;

        /// <summary>
        /// Who may send CoT to TABTAK (security review S3): this PC always; other hosts only if listed in
        /// AllowedSources= (comma separated IPs), or everyone with "any". Multicast feeds (SA, opt-in) take
        /// everyone's positions and markers but never TABTAK's control types (y-a-*).
        /// </summary>
        public static volatile string[] AllowedSources = new string[0];
        /// <summary>The last host refused, how many packets, and when (for the Network page's "Allow" button).</summary>
        public static volatile string LastRefusedSource;
        public static long RefusedPackets;
        static IPAddress[] _local = new IPAddress[0];
        static DateTime _localAt = DateTime.MinValue;

        public static bool IsLocal(IPAddress a)
        {
            if (a == null) return false;
            if (IPAddress.IsLoopback(a)) return true;
            if (DateTime.UtcNow - _localAt > TimeSpan.FromSeconds(60))
            {
                try
                {
                    _local = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                        .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(u => u.Address)).ToArray();
                }
                catch { }
                _localAt = DateTime.UtcNow;
            }
            return _local.Any(l => l.Equals(a));
        }

        public static bool SourceAllowed(IPAddress a)
        {
            if (IsLocal(a)) return true;
            var list = AllowedSources;
            if (list.Any(x => x.Equals("any", StringComparison.OrdinalIgnoreCase))) return true;
            string ip = a?.ToString();
            return ip != null && list.Contains(ip);
        }

        /// <summary>At most this many events per datagram (S3).</summary>
        public const int MaxEventsPerPacket = 50;

        /// <summary>The address our own position (ArmaTAK, port 4349) last came from.</summary>
        public static volatile IPAddress SelfSource;

        /// <summary>
        /// A TAK Server account (y-a-t-s) decides where TABTAK sends the player's position, chat and markers, so it is
        /// taken only from this PC or from the ArmaTAK that sends our own position, never from anyone else on the LAN.
        /// </summary>
        public static bool TrustedForAccount(IPAddress from)
            => from != null && (IPAddress.IsLoopback(from) || from.Equals(SelfSource));

        readonly TrackStore _store;
        readonly NmeaState _nmea = new NmeaState();
        UdpClient _client;
        Thread _thread;
        volatile bool _running;

        public UdpFeed(int port, FeedRole role, TrackStore store, string multicast = null)
        {
            Port = port; Role = role; _store = store; Multicast = multicast;
        }

        /// <summary>What this feed has already logged (sources seen, refused, protobuf), so each is logged once.</summary>
        readonly HashSet<string> _seen = new HashSet<string>();
        int _badLogged;
        bool Once(string key) { lock (_seen) return _seen.Add(key); }

        public void Start()
        {
            try
            {
                var c = new UdpClient(AddressFamily.InterNetwork);
                // Share the port only for multicast. For unicast, Windows would hand each datagram to just one
                // of the sharing apps, so a clear "port in use" error is better than silently missing packets.
                if (!string.IsNullOrEmpty(Multicast))
                    c.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                c.Client.ReceiveBufferSize = 1 << 20;
                c.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                if (!string.IsNullOrEmpty(Multicast)) c.JoinMulticastGroup(IPAddress.Parse(Multicast));
                _client = c;
                _running = true;
                _thread = new Thread(Loop) { IsBackground = true, Name = "udp" + Port };
                _thread.Start();
            }
            catch (Exception ex)
            {
                Error = ex is SocketException se && se.SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? "port in use (is WinTAK or another copy running?)" : ex.Message;
            }
        }

        void Loop()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                byte[] data;
                try { data = _client.Receive(ref any); }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { if (!_running) return; continue; }
                Interlocked.Increment(ref Packets);
                LastPacketUtc = DateTime.UtcNow;
                bool multicast = !string.IsNullOrEmpty(Multicast);
                if (!multicast && !SourceAllowed(any.Address))
                {
                    Interlocked.Increment(ref Rejected); Interlocked.Increment(ref RefusedPackets);
                    LastRefusedSource = any.Address.ToString();
                    if (Once("refused " + LastRefusedSource))
                        AppLog.Warn($"UDP {Port}: refused CoT from {LastRefusedSource} (another computer; allow it on the Network page if it is yours)");
                    continue;
                }
                if (Once(any.Address.ToString())) AppLog.Info($"UDP {Port}: first packet from {any.Address}");
                Handle(data, any.Address, multicast);
            }
        }

        void Handle(byte[] data, IPAddress from, bool multicast = false)
        {
            if (data.Length == 0) return;
            // TAK Protocol (protobuf) packets start with 0xBF. ArmaTAK sends XML, so these are counted and skipped.
            if (data[0] == 0xBF) { Interlocked.Increment(ref Rejected); if (Once("protobuf")) AppLog.Warn($"UDP {Port}: TAK protobuf packet from {from} skipped (TABTAK reads XML CoT)"); return; }
            string text = Encoding.UTF8.GetString(data);
            if (text.TrimStart().StartsWith("$", StringComparison.Ordinal))
            {
                var ev = _nmea.Feed(text);
                if (ev != null) { _store.Apply(ev, Role); Interlocked.Increment(ref Events); NoteSelfSource(from); }
                return;
            }
            var events = CotParser.Parse(text);
            if (events.Count == 0)
            {
                Interlocked.Increment(ref Rejected);
                if (Interlocked.Increment(ref _badLogged) <= 5) AppLog.Warn($"UDP {Port}: unreadable packet from {from} ({data.Length} bytes)" +
                        // The log goes into bug reports: never the start of a control message (an account carries its password).
                        (text.IndexOf("y-a-", StringComparison.Ordinal) >= 0 ? "" : ": " + (text.Length > 200 ? text.Substring(0, 200) + "…" : text)));
                return;
            }
            if (events.Count > MaxEventsPerPacket) { Interlocked.Increment(ref Rejected); events = events.Take(MaxEventsPerPacket).ToList(); }
            foreach (var ev in events)
            {
                if (multicast && ev.Type.StartsWith("y-a-", StringComparison.Ordinal)) { Interlocked.Increment(ref Rejected); continue; }
                if (ev.Type == "y-a-t-s" && !TrustedForAccount(from)) { Interlocked.Increment(ref Rejected); continue; }
                _store.Apply(ev, Role); Interlocked.Increment(ref Events);
                if (!ev.Type.StartsWith("y-a-", StringComparison.Ordinal)) NoteSelfSource(from);
            }
        }

        /// <summary>
        /// Remembers where our own position comes from, once a position was read from it. Only this PC or a host
        /// listed by address counts: with AllowedSources=any, one packet to this port must not make a stranger the
        /// sender TABTAK takes a TAK Server account from.
        /// </summary>
        void NoteSelfSource(IPAddress from)
        {
            if (Role != FeedRole.Self || from == null) return;
            if (IsLocal(from) || AllowedSources.Contains(from.ToString())) SelfSource = from;
        }

        public string Describe()
        {
            string name = Role == FeedRole.Self ? "own position" : "team/markers";
            string mc = string.IsNullOrEmpty(Multicast) ? "" : " " + Multicast;
            if (Error != null) return $"UDP {Port}{mc} ({name}): {Error}";
            return $"UDP {Port}{mc} ({name}): {Packets} pkts";
        }

        public void Dispose()
        {
            _running = false;
            try { _client?.Close(); } catch { }
        }
    }

    public class Track
    {
        public CotEvent Event;
        public DateTime ReceivedUtc;
        public DateTime ExpiresUtc;
        public FeedRole Source;
        /// <summary>The data package this came from, or null for live CoT.</summary>
        public string Package;
        public readonly List<GeoPoint> Trail = new List<GeoPoint>();
    }

    /// <summary>Thread-safe set of live CoT tracks keyed by uid.</summary>
    public class TrackStore
    {
        readonly object _lock = new object();
        readonly Dictionary<string, Track> _tracks = new Dictionary<string, Track>();
        readonly Dictionary<string, DcsReports> _dcs = new Dictionary<string, DcsReports>();   // both reports of each DCS aircraft
        readonly OwnLook _ownLook = new OwnLook();   // a player's own look, beside what ArmaTAK says of them
        public string SelfUid { get; private set; }
        /// <summary>The terrain ArmaTAK says is loaded (Arma's worldName, lower case), or null until it says.</summary>
        public string World { get; private set; }
        public int Version { get; private set; }
        public int TrailLength = 60;
        /// <summary>Most live contacts kept (security review S10).</summary>
        public const int MaxTracks = 5000;

        public event Action Changed;

        /// <summary>
        /// Package id of the markers and shapes made on this tablet. ArmaTAK's marker relay sends shared markers to
        /// all of a player's devices, so a copy of one of ours can come back: it must not overwrite ours (and drop
        /// it from "mine"). A delete of one of ours (deleted on another device) removes it and raises OwnDeleted.
        /// </summary>
        public string OwnPackage;
        public event Action<string> OwnDeleted;

        /// <summary>GeoChat received on any port (cTab messages ArmaTAK forwards).</summary>
        public readonly ChatLog Chat = new ChatLog();

        public TrackStore()
        {
            Chat.IsMyUid = uid =>
            {
                if (string.IsNullOrEmpty(uid)) return false;
                if (uid.StartsWith("TABTAK-", StringComparison.Ordinal) && (uid == "TABTAK-" + Environment.MachineName || IsSelf(uid.Substring(7)))) return true;
                return IsSelf(uid);
            };
            Chat.IsOnMap = uid => { lock (_lock) return _tracks.ContainsKey(uid); };
        }

        bool IsSelf(string uid) { lock (_lock) return uid == SelfUid || (ManualActive && uid == _uidBeforeManual); }

        /// <summary>The player's ACRE2 radios, from ArmaTAK's radio bridge.</summary>
        public readonly RadioState Radio = new RadioState();

        /// <summary>The player's MPU-5 / Wave Relay, from ArmaTAK (Radios > WaveRelay).</summary>
        public readonly WaveRelayState WaveRelay = new WaveRelayState();

        /// <summary>Emergency alerts (911, troops in contact ...) other users raised (v0.9.32).</summary>
        public readonly EmergencyBoard Emergencies = new EmergencyBoard();

        /// <summary>ArmaTAK's TAK Server account for this player's side or Zeus slot (y-a-t-s).</summary>
        public event Action<CotEvent> TakServerAccount;
        /// <summary>ArmaTAK sent something for a plugin (y-a-p-s). Raised on the thread that received it.</summary>
        public event Action<CotEvent> PluginData;

        // ---------- manual position ----------
        // For a user who gets no GPS: a position entered by hand stands in as our own until real GPS arrives, the user
        // cancels it or TABTAK closes. It lives only here, in memory: it is never written to the settings.

        /// <summary>Our own position is one entered by hand.</summary>
        public bool ManualActive { get; private set; }
        /// <summary>Real GPS arrived and replaced the manual position (raised on the feed's thread).</summary>
        public event Action ManualReplaced;
        public const string ManualRemark = "Position entered by hand";
        CotEvent _lastGps;       // the last own position from GPS: who we are, also after it went stale

        /// <summary>The team colour and role the player picked (TeamDots), "" to keep what our position arrives with.
        /// _mySymbol is the symbol they picked (UnitSymbol), "" for what ArmaTAK gives.</summary>
        string _myTeam = "", _myRole = "", _mySymbol = "";

        /// <summary>Puts the player's own colour and role on our position, now and on every report from here on.</summary>
        public void SetMyIcon(string team, string role, string symbol = "")
        {
            lock (_lock)
            {
                _myTeam = TeamDots.Colour(team); _myRole = TeamDots.Role(role); _mySymbol = UnitSymbol.Valid(symbol);
                if (SelfUid != null && _tracks.TryGetValue(SelfUid, out var t)) MyIcon(t.Event);
                Version++;
            }
            Changed?.Invoke();
        }

        void MyIcon(CotEvent ev)
        {
            // Commanding a vehicle: its symbol, not ours, and no team colour, or TAK would draw a dot.
            if (ev.InVehicle && !ev.ManualFix) { ev.GroupName = ""; ev.GroupRole = ""; return; }
            if (_mySymbol != "" && !ev.ManualFix) { ev.Type = UnitSymbol.Type(_mySymbol); ev.SymbolWords = UnitSymbol.Words(_mySymbol); }
            if (!ev.ManualFix && UnitSymbol.IsOwnSymbol(ev))
            {
                if (_myTeam != "") ev.DotColour = _myTeam;
                ev.GroupName = ""; ev.GroupRole = ""; return;
            }
            // The colour picked here, else the one ArmaTAK gives our callsign.
            if (_myTeam != "") ev.GroupName = _myTeam;
            else if (ev.DotColour != "") ev.GroupName = ev.DotColour;
            if (_myRole == "") return;
            ev.GroupRole = _myRole;
            if (string.IsNullOrEmpty(ev.GroupName)) ev.GroupName = TeamDots.DefaultColour;   // a role travels with a colour
        }
        Track _beforeManual;     // the own-position track the manual one covers
        string _uidBeforeManual;

        DateTime _lastGpsAt;

        /// <summary>Whether the latest own-position report from ArmaTAK says the Arma server sends us, and its age in seconds.</summary>
        public (bool ServerSends, double Age) ServerTrack(DateTime now)
        {
            lock (_lock) return (_lastGps?.ServerSends == true, (now - _lastGpsAt).TotalSeconds);
        }

        /// <summary>Own position from GPS in the last 10 seconds.</summary>
        public bool GpsLive
        {
            get
            {
                lock (_lock)
                    return !ManualActive && SelfUid != null && _tracks.TryGetValue(SelfUid, out var t) && (DateTime.UtcNow - t.ReceivedUtc).TotalSeconds <= 10;
            }
        }

        /// <summary>The uid ArmaTAK knows us by, or null when no own position came from it (a manual one doesn't count).</summary>
        public string GpsUid { get { lock (_lock) return ManualActive ? _uidBeforeManual : Self?.Event.Uid; } }

        /// <summary>Makes a point entered by hand our own position. False when GPS is arriving or the point isn't on Earth.</summary>
        public bool SetManual(double lat, double lon, double hae, string fallbackUid, string callsign)
        {
            if (!CotParser.OnEarth(lat, lon) || GpsLive) return false;
            lock (_lock)
            {
                if (!ManualActive)
                {
                    _uidBeforeManual = SelfUid;
                    _beforeManual = SelfUid != null && _tracks.TryGetValue(SelfUid, out var was) ? was : null;
                }
                var gps = SelfUid != null && _lastGps?.Uid == SelfUid ? _lastGps : null;
                var now = DateTime.UtcNow;
                string uid = SelfUid ?? fallbackUid;
                var manual = _tracks[uid] = new Track
                {
                    Event = new CotEvent
                    {
                        Uid = uid, Type = gps?.Type ?? "a-f-G-U-C", How = "h-e", Callsign = string.IsNullOrEmpty(gps?.Callsign) ? callsign : gps.Callsign,
                        GroupName = gps?.GroupName ?? "", GroupRole = gps?.GroupRole ?? "", DotColour = gps?.DotColour ?? "",
                        Lat = lat, Lon = lon, Hae = hae, Time = now, Start = now, Stale = now.AddYears(1), Remarks = ManualRemark, ManualFix = true,
                    },
                    ReceivedUtc = now, ExpiresUtc = DateTime.MaxValue, Source = FeedRole.Self,
                };
                MyIcon(manual.Event);
                SelfUid = uid; ManualActive = true; Version++;
            }
            Changed?.Invoke();
            return true;
        }

        /// <summary>Drops the manual position. The last GPS position shows again if it hasn't gone stale.</summary>
        public void CancelManual()
        {
            lock (_lock)
            {
                if (!ManualActive) return;
                EndManual();
                if (_beforeManual != null && _beforeManual.ExpiresUtc > DateTime.UtcNow) _tracks[SelfUid] = _beforeManual;
                _beforeManual = null; Version++;
            }
            Changed?.Invoke();
        }

        void EndManual()
        {
            _tracks.Remove(SelfUid);
            SelfUid = _uidBeforeManual;
            ManualActive = false;
        }

        DateTime _newMinute = DateTime.MinValue; int _newCount;

        /// <param name="fromServer">It came through the TAK Server, not from ArmaTAK on this PC.</param>
        public void Apply(CotEvent ev, FeedRole source, bool fromServer = false)
        {
            if (ev == null || !CotParser.OnEarth(ev.Lat, ev.Lon)) return;   // NMEA and plugins come this way too
            if (ServerTracking.IsServerLink(ev.Uid) || ServerTracking.IsServerLink(ev.DeleteTarget)) return;   // no user, not shown
            if (ev.Type == "y-a-t-s") { AppLog.Info("TAK Server account offered by ArmaTAK (" + source + ")"); TakServerAccount?.Invoke(ev); return; }
            if (ev.Type == PluginArmaProtocol.DataType) { if (!fromServer) PluginData?.Invoke(ev); return; }   // never from a TAK Server
            if (ev.IsChat) { AppLog.Info($"Chat in: from {AppLog.Name(!string.IsNullOrEmpty(ev.ChatSender) ? ev.ChatSender : !string.IsNullOrEmpty(ev.Callsign) ? ev.Callsign : "?")}"); Chat.AddIncoming(ev); return; }
            if (ev.Type == "y-a-r-w" || ev.Type == "y-a-r-m") { WaveRelay.Apply(ev); return; } // Radios > WaveRelay (MPU-5)
            if (ev.Type.StartsWith("y-a-r-", StringComparison.Ordinal)) { Radio.Apply(ev); return; }   // ArmaTAK radio bridge (Radios > Harris)
            // Emergencies (ATAK b-a-o-*): a banner and a map highlight, not a marker.
            if (Emergency.IsEmergency(ev) || ev.Type == Emergency.CancelType) { Emergencies.Apply(ev); Changed?.Invoke(); return; }
            if (ev.IsDelete && Emergencies.Remove(ev.DeleteTarget)) { Changed?.Invoke(); return; }
            string ownDeleted = null, logLine = null;
            bool gpsBack = false;
            lock (_lock)
            {
                if (ManualActive && source == FeedRole.Self && !ev.IsDelete) { EndManual(); _beforeManual = null; gpsBack = true; }
                // The TAK Server can send our own report (or its removal) back to us: the manual position stays.
                else if (ManualActive && (ev.Uid == SelfUid || ev.DeleteTarget == SelfUid)) return;
                // And the Arma server's copy of our position reaches us through it: we know better where we are.
                if (fromServer && SelfUid != null && (ev.Uid == SelfUid || ev.DeleteTarget == SelfUid)) return;
                if (ev.IsDelete)
                {
                    if (ev.DeleteTarget != null && _dcs.TryGetValue(ev.DeleteTarget, out var dcs))
                    {
                        dcs.Drop(fromServer);
                        if (ShowOtherDcsReport(ev.DeleteTarget, dcs)) { Version++; goto done; }
                    }
                    if (ev.DeleteTarget != null && _tracks.TryGetValue(ev.DeleteTarget, out var gone))
                    {
                        _tracks.Remove(ev.DeleteTarget);
                        if (OwnPackage != null && gone.Package == OwnPackage) ownDeleted = ev.DeleteTarget;
                        logLine = $"Deleted by sender: {AppLog.Name(gone.Event?.Callsign)} ({gone.Event?.Type}, uid {AppLog.Uid(ev.DeleteTarget)})";
                    }
                    else logLine = $"Delete for something not on the map: uid {AppLog.Uid(ev.DeleteTarget)}";
                    Version++;
                }
                else if (OwnPackage != null && _tracks.TryGetValue(ev.Uid, out var mine) && mine.Package == OwnPackage)
                {
                    return; // an echo of a marker made here: ours stays as it is
                }
                else
                {
                    var now = DateTime.UtcNow;
                    // Use the sender's intended lifetime (stale - time) from the moment of receipt, so a
                    // clock difference between Arma's PC and this one doesn't expire contacts early.
                    TimeSpan life = TimeSpan.FromMinutes(5);
                    if (ev.Stale > DateTime.MinValue && ev.Time > DateTime.MinValue && ev.Stale > ev.Time)
                        life = ev.Stale - ev.Time;
                    if (life > TimeSpan.FromHours(24)) life = TimeSpan.FromHours(24);
                    if (source == FeedRole.Team && ev.Uid != SelfUid) _ownLook.Apply(ev, fromServer, now, life, MaxTracks);

                    if (source == FeedRole.Team && ev.IsDcsAircraft)
                    {
                        if (!_dcs.TryGetValue(ev.Uid, out var both)) _dcs[ev.Uid] = both = new DcsReports();
                        both.Add(ev, now, life, fromServer);
                        var show = both.Choose(now) ?? (ev.FromDcs ? both.Own : both.StandIn);
                        if (show.Event != ev && _tracks.ContainsKey(ev.Uid)) return;   // the other report is the one on the map
                        ev = both.Merged(show); life = show.Expires - now;
                    }

                    if (!_tracks.TryGetValue(ev.Uid, out var t))
                    {
                        // Security review S10: at most MaxTracks live contacts; a flood of new uids pushes out the
                        // oldest live ones (never our own position or data-package items).
                        if (_tracks.Count >= MaxTracks)
                        {
                            var oldest = _tracks.Where(kv => kv.Key != SelfUid && kv.Value.Package == null)
                                .OrderBy(kv => kv.Value.ReceivedUtc).Take(_tracks.Count - MaxTracks + MaxTracks / 10).Select(kv => kv.Key).ToList();
                            foreach (var k in oldest) _tracks.Remove(k);
                        }
                        t = new Track();
                        _tracks[ev.Uid] = t;
                        // At most 100 new items a minute are listed one by one (a flood or a big mission would fill the log).
                        if (DateTime.UtcNow - _newMinute > TimeSpan.FromMinutes(1))
                        {
                            if (_newCount > 100) logLine = $"… and {_newCount - 100} more new items in that minute (not listed). ";
                            _newMinute = DateTime.UtcNow; _newCount = 0;
                        }
                        if (++_newCount <= 100) logLine += $"New on the map: {AppLog.Name(ev.Callsign)} ({ev.Type}, uid {AppLog.Uid(ev.Uid)}, {(source == FeedRole.Self ? "own position" : "team feed")})";
                    }
                    if (source == FeedRole.Self || ev.Uid == SelfUid) MyIcon(ev);
                    bool moved = t.Event == null || Math.Abs(t.Event.Lat - ev.Lat) > 1e-7 || Math.Abs(t.Event.Lon - ev.Lon) > 1e-7;
                    t.Event = ev;
                    t.ReceivedUtc = now;
                    // v0.9.23: marks never go stale, only users/units whose source stops sending do.
                    // A mark stays until it is deleted (t-x-d-d), cleared, or its data package/mission is removed.
                    t.ExpiresUtc = source == FeedRole.Self || ev.IsLive ? now + life : DateTime.MaxValue;
                    t.Source = source;
                    t.Package = null;
                    // A contact with no position (aboard a vehicle) has no trail, to it or from it.
                    if (ev.NoPosition || (t.Trail.Count > 0 && t.Trail[t.Trail.Count - 1].Lat == 0 && t.Trail[t.Trail.Count - 1].Lon == 0)) t.Trail.Clear();
                    if (moved && !ev.NoPosition && !ev.IsDrawing && ev.Type.StartsWith("a-", StringComparison.Ordinal))
                    {
                        t.Trail.Add(new GeoPoint(ev.Lat, ev.Lon));
                        if (t.Trail.Count > TrailLength) t.Trail.RemoveAt(0);
                    }
                    if (source == FeedRole.Self) { SelfUid = ev.Uid; _lastGps = ev; _lastGpsAt = now; }
                    if (source == FeedRole.Self && !string.IsNullOrEmpty(ev.World)) World = ev.World;
                    Version++;
                }
                done:;
            }
            if (logLine != null) AppLog.Info(logLine);
            if (ownDeleted != null) OwnDeleted?.Invoke(ownDeleted);
            if (gpsBack) ManualReplaced?.Invoke();
            Changed?.Invoke();
        }

        /// <summary>Puts the report of a DCS aircraft that is still good on its track. False when there is none.</summary>
        bool ShowOtherDcsReport(string uid, DcsReports both)
        {
            var show = both.Choose(DateTime.UtcNow);
            if (show == null || !_tracks.TryGetValue(uid, out var t)) { _dcs.Remove(uid); return false; }
            t.Event = both.Merged(show); t.ReceivedUtc = show.At; t.ExpiresUtc = show.Expires;
            return true;
        }

        /// <summary>Removes expired tracks; returns true if anything changed.</summary>
        public bool Expire()
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                var dead = _tracks.Where(kv => kv.Value.ExpiresUtc < now).Select(kv => kv.Key).ToList();
                int stale = dead.Count;
                if (_dcs.Count > 0)
                {
                    dead.RemoveAll(k => _dcs.TryGetValue(k, out var both) && ShowOtherDcsReport(k, both));
                    foreach (var k in _dcs.Keys.Where(k => !_tracks.ContainsKey(k)).ToList()) _dcs.Remove(k);
                }
                if (dead.Count > 0)
                    AppLog.Info($"Went stale ({dead.Count}): " + string.Join(", ", dead.Take(10).Select(k => AppLog.Name(_tracks[k].Event?.Callsign ?? k))) + (dead.Count > 10 ? ", …" : ""));
                foreach (var k in dead) _tracks.Remove(k);
                if (stale > 0) Version++;
                return stale > 0;
            }
        }

        /// <summary>Removes live tracks; imported data package items stay, and so does a manual own position.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                foreach (var k in _tracks.Where(kv => kv.Value.Package == null && !(ManualActive && kv.Key == SelfUid)).Select(kv => kv.Key).ToList()) _tracks.Remove(k);
                _dcs.Clear();
                if (ManualActive) _beforeManual = null; else SelfUid = null;
                Version++;
            }
            Changed?.Invoke();
        }

        /// <summary>Adds a data package's items. They don't go stale; they stay until the package is removed.</summary>
        public void ApplyPackage(string packageUid, IEnumerable<CotEvent> events)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                foreach (var ev in events)
                    _tracks[ev.Uid] = new Track { Event = ev, ReceivedUtc = now, ExpiresUtc = DateTime.MaxValue, Source = FeedRole.Team, Package = packageUid };
                Version++;
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// The contents of a TAK Server Data Sync mission: kept until removed from the mission (no expiry), replacing
        /// what the mission held before. Markers made on this tablet stay ours. A mark moved without being published
        /// again is newer here than in the mission, and stays where it was moved to.
        /// </summary>
        public void ApplyMission(string mission, IEnumerable<CotEvent> events)
        {
            string pkg = "mission:" + mission;
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                var keep = new HashSet<string>();
                foreach (var ev in events)
                {
                    if (string.IsNullOrEmpty(ev.Uid) || ev.Uid == SelfUid) continue;
                    if (_tracks.TryGetValue(ev.Uid, out var t) && OwnPackage != null && t.Package == OwnPackage) continue;
                    keep.Add(ev.Uid);
                    var show = ev;
                    if (t != null && (t.Package == null || t.Package == pkg) && t.Event.Time > ev.Time)
                    {
                        if (t.Event.IsLive) continue;
                        show = t.Event;
                    }
                    _tracks[ev.Uid] = new Track { Event = show, ReceivedUtc = now, ExpiresUtc = DateTime.MaxValue, Source = FeedRole.Team, Package = pkg };
                }
                foreach (var k in _tracks.Where(kv => kv.Value.Package == pkg && !keep.Contains(kv.Key)).Select(kv => kv.Key).ToList()) _tracks.Remove(k);
                Version++;
            }
            Changed?.Invoke();
        }

        /// <summary>Items the server says were taken out of a mission. Ours stay, and so does a user or unit reporting live.</summary>
        public void RemoveFromMission(string mission, IEnumerable<string> uids)
        {
            string pkg = "mission:" + mission;
            bool any = false;
            lock (_lock)
            {
                foreach (var uid in uids)
                    if (_tracks.TryGetValue(uid, out var t) && (t.Package == pkg || t.Package == null && t.Source == FeedRole.Team && !t.Event.IsLive))
                        any |= _tracks.Remove(uid);
                if (any) Version++;
            }
            if (any) Changed?.Invoke();
        }

        public void Remove(string uid)
        {
            lock (_lock) { _tracks.Remove(uid); _dcs.Remove(uid); Version++; }
            Changed?.Invoke();
        }

        public void RemovePackage(string packageUid)
        {
            lock (_lock)
            {
                foreach (var k in _tracks.Where(kv => kv.Value.Package == packageUid).Select(kv => kv.Key).ToList()) _tracks.Remove(k);
                Version++;
            }
            Changed?.Invoke();
        }

        public List<Track> Snapshot()
        {
            lock (_lock) return _tracks.Values.Select(t => new Track
            {
                Event = t.Event, ReceivedUtc = t.ReceivedUtc, ExpiresUtc = t.ExpiresUtc, Source = t.Source, Package = t.Package,
            }.WithTrail(t.Trail)).ToList();
        }

        public Track Self
        {
            get
            {
                lock (_lock)
                    return SelfUid != null && _tracks.TryGetValue(SelfUid, out var t) ? t : null;
            }
        }
    }

    static class TrackExtensions
    {
        public static Track WithTrail(this Track t, List<GeoPoint> trail) { t.Trail.AddRange(trail); return t; }
    }
}
