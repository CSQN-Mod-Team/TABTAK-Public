using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>v0.9.51: chat groups. Pick people, name the group and write to all of them; works with ATAK's and WinTAK's groups.</summary>
    public partial class MainForm
    {
        ChatGroup _groupDraft;      // the group being made or changed; its members are the people picked
        string _groupMsg;

        void InitGroups()
        {
            _store.Chat.Me = () => (MyUid, MyName);
            _store.Chat.LoadGroups(Path.Combine(Settings.UserDir, "chatgroups.xml"));
        }

        /// <summary>The people who can be in a group: every friendly contact that gets chat.</summary>
        List<GroupMember> GroupPeople() => _store.Snapshot().Select(t => t.Event)
            .Where(e => IsContact(e) && e.Type.StartsWith("a-f", StringComparison.Ordinal))
            .Select(e => new GroupMember(e.Uid, e.DisplayName)).OrderBy(m => m.Name).ToList();

        /// <summary>The group with its members' uids as they are now (they change with a new mission).</summary>
        ChatGroup CurrentGroup(string id)
        {
            var g = _store.Chat.Group(id);
            if (g != null && g.Active && g.Resolve(MyUid, MyName, GroupPeople())) _store.Chat.PutGroup(g);
            return g;
        }

        string SendGroupChat(string id, string text)
        {
            var g = CurrentGroup(id);
            if (g == null || !g.Active) return "You are no longer in this group.";
            string err = SendGroup(g, text, g.Members, out string msgId);
            if (err == null) _store.Chat.AddOutgoing(id, null, MyName, text, msgId);
            return err;
        }

        string SendGroup(ChatGroup g, string text, List<GroupMember> to, out string msgId)
        {
            var (lat, lon) = MyPos;
            string xml = CotWriter.GroupChat(MyUid, MyName, g, text, to, lat, lon, out msgId);
            return xml == null ? "There is nobody else in this group." : SendOut(xml);
        }

        void NewGroup()
        {
            _groupMsg = null;
            _groupDraft = new ChatGroup { Id = Guid.NewGuid().ToString(), Mine = true };
            ShowPage("group-edit");
        }

        void BuildGroupEditPage()
        {
            var d = _groupDraft;
            if (d == null) { ShowPage("chat"); return; }
            var old = _store.Chat.Group(d.Id);
            Side.Title = old == null ? "New group" : "Change group";
            Side.Heading("Name");
            var field = Side.Add(new FieldItem { Value = d.Name, FreeText = true, MaxLength = 40 });
            field.Changed = () => { d.Name = field.Value; _groupMsg = null; };
            string me = MyUid;
            Side.Heading($"People ({d.Members.Count(m => m.Uid != me)} picked)");
            var people = GroupPeople();
            // Members who aren't on the map now can still be taken out.
            people.AddRange(d.Members.Where(m => m.Uid != me && !people.Any(p => p.Uid == m.Uid)));
            if (people.Count == 0) Side.Text("Nobody to pick yet. Players show up here when their ArmaTAK has player chat on, and so do ATAK, WinTAK and TABTAK users on the TAK Server.");
            foreach (var p in people)
            {
                var who = p; bool on = d.Members.Any(m => m.Uid == p.Uid);
                Side.Button((on ? "● " : "○ ") + p.Name, () =>
                {
                    _groupMsg = null;
                    if (d.Members.RemoveAll(m => m.Uid == who.Uid) == 0) d.Members.Add(new GroupMember(who.Uid, who.Name));
                    ShowPageNow("group-edit");
                }, on, half: true);
            }
            if (people.Count % 2 == 1) Side.Add(new TextItem { Text = "", Color = Color.Gray });
            Side.PinFrom = Side.Items.Count;
            if (_groupMsg != null) Side.Text(_groupMsg, Color.Orange, 13);
            Side.Button(old == null ? "Create group" : "Save", SaveGroup, true, half: true);
            Side.Button("Cancel", () => { _groupDraft = null; _groupMsg = null; ShowPage(old == null ? "chat" : "group:" + d.Id); }, half: true);
            string seen = string.Join("|", people.Select(p => p.Uid + p.Name));
            _refreshPage = () =>
            {
                if (Side.Focused == field) return;
                var now = GroupPeople(); now.AddRange(d.Members.Where(m => m.Uid != me && !now.Any(p => p.Uid == m.Uid)));
                if (string.Join("|", now.Select(p => p.Uid + p.Name)) != seen) ShowPageNow("group-edit");
            };
        }

        void SaveGroup()
        {
            var d = _groupDraft;
            string name = GroupMessage.Clean(d.Name, 40), me = MyUid;
            _groupMsg = name.Length == 0 ? "Give the group a name."
                : name == CotWriter.AllChatRooms || _store.Chat.Groups().Any(x => x.Active && x.Id != d.Id && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) ? "There is already a group with that name."
                : d.Members.Count(m => m.Uid != me) >= GroupMessage.MaxMembers ? $"A group can have {GroupMessage.MaxMembers} people at most."
                : d.Members.All(m => m.Uid == me) ? "Pick at least one person." : null;
            if (_groupMsg != null) { ShowPageNow("group-edit"); return; }
            var old = CurrentGroup(d.Id);
            d.Name = name; d.UidsFor = me; d.OwnerUid = me; d.OwnerName = MyName;
            d.Members.RemoveAll(m => m.Uid == me);
            d.Members.Insert(0, new GroupMember(me, MyName));
            var gone = old?.Members.Where(m => !d.Members.Any(x => x.Uid == m.Uid)).ToList() ?? new List<GroupMember>();
            // Told first who is out, so nobody still in the group writes to them in between.
            string err = gone.Count > 0 ? SendGroup(d, GroupMessage.Kicked, gone, out _) : null;
            if (err == null) err = SendGroup(d, GroupMessage.Updated, d.Members, out _);
            if (err != null) { Notify(err, "Group not saved"); return; }
            _store.Chat.PutGroup(d);
            var added = d.Members.Where(m => m.Uid != me && (old == null || !old.Members.Any(x => x.Uid == m.Uid))).Select(m => m.Name).ToList();
            var parts = new List<string>();
            if (old != null && old.Name != name) parts.Add("renamed the group to " + name);
            if (added.Count > 0) parts.Add("added " + string.Join(", ", added));
            if (gone.Count > 0) parts.Add("removed " + string.Join(", ", gone.Select(m => m.Name)));
            if (parts.Count > 0) _store.Chat.AddNotice(d.Id, "You " + string.Join(", ", parts));
            _groupDraft = null;
            ShowPage("conv:" + d.Id);
        }

        /// <summary>What a group's conversation has above the text box. True when we can't write to it any more.</summary>
        bool AddGroupBar(string conv)
        {
            var g = _store.Chat.Group(conv);
            if (g == null) return false;
            if (g.Active) { Side.Button($"{g.Members.Count} people in this group…", () => ShowPage("group:" + conv)); return false; }
            Side.Text("You are no longer in this group. You can still read the messages.", Color.Gray, 12);
            Side.Button("Remove from the list", () => { _store.Chat.LeaveGroup(conv); ShowPage("chat"); });
            int version = _store.Chat.Version;
            _refreshPage = () => { if (_store.Chat.Version != version) ShowPageNow("conv:" + conv); };
            return true;
        }

        void BuildGroupPage(string id)
        {
            var g = CurrentGroup(id);
            if (g == null || !g.Active) { ShowPage("chat"); return; }
            Side.Title = g.Name;
            Side.Button("Open the chat", () => ShowPage("conv:" + id), true);
            Side.Heading("People");
            var seen = new HashSet<string>(GroupPeople().Select(p => p.Uid)); string me = MyUid;
            foreach (var m in g.Members.OrderBy(m => m.Uid == me ? 0 : 1).ThenBy(m => m.Name))
            {
                bool self = m.Uid == me, here = self || seen.Contains(m.Uid);
                string note = (self ? " (you)" : "") + (g.Mine ? (self ? ", made this group" : "") : g.IsOwner(m.Uid, null) ? ", made this group" : "") + (here ? "" : ", not on the map now");
                Side.Text((m.Name.Length > 0 ? m.Name : m.Uid) + note, here ? Color.Gainsboro : Color.Gray, 14);
            }
            if (g.Mine)
            {
                Side.Button("Change name or people…", () => { _groupMsg = null; _groupDraft = CurrentGroup(id); ShowPage("group-edit"); });
            }
            else
            {
                Side.Button("Leave group…", () => ShowPage("group-end:" + id));
                Side.Text("Only the person who made a group can change its name or its people.", Color.Gray, 12);
            }
            Side.Text("Without a TAK Server, a group message reaches the people whose ArmaTAK has chat groups too. Messages aren't kept for people who are offline.", Color.Gray, 12);
            if (g.Mine) DangerButton("Delete group…", () => ShowPage("group-end:" + id));
            int version = _store.Chat.Version;
            _refreshPage = () => { if (_store.Chat.Version != version) ShowPageNow("group:" + id); };
        }

        void BuildGroupEndPage(string id)
        {
            var g = CurrentGroup(id);
            if (g == null || !g.Active) { ShowPage("chat"); return; }
            Side.Title = g.Mine ? "Delete group" : "Leave group";
            Side.Text(g.Mine ? $"Delete {g.Name} for everyone in it? Its messages go from this TABTAK too."
                             : $"Leave {g.Name}? Its messages go from this TABTAK. The others see that you left; to come back, ask the person who made the group.", Color.Gainsboro, 14);
            var end = Side.Button(g.Mine ? "Delete group" : "Leave group", () =>
            {
                var now = CurrentGroup(id);
                if (now != null && now.Active)
                {
                    string me = MyUid;
                    var others = now.Members.Where(m => m.Uid != me).ToList();
                    if (others.Count > 0)
                    {
                        if (now.Mine) now.Members.RemoveAll(m => m.Uid != me);
                        string err = SendGroup(now, now.Mine ? GroupMessage.Kicked : "left the group", others, out _);
                        if (err != null) { Notify(err, now.Mine ? "Group not deleted" : "You haven't left the group"); return; }
                    }
                }
                _store.Chat.LeaveGroup(id);
                ShowPage("chat");
            }, true, half: true);
            end.Danger = g.Mine;
            Side.Button("Cancel", () => ShowPage("group:" + id), half: true);
        }
    }
}
