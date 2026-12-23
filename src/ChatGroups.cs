using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace ArmaTakMap
{
    /// <summary>One person in a chat group. The uid can change between missions, so the callsign finds them again.</summary>
    public class GroupMember
    {
        public string Uid = "", Name = "";
        public GroupMember() { }
        public GroupMember(string uid, string name) { Uid = uid ?? ""; Name = name ?? ""; }
        public bool Is(string uid, string name) =>
            (!string.IsNullOrEmpty(uid) && Uid == uid) || (!string.IsNullOrEmpty(name) && string.Equals(Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The group part of a GeoChat message, the way ATAK and WinTAK write it: &lt;__chat parent="UserGroups"
    /// groupOwner=".." chatroom="name" id="group id"&gt; with the members in &lt;chatgrp uid0..uidN&gt; and, with their
    /// names, in &lt;hierarchy&gt;. A group inside a group has the outer group's id as its parent.
    /// </summary>
    public class GroupMessage
    {
        public const string Root = "UserGroups", RootName = "Groups";
        /// <summary>ATAK's texts for a change to a group; they are not something a person wrote.</summary>
        public const string Updated = "[UPDATED CONTACTS]", Kicked = "[KICKED FROM GROUP]";
        public const int MaxMembers = 100, MaxName = 64, MaxUid = 128, MaxDepth = 5;

        public string Id, Name, Parent, DeleteChild;
        public bool FromOwner;
        /// <summary>Who gets the group's messages: its members, those of its sub-groups and those of the groups around it.</summary>
        public List<GroupMember> Members = new List<GroupMember>();
        /// <summary>The &lt;hierarchy&gt; rebuilt from its uids and names only, or null when the message has none.</summary>
        public string Hierarchy;

        /// <summary>Reads the group part of a chat message; null for All Chat Rooms, a named room or a direct message.</summary>
        public static GroupMessage Read(XElement detail)
        {
            var chat = detail?.Element("__chat");
            string id = Clean((string)chat?.Attribute("id"), MaxUid), room = Clean((string)chat?.Attribute("chatroom"), MaxName);
            if (id.Length == 0 || id == CotWriter.AllChatRooms || id == room) return null;   // team rooms have the same id and name
            string parent = Clean((string)chat.Attribute("parent"), MaxUid);
            var hier = chat.Element("hierarchy");
            var grp = chat.Element("chatgrp");
            bool group = parent == Root || (hier != null && parent.Length > 0 && parent != "RootContactGroup" && parent != "TeamGroups") || grp?.Attribute("uid2") != null;
            if (!group) return null;
            var g = new GroupMessage
            {
                Id = id, Name = room.Length > 0 ? room : "Group", Parent = parent.Length > 0 && parent != "RootContactGroup" ? parent : Root,
                FromOwner = string.Equals((string)chat.Attribute("groupOwner"), "true", StringComparison.OrdinalIgnoreCase),
                DeleteChild = Clean((string)chat.Attribute("deleteChild"), MaxUid),
            };
            if (hier != null)
            {
                int left = MaxMembers;
                var safe = new XElement("hierarchy", hier.Elements("group").Take(4).Select(x => Safe(x, 0, ref left)).Where(x => x != null).ToArray());
                if (MembersOf(safe, id) is List<GroupMember> m) { g.Members = m; g.Hierarchy = safe.ToString(SaveOptions.DisableFormatting); }
            }
            if (g.Hierarchy == null && grp != null)
                for (int i = 0; i < MaxMembers; i++)
                {
                    string uid = Clean((string)grp.Attribute("uid" + i), MaxUid);
                    if (uid.Length == 0) break;
                    if (uid != id && !g.Members.Any(m => m.Uid == uid)) g.Members.Add(new GroupMember(uid, i == 0 ? Clean((string)chat.Attribute("senderCallsign"), MaxName) : ""));
                }
            return g;
        }

        static XElement Safe(XElement g, int depth, ref int left)
        {
            string uid = Clean((string)g.Attribute("uid"), MaxUid);
            if (uid.Length == 0 || depth >= MaxDepth) return null;
            var o = new XElement("group", new XAttribute("uid", uid), new XAttribute("name", Clean((string)g.Attribute("name"), MaxName)));
            foreach (var e in g.Elements())
            {
                if (left <= 0) break;
                if (e.Name.LocalName == "contact")
                {
                    string c = Clean((string)e.Attribute("uid"), MaxUid);
                    if (c.Length > 0) { left--; o.Add(new XElement("contact", new XAttribute("uid", c), new XAttribute("name", Clean((string)e.Attribute("name"), MaxName)))); }
                }
                else if (e.Name.LocalName == "group") { left--; var s = Safe(e, depth + 1, ref left); if (s != null) o.Add(s); }
            }
            return o;
        }

        /// <summary>The members of one group in a hierarchy, or null when that group isn't in it.</summary>
        static List<GroupMember> MembersOf(XElement hierarchy, string id)
        {
            var node = hierarchy.Descendants("group").FirstOrDefault(x => (string)x.Attribute("uid") == id);
            if (node == null) return null;
            var l = new List<GroupMember>();
            foreach (var c in node.Descendants("contact").Concat(node.Ancestors("group").SelectMany(a => a.Elements("contact"))))
            {
                string uid = (string)c.Attribute("uid");
                if (!l.Any(m => m.Uid == uid)) l.Add(new GroupMember(uid, (string)c.Attribute("name")));
            }
            return l;
        }

        /// <summary>Text safe for XML and one line of screen.</summary>
        public static string Clean(string s, int max)
        {
            var sb = new StringBuilder();
            foreach (char c in (s ?? "").Trim())
            {
                if (sb.Length >= max) break;
                if (!char.IsControl(c) && !char.IsSurrogate(c) && c != '\uFFFE' && c != '\uFFFF') sb.Append(c);
            }
            return sb.ToString();
        }
    }

    /// <summary>A chat group this TABTAK is in.</summary>
    public class ChatGroup
    {
        public string Id = "", Name = "", Parent = GroupMessage.Root, OwnerUid = "", OwnerName = "";
        public List<GroupMember> Members = new List<GroupMember>();
        /// <summary>Made here: only this TABTAK changes who is in it.</summary>
        public bool Mine;
        /// <summary>Left, or taken off the list: its messages are ignored. It stays on file, so a late message doesn't bring it back.</summary>
        public bool Left;
        /// <summary>The owner took us out or deleted it: the messages stay to read, sending is off.</summary>
        public bool Closed;
        /// <summary>The owner's own hierarchy, sent back unchanged with our messages; null for a group made here.</summary>
        public string Hierarchy;
        /// <summary>Our own uid when the members' uids were last known to be right. A uid from an earlier mission can belong to someone else.</summary>
        public string UidsFor;

        public bool Active => !Left && !Closed;
        public bool IsOwner(string uid, string name) => new GroupMember(OwnerUid, OwnerName).Is(uid, name);
        public bool HasOwner => Mine || OwnerUid.Length > 0;

        public string HierarchyXml()
        {
            if (Hierarchy != null) return Hierarchy;
            return new XElement("hierarchy", new XElement("group", new XAttribute("uid", GroupMessage.Root), new XAttribute("name", GroupMessage.RootName),
                new XElement("group", new XAttribute("uid", Id), new XAttribute("name", Name),
                    Members.Select(m => new XElement("contact", new XAttribute("uid", m.Uid), new XAttribute("name", m.Name)))))).ToString(SaveOptions.DisableFormatting);
        }

        void Rename(GroupMember m, string uid)
        {
            if (Hierarchy != null)
            {
                var h = XElement.Parse(Hierarchy);
                foreach (var c in h.Descendants("contact").Where(c => (string)c.Attribute("uid") == m.Uid)) c.SetAttributeValue("uid", uid);
                Hierarchy = h.ToString(SaveOptions.DisableFormatting);
            }
            if (OwnerUid == m.Uid) OwnerUid = uid;
            m.Uid = uid;
        }

        /// <summary>
        /// Finds the members among the people seen now (our own uid and name included). A uid is made from the unit in the
        /// mission, so after a new mission it can be somebody else's: then the callsign counts, and a member who can't be
        /// found gets a uid nobody has. Returns true when a uid changed.
        /// </summary>
        public bool Resolve(string myUid, string myName, IEnumerable<GroupMember> people)
        {
            var seen = people.Where(p => p.Uid != myUid).ToList();
            bool fresh = UidsFor == myUid, changed = false;
            foreach (var m in Members)
            {
                var byUid = seen.FirstOrDefault(p => p.Uid == m.Uid);
                if (m.Uid == myUid ? fresh || Same(m.Name, myName) : byUid != null && (fresh || Same(byUid.Name, m.Name))) continue;
                string now = null;
                if (m.Name.Length > 0)
                {
                    var named = seen.Where(p => Same(p.Name, m.Name)).ToList();
                    if (named.Count == 1) now = named[0].Uid;
                    else if (named.Count == 0 && Same(m.Name, myName)) now = myUid;
                }
                if (now != null && Members.Any(o => o != m && o.Uid == now)) now = null;
                if (now == null && (byUid != null || m.Uid == myUid)) now = "offline-" + Guid.NewGuid().ToString("N").Substring(0, 12);
                if (now == null || now == m.Uid) continue;
                Rename(m, now); changed = true;
            }
            // Members who still aren't found keep an old uid: it stays unproven until everyone was seen.
            if (!fresh && Members.All(m => m.Uid == myUid || seen.Any(p => p.Uid == m.Uid))) { UidsFor = myUid; changed = true; }
            return changed;
        }

        static bool Same(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        public ChatGroup Copy()
        {
            var g = (ChatGroup)MemberwiseClone();
            g.Members = Members.Select(m => new GroupMember(m.Uid, m.Name)).ToList();
            return g;
        }
    }

    /// <summary>What a received group message did.</summary>
    public class GroupResult
    {
        /// <summary>A message somebody wrote, to show in the group.</summary>
        public bool Show;
        /// <summary>A line about the group itself ("Alpha 1 added you to the group"), or null.</summary>
        public string Notice;
    }

    /// <summary>
    /// The chat groups of this TABTAK, kept in chatgroups.xml (names and members, never messages). The person who made a
    /// group decides who is in it, as in ATAK: others only follow the owner's list. Used under ChatLog's lock.
    /// </summary>
    public class ChatGroups
    {
        public const int MaxGroups = 100;
        readonly List<ChatGroup> _groups = new List<ChatGroup>();
        string _file;

        public ChatGroup Find(string id) => id == null ? null : _groups.FirstOrDefault(g => g.Id == id);
        public IEnumerable<ChatGroup> All => _groups;

        public void Put(ChatGroup g)
        {
            int i = _groups.FindIndex(x => x.Id == g.Id);
            if (i >= 0) _groups[i] = g; else _groups.Add(g);
            Save();
        }

        /// <summary>Applies a received group message. isMe tells whether a uid or callsign is ours.</summary>
        public GroupResult Apply(GroupMessage m, string senderUid, string senderName, string text, string myUid, Func<string, string, bool> isMe)
        {
            var r = new GroupResult();
            var g = Find(m.Id);
            text = (text ?? "").Trim();
            bool kick = text == GroupMessage.Kicked, control = kick || text == GroupMessage.Updated || m.DeleteChild.Length > 0;
            if (isMe(senderUid, null)) return r;

            if (m.DeleteChild.Length > 0)
            {
                var child = Find(m.DeleteChild);
                if (child != null && child.Active && !child.Mine && m.FromOwner && (!child.HasOwner || child.IsOwner(senderUid, senderName)))
                { child.Closed = true; Save(); }
                if (g == null || !g.Active) return r;
            }
            if (kick)
            {
                if (g == null || g.Mine || !m.FromOwner || (g.HasOwner && !g.IsOwner(senderUid, senderName))) return r;
                if (m.Hierarchy == null || !m.Members.Any(x => isMe(x.Uid, x.Name)))
                {
                    if (g.Closed) return r;
                    g.Closed = true; Save();
                    if (g.Left) return r;
                    r.Notice = senderName + " took you out of this group";
                    return r;
                }
            }
            if (g == null)
            {
                if (_groups.Count >= MaxGroups && !DropOldest()) return r;
                g = new ChatGroup { Id = m.Id, UidsFor = myUid };
                Take(g, m, senderUid, senderName);
                _groups.Add(g); Save();
                r.Notice = m.FromOwner ? senderName + " added you to this group" : "You are in this group";
                r.Show = !control;
                return r;
            }
            if (g.Left)
            {
                // Once the owner has taken us out, or deleted it, only the owner can bring it back.
                if (!g.Closed || g.Mine || !m.FromOwner || !g.IsOwner(senderUid, senderName)) return r;
                g.Left = false;
            }
            if (g.Mine)
            {
                // Only we change who is in it, and somebody we took out can't write to it any more.
                r.Show = !control && g.Members.Any(x => x.Is(senderUid, senderName));
                return r;
            }
            if (m.FromOwner && (!g.HasOwner || g.IsOwner(senderUid, senderName)))
            {
                var before = g.Members.Select(x => x.Name.Length > 0 ? x.Name : x.Uid).ToList(); string oldName = g.Name; bool wasClosed = g.Closed;
                g.Closed = false; g.UidsFor = myUid;
                Take(g, m, senderUid, senderName);
                Save();
                if (wasClosed) r.Notice = senderName + " added you to this group again";
                else
                {
                    var after = g.Members.Select(x => x.Name.Length > 0 ? x.Name : x.Uid).ToList();
                    var parts = new List<string>();
                    if (oldName != g.Name) parts.Add("renamed the group to " + g.Name);
                    var added = after.Except(before).ToList(); var gone = before.Except(after).ToList();
                    if (added.Count > 0) parts.Add("added " + Names(added));
                    if (gone.Count > 0) parts.Add("removed " + Names(gone));
                    if (parts.Count > 0) r.Notice = senderName + " " + string.Join(", ", parts);
                }
            }
            else if (!g.HasOwner && !m.FromOwner)
            {
                // The owner hasn't been heard yet: put the members' lists together.
                foreach (var x in m.Members.Where(x => g.Members.Count < GroupMessage.MaxMembers && !g.Members.Any(o => o.Uid == x.Uid)).ToList())
                {
                    g.Members.Add(x);
                    if (g.Parent == GroupMessage.Root) g.Hierarchy = null;   // written from the list from now on
                }
                Save();
            }
            r.Show = !control && !g.Closed;
            return r;
        }

        static string Names(List<string> l) => string.Join(", ", l.Take(4)) + (l.Count > 4 ? $" and {l.Count - 4} more" : "");

        static void Take(ChatGroup g, GroupMessage m, string senderUid, string senderName)
        {
            g.Name = m.Name; g.Parent = m.Parent; g.Members = m.Members; g.Hierarchy = m.Hierarchy;
            if (m.FromOwner) { g.OwnerUid = GroupMessage.Clean(senderUid, GroupMessage.MaxUid); g.OwnerName = GroupMessage.Clean(senderName, GroupMessage.MaxName); }
            if (!string.IsNullOrEmpty(senderUid) && !g.Members.Any(x => x.Is(senderUid, senderName))) g.Members.Add(new GroupMember(senderUid, senderName));
        }

        /// <summary>Makes room: the oldest group we are no longer in goes first. False when all are in use.</summary>
        bool DropOldest()
        {
            var old = _groups.FirstOrDefault(g => !g.Active);
            return old != null && _groups.Remove(old);
        }

        // ---------- chatgroups.xml ----------

        public void Load(string file)
        {
            _file = file;
            _groups.Clear();
            if (!File.Exists(file)) return;
            try
            {
                foreach (var e in XElement.Load(file).Elements("chatgroup").Take(MaxGroups))
                {
                    string A(string n) => (string)e.Attribute(n) ?? "";
                    var g = new ChatGroup
                    {
                        Id = A("id"), Name = A("name"), Parent = A("parent").Length > 0 ? A("parent") : GroupMessage.Root, OwnerUid = A("ownerUid"), OwnerName = A("owner"),
                        Mine = A("mine") == "true", Left = A("left") == "true", Closed = A("closed") == "true",
                        Hierarchy = e.Element("hierarchy")?.ToString(SaveOptions.DisableFormatting),
                        Members = e.Elements("member").Take(GroupMessage.MaxMembers).Select(x => new GroupMember((string)x.Attribute("uid"), (string)x.Attribute("name"))).ToList(),
                    };
                    if (g.Id.Length > 0 && Find(g.Id) == null) _groups.Add(g);
                }
            }
            catch (Exception ex) { AppLog.Error("chatgroups.xml can't be read; starting without chat groups", ex); _groups.Clear(); try { File.Copy(file, file + ".bad", true); } catch { } }
        }

        public void Save()
        {
            if (_file == null) return;
            try
            {
                var x = new XElement("chatgroups", _groups.Select(g => new XElement("chatgroup",
                    new XAttribute("id", g.Id), new XAttribute("name", g.Name), new XAttribute("parent", g.Parent), new XAttribute("ownerUid", g.OwnerUid), new XAttribute("owner", g.OwnerName),
                    new XAttribute("mine", g.Mine), new XAttribute("left", g.Left), new XAttribute("closed", g.Closed),
                    g.Members.Select(m => new XElement("member", new XAttribute("uid", m.Uid), new XAttribute("name", m.Name))),
                    g.Hierarchy == null ? null : XElement.Parse(g.Hierarchy))));
                Directory.CreateDirectory(Path.GetDirectoryName(_file));
                string tmp = _file + ".tmp";
                File.WriteAllText(tmp, x.ToString(), new UTF8Encoding(false));
                if (File.Exists(_file)) File.Replace(tmp, _file, null); else File.Move(tmp, _file);
            }
            catch (Exception ex) { AppLog.Error("chatgroups.xml can't be saved", ex); }
        }
    }
}
