using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Security;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>
    /// CoT this app sends back into Arma through ArmaTAK. ArmaTAK's "TAK chat input port" (17013 by default,
    /// UDP and TCP) accepts GeoChat, which it delivers to cTab, and shared markers, which it draws on the Arma
    /// map. It ignores anything whose remarks source starts with "ARMATAK.", anything carrying &lt;takv&gt;
    /// (device positions), and chat without text, so these messages avoid all three.
    /// </summary>
    public static class CotWriter
    {
        /// <summary>
        /// Tells ArmaTAK the team colour and role the player picked, so it reports them for this player to everybody
        /// else, and the symbol (UnitSymbol). "" hands that one back to the mission. An ArmaTAK that doesn't know this type ignores it.
        /// </summary>
        public static string MyIcon(string team, string role, string symbol = "")
        {
            var now = DateTime.UtcNow;
            string T(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string X(string v) => SecurityElement.Escape(v ?? "");
            // Named only when one is picked: without it the message is the one ArmaTAK has always had.
            var pick = UnitSymbol.Valid(symbol).Length == 0 ? "" : $" symbol=\"{X(UnitSymbol.Valid(symbol))}\"";
            return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><event version=\"2.0\" uid=\"TABTAK.icon\" type=\"y-a-t-m\" how=\"h-e\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddSeconds(30))}\">" +
                   "<point lat=\"0\" lon=\"0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                   $"<detail><__tabtak_icon team=\"{X(TeamDots.Colour(team))}\" role=\"{X(TeamDots.Role(role))}\"{pick}/></detail></event>";
        }

        /// <summary>
        /// How long the marks TABTAK sends (markers, shapes, 9-lines) stay up on other TAK clients: a year, so they
        /// never go stale and only disappear when deleted (v0.9.23). Only positions go stale.
        /// </summary>
        public static readonly TimeSpan MarkLife = TimeSpan.FromDays(365);

        public const string AllChatRooms = "All Chat Rooms";

        static string T(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        static string N(double v) => v.ToString("0.0000000", CultureInfo.InvariantCulture);
        static string X(string s) => SecurityElement.Escape(s ?? "");

        /// <summary>
        /// A GeoChat message in the ATAK/WinTAK layout. chatId is "All Chat Rooms" or the UID of the
        /// contact it is for; chatroom is the room name or that contact's callsign.
        /// </summary>
        public static string GeoChat(string senderUid, string senderCallsign, string chatId, string chatroom, string text,
            double lat, double lon, out string messageId)
        {
            var now = DateTime.UtcNow;
            messageId = Guid.NewGuid().ToString();
            string room = string.IsNullOrEmpty(chatroom) ? AllChatRooms : chatroom;
            string id = string.IsNullOrEmpty(chatId) ? AllChatRooms : chatId;
            string uid = $"GeoChat.{senderUid}.{id.Replace(' ', '_')}.{messageId}";
            // Only the person it is for: without this a TAK Server gives a direct message to everyone.
            string dest = id == AllChatRooms || id == room ? "" : Dest(id, room);
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<event version=\"2.0\" uid=\"{X(uid)}\" type=\"b-t-f\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddDays(1))}\" how=\"h-g-i-g-o\">" +
                $"<point lat=\"{N(lat)}\" lon=\"{N(lon)}\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                "<detail>" +
                $"<__chat parent=\"RootContactGroup\" groupOwner=\"false\" messageId=\"{messageId}\" chatroom=\"{X(room)}\" id=\"{X(id)}\" senderCallsign=\"{X(senderCallsign)}\">" +
                $"<chatgrp uid0=\"{X(senderUid)}\" uid1=\"{X(id)}\" id=\"{X(id)}\"/></__chat>" +
                $"<link uid=\"{X(senderUid)}\" type=\"a-f-G-U-C\" relation=\"p-p\"/>" +
                $"<remarks source=\"TABTAK.{X(senderUid)}\" to=\"{X(id)}\" time=\"{T(now)}\">{X(text)}</remarks>" + dest +
                "</detail></event>";
        }

        /// <summary>
        /// A message to a chat group, the way ATAK and WinTAK write it: the group's id and name, its members in
        /// &lt;chatgrp&gt; and &lt;hierarchy&gt;, and one &lt;dest&gt; for each person who gets it. A TAK Server and
        /// ArmaTAK's chat relay deliver it to those people only. Null when there is nobody to send it to: without a
        /// &lt;dest&gt; the server would give it to everyone.
        /// </summary>
        public static string GroupChat(string senderUid, string senderCallsign, ChatGroup g, string text, IEnumerable<GroupMember> to,
            double lat, double lon, out string messageId)
        {
            var now = DateTime.UtcNow;
            messageId = Guid.NewGuid().ToString();
            var dests = to.Where(m => m.Uid != senderUid).ToList();
            if (dests.Count == 0) return null;
            var uids = new List<string> { senderUid };
            uids.AddRange(g.Members.Select(m => m.Uid).Where(u => u != senderUid));
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<event version=\"2.0\" uid=\"GeoChat.{X(senderUid)}.{X(g.Id)}.{messageId}\" type=\"b-t-f\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddDays(1))}\" how=\"h-g-i-g-o\">" +
                $"<point lat=\"{N(lat)}\" lon=\"{N(lon)}\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                "<detail>" +
                $"<__chat parent=\"{X(g.Parent)}\" groupOwner=\"{(g.Mine ? "true" : "false")}\" messageId=\"{messageId}\" chatroom=\"{X(g.Name)}\" id=\"{X(g.Id)}\" senderCallsign=\"{X(senderCallsign)}\">" +
                "<chatgrp " + string.Concat(uids.Select((u, i) => $"uid{i}=\"{X(u)}\" ")) + $"id=\"{X(g.Id)}\"/>{g.HierarchyXml()}</__chat>" +
                $"<link uid=\"{X(senderUid)}\" type=\"a-f-G-U-C\" relation=\"p-p\"/>" +
                $"<remarks source=\"TABTAK.{X(senderUid)}\" to=\"{X(g.Id)}\" time=\"{T(now)}\">{X(text)}</remarks>" +
                "<marti>" + string.Concat(dests.Select(m => Dest(m.Uid, m.Name)).Select(d => d.Replace("<marti>", "").Replace("</marti>", ""))) + "</marti>" +
                "</detail></event>";
        }

        /// <summary>
        /// &lt;marti&gt;&lt;dest uid=".." callsign=".."/&gt;&lt;/marti&gt; for an event sent to one contact, or "" for everyone
        ///. A TAK Server delivers such an event to that contact only; ArmaTAK reads it to tell which contact
        /// a 9-line is for.
        /// </summary>
        public static string Dest(string uid, string callsign)
        {
            uid = (uid ?? "").Trim(); callsign = (callsign ?? "").Trim();
            if (uid.Length == 0 && callsign.Length == 0) return "";
            return "<marti><dest" + (uid.Length > 0 ? $" uid=\"{X(uid)}\"" : "") + (callsign.Length > 0 ? $" callsign=\"{X(callsign)}\"" : "") + "/></marti>";
        }

        /// <summary>The contact a &lt;detail&gt; is addressed to: the first &lt;marti&gt;&lt;dest&gt; with a uid or callsign (a mission dest is skipped).</summary>
        public static (string Uid, string Callsign) ReadDest(System.Xml.Linq.XElement detail)
        {
            if (detail == null) return ("", "");
            foreach (var m in detail.Elements("marti"))
                foreach (var d in m.Elements("dest"))
                {
                    string uid = ((string)d.Attribute("uid") ?? "").Trim(), cs = ((string)d.Attribute("callsign") ?? "").Trim();
                    if (uid.Length > 128 || cs.Length > 128) continue;
                    if (uid.Length > 0 || cs.Length > 0) return (uid, cs);
                }
            return ("", "");
        }

        /// <summary>A shared spot marker (or a friendly/hostile point when type starts "a-").</summary>
        public static string Marker(CotEvent m)
        {
            var now = DateTime.UtcNow;
            string colour = m.StrokeArgb.HasValue ? m.StrokeArgb.Value.ToString(CultureInfo.InvariantCulture) : "-65536";
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<event version=\"2.0\" uid=\"{X(m.Uid)}\" type=\"{X(m.Type)}\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now + CotWriter.MarkLife)}\" how=\"h-g-i-g-o\">" +
                $"<point lat=\"{N(m.Lat)}\" lon=\"{N(m.Lon)}\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                "<detail>" +
                $"<contact callsign=\"{X(m.Callsign)}\"/>" +
                $"<color argb=\"{colour}\"/><strokeColor value=\"{colour}\"/>" +
                (string.IsNullOrEmpty(m.IconsetPath) ? "" : $"<usericon iconsetpath=\"{X(m.IconsetPath)}\"/>") +
                (string.IsNullOrEmpty(m.ArmaMarker) ? "" : $"<__armatak marker=\"{X(m.ArmaMarker)}\"/>") +
                "<archive/><__tabtak/>" +
                $"<remarks>{X(m.Remarks)}</remarks>" +
                Dest(m.DestUid, m.DestCallsign) +
                "</detail></event>";
        }

        /// <summary>The uid and callsign endings TAK gives a user's first digital pointer.</summary>
        public const string PointerUidSuffix = ".SPI1", PointerNameSuffix = ".DP1";
        /// <summary>How long a digital pointer lives without being sent again, and how often TABTAK sends it.</summary>
        public const int PointerStaleSeconds = 20, PointerRepeatSeconds = 5;

        /// <summary>
        /// A digital pointer (v0.9.46): "look here" as TAK sends it, a sensor point of interest (b-m-p-s-p-i) tied to
        /// its owner by a p-p link. It lives a few seconds, so it is sent again while it is up.
        /// </summary>
        public static string Pointer(string selfUid, string selfType, string callsign, double lat, double lon, double hae)
        {
            var now = DateTime.UtcNow;
            string h = double.IsNaN(hae) ? "9999999.0" : hae.ToString("0.0", CultureInfo.InvariantCulture);
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<event version=\"2.0\" uid=\"{X(selfUid + PointerUidSuffix)}\" type=\"b-m-p-s-p-i\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddSeconds(PointerStaleSeconds))}\" how=\"h-e\">" +
                $"<point lat=\"{N(lat)}\" lon=\"{N(lon)}\" hae=\"{h}\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                "<detail>" +
                $"<contact callsign=\"{X(callsign + PointerNameSuffix)}\"/>" +
                $"<link uid=\"{X(selfUid)}\" type=\"{X(string.IsNullOrEmpty(selfType) ? "a-f-G-U-C" : selfType)}\" relation=\"p-p\"/>" +
                "<__tabtak/>" +
                "</detail></event>";
        }

        /// <summary>A marker, or a drawing (circle, ellipse, rectangle, polyline) in ATAK's form.</summary>
        public static string For(CotEvent e) => e.IsRoute ? Routes.Xml(e, MarkLife) : e.IsDrawing ? CotShapes.Shape(e) : e.NineLine != null ? NineLine.TargetCot(e) : e.Medevac != null ? Medevac.Cot(e) : Marker(e);

        public static string Delete(string targetUid, string targetType)
        {
            var now = DateTime.UtcNow;
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<event version=\"2.0\" uid=\"{X(Guid.NewGuid().ToString())}\" type=\"t-x-d-d\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddMinutes(1))}\" how=\"h-g-i-g-o\">" +
                "<point lat=\"0\" lon=\"0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                $"<detail><link uid=\"{X(targetUid)}\" relation=\"none\" type=\"{X(targetType)}\"/><__forcedelete/><__tabtak/></detail></event>";
        }

        /// <summary>Sends one CoT document to ArmaTAK's chat input port over UDP. Returns null or an error.</summary>
        /// <summary>
        /// Tells ArmaTAK whether this tablet is on a TAK Server (y-a-t-l). While it is, ArmaTAK's in-Arma chat and
        /// marker relays leave out messages between two players who are both on the TAK Server: it carries them.
        /// <paramref name="serverPosition"/>: we have stopped our position reports, so the Arma server is to send us.
        /// </summary>
        public static string TakLinkStatus(bool linked, string selfUid, bool serverPosition = false)
        {
            var now = DateTime.UtcNow;
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<event version=\"2.0\" uid=\"TABTAK-TAKLINK\" type=\"y-a-t-l\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddSeconds(90))}\" how=\"m-g\">" +
                "<point lat=\"0\" lon=\"0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                $"<detail><__takserver linked=\"{(linked ? "true" : "false")}\" uid=\"{X(selfUid ?? "")}\"{(linked && serverPosition ? " position=\"server\"" : "")}/><__tabtak/></detail></event>";
        }

        static readonly System.Text.RegularExpressions.Regex Attr = new System.Text.RegularExpressions.Regex("\\b(type|uid|callsign)=\"([^\"]{0,80})\"");

        /// <summary>"type a-h-G uid X callsign Y" for the log (first of each; never message text).</summary>
        static string Describe(string xml)
        {
            var seen = new Dictionary<string, string>();
            foreach (System.Text.RegularExpressions.Match m in Attr.Matches(xml ?? ""))
                if (!seen.ContainsKey(m.Groups[1].Value)) seen[m.Groups[1].Value] = m.Groups[2].Value;
            return seen.Count == 0 ? (xml ?? "").Length + " bytes" : string.Join(" ", seen.Select(kv => kv.Key + " " + (kv.Key == "uid" ? AppLog.Uid(kv.Value) : kv.Key == "callsign" ? AppLog.Name(kv.Value) : kv.Value)));
        }

        public static string Send(string host, int port, string xml)
        {
            try
            {
                using (var u = new UdpClient())
                {
                    var bytes = Encoding.UTF8.GetBytes(xml);
                    u.Send(bytes, bytes.Length, host, port);
                }
                AppLog.Info($"Sent to {host}:{port}: {Describe(xml)}");
                return null;
            }
            catch (Exception ex) { AppLog.Error($"Not sent to {host}:{port}: {Describe(xml)}", ex); return ex.Message; }
        }
    }

    public static class CotShapes
    {
        static string N(double v) => v.ToString("0.0000000", CultureInfo.InvariantCulture);
        static string M(double v) => v.ToString("0.0#", CultureInfo.InvariantCulture);
        static string T(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        static string X(string s) => System.Security.SecurityElement.Escape(s ?? "");

        /// <summary>
        /// A drawing in ATAK's form: &lt;shape&gt;&lt;ellipse major minor angle/&gt; (semi-axes in metres, angle the
        /// bearing of the major axis) for circles and ellipses, &lt;link point="lat,lon"/&gt; per vertex for the
        /// rest, with stroke and fill colours, the name in &lt;contact callsign&gt;, &lt;archive/&gt; and labels on.
        /// </summary>
        public static string Shape(CotEvent ev)
        {
            var now = DateTime.UtcNow;
            int stroke = ev.StrokeArgb ?? unchecked((int)0xFFFF0000);
            int fill = ev.FillArgb ?? (stroke & 0x00FFFFFF);
            var sb = new StringBuilder();
            string weight = (double.IsNaN(ev.StrokeWeight) ? 3.0 : ev.StrokeWeight).ToString("0.0#", CultureInfo.InvariantCulture);
            bool line = ev.IsRbLine, bull = ev.Bullseye != null;
            // A range and bearing line starts at its point; the others sit on theirs.
            double lat = line ? ev.Points[0].Lat : ev.Lat, lon = line ? ev.Points[0].Lon : ev.Lon;
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.Append($"<event version=\"2.0\" uid=\"{X(ev.Uid)}\" type=\"{X(ev.Type)}\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now + CotWriter.MarkLife)}\" how=\"{(bull ? "h-g-i-g-o" : "h-e")}\">");
            sb.Append($"<point lat=\"{N(lat)}\" lon=\"{N(lon)}\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>");
            sb.Append("<detail>");
            if (line)
            {
                // TAK's pinned range and bearing line (v0.9.46): metres and degrees true from the point.
                var a = ev.Points[0]; var z = ev.Points[1];
                sb.Append($"<range value=\"{M(GeoMath.Distance(a.Lat, a.Lon, z.Lat, z.Lon))}\"/>");
                sb.Append($"<bearing value=\"{GeoMath.Bearing(a.Lat, a.Lon, z.Lat, z.Lon).ToString("0.0#####", CultureInfo.InvariantCulture)}\"/>");
                sb.Append("<inclination value=\"0.0\"/><rangeUnits value=\"1\"/><bearingUnits value=\"0\"/><northRef value=\"1\"/>");
            }
            else if (bull)
            {
                var be = ev.Bullseye;
                sb.Append($"<bullseye mils=\"{(be.Mils ? "true" : "false")}\" distance=\"{M(be.Distance)}\" bearingRef=\"{X(be.BearingRef)}\" bullseyeUID=\"{X(ev.Uid)}\" distanceUnits=\"m\"");
                sb.Append($" edgeToCenter=\"{(be.EdgeToCenter ? "true" : "false")}\" rangeRingVisible=\"false\" title=\"{X(string.IsNullOrEmpty(be.Title) ? ev.Callsign : be.Title)}\" hasRangeRings=\"false\"/>");
            }
            else if (ev.Rings != null && ev.Rings.Count > 0)
            {
                // A range circle: one <ellipse> per ring.
                sb.Append("<shape>");
                foreach (double r in ev.Rings) sb.Append($"<ellipse major=\"{M(r)}\" minor=\"{M(r)}\" angle=\"360\"/>");
                sb.Append("</shape>");
            }
            else if (ev.HasEllipse)
                sb.Append($"<shape><ellipse major=\"{M(ev.EllipseMajor)}\" minor=\"{M(ev.EllipseMinor)}\" angle=\"{M(ev.EllipseAngle)}\"/></shape>");
            else
                foreach (var p in ev.Points) sb.Append($"<link point=\"{N(p.Lat)},{N(p.Lon)}\"/>");
            sb.Append($"<strokeColor value=\"{stroke.ToString(CultureInfo.InvariantCulture)}\"/><strokeWeight value=\"{weight}\"/>");
            if (!line && !bull) sb.Append($"<fillColor value=\"{fill.ToString(CultureInfo.InvariantCulture)}\"/>");
            if (line || bull) sb.Append($"<color argb=\"{stroke.ToString(CultureInfo.InvariantCulture)}\"/>");
            sb.Append($"<contact callsign=\"{X(ev.Callsign)}\"/>");
            if (ev.Sidc != null && ev.Sidc.StartsWith("G", StringComparison.Ordinal))
            {
                // The 2525C code and its texts, or the others would see plain lines.
                sb.Append($"<__milsym id=\"{X(ev.Sidc)}\">");
                foreach (var m in ev.Modifiers) sb.Append($"<unitmodifier code=\"{X(m.Key)}\">{X(m.Value)}</unitmodifier>");
                if (ev.MilsymPoint.HasValue) sb.Append($"<link point=\"{N(ev.MilsymPoint.Value.Lat)},{N(ev.MilsymPoint.Value.Lon)}\"/>");
                sb.Append("</__milsym>");
            }
            sb.Append($"<remarks>{X(ev.Remarks)}</remarks><archive/><labels_on value=\"true\"/><__tabtak/>");
            sb.Append("</detail></event>");
            return sb.ToString();
        }
    }

    public class ChatMessage
    {
        public string Conversation;   // "All Chat Rooms", the other party's UID or a group's id
        public string From, Text, Id;
        public DateTime Time;
        public bool Outgoing;
        /// <summary>A line about the group (somebody added or removed), not a message.</summary>
        public bool Notice;
        /// <summary>The name of the group it was sent to, or null.</summary>
        public string Group;
    }

    /// <summary>Chat history by conversation, newest last. Thread-safe.</summary>
    public class ChatLog
    {
        readonly object _lock = new object();
        readonly List<ChatMessage> _all = new List<ChatMessage>();
        readonly HashSet<string> _ids = new HashSet<string>();
        readonly Dictionary<string, string> _titles = new Dictionary<string, string>();
        readonly Dictionary<string, int> _unread = new Dictionary<string, int>();
        public int Version { get; private set; }
        public event Action<ChatMessage> Received;

        /// <summary>Adds a received GeoChat event. Duplicates (same message id) are dropped.</summary>
        public bool AddIncoming(CotEvent ev)
        {
            if (string.IsNullOrWhiteSpace(ev.Remarks)) return false;
            string sender = Person(ev.ChatSenderUid);
            var gm = GroupMessage.Read(ev.Detail);
            if (gm != null) return AddGroup(ev, gm, sender);
            string conv = string.IsNullOrEmpty(ev.ChatId) || ev.ChatId == CotWriter.AllChatRooms ? CotWriter.AllChatRooms : ev.ChatId;
            // A direct message from ATAK, WinTAK or a TAK Server carries our own uid and name: the conversation is with its sender.
            bool toMe = conv != CotWriter.AllChatRooms && IsMyUid(conv) && !string.IsNullOrEmpty(sender) && !IsMyUid(sender);
            if (toMe) conv = sender; else if (conv != CotWriter.AllChatRooms) conv = Person(conv);
            var m = new ChatMessage
            {
                Conversation = conv, From = !string.IsNullOrEmpty(ev.ChatSender) ? ev.ChatSender : !string.IsNullOrEmpty(ev.Callsign) ? ev.Callsign : "?", Text = ev.Remarks,
                Id = ev.MessageId ?? ev.Uid, Time = DateTime.Now,
            };
            lock (_lock)
            {
                if (!string.IsNullOrEmpty(m.Id)) { if (!_ids.Add(m.Id)) return false; _idOrder.Enqueue(m.Id); }
                _all.Add(m);
                if (conv != CotWriter.AllChatRooms && !_titles.ContainsKey(conv)) _titles[conv] = toMe || string.IsNullOrEmpty(ev.ChatRoom) ? m.From : ev.ChatRoom;
                _unread[conv] = (_unread.TryGetValue(conv, out int n) ? n : 0) + 1;
                Trim();
                Version++;
            }
            Received?.Invoke(m);
            return true;
        }

        /// <summary>Whether a uid is ours, and whether somebody with it is on the map (set by TrackStore).</summary>
        public Func<string, bool> IsMyUid = uid => false, IsOnMap = uid => false;
        /// <summary>Our callsign and the uid others know us by (set by the window).</summary>
        public Func<(string uid, string name)> Me = () => (null, null);

        /// <summary>The contact a sender's uid belongs to: TABTAK before 0.9.51 put "TABTAK-" in front of it.</summary>
        string Person(string uid) => uid != null && uid.StartsWith("TABTAK-", StringComparison.Ordinal) && IsOnMap(uid.Substring(7)) ? uid.Substring(7) : uid;

        readonly ChatGroups _groups = new ChatGroups();
        public void LoadGroups(string file) { lock (_lock) { _groups.Load(file); Version++; } }
        /// <summary>A copy of the group with this id, or null.</summary>
        public ChatGroup Group(string id) { lock (_lock) return _groups.Find(id)?.Copy(); }
        public List<ChatGroup> Groups() { lock (_lock) return _groups.All.Select(g => g.Copy()).ToList(); }
        public void PutGroup(ChatGroup g) { lock (_lock) { _groups.Put(g.Copy()); Version++; } }
        /// <summary>Takes a group off the list, with its messages; new ones are ignored.</summary>
        public void LeaveGroup(string id)
        {
            lock (_lock)
            {
                var g = _groups.Find(id);
                if (g != null) { g.Left = true; _groups.Save(); }
                _all.RemoveAll(m => m.Conversation == id); _unread.Remove(id);
                Version++;
            }
        }

        /// <summary>A line about the group in its conversation.</summary>
        public void AddNotice(string conv, string text) { lock (_lock) { _all.Add(new ChatMessage { Conversation = conv, From = "", Text = text, Time = DateTime.Now, Notice = true }); Trim(); Version++; } }

        bool AddGroup(CotEvent ev, GroupMessage gm, string sender)
        {
            string from = !string.IsNullOrEmpty(ev.ChatSender) ? ev.ChatSender : "?", id = ev.MessageId ?? ev.Uid;
            var me = Me();
            var news = new List<ChatMessage>();
            lock (_lock)
            {
                if (!string.IsNullOrEmpty(id)) { if (!_ids.Add(id)) return false; _idOrder.Enqueue(id); }
                var r = _groups.Apply(gm, sender, from, ev.Remarks, me.uid, (uid, name) =>
                    IsMyUid(uid) || (!string.IsNullOrEmpty(uid) && uid == me.uid) || (!string.IsNullOrEmpty(name) && string.Equals(name, me.name, StringComparison.OrdinalIgnoreCase)));
                string title = _groups.Find(gm.Id)?.Name ?? gm.Name;
                if (r.Notice != null) news.Add(new ChatMessage { Conversation = gm.Id, From = from, Text = r.Notice, Time = DateTime.Now, Notice = true, Group = title });
                if (r.Show) news.Add(new ChatMessage { Conversation = gm.Id, From = from, Text = ev.Remarks, Id = id, Time = DateTime.Now, Group = title });
                _all.AddRange(news);
                if (news.Count > 0) _unread[gm.Id] = (_unread.TryGetValue(gm.Id, out int n) ? n : 0) + 1;
                Trim();
                Version++;
            }
            foreach (var m in news) Received?.Invoke(m);
            return news.Count > 0;
        }

        public void AddOutgoing(string conv, string title, string from, string text, string id)
        {
            lock (_lock)
            {
                _all.Add(new ChatMessage { Conversation = conv, From = from, Text = text, Id = id, Time = DateTime.Now, Outgoing = true, Group = _groups.Find(conv)?.Name });
                if (id != null && _ids.Add(id)) _idOrder.Enqueue(id);
                if (conv != CotWriter.AllChatRooms && title != null) _titles[conv] = title;
                Trim();
                Version++;
            }
        }

        readonly Queue<string> _idOrder = new Queue<string>();

        /// <summary>Keeps the last 500 messages and the last 2,000 message ids (security review S10: a flood of unique
        /// ids must not grow memory forever).</summary>
        void Trim()
        {
            if (_all.Count > 500) _all.RemoveRange(0, _all.Count - 500);
            while (_idOrder.Count > 2000) _ids.Remove(_idOrder.Dequeue());
            if (_titles.Count > 500)
                foreach (var k in _titles.Keys.Where(k => !_all.Any(m => m.Conversation == k)).ToList()) _titles.Remove(k);
        }

        public List<ChatMessage> Messages(string conv) { lock (_lock) return _all.Where(m => m.Conversation == conv).ToList(); }

        /// <summary>Conversations, All Chat Rooms first, then the most recent.</summary>
        public List<(string id, string title, int unread, ChatMessage last)> Conversations()
        {
            lock (_lock)
            {
                var ids = new List<string> { CotWriter.AllChatRooms };
                ids.AddRange(_all.Select(m => m.Conversation).Where(c => c != CotWriter.AllChatRooms).Distinct().Reverse());
                ids.AddRange(_groups.All.Where(g => !g.Left).Select(g => g.Id));   // also those without a message yet
                return ids.Distinct().Select(c => (c, Title(c), _unread.TryGetValue(c, out int n) ? n : 0, _all.LastOrDefault(m => m.Conversation == c))).ToList();
            }
        }

        public string Title(string conv)
        {
            lock (_lock) return conv == CotWriter.AllChatRooms ? CotWriter.AllChatRooms : _groups.Find(conv)?.Name ?? (_titles.TryGetValue(conv, out var t) ? t : conv);
        }

        public void SetTitle(string conv, string title) { lock (_lock) if (!_titles.ContainsKey(conv)) _titles[conv] = title; }

        public int Unread { get { lock (_lock) return _unread.Values.Sum(); } }

        public void MarkRead(string conv) { lock (_lock) if (_unread.Remove(conv)) Version++; }
    }

    /// <summary>One of the player's ACRE2 radios, as ArmaTAK's radio bridge reports it.</summary>
    public class RadioInfo
    {
        public string Id = "", Base = "", Name = "", Label = "", TxMhz = "", RxMhz = "", Ear = "CENTER", Source = "";
        public string[] Sources = new string[0];
        /// <summary>1 on, 0 off, -1 unknown.</summary>
        public int On = -1;
        /// <summary>Current channel (1..Channels), or -1 for a radio tuned without channel numbers (PRC-77).</summary>
        public int Channel, Channels;
        public double Volume = 1;
        /// <summary>"ACRE_PRC152_ID_12" -> 12, to tell two radios of one type apart.</summary>
        public string Number { get { int i = Id.LastIndexOf('_'); return i >= 0 ? Id.Substring(i + 1) : ""; } }
        /// <summary>A short name for a tab: "PRC-152 #12".</summary>
        public string Short
        {
            get
            {
                string b = Base.StartsWith("ACRE_", StringComparison.Ordinal) ? Base.Substring(5) : Base;
                if (b.StartsWith("PRC", StringComparison.Ordinal)) b = "PRC-" + b.Substring(3);
                return b + " #" + Number;
            }
        }
    }

    public class RadioChannel { public int N; public string Label = "", TxMhz = "", RxMhz = ""; }

    /// <summary>
    /// The player's ACRE2 radios (Radios > Harris), from ArmaTAK's radio bridge: y-a-r-s carries the state,
    /// y-a-r-l one radio's channel list. Commands go back as y-a-r-c to ArmaTAK's chat input port. Thread-safe.
    /// </summary>
    public class RadioState
    {
        readonly object _lock = new object();
        readonly Dictionary<string, List<RadioChannel>> _channels = new Dictionary<string, List<RadioChannel>>();
        public bool Received { get; private set; }
        public bool Acre { get; private set; }
        public bool Transmitting { get; private set; }
        public string Active { get; private set; } = "";
        public string[] Ptt { get; private set; } = new string[0];
        public string Ack { get; private set; } = "";
        public string Error { get; private set; } = "";
        public DateTime ReceivedUtc { get; private set; }
        public List<RadioInfo> Radios { get; private set; } = new List<RadioInfo>();
        public int Version { get; private set; }
        public event Action Changed;
        int _seq;

        public void Apply(CotEvent ev)
        {
            var d = ev.Detail;
            if (d == null) return;
            lock (_lock)
            {
                var st = d.Element("__tabtak_radio");
                if (ev.Type == "y-a-r-s" && st != null)
                {
                    Received = true; ReceivedUtc = DateTime.UtcNow;
                    Acre = (string)st.Attribute("acre") == "1";
                    Transmitting = (string)st.Attribute("tx") == "1";
                    Active = (string)st.Attribute("active") ?? "";
                    Ptt = ((string)st.Attribute("ptt") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    Ack = (string)st.Attribute("ack") ?? "";
                    Error = (string)st.Attribute("error") ?? "";
                    Radios = st.Elements("radio").Select(r => new RadioInfo
                    {
                        Id = (string)r.Attribute("id") ?? "", Base = (string)r.Attribute("base") ?? "", Name = (string)r.Attribute("name") ?? "",
                        On = I(r, "on", -1), Channel = I(r, "ch", 0), Channels = I(r, "chs", 0),
                        Label = (string)r.Attribute("label") ?? "", TxMhz = (string)r.Attribute("txf") ?? "", RxMhz = (string)r.Attribute("rxf") ?? "",
                        Volume = D(r, "vol", 1), Ear = (string)r.Attribute("ear") ?? "CENTER", Source = (string)r.Attribute("src") ?? "",
                        Sources = ((string)r.Attribute("srcs") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries),
                    }).Where(r => r.Id.Length > 0 && r.Base.IndexOf("MPU5", StringComparison.OrdinalIgnoreCase) < 0).ToList(); // MPU-5 has its own WaveRelay page
                    Version++;
                }
                var cl = d.Element("__tabtak_radio_channels");
                if (ev.Type == "y-a-r-l" && cl != null)
                {
                    _channels[(string)cl.Attribute("radio") ?? ""] = cl.Elements("ch").Select(c => new RadioChannel
                    {
                        N = I(c, "n", 0), Label = (string)c.Attribute("label") ?? "", TxMhz = (string)c.Attribute("txf") ?? "", RxMhz = (string)c.Attribute("rxf") ?? "",
                    }).Where(c => c.N > 0).ToList();
                    Version++;
                }
            }
            Changed?.Invoke();
        }

        static int I(System.Xml.Linq.XElement e, string a, int def) => int.TryParse((string)e.Attribute(a), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
        static double D(System.Xml.Linq.XElement e, string a, double def) => double.TryParse((string)e.Attribute(a), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;

        public List<RadioChannel> Channels(string radio) { lock (_lock) return _channels.TryGetValue(radio, out var l) ? l : null; }
        /// <summary>Alternate PTT key (1-3) the radio is on, or 0.</summary>
        public int PttSlot(string radio) { int i = Array.IndexOf(Ptt, radio); return i >= 0 && i < 3 ? i + 1 : 0; }

        /// <summary>A command for ArmaTAK (see the bridge's fnc_onRadioCommand). Returns the CoT to send.</summary>
        public string Command(string cmd, string radio, string value)
        {
            int seq = System.Threading.Interlocked.Increment(ref _seq);
            var now = DateTime.UtcNow;
            string T(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string X(string v) => SecurityElement.Escape(v ?? "");
            return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><event version=\"2.0\" uid=\"TABTAK.radio.{seq}\" type=\"y-a-r-c\" how=\"h-e\" time=\"{T(now)}\" start=\"{T(now)}\" stale=\"{T(now.AddSeconds(30))}\">" +
                   "<point lat=\"0\" lon=\"0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/>" +
                   $"<detail><__tabtak_radio_cmd cmd=\"{X(cmd)}\" radio=\"{X(radio)}\" value=\"{X(value)}\" seq=\"{seq}\"/></detail></event>";
        }
    }

    public class WaveRelayMonitor { public int Tg; public string Ear = "BOTH"; public double Volume = 1; }

    public class WaveRelayNode
    {
        public string Id = "", Name = "", Kind = "player", Status = "";
        public double Lat, Lon, Mbps, DistanceM;
        public int Hops = -1, Quality, Tg;
        public bool Gateway;
        public bool Reachable => Hops >= 0;
    }

    /// <summary>The signal between two mesh nodes, signal to noise in dB (SRS-A3's MPU-5).</summary>
    public class WaveRelayLink
    {
        public WaveRelayNode A, B;
        public int Db;
        /// <summary>Near the end of its range, where SRS-A3's radio starts to fade.</summary>
        public bool Weak => Db < 7;
    }

    /// <summary>
    /// The player's MPU-5 / Wave Relay (Radios > WaveRelay), from ArmaTAK: y-a-r-w carries the state (bank, TX1-TX4
    /// talkgroups, monitored talkgroups with ear and volume, gateway), y-a-r-m the simulated mesh. Commands go back
    /// as y-a-r-c "wr*" commands (see ArmaTAK's fnc_wr_command). The Wave Relay itself is Cole's (Iceman ATAK
    /// Enhancements): his when his mod's Wave Relay is loaded, ArmaTAK's fork of it otherwise. Thread-safe.
    /// </summary>
    public class WaveRelayState
    {
        readonly object _lock = new object();
        public bool Received { get; private set; }
        public DateTime ReceivedUtc { get; private set; }
        /// <summary>"iceman" (Cole's Wave Relay drives the radio), "armatak" (ArmaTAK's fork), "srs-a3" (SRS-A3's own MPU-5), "" (no MPU-5 radio mod).</summary>
        public string Mode { get; private set; } = "";
        public string Build { get; private set; } = "";
        public bool HasRadio { get; private set; }
        public string RadioId { get; private set; } = "";
        public string Bank { get; private set; } = "32.0";
        public int ActiveTg { get; private set; } = 1;
        /// <summary>The TX slot (1-4) being keyed, or -1.</summary>
        public int ActiveSlot { get; private set; } = -1;
        /// <summary>Talkgroup on TX1..TX4 (0 = empty).</summary>
        public int[] Tx { get; private set; } = new int[4];
        public bool Gateway { get; private set; }
        public bool Transmitting { get; private set; }
        public int Nodes { get; private set; }
        public string[] Banks { get; private set; } = new string[0];
        public List<WaveRelayMonitor> Monitors { get; private set; } = new List<WaveRelayMonitor>();
        public string Ack { get; private set; } = "";
        public string Error { get; private set; } = "";
        public List<WaveRelayNode> Mesh { get; private set; } = new List<WaveRelayNode>();
        public DateTime MeshUtc { get; private set; }
        /// <summary>The signal between the nodes in Mesh. Empty when ArmaTAK sends none (ACRE's MPU-5, or an SRS-A3 server with range off).</summary>
        public List<WaveRelayLink> Links { get; private set; } = new List<WaveRelayLink>();
        /// <summary>The server's names for the talkgroups (SRS-A3), TG1 first.</summary>
        string[] _names = new string[0];
        public int Version { get; private set; }
        public event Action Changed;

        public void Apply(CotEvent ev)
        {
            var d = ev.Detail;
            if (d == null) return;
            lock (_lock)
            {
                var st = d.Element("__tabtak_wr");
                if (ev.Type == "y-a-r-w" && st != null)
                {
                    Received = true; ReceivedUtc = DateTime.UtcNow;
                    Mode = (string)st.Attribute("mode") ?? "";
                    Build = (string)st.Attribute("build") ?? "";
                    HasRadio = (string)st.Attribute("radio") == "1";
                    RadioId = (string)st.Attribute("id") ?? "";
                    Bank = (string)st.Attribute("bank") ?? "32.0";
                    ActiveTg = I(st, "active", 1);
                    ActiveSlot = I(st, "slot", -1);
                    var tx = ((string)st.Attribute("tx") ?? "").Split(',');
                    var slots = new int[4];
                    for (int s = 0; s < 4 && s < tx.Length; s++)
                        if (int.TryParse(tx[s], NumberStyles.Integer, CultureInfo.InvariantCulture, out int tg) && tg >= 1 && tg <= 16) slots[s] = tg;
                    Tx = slots;
                    Gateway = (string)st.Attribute("gw") == "1";
                    Transmitting = (string)st.Attribute("txing") == "1";
                    Nodes = I(st, "nodes", 0);
                    Banks = ((string)st.Attribute("banks") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                    _names = ((string)st.Attribute("names") ?? "").Split('|');
                    Ack = (string)st.Attribute("ack") ?? "";
                    Error = (string)st.Attribute("error") ?? "";
                    Monitors = st.Elements("mon").Select(m => new WaveRelayMonitor
                    {
                        Tg = I(m, "tg", 0), Ear = (string)m.Attribute("ear") ?? "BOTH", Volume = Math.Max(0, Math.Min(1, D(m, "vol", 1))),
                    }).Where(m => m.Tg >= 1 && m.Tg <= 16).Take(16).ToList();
                    Version++;
                }
                var mesh = d.Element("__tabtak_wr_mesh");
                if (ev.Type == "y-a-r-m" && mesh != null)
                {
                    Mesh = mesh.Elements("node").Take(128).Select(n => new WaveRelayNode
                    {
                        Id = (string)n.Attribute("id") ?? "", Name = (string)n.Attribute("name") ?? "", Kind = (string)n.Attribute("kind") ?? "player",
                        Status = (string)n.Attribute("status") ?? "", Lat = D(n, "lat", 0), Lon = D(n, "lon", 0), Mbps = D(n, "mbps", 0),
                        DistanceM = D(n, "dist", 0), Hops = I(n, "hops", -1), Quality = I(n, "q", 0), Tg = I(n, "tg", 0), Gateway = (string)n.Attribute("gw") == "1",
                    }).ToList();
                    var links = new List<WaveRelayLink>();
                    foreach (var part in ((string)mesh.Attribute("links") ?? "").Split(';').Take(512))
                    {
                        var f = part.Split(',');
                        if (f.Length == 3 && N(f[0], out int a) && N(f[1], out int b) && N(f[2], out int db)
                            && a >= 0 && b >= 0 && a != b && a < Mesh.Count && b < Mesh.Count) links.Add(new WaveRelayLink { A = Mesh[a], B = Mesh[b], Db = db });
                    }
                    Links = links;
                    MeshUtc = DateTime.UtcNow;
                    Version++;
                }
            }
            Changed?.Invoke();
        }

        static int I(System.Xml.Linq.XElement e, string a, int def) => int.TryParse((string)e.Attribute(a), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
        static double D(System.Xml.Linq.XElement e, string a, double def) => double.TryParse((string)e.Attribute(a), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : def;

        static bool N(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

        /// <summary>The server's name for a talkgroup, or "".</summary>
        public string Name(int tg) { lock (_lock) return tg >= 1 && tg <= _names.Length ? _names[tg - 1].Trim() : ""; }
        /// <summary>The signal between this player's radio and a node, or null when they are not in direct reach.</summary>
        public int? OwnDb(WaveRelayNode n) { lock (_lock) return Links.FirstOrDefault(l => (l.A == n && l.B.Hops == 0) || (l.B == n && l.A.Hops == 0))?.Db; }
        public WaveRelayMonitor Monitor(int tg) { lock (_lock) return Monitors.FirstOrDefault(m => m.Tg == tg); }
        /// <summary>The TX slot (1-4) a talkgroup is on, or 0.</summary>
        public int SlotOf(int tg) { int i = Array.IndexOf(Tx, tg); return tg > 0 && i >= 0 ? i + 1 : 0; }
    }
}

