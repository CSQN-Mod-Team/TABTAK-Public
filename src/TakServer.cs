using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// The TAK Server account ArmaTAK hands this player for their Arma side or Zeus slot
    /// (CoT type y-a-t-s, &lt;__takserver host enrollPort streamPort username password role/&gt;).
    /// An empty host means: disconnect.
    /// </summary>
    public class TakServerProfile
    {
        public string Host = "", Username = "", Password = "", Role = "";
        public int EnrollPort = 8446, StreamPort = 8089, MissionPort = 8443;
        /// <summary>A ready client certificate and the server's CA (the built-in account): no enrollment, no password.</summary>
        public X509Certificate2 Cert, Ca;
        /// <summary>Opens the ready-made certificate again from its .p12, when its key can no longer be used.</summary>
        public Func<X509Certificate2> Reopen;
        public bool BuiltIn;
        /// <summary>v0.9.39: the name of the plugin a built-in account came from, or null.</summary>
        public string FromPlugin;

        public bool IsEmpty => string.IsNullOrEmpty(Host) || string.IsNullOrEmpty(Username);
        public string Key => $"{Host}|{EnrollPort}|{StreamPort}|{Username}|{Password}|{Cert?.Thumbprint}";

        public static TakServerProfile FromEvent(CotEvent ev)
        {
            var el = ev.Detail?.Element("__takserver");
            if (el == null) return null;
            string A(string n) => (string)el.Attribute(n) ?? "";
            int P(string n, int d) => int.TryParse(A(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0 && v < 65536 ? v : d;
            return new TakServerProfile
            {
                Host = A("host").Trim(), Username = A("username").Trim(), Password = A("password"), Role = A("role"),
                EnrollPort = P("enrollPort", 8446), StreamPort = P("streamPort", 8089), MissionPort = P("missionPort", 8443),
            };
        }

        /// <summary>
        /// Which account to use. In Arma (ArmaTAK feeds our position) the account ArmaTAK hands out for the slot wins,
        /// even an empty one ("no account for your slot"), so a player on another side never ends up on BLUFOR's
        /// picture. Then the one typed in, then the built-in (planning) one: outside Arma, and in a mission that hands out
        /// nothing at all, once ArmaTAK has had its time ("outside", <paramref name="armaSilent"/>) or without waiting
        /// ("always"). <paramref name="armaFresh"/>: ArmaTAK's last account is recent.
        /// </summary>
        public static TakServerProfile Choose(bool linkOn, TakServerProfile arma, bool armaFresh, bool inArma, bool armaSilent,
            TakServerProfile manual, TakServerProfile builtIn, string builtInMode)
        {
            var none = new TakServerProfile();
            if (!linkOn) return none;
            bool armaApplies = arma != null && (inArma || armaFresh);
            if (armaApplies && !arma.IsEmpty) return arma;
            if (manual != null && !manual.IsEmpty) return manual;
            bool builtInOk = builtIn != null && !builtIn.IsEmpty && builtInMode != "off"
                && (!inArma && builtInMode != "always" || !armaApplies && (armaSilent || builtInMode == "always"));
            if (builtInOk) return builtIn;
            return armaApplies ? arma : none;
        }

        /// <summary>v0.9.52: where the account came from, for the usage summary: the mission, ready-made (a plugin's), or typed in.</summary>
        public string Kind => BuiltIn ? "ready" : Role == "manual" ? "typed" : "mission";

        public string RoleLabel => Role switch
        {
            "zeus" => "Zeus",
            "west" => "BLUFOR",
            "east" => "OPFOR",
            "guer" => "Independent",
            "civ" => "Civilian",
            _ => Role,
        };
    }

    /// <summary>
    /// Connection to a TAK Server with the account ArmaTAK gave us: enrolls for a client certificate
    /// (/Marti/api/tls/signClient/v2, kept per server and user), then streams CoT over TLS. What the
    /// server sends goes into the track store; markers, drawings, deletes, chat and our own position go
    /// to the server, which then shares them with Arma (ArmaTAK's TAK Server sync) and other users.
    /// </summary>
    public partial class TakServerLink : IDisposable
    {
        public volatile string Status = "Not connected";
        public volatile bool Connected;
        public TakServerProfile Profile { get; private set; }
        public long Received, Sent;
        long _connectedAt, _heardAt;
        /// <summary>When this connection was made, and when the server last sent anything at all (pings count).</summary>
        public DateTime ConnectedAt => new DateTime(Interlocked.Read(ref _connectedAt), DateTimeKind.Utc);
        public DateTime HeardAt => new DateTime(Interlocked.Read(ref _heardAt), DateTimeKind.Utc);
        /// <summary>Why the last connection failed or ended ("" before the first failure).</summary>
        public volatile string LastError = "";
        /// <summary>v0.9.52: told, on the link's own thread, of each connection made ("connects"), lost ("drop.closed") and
        /// tried in vain ("fail.refused"). The part after the dot is one of <see cref="Kinds"/>, never the server's own words.</summary>
        public Action<string> Happened;
        /// <summary>Data Sync calls in a row that got no answer. A refusal is an answer: the server works.</summary>
        public volatile int DataSyncTimeouts;
        /// <summary>Data Sync missions this account can see (each side sees only its own), and the one our markers go into.</summary>
        public volatile string[] Missions = new string[0];
        public volatile string PublishMission;
        public volatile string MissionStatus = "";
        /// <summary>The uid we report our position with (subscriptions are tied to it).</summary>
        public Func<string> ClientUid = () => "TABTAK-" + Environment.MachineName;
        X509Certificate2 _client, _ca;
        readonly AutoResetEvent _missionPoke = new AutoResetEvent(false);
        /// <summary>The missions seen on this connection, each with the uid we are subscribed to it as (null: not yet).</summary>
        readonly Dictionary<string, string> _subscribed = new Dictionary<string, string>();
        volatile string _registeredUid;
        /// <summary>When the next look at the missions is due. Kept across reconnects: what it saw of the unit counts.</summary>
        readonly MissionPace _pace = new MissionPace();
        readonly MissionRemovals _removals = new MissionRemovals();
        readonly Random _jitter = new Random(Guid.NewGuid().GetHashCode());
        /// <summary>Marks sent live while the first look at the missions was still to come, to be stored once we have
        /// joined: in the order placed, one per uid.</summary>
        readonly List<(string Uid, string Xml)> _waiting = new List<(string, string)>();
        const int MaxWaiting = 200;
        /// <summary>Set while the link ends a connection itself, to register a new uid.</summary>
        volatile bool _leaving;
        DateTime _leftAt = DateTime.MinValue;

        /// <summary>
        /// The uid the server has for this connection, or null. It takes it from the first event whose contact has an
        /// endpoint and a callsign (our position report) and keeps it until the connection ends. Direct chat, mission
        /// markers and mission updates all go by it.
        /// </summary>
        public string RegisteredUid => _registeredUid;

        readonly TrackStore _store;
        readonly string _certDir;
        readonly BlockingCollection<string> _outbox = new BlockingCollection<string>(new ConcurrentQueue<string>(), 512);
        Thread _thread;
        volatile bool _running;
        bool _heard;   // the server sent something on this connection
        Stream _stream;
        TcpClient _tcp;

        public TakServerLink(TrackStore store, string certDir)
        {
            _store = store;
            _certDir = certDir;
            try { if (File.Exists(RemovedFile)) _removed.AddRange(File.ReadAllLines(RemovedFile).Where(l => l.Length > 0)); } catch { }
        }

        /// <summary>Uses this account: reconnects if it differs from the current one; an empty one disconnects.</summary>
        public void Use(TakServerProfile p)
        {
            if (p == null) return;
            if (Profile != null && p.Key == Profile.Key && (_running || p.IsEmpty)) return;
            Stop();
            Profile = p; LastError = ""; DataSyncTimeouts = 0;
            if (p.IsEmpty) { Status = string.IsNullOrEmpty(p.Role) ? "Not connected" : "Not connected (no account for this slot)"; return; }
            _running = true;
            _thread = new Thread(Run) { IsBackground = true, Name = "takserver" };
            _thread.Start();
        }

        static readonly Regex XmlDeclRx = new Regex(@"^\s*<\?xml[^>]*\?>", RegexOptions.CultureInvariant);

        /// <summary>Queues CoT for the server. False if not connected (the caller sends it to ArmaTAK instead).</summary>
        public bool Send(string xml)
        {
            if (!Connected || _leaving || string.IsNullOrEmpty(xml)) return false;
            // The server takes events one after another: drop the XML declaration.
            xml = XmlDeclRx.Replace(xml, "");
            return _outbox.TryAdd(xml);
        }

        /// <summary>
        /// Queues our position report (<see cref="TakFraming.SelfReport"/>) with its uid. When the uid is no longer the
        /// one the server has, the link connects again, at most every 30 s, and returns false: send it again.
        /// </summary>
        public bool SendSelf(string uid, string xml)
        {
            string known = _registeredUid;
            if (Connected && !_leaving && known != null && known != uid && DateTime.UtcNow - _leftAt >= TimeSpan.FromSeconds(30))
            {
                _leftAt = DateTime.UtcNow;
                _leaving = true;
                AppLog.Info("TAK Server: connecting again, so the server learns our new id.");
                // The writer closes the connection when it gets here, after what is already queued.
                if (!_outbox.TryAdd(null)) try { _tcp?.Close(); } catch { }
                return false;
            }
            if (!Send(xml)) return false;
            // Before the first look there is nothing to hurry for: that one subscribes under this uid.
            if (_registeredUid == null) { _registeredUid = uid; if (!_pace.FirstPending) HurryLook(); }
            return true;
        }

        public void Stop()
        {
            _running = false;
            Connected = false;
            _registeredUid = null; _leaving = false;
            try { _stream?.Dispose(); } catch { }
            try { _tcp?.Close(); } catch { }
            _thread?.Join(2000);
            _thread = null;
            while (_outbox.TryTake(out _)) { }
            _missionPoke.Set();
            Missions = new string[0]; PublishMission = null; MissionStatus = "";
            _pace.Reset();
            lock (_waiting) _waiting.Clear();
            Status = "Not connected";
        }

        public void Dispose() => Stop();

        void Run()
        {
            int backoff = 2;
            bool again = false;   // connecting again to register a new uid: not counted, and at once
            while (_running)
            {
                var p = Profile;
                bool offered = false, made = false; _heard = false;
                double wait = 0;
                Thread writer = null;
                try
                {
                    var (client, ca) = LoadOrEnroll(p);
                    _client = client; _ca = ca;
                    Status = $"Connecting to {p.Host}:{p.StreamPort}…";
                    _tcp = new TcpClient();
                    var connect = _tcp.BeginConnect(p.Host, p.StreamPort, null, null);
                    if (!connect.AsyncWaitHandle.WaitOne(10000)) throw new LinkException("timeout", "timed out connecting");
                    _tcp.EndConnect(connect);
                    var ssl = new SslStream(_tcp.GetStream(), false, (s, cert, chain, errors) => ServerTrusted(cert, ca));
                    offered = true;
                    ssl.AuthenticateAsClient(p.Host, new X509CertificateCollection { client }, SslProtocols.Tls12, false);
                    _stream = ssl;
                    DataSyncTimeouts = 0;
                    Interlocked.Exchange(ref _connectedAt, DateTime.UtcNow.Ticks);
                    DropStale();
                    lock (_subscribed) _subscribed.Clear();
                    _leaving = false;   // asked for just as the last connection ended on its own
                    _pace.Connected(DateTime.UtcNow);   // before anybody sees us connected: its first look is pending
                    Connected = made = true;
                    if (!again) Happened?.Invoke("connects");
                    again = false;
                    backoff = 2;
                    Status = $"Connected to {p.Host} as {p.Username} ({p.RoleLabel})";
                    writer = new Thread(() => WriteLoop(ssl)) { IsBackground = true, Name = "takserver-w" };
                    writer.Start();
                    var missions = new Thread(() => MissionLoop(p, ssl)) { IsBackground = true, Name = "takserver-m" };
                    missions.Start();
                    ReadLoop(ssl);
                }
                catch (Exception ex)
                {
                    if (!_running) break;
                    if (!_leaving)
                    {
                        // Turned away with this certificate: its temporary key may be gone (Windows can drop it), so the next
                        // try opens the .p12 again.
                        if (offered && !_heard && p.Reopen != null) try { p.Cert = p.Reopen(); } catch { }
                        LastError = Explain(ex);
                        Happened?.Invoke(made ? "drop." + Kind(ex, "closed") : "fail." + Kind(ex, offered ? "tls" : "other"));
                        // Not the same wait for everybody: after a server restart a whole unit would come back at once.
                        wait = MissionPace.RetryWait(backoff, _jitter.NextDouble());
                        Status = $"TAK Server {p.Host}: {LastError} (retrying in {Math.Round(wait)} s)";
                        again = false;
                    }
                }
                Connected = false;
                _registeredUid = null;
                _missionPoke.Set();
                try { _stream?.Dispose(); } catch { }
                try { _tcp?.Close(); } catch { }
                if (_leaving)
                {
                    writer?.Join(2000);   // no wait follows, so see it gone before it can take what is meant for the next one
                    _leaving = false; again = true; continue;
                }
                for (int i = 0; i < wait * 10 && _running; i++) Thread.Sleep(100);
                backoff = Math.Min(backoff * 2, 60);
            }
        }

        static readonly Regex MissionDestRx = new Regex(@"<dest mission=""[^""]*""\s*/>", RegexOptions.CultureInvariant);

        /// <summary>
        /// What the last connection left unsent, before the next one takes it: a position report would register a uid we
        /// may no longer use, and the server drops a mission address until it has our uid, so that goes.
        /// </summary>
        void DropStale()
        {
            for (int n = _outbox.Count; n > 0 && _outbox.TryTake(out var left); n--)
                if (left != null && !left.Contains(TakFraming.StreamingEndpoint))
                    _outbox.TryAdd(MissionDestRx.Replace(left, "").Replace("<marti></marti>", ""));
        }

        /// <summary>The reason itself: .NET's TLS errors only say "see inner exception".</summary>
        public static string Explain(Exception ex) =>
            ex is AuthenticationException && ex.InnerException != null ? "the secure connection failed (" + ex.GetBaseException().Message.TrimEnd('.') + ")" : ex.Message;

        /// <summary>The kinds of reason a connection can fail or end for.</summary>
        public static readonly string[] Kinds = { "refused", "timeout", "name", "network", "closed", "tls", "certificate", "login", "enroll", "other" };

        /// <summary>Which of <see cref="Kinds"/> this is, or <paramref name="otherwise"/> when it doesn't say.</summary>
        public static string Kind(Exception ex, string otherwise = "other")
        {
            for (var e = ex; e != null; e = e.InnerException)
                switch (e)
                {
                    case LinkException l: return l.Kind;
                    case AuthenticationException _: return "tls";
                    case CryptographicException _: return "certificate";
                    case SocketException s:
                        switch (s.SocketErrorCode)
                        {
                            case SocketError.ConnectionRefused: return "refused";
                            case SocketError.TimedOut: return "timeout";
                            case SocketError.HostNotFound: case SocketError.NoData: case SocketError.TryAgain: case SocketError.NoRecovery: return "name";
                            case SocketError.NetworkUnreachable: case SocketError.HostUnreachable: case SocketError.NetworkDown: case SocketError.HostDown: case SocketError.AddressNotAvailable: return "network";
                            case SocketError.ConnectionReset: case SocketError.ConnectionAborted: case SocketError.Shutdown: return "closed";
                        }
                        break;
                    case WebException w when w.Status == WebExceptionStatus.Timeout: return "timeout";
                    case WebException w when w.Status == WebExceptionStatus.NameResolutionFailure: return "name";
                    case WebException w when w.Status == WebExceptionStatus.TrustFailure || w.Status == WebExceptionStatus.SecureChannelFailure: return "tls";
                }
            return otherwise;
        }

        /// <summary>A failure TABTAK itself found, with its kind.</summary>
        public class LinkException : IOException
        {
            public readonly string Kind;
            public LinkException(string kind, string message) : base(message) { Kind = kind; }
        }

        void ReadLoop(Stream s)
        {
            var buf = new byte[16384];
            var bytes = new List<byte>();
            var text = new StringBuilder();
            while (_running)
            {
                int n = s.Read(buf, 0, buf.Length);
                if (n <= 0) throw new LinkException("closed", "the server closed the connection");
                _heard = true;
                Interlocked.Exchange(ref _heardAt, DateTime.UtcNow.Ticks);
                for (int i = 0; i < n; i++) bytes.Add(buf[i]);
                // Keep a multi-byte character split across reads whole.
                int valid = Utf8Prefix(bytes);
                text.Append(Encoding.UTF8.GetString(bytes.GetRange(0, valid).ToArray()));
                bytes.RemoveRange(0, valid);
                foreach (var xml in TakFraming.TakeEvents(text))
                    foreach (var ev in CotParser.Parse(xml))
                    {
                        if (ev.Type == "t-x-c-t" || ev.Type == "t-x-c-t-r") continue;   // pings
                        if (ev.Type.StartsWith("t-x-m-", StringComparison.Ordinal)) { _pace.Changed(DateTime.UtcNow); _removals.Changed(ev, _store); continue; } // a Data Sync mission changed
                        if (ev.Type.StartsWith("y-a-", StringComparison.Ordinal)) continue;                        // ArmaTAK-private, never from a server
                        // Another user's position report: how many there are sets how far apart we all load.
                        if (!string.IsNullOrEmpty(ev.Endpoint) && ev.Type.StartsWith("a-", StringComparison.Ordinal) && ev.Uid != _registeredUid && ev.Uid != ClientUid()) _pace.Heard(ev.Uid);
                        if (ev.IsDelete) Unwait(ev.DeleteTarget);   // deleted by someone else: not to be stored after all
                        Interlocked.Increment(ref Received);
                        _store.Apply(ev, FeedRole.Team, fromServer: true);
                    }
            }
        }

        void WriteLoop(Stream s)
        {
            var lastPing = DateTime.UtcNow;
            // A writer left over from a dropped connection must not take what is meant for the next one, or close it.
            while (_running && Connected && ReferenceEquals(_stream, s))
            {
                string xml;
                // Every 15 s, busy or not: an unanswered ping is how a server that has stopped working shows.
                if ((DateTime.UtcNow - lastPing).TotalSeconds >= 15)
                {
                    xml = TakFraming.Ping(Profile.Username);
                    lastPing = DateTime.UtcNow;
                }
                else if (!_outbox.TryTake(out xml, 1000)) continue;
                if (!ReferenceEquals(_stream, s)) { if (xml != null) _outbox.TryAdd(xml); return; }
                if (xml == null) { try { _tcp?.Close(); } catch { } return; }   // SendSelf: connect again
                try
                {
                    var b = Encoding.UTF8.GetBytes(xml);
                    s.Write(b, 0, b.Length);
                    s.Flush();
                    Interlocked.Increment(ref Sent);
                }
                catch { if (ReferenceEquals(_stream, s)) { Connected = false; try { _tcp?.Close(); } catch { } } return; }
            }
        }

        static int Utf8Prefix(List<byte> b)
        {
            int end = b.Count;
            // Step back over an incomplete trailing sequence (at most 3 bytes).
            for (int back = 1; back <= Math.Min(3, end); back++)
            {
                byte c = b[end - back];
                if ((c & 0xC0) == 0x80) continue;                 // continuation byte
                int need = (c & 0xE0) == 0xC0 ? 2 : (c & 0xF0) == 0xE0 ? 3 : (c & 0xF8) == 0xF0 ? 4 : 1;
                return need > back ? end - back : end;
            }
            return end;
        }


        /// <summary>
        /// Data Sync: lists the missions this account can see, subscribes to each, and loads what is in them, so
        /// graphics built before a session show up for everyone who joins later. They stay until removed from the
        /// mission. <see cref="MissionPace"/> says when: now and then, after a connection and after the server says a
        /// mission changed, each copy at its own time so that the server is not asked by everybody at once.
        /// </summary>
        void MissionLoop(TakServerProfile p, Stream mine)
        {
            string baseUrl = $"https://{p.Host}:{p.MissionPort}/Marti/api";
            if (MissionStatus == "") MissionStatus = "Data Sync: loading shortly";
            // Each connection has its own loop: one left over from a dropped connection ends here.
            while (_running && Connected && Profile == p && ReferenceEquals(_stream, mine))
            {
                // Short steps: the time it is due moves as others are heard.
                if (!_pace.Due(DateTime.UtcNow)) { _missionPoke.WaitOne(500); continue; }
                _pace.LookStarted(DateTime.UtcNow);
                _removals.LookStarted();
                bool ok = false;
                string registered = _registeredUid;
                try
                {
                    var names = TakFraming.MissionNames(Marti("GET", baseUrl + "/missions", null));
                    DataSyncTimeouts = 0;
                    Missions = names.ToArray();
                    PublishMission = TakFraming.PickMission(names, p.Role, p.RoleLabel);
                    int items = 0;
                    string refused = null;
                    foreach (var name in names)
                    {
                        string esc = Uri.EscapeDataString(name);
                        // As the uid the server has for us, and again when that turns out to be another.
                        string uid = _registeredUid ?? ClientUid(), was;
                        lock (_subscribed)
                            if (!_subscribed.TryGetValue(name, out was) && ReferenceEquals(_stream, mine)) _subscribed[name] = null;
                        if (was != uid)
                            try
                            {
                                Marti("PUT", baseUrl + "/missions/" + esc + "/subscription?uid=" + Uri.EscapeDataString(uid), null);
                                lock (_subscribed) if (ReferenceEquals(_stream, mine)) _subscribed[name] = uid;
                            }
                            catch (IOException ex) { refused = ex.Message; }   // tried again next time
                        // Before the mission is read, so that the answer can have them already.
                        if (name == PublishMission) SendWaiting(mine, name);
                        var events = CotParser.Parse(Marti("GET", baseUrl + "/missions/" + esc + "/cot", null))
                            .Where(e => !e.Type.StartsWith("y-a-", StringComparison.Ordinal) && !e.IsChat && !e.IsDelete).ToList();
                        // Deleted here while the server was out of reach, or its removal failed: it stays off the map
                        // and the mission (and whoever it handed it back to) is told again.
                        foreach (var e in events.Where(e => WasRemoved(e.Uid)).ToList())
                        {
                            events.Remove(e);
                            Send(CotWriter.Delete(e.Uid, e.Type));
                            try { DeleteFromMission(p, name, e.Uid); } catch { }   // tried again with the next look
                        }
                        _removals.Apply(name, events, _store);
                        items += events.Count;
                    }
                    lock (_subscribed)
                        foreach (var gone in _subscribed.Keys.Where(n => !names.Contains(n)).ToList()) { _subscribed.Remove(gone); _store.ApplyMission(gone, new CotEvent[0]); }
                    MissionStatus = names.Count == 0 ? "No Data Sync missions for this account."
                        : $"Data Sync: {string.Join(", ", names)} ({items} items)" + (PublishMission != null ? $"; your markers go into {PublishMission}" + (_registeredUid == null ? " once the server has your position" : "") : "")
                        + (refused != null ? "; " + refused : "");
                    ok = true;
                }
                catch (Exception ex)
                {
                    MissionStatus = "Data Sync: " + ex.Message;
                    if (ReferenceEquals(_stream, mine))
                        if ((ex as WebException)?.Status == WebExceptionStatus.Timeout) DataSyncTimeouts++; else DataSyncTimeouts = 0;
                }
                if (!_running || Profile != p || !ReferenceEquals(_stream, mine)) break;   // the pace is the next connection's now
                _pace.Looked(DateTime.UtcNow, ok);
                if (ok && LookAgain(registered)) _pace.Hurry();
            }
        }

        void HurryLook() { _pace.Hurry(); _missionPoke.Set(); }

        /// <summary>Our uid was registered while the look ran, and it subscribed under another one or left marks waiting.
        /// Only then: a subscription the server refuses is not asked for again at once.</summary>
        bool LookAgain(string before)
        {
            string me = _registeredUid;
            if (me == null || me == before) return false;
            lock (_subscribed) if (_subscribed.Values.Any(u => u != null && u != me)) return true;
            lock (_waiting) return _waiting.Count > 0 && WhyNotShared(PublishMission) == null;
        }

        /// <summary>Stores the waiting marks in the mission, once we have joined it. What can't be queued stays.</summary>
        void SendWaiting(Stream mine, string mission)
        {
            lock (_waiting)
            {
                if (!ReferenceEquals(_stream, mine) || WhyNotShared(mission) != null) return;
                _waiting.RemoveAll(w => Send(TakFraming.ToMission(w.Xml, mission)));
            }
        }

        void Unwait(string uid) { lock (_waiting) _waiting.RemoveAll(w => w.Uid == uid); }

        /// <summary>Removes a marker or shape from the mission it went into (the live delete goes over the stream).</summary>
        public void RemoveFromMission(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return;
            Unwait(uid);
            Remember(uid, true);   // also when out of reach: the next look at the missions sees to it
            var p = Profile; string m = PublishMission;
            if (!Connected || p == null || m == null) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { DeleteFromMission(p, m, uid); }
                catch { }
            });
        }

        void DeleteFromMission(TakServerProfile p, string mission, string uid) =>
            Marti("DELETE", $"https://{p.Host}:{p.MissionPort}/Marti/api/missions/{Uri.EscapeDataString(mission)}/contents?uid={Uri.EscapeDataString(uid)}&creatorUid={Uri.EscapeDataString(ClientUid())}", null);

        // ---------- what was deleted here ----------

        /// <summary>Most deleted uids kept (mission-removals.txt beside the certificates).</summary>
        public const int MaxRemoved = 500;
        readonly List<string> _removed = new List<string>();
        string RemovedFile => Path.Combine(_certDir, "mission-removals.txt");

        public bool WasRemoved(string uid) { lock (_removed) return _removed.Contains(uid); }

        /// <summary>Notes a uid as deleted here, or (removed false) as put into a mission again.</summary>
        void Remember(string uid, bool removed)
        {
            lock (_removed)
            {
                if (!_removed.Remove(uid) && !removed) return;
                if (removed) _removed.Add(uid);
                if (_removed.Count > MaxRemoved) _removed.RemoveRange(0, _removed.Count - MaxRemoved);
                try { Directory.CreateDirectory(_certDir); File.WriteAllLines(RemovedFile, _removed); }
                catch (Exception ex) { AppLog.Error("The list of deleted marks could not be saved", ex); }
            }
        }

        static readonly Regex EventUidRx = new Regex("<event\\b[^>]*?\\suid=\"([^\"]*)\"", RegexOptions.CultureInvariant);

        /// <summary>Something sent into a mission is wanted there again, whatever was deleted before.</summary>
        void Wanted(string xml)
        {
            var m = EventUidRx.Match(xml ?? "");
            if (m.Success) Remember(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), false);
        }

        /// <summary>
        /// v0.9.27: puts every item
        /// of an imported data package into a Data Sync mission (each event over the stream with &lt;marti&gt;&lt;dest
        /// mission&gt;, as markers go), then uploads the package file itself and adds it to the mission's files, so
        /// ATAK/WinTAK users subscribed to it get the whole package. Runs in the background; done gets a one-line result.
        /// </summary>
        public void PublishPackage(string mission, string file, IList<string> cot, Action<string> done)
        {
            var p = Profile;
            if (!Connected || p == null || string.IsNullOrEmpty(mission)) { done?.Invoke("Not connected to a TAK Server: nothing was published."); return; }
            var th = new Thread(() =>
            {
                int sent = 0, stored = 0;
                string why = null;
                // Publishing right after a connection: join now rather than send the package live only.
                if (_registeredUid != null && _pace.FirstPending && WhyNotShared(mission) != null)
                {
                    HurryLook();
                    var join = DateTime.UtcNow.AddSeconds(20);
                    while (Connected && _pace.FirstPending && WhyNotShared(mission) != null && DateTime.UtcNow < join) Thread.Sleep(50);
                }
                foreach (var xml in cot)
                {
                    string not = WhyNotShared(mission);
                    if (not == null) Wanted(xml);
                    string x = not == null ? TakFraming.ToMission(xml, mission) : xml;   // else live only, never lost
                    var until = DateTime.UtcNow.AddSeconds(30);
                    while (!Send(x) && Connected && DateTime.UtcNow < until) Thread.Sleep(50);   // outbox full: wait for the stream
                    if (!Connected) break;
                    sent++;
                    if (not == null) stored++; else why = not;
                }
                string result = $"{stored} of {cot.Count} items into {mission}";
                if (stored < sent) result += $"; {sent - stored} sent live only ({why})";
                if (sent < cot.Count) result += " (the link dropped)";
                if (file != null)   // over its own connection, so also when the stream has dropped meanwhile
                {
                    try
                    {
                        string name = TakFraming.UploadName(Path.GetFileName(file));
                        string baseUrl = $"https://{p.Host}:{p.MissionPort}/Marti";
                        string json = MartiBytes("POST", baseUrl + "/sync/upload?name=" + Uri.EscapeDataString(name) + "&creatorUid=" + Uri.EscapeDataString(ClientUid()),
                            File.ReadAllBytes(file), TakFraming.UploadMime(file));
                        string hash = TakFraming.JsonString(json, "Hash") ?? throw new IOException("the server gave no hash for the file");
                        Marti("PUT", baseUrl + "/api/missions/" + Uri.EscapeDataString(mission) + "/contents?creatorUid=" + Uri.EscapeDataString(ClientUid()),
                            "{\"hashes\":[\"" + hash + "\"]}");
                        result += $", and the file {name} added to the mission";
                    }
                    catch (Exception ex) { result += $"; the file could not be added ({ex.Message})"; }
                }
                HurryLook();
                done?.Invoke(result + ".");
            }) { IsBackground = true, Name = "takserver-publish" };
            th.Start();
        }

        /// <summary>
        /// Why something addressed to this mission would not get there, or null. The server takes it only from a uid it
        /// has for this connection that is subscribed to the mission, and drops it otherwise.
        /// </summary>
        public string WhyNotShared(string mission)
        {
            if (!Connected) return "not connected to the TAK Server";
            if (mission == null) return "there is no Data Sync mission for this account";
            string me = _registeredUid;
            if (me == null) return "the TAK Server does not have your position yet";
            lock (_subscribed) return _subscribed.TryGetValue(mission, out var uid) && uid == me ? null : "TABTAK has not joined the mission yet";
        }

        /// <summary>
        /// Queues a marker or shape. While a mission is picked and can take it, it is also stored there (late joiners get
        /// it) and <paramref name="mission"/> names it; otherwise it goes live only and that is null. Placed before the
        /// first look at the missions of a connection, it goes live now and into the mission once we have joined it,
        /// and <paramref name="mission"/> names it already.
        /// </summary>
        public bool SendShared(string xml, out string mission)
        {
            var m = EventUidRx.Match(xml ?? "");
            string uid = m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : null;
            lock (_waiting)
            {
                mission = PublishMission;
                int at = uid == null ? -1 : _waiting.FindIndex(w => w.Uid == uid);
                if (at >= 0) _waiting[at] = (uid, xml);   // only the latest is stored, however this one goes
                bool join = WhyNotShared(mission) != null;
                if (join && uid != null && Connected && _registeredUid != null && mission != null
                    && (at >= 0 || _pace.FirstPending && _waiting.Count < MaxWaiting))
                {
                    if (!Send(xml)) { mission = null; return false; }
                    if (at < 0) _waiting.Add((uid, xml));
                    Wanted(xml);
                    HurryLook();
                    return true;
                }
                if (join) mission = null;
                if (mission != null) Wanted(xml);
                bool sent = Send(mission == null ? xml : TakFraming.ToMission(xml, mission));
                if (!sent) mission = null;
                else if (mission != null && at >= 0) _waiting.RemoveAt(at);
                return sent;
            }
        }

        public bool SendShared(string xml) => SendShared(xml, out _);

        /// <summary>
        /// A marker made here: into the mission when <paramref name="publish"/> asks or it is one of
        /// <paramref name="inMission"/>, which it joins only when it really was addressed there.
        /// </summary>
        public bool SendMark(string uid, string xml, bool publish, ISet<string> inMission, out string mission)
        {
            mission = null;
            if (!publish && !inMission.Contains(uid)) return Send(xml);
            bool sent = SendShared(xml, out mission);
            if (mission != null) inMission.Add(uid);
            return sent;
        }

        string Marti(string method, string url, string body) =>
            MartiBytes(method, url, body == null ? null : Encoding.UTF8.GetBytes(body), "application/json");

        string MartiBytes(string method, string url, byte[] body, string contentType)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = 15000;
            req.KeepAlive = false;
            req.Accept = "application/json, application/xml";
            var ca = _ca;
            req.ServerCertificateValidationCallback = (s, c, ch, e) => ServerTrusted(c, ca);
            if (_client != null) req.ClientCertificates.Add(_client);
            byte[] b = body ?? new byte[0];
            if (body != null && body.Length > (1 << 20)) req.Timeout = 300000;   // big package upload
            if (method != "GET") { req.ContentType = contentType; req.ContentLength = b.Length; using (var w = req.GetRequestStream()) w.Write(b, 0, b.Length); }
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return r.ReadToEnd();
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse hr)
            {
                using (hr) throw new IOException($"{method} {new Uri(url).AbsolutePath} failed ({(int)hr.StatusCode} {hr.StatusDescription})");
            }
        }

        static bool ServerTrusted(X509Certificate cert, X509Certificate2 ca)
        {
            if (cert == null || ca == null) return false;
            using (var chain = new X509Chain())
            {
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
                chain.ChainPolicy.ExtraStore.Add(ca);
                var c2 = new X509Certificate2(cert);
                if (!chain.Build(c2)) return false;
                // The chain must end at the server's own CA from enrollment.
                return chain.ChainElements.Cast<X509ChainElement>().Any(e => e.Certificate.Thumbprint == ca.Thumbprint);
            }
        }

        string CertPath(TakServerProfile p, string ext)
        {
            string safe = Regex.Replace($"{p.Host}_{p.Username}", @"[^A-Za-z0-9._-]", "_");
            return Path.Combine(_certDir, safe + ext);
        }

        (X509Certificate2, X509Certificate2) LoadOrEnroll(TakServerProfile p)
        {
            if (p.Cert != null && p.Ca != null)
            {
                if (p.Cert.NotAfter < DateTime.Now) throw new LinkException("certificate", $"the built-in certificate ran out on {p.Cert.NotAfter:yyyy-MM-dd}");
                return (p.Cert, p.Ca);
            }
            Directory.CreateDirectory(_certDir);
            string pfx = CertPath(p, ".p12"), caPath = CertPath(p, "-ca.cer");
            if (File.Exists(pfx) && File.Exists(caPath))
            {
                try
                {
                    var c = new X509Certificate2(pfx, "", X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
                    if (c.HasPrivateKey && c.NotAfter > DateTime.Now.AddDays(1)) return (c, new X509Certificate2(caPath));
                }
                catch { }
            }
            Status = $"Enrolling with {p.Host} as {p.Username}…";
            var (cert, ca) = Enroll(p);
            File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pkcs12, ""));
            File.WriteAllBytes(caPath, ca.Export(X509ContentType.Cert));
            return (new X509Certificate2(pfx, "", X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable), ca);
        }

        /// <summary>TAK Server client certificate enrollment, as ATAK does it.</summary>
        static (X509Certificate2, X509Certificate2) Enroll(TakServerProfile p)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string auth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Username + ":" + p.Password));
            string baseUrl = $"https://{p.Host}:{p.EnrollPort}";

            // The enrollment port shows the server's own CA, which we only learn from the answer, so this
            // first contact can't be checked. The certificate we get back pins the CA for streaming.
            string config = Http("GET", baseUrl + "/Marti/api/tls/config", auth, null, null);
            string path = TakFraming.Tag(config, "enrollPath") ?? "/Marti/api/tls/signClient/v2";
            var names = TakFraming.NameEntries(config);

            using (var rsa = RSA.Create(2048))
            {
                var req = new CertificateRequest(TakFraming.CsrSubject(p.Username, names), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                // TAK Server reads the request as base64 PEM text: raw DER gets a 500 (seen on 5.8).
                byte[] csr = Encoding.ASCII.GetBytes(TakFraming.CsrPem(req.CreateSigningRequest()));
                string uid = "TABTAK-" + Environment.MachineName;
                string json = Http("POST", baseUrl + path + "?clientUid=" + Uri.EscapeDataString(uid) + "&version=TABTAK", auth,
                    "application/pkcs10", csr);
                string signed = TakFraming.JsonString(json, "signedCert") ?? throw new LinkException("enroll", "no signed certificate in the answer");
                string caText = TakFraming.JsonString(json, "ca0") ?? throw new LinkException("enroll", "no CA in the answer");
                var cert = new X509Certificate2(TakFraming.Der(signed));
                var withKey = cert.CopyWithPrivateKey(rsa);
                return (withKey, new X509Certificate2(TakFraming.Der(caText)));
            }
        }


        static string Http(string method, string url, string auth, string contentType, byte[] body)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = 15000;
            req.KeepAlive = false;
            req.Headers["Authorization"] = auth;
            req.Accept = "application/json, application/xml";
            req.ServerCertificateValidationCallback = (s, c, ch, e) => true;
            if (body != null)
            {
                req.ContentType = contentType;
                req.ContentLength = body.Length;
                using (var w = req.GetRequestStream()) w.Write(body, 0, body.Length);
            }
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return r.ReadToEnd();
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse hr)
            {
                using (hr) throw new LinkException(hr.StatusCode == HttpStatusCode.Unauthorized ? "login" : "enroll", hr.StatusCode == HttpStatusCode.Unauthorized
                    ? "wrong username or password" : $"enrollment failed ({(int)hr.StatusCode} {hr.StatusDescription})");
            }
        }
    }

    /// <summary>
    /// The BLUFOR TAK Server account built into TABTAK (v0.9.20), so players can plan without
    /// joining the Arma server. A client certificate with its key and the server's CA (tabtak-tak.p12, password
    /// "tabtak") plus where the server is (tabtak-tak.txt: host, stream_port, mission_port, role). The username is
    /// the certificate's CN. Files with those names beside TABTAK.exe replace the built-in ones, so a new or
    /// revoked certificate needs no new release.
    /// </summary>
    public static class BuiltInTak
    {
        public const string P12Name = "tabtak-tak.p12", InfoName = "tabtak-tak.txt", CaName = "tabtak-tak-ca.cer", Password = "tabtak";
        static TakServerProfile _profile;
        static bool _loaded;
        static readonly object _lock = new object();
        public static string Source { get; private set; } = "";

        public static TakServerProfile Get()
        {
            lock (_lock)
            {
                if (_loaded) return _profile;
                _loaded = true;
                try
                {
                    // Files beside the EXE come first, then a plugin's account, then one built into the EXE.
                    if (_plugin != null && !File.Exists(Path.Combine(Settings.ExeDir ?? "", P12Name)))
                    {
                        Source = "plugin " + _plugin;
                        _profile = Load(_plugP12, _plugInfo, _plugCa, _plugPassword);
                        if (_profile != null) _profile.FromPlugin = _plugin;
                    }
                    else _profile = Load(Read(P12Name), Read(InfoName), Read(CaName));
                }
                catch (Exception ex) { _profile = null; Source = "unreadable: " + ex.Message; }
                return _profile;
            }
        }

        static string _plugin, _plugPassword;
        static byte[] _plugP12, _plugInfo, _plugCa;

        /// <summary>v0.9.39: the account a plugin provides (null name = none). The next Get() uses it.</summary>
        public static void SetPlugin(string name, byte[] p12, byte[] info, byte[] ca, string password)
        {
            lock (_lock)
            {
                _plugin = name; _plugP12 = p12; _plugInfo = info; _plugCa = ca; _plugPassword = password;
                _loaded = false; _profile = null; Source = "";
            }
        }

        static byte[] Read(string name)
        {
            string file = Path.Combine(Settings.ExeDir ?? "", name);
            if (File.Exists(file)) { Source = name == P12Name ? file : Source; return File.ReadAllBytes(file); }
            using (var s = typeof(BuiltInTak).Assembly.GetManifestResourceStream("ArmaTakMap." + name))
            {
                if (s == null) return null;
                if (name == P12Name) Source = "built in";
                var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
            }
        }

        /// <summary>
        /// Builds the profile from the .p12 and the info text (null if either is missing). The server CA comes from
        /// the .p12, else from <paramref name="caCer"/> (Mono drops the CA when it reads a .p12).
        /// </summary>
        public static TakServerProfile Load(byte[] p12, byte[] info, byte[] caCer = null, string password = Password)
        {
            if (p12 == null || info == null) { if (p12 == null) Source = "none"; return null; }
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in Encoding.UTF8.GetString(info).Split('\n'))
            {
                var t = line.Trim();
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal)) continue;
                int eq = t.IndexOf('=');
                if (eq > 0) kv[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
            }
            string V(string k, string d) => kv.TryGetValue(k, out var v) && v.Length > 0 ? v : d;
            int P(string k, int d) => int.TryParse(V(k, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0 && v < 65536 ? v : d;

            // UserKeySet, not EphemeralKeySet: Windows TLS (SChannel) cannot sign with an ephemeral key.
            var all = new X509Certificate2Collection();
            all.Import(p12, password, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
            // The certificate itself is opened on its own. One taken from the collection loses its key on Windows as soon as
            // a chain is built with it, which TLS does when the server names the CAs it accepts: the first connection
            // worked and every later one failed (0.9.20 to 0.9.46).
            Func<X509Certificate2> open = () => new X509Certificate2(p12, password, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
            var leaf = open();
            if (!leaf.HasPrivateKey) throw new IOException("no certificate with a key in " + P12Name);
            var ca = all.Cast<X509Certificate2>().FirstOrDefault(c => !c.HasPrivateKey && c.Subject == leaf.Issuer)
                     ?? all.Cast<X509Certificate2>().FirstOrDefault(c => !c.HasPrivateKey);
            if (ca == null && caCer != null) ca = new X509Certificate2(TakFraming.Der(Encoding.ASCII.GetString(caCer).Contains("-----BEGIN") ? Encoding.ASCII.GetString(caCer) : Convert.ToBase64String(caCer)));
            if (ca == null) throw new IOException("no server CA in " + P12Name + " or " + CaName);
            return new TakServerProfile
            {
                Host = V("host", ""), Username = leaf.GetNameInfo(X509NameType.SimpleName, false),
                StreamPort = P("stream_port", 8089), MissionPort = P("mission_port", 8443), EnrollPort = P("enroll_port", 8446),
                Role = V("role", "west"), Cert = leaf, Ca = ca, Reopen = open, BuiltIn = true,
            };
        }

        public static string Describe()
        {
            var p = Get();
            return p == null ? "No built-in TAK Server account (" + Source + ")."
                : (p.FromPlugin != null ? "Account" : "Built-in account") + $" {p.Username} ({p.RoleLabel}) on {p.Host}, certificate valid to {p.Cert.NotAfter:yyyy-MM-dd} ({Source}).";
        }
    }

    /// <summary>Small helpers for the TAK Server link, kept apart so the unit tests can reach them.</summary>
    public static class TakFraming
    {
        /// <summary>Mission names from GET /Marti/api/missions ({"data":[{"name":...},...]}).</summary>
        public static List<string> MissionNames(string json)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(json)) return list;
            int data = json.IndexOf("\"data\"", StringComparison.Ordinal);
            if (data < 0) return list;
            // Top-level objects of the data array: take each object's first "name" at depth 1.
            int depth = 0; bool inStr = false;
            for (int i = json.IndexOf('[', data); i >= 0 && i < json.Length; i++)
            {
                char c = json[i];
                if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
                if (c == '"')
                {
                    if (depth == 2 && string.CompareOrdinal(json, i, "\"name\"", 0, 6) == 0)
                    {
                        string v = JsonString(json.Substring(i, Math.Min(4096, json.Length - i)), "name");
                        if (!string.IsNullOrEmpty(v) && !list.Contains(v)) list.Add(v);
                    }
                    inStr = true; continue;
                }
                if (c == '[' || c == '{') depth++;
                else if (c == ']' || c == '}') { depth--; if (depth == 0) break; }
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>
        /// Which mission our markers go into: the one named for our side (BLUFOR, OPFOR, Zeus...), else the only one
        /// there is. Zeus only ever writes into a mission named for Zeus, never into a side's.
        /// </summary>
        public static string PickMission(IList<string> names, string role, string roleLabel)
        {
            if (names == null || names.Count == 0) return null;
            string label = string.IsNullOrEmpty(roleLabel) ? role : roleLabel;
            if (!string.IsNullOrEmpty(label))
            {
                var m = names.FirstOrDefault(n => n.IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0);
                if (m != null) return m;
            }
            if (role == "zeus") return null;
            return names.Count == 1 ? names[0] : null;
        }

        /// <summary>
        /// Missions a data package can be published to (v0.9.27): the one our markers go into first, then the others
        /// this account can see. Zeus only ever writes into missions named for Zeus, never into a side's.
        /// </summary>
        public static List<string> PublishTargets(IList<string> names, string role, string roleLabel)
        {
            var list = new List<string>();
            if (names == null) return list;
            string first = PickMission(names, role, roleLabel);
            if (first != null) list.Add(first);
            string label = string.IsNullOrEmpty(roleLabel) ? role : roleLabel;
            foreach (var n in names)
            {
                if (list.Contains(n)) continue;
                if (role == "zeus" && (string.IsNullOrEmpty(label) || n.IndexOf(label, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                list.Add(n);
            }
            return list;
        }

        /// <summary>
        /// A data package item as it goes into a mission: the event as it came (every detail kept), times set to now
        /// and stale a year on so it never drops off (marks don't stale out, v0.9.23), any old &lt;marti&gt; routing
        /// removed. Items read from KML have no CoT of their own and are written as TABTAK writes markers and shapes.
        /// </summary>
        public static string PackageItemCot(CotEvent e, DateTime nowUtc)
        {
            if (e.Source == null) return CotWriter.For(e);
            var x = new System.Xml.Linq.XElement(e.Source);
            string t = nowUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            x.SetAttributeValue("time", t);
            x.SetAttributeValue("start", t);
            x.SetAttributeValue("stale", (nowUtc + CotWriter.MarkLife).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
            x.Element("detail")?.Elements("marti").Remove();
            // Someone's endpoint in a package must never be what the server registers this connection as.
            x.Element("detail")?.Element("contact")?.Attribute("endpoint")?.Remove();
            return x.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
        }

        /// <summary>The package's file name as the TAK Server takes it (letters, digits, space and . _ - ( ) only).</summary>
        public static string UploadName(string fileName)
        {
            var sb = new StringBuilder();
            foreach (char c in fileName ?? "") sb.Append(char.IsLetterOrDigit(c) || " ._-()".IndexOf(c) >= 0 ? c : '_');
            string n = sb.ToString().Trim();
            if (n.Length > 120) n = n.Substring(n.Length - 120);
            return n.Length == 0 ? "package.zip" : n;
        }

        public static string UploadMime(string file)
        {
            switch (Path.GetExtension(file ?? "").ToLowerInvariant())
            {
                case ".zip": case ".dpk": return "application/x-zip-compressed";
                case ".kmz": return "application/vnd.google-earth.kmz";
                case ".kml": return "application/vnd.google-earth.kml+xml";
                case ".cot": case ".xml": return "application/xml";
                default: return "application/octet-stream";
            }
        }

        /// <summary>Adds &lt;marti&gt;&lt;dest mission="..."/&gt;&lt;/marti&gt; so the TAK Server stores the event in that mission.</summary>
        public static string ToMission(string xml, string mission)
        {
            if (string.IsNullOrEmpty(mission) || xml == null) return xml;
            // An event already addressed to a contact keeps one <marti>: the mission goes in beside that dest.
            int marti = xml.LastIndexOf("</marti>", StringComparison.Ordinal);
            if (marti >= 0) return xml.Insert(marti, $"<dest mission=\"{SecurityElement.Escape(mission)}\"/>");
            string tag = $"<marti><dest mission=\"{SecurityElement.Escape(mission)}\"/></marti>";
            int end = xml.LastIndexOf("</detail>", StringComparison.Ordinal);
            if (end >= 0) return xml.Insert(end, tag);
            int ev = xml.LastIndexOf("</event>", StringComparison.Ordinal);
            return ev < 0 ? xml : xml.Insert(ev, "<detail>" + tag + "</detail>");
        }

        /// <summary>Removes whole &lt;event&gt; elements from the front of the buffer and returns them.</summary>
        public static List<string> TakeEvents(StringBuilder buffer)
        {
            var list = new List<string>();
            string s = buffer.ToString();
            int pos = 0;
            while (true)
            {
                int start = s.IndexOf("<event", pos, StringComparison.Ordinal);
                if (start < 0) { pos = Math.Max(pos, s.Length - 6); break; }
                int gt = s.IndexOf('>', start);
                if (gt < 0) { pos = start; break; }
                int end;
                if (s[gt - 1] == '/') end = gt + 1;
                else
                {
                    int close = s.IndexOf("</event>", gt, StringComparison.Ordinal);
                    if (close < 0) { pos = start; break; }
                    end = close + "</event>".Length;
                }
                list.Add(s.Substring(start, end - start));
                pos = end;
            }
            buffer.Remove(0, Math.Min(pos, buffer.Length));
            if (buffer.Length > 1 << 20) buffer.Clear();
            return list;
        }

        public static string Ping(string user)
        {
            var now = DateTime.UtcNow;
            string T(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            return $"<event version=\"2.0\" uid=\"{SecurityElement.Escape(user)}-ping\" type=\"t-x-c-t\" how=\"h-g-i-g-o\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddSeconds(20))}\"><point lat=\"0\" lon=\"0\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/><detail/></event>";
        }

        public static string Tag(string xml, string tag)
        {
            var m = Regex.Match(xml ?? "", $"<(?:\\w+:)?{tag}>([^<]*)</(?:\\w+:)?{tag}>");
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        /// <summary>
        /// The request's subject: CN = the account, then the server's name entries, encoded in that order
        /// (CN first, as ATAK and ArmaTAK send it). .NET encodes a DN string last-to-first, so it is written reversed.
        /// </summary>
        public static string CsrSubject(string username, IEnumerable<KeyValuePair<string, string>> names)
        {
            string Dn(string v) => Regex.Replace(v ?? "", "[,=+<>#;\"\\\\]", "_");
            var parts = new List<string> { "CN=" + Dn(username) };
            parts.AddRange(names.Select(kv => kv.Key + "=" + Dn(kv.Value)));
            parts.Reverse();
            return string.Join(", ", parts);
        }

        /// <summary>A DER certificate request as PEM text, the form signClient reads.</summary>
        public static string CsrPem(byte[] der) =>
            "-----BEGIN CERTIFICATE REQUEST-----\n" + Convert.ToBase64String(der, Base64FormattingOptions.InsertLineBreaks).Replace("\r\n", "\n") +
            "\n-----END CERTIFICATE REQUEST-----\n";

        /// <summary>&lt;nameEntry name="O" value="TAK"/&gt; pairs from /Marti/api/tls/config.</summary>
        public static List<KeyValuePair<string, string>> NameEntries(string xml)
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (Match m in Regex.Matches(xml ?? "", "<(?:\\w+:)?nameEntry\\b[^>]*>"))
            {
                var n = Regex.Match(m.Value, "name=\"([^\"]*)\"");
                var v = Regex.Match(m.Value, "value=\"([^\"]*)\"");
                if (n.Success && v.Success && Regex.IsMatch(n.Groups[1].Value, "^(O|OU|C|ST|L)$"))
                    list.Add(new KeyValuePair<string, string>(n.Groups[1].Value, v.Groups[1].Value));
            }
            return list;
        }

        /// <summary>A string field from a flat JSON object (enough for signClient's answer).</summary>
        public static string JsonString(string json, string key)
        {
            var m = Regex.Match(json ?? "", "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return null;
            return m.Groups[1].Value.Replace("\\n", "\n").Replace("\\r", "").Replace("\\/", "/").Replace("\\\"", "\"");
        }

        /// <summary>DER bytes from base64 or PEM text.</summary>
        public static byte[] Der(string text)
        {
            string b64 = Regex.Replace(text ?? "", "-----[A-Z ]+-----", "");
            b64 = Regex.Replace(b64, "\\s", "");
            return Convert.FromBase64String(b64);
        }

        /// <summary>The contact endpoint ATAK sends on a streaming connection: "reach me through the server", not an address.</summary>
        public const string StreamingEndpoint = "*:-1:stcp";

        /// <summary>Our own position as an ATAK-style position report, so TAK users and Zeus see us.</summary>
        public static string SelfReport(CotEvent self, string callsign, string version)
        {
            var now = DateTime.UtcNow;
            string T(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string N(double v) => v.ToString("0.0000000", CultureInfo.InvariantCulture);
            string X(string v) => SecurityElement.Escape(v ?? "");
            // Aboard someone else's vehicle: still a contact, with no position, so nothing is drawn where we are.
            double lat = self.Aboard ? 0 : self.Lat, lon = self.Aboard ? 0 : self.Lon;
            string hae = self.Aboard || double.IsNaN(self.Hae) ? "9999999.0" : self.Hae.ToString("0.0", CultureInfo.InvariantCulture);
            string type = string.IsNullOrEmpty(self.Type) || !self.Type.StartsWith("a-f", StringComparison.Ordinal) ? "a-f-G-U-C" : self.Type;
            // Entered by hand: a headquarters for everyone. ATAK draws a user with a team as a circle with the role in it (HQ),
            // and one without a team by its type, as do older TABTAKs. Uid, callsign and team colour stay the same.
            if (self.ManualFix) type = "a-f-G-U-H";
            string role = self.ManualFix ? "HQ" : string.IsNullOrEmpty(self.GroupRole) ? "Team Member" : self.GroupRole;
            var sb = new StringBuilder();
            sb.Append($"<event version=\"2.0\" uid=\"{X(self.Uid)}\" type=\"{X(type)}\" how=\"{(self.ManualFix ? "h-e" : "m-g")}\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddSeconds(30))}\">");
            sb.Append($"<point lat=\"{N(lat)}\" lon=\"{N(lon)}\" hae=\"{hae}\" ce=\"9999999.0\" le=\"9999999.0\"/>");
            sb.Append("<detail>");
            sb.Append($"<takv device=\"{X(Environment.MachineName)}\" platform=\"TABTAK\" os=\"Windows\" version=\"{X(version)}\"/>");
            // With the endpoint, the server learns this connection's uid from it (see TakServerLink.RegisteredUid).
            sb.Append($"<contact callsign=\"{X(callsign)}\" endpoint=\"{StreamingEndpoint}\"/>");
            sb.Append($"<uid Droid=\"{X(callsign)}\"/>");
            // Entered by hand, not GPS: marked the way ATAK marks it, and said in words for everyone else.
            if (self.ManualFix) sb.Append($"<precisionlocation geopointsrc=\"USER\" altsrc=\"{(double.IsNaN(self.Hae) ? "???" : "DTED")}\"/><remarks>{X(TrackStore.ManualRemark)}</remarks>");
            if (!string.IsNullOrEmpty(self.GroupName)) sb.Append($"<__group name=\"{X(self.GroupName)}\" role=\"{X(role)}\"/>");
            if (!self.Aboard && !double.IsNaN(self.Course)) sb.Append($"<track course=\"{self.Course.ToString("0.0", CultureInfo.InvariantCulture)}\" speed=\"{(double.IsNaN(self.Speed) ? 0 : self.Speed).ToString("0.0", CultureInfo.InvariantCulture)}\"/>");
            // v0.9.35: the pilot's TGP stream ArmaTAK put on our own position goes on with our PLI, so TAK users can
            // open it from our icon.
            if (self.Video != null && VideoFeed.IsSafe(self.Video)) sb.Append(self.Video.ToDetailXml(self.Uid, callsign));
            // In a vehicle only its type label goes on ("#MH47"), never VEHICLE, and no picked symbol's words with it.
            string words = self.ManualFix ? "" : !self.InVehicle ? self.SymbolWords : self.VehicleLabel != "" ? "#" + self.VehicleLabel : "";
            // Sent without a team colour for its symbol's sake: the colour goes along for those who show dots.
            if (!self.ManualFix && !self.InVehicle && self.GroupName.Length == 0 && self.DotColour.Length > 0) words = (words + " DOT:" + self.DotColour).Trim();
            if (words != "") sb.Append($"<__tabtak_symbol text=\"{X(words)}\"/>");
            sb.Append("<__tabtak/></detail></event>");
            return sb.ToString();
        }
    }
}
