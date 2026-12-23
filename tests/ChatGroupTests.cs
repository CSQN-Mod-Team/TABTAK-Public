using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>Chat groups: ATAK's message format in and out, who may change a group, and finding members again in a new mission.</summary>
static class ChatGroupTests
{
    static int _n;

    /// <summary>A group message as ATAK and WinTAK write it.</summary>
    static string Atak(string sender, string name, string text, (string uid, string name)[] members, bool owner = true, string id = "G-1", string room = "Recce", string extra = "", string parent = "UserGroups", string hierarchy = null) =>
        $"<event version=\"2.0\" uid=\"GeoChat.{sender}.{room}.{++_n}\" type=\"b-t-f\" time=\"2026-12-23T06:00:00Z\" start=\"2026-12-23T06:00:00Z\" stale=\"2026-12-24T06:00:00Z\" how=\"h-g-i-g-o\"><point lat=\"1\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail>" +
        $"<__chat parent=\"{parent}\" groupOwner=\"{(owner ? "true" : "false")}\" messageId=\"m{_n}\" chatroom=\"{room}\" id=\"{id}\" senderCallsign=\"{name}\"{extra}><chatgrp {string.Join(" ", members.Select((m, i) => $"uid{i}=\"{m.uid}\""))} id=\"{id}\"/>" +
        (hierarchy ?? $"<hierarchy><group uid=\"UserGroups\" name=\"Groups\"><group uid=\"{id}\" name=\"{room}\">{string.Concat(members.Select(m => $"<contact uid=\"{m.uid}\" name=\"{m.name}\"/>"))}</group></group></hierarchy>") +
        $"</__chat><link uid=\"{sender}\" type=\"a-f-G-U-C\" relation=\"p-p\"/><remarks source=\"BAO.F.ATAK.{sender}\" to=\"{id}\" time=\"2026-12-23T06:00:00Z\">{text}</remarks></detail></event>";

    static ChatLog Log(string uid, string name) => new ChatLog { IsMyUid = u => u == uid, Me = () => (uid, name) };
    static bool In(ChatLog log, string xml) => log.AddIncoming(CotParser.Parse(xml)[0]);

    public static void Run(Action<bool, string> check)
    {
        var all = new[] { ("PH-1", "Hope"), ("ME", "Lee"), ("PH-2", "Kim") };

        // --- A group an ATAK user makes.
        var log = Log("ME", "Lee"); var seen = new List<ChatMessage>(); log.Received += seen.Add;
        In(log, Atak("PH-1", "Hope", "[UPDATED CONTACTS]", all));
        var g = log.Group("G-1");
        check(g != null && g.Active && !g.Mine && g.Name == "Recce" && g.OwnerUid == "PH-1" && g.Members.Select(m => m.Name).SequenceEqual(new[] { "Hope", "Lee", "Kim" }), "groups: ATAK's group is read with its name, owner and members");
        check(seen.Count == 1 && seen[0].Notice && seen[0].Group == "Recce" && seen[0].Text == "Hope added you to this group" && log.Unread == 1, "groups: being added is said once, and [UPDATED CONTACTS] isn't shown as a message");
        check(In(log, Atak("PH-2", "Kim", "At the bridge", all, owner: false)) && log.Messages("G-1").Last().Text == "At the bridge" && log.Title("G-1") == "Recce", "groups: a member's message goes into the group's conversation");
        check(log.Conversations().Any(c => c.id == "G-1" && c.unread == 2), "groups: unread messages are counted on the group");

        // --- Only the owner changes it.
        In(log, Atak("PH-2", "Kim", "hi", new[] { ("PH-2", "Kim"), ("X", "Stranger") }, owner: true, room: "Hijack"));
        check(log.Group("G-1").Name == "Recce" && log.Group("G-1").Members.Count == 3, "groups: someone else who claims to be the owner can't change it");
        In(log, Atak("PH-2", "Kim", "hi", new[] { ("PH-2", "Kim"), ("X", "Stranger") }, owner: false));
        check(log.Group("G-1").Members.Count == 3, "groups: a member's list doesn't replace the owner's");
        In(log, Atak("PH-2", "Kim", "[KICKED FROM GROUP]", new[] { ("PH-2", "Kim") }, owner: true));
        check(log.Group("G-1").Active, "groups: a member can't take anyone out");
        In(log, Atak("PH-1", "Hope", "[UPDATED CONTACTS]", new[] { ("PH-1", "Hope"), ("ME", "Lee"), ("PH-3", "Ray") }, room: "Recce 2"));
        check(log.Group("G-1").Name == "Recce 2" && log.Messages("G-1").Last().Text == "Hope renamed the group to Recce 2, added Ray, removed Kim", "groups: the owner's change is taken over and said in words");

        // --- Our message to that group goes back in ATAK's format, to its members only.
        g = log.Group("G-1");
        string xml = CotWriter.GroupChat("ME", "Lee", g, "Copy <all>", g.Members, 1, 2, out string id);
        var ev = CotParser.Parse(xml)[0]; var chat = ev.Detail.Element("__chat");
        check((string)chat.Attribute("parent") == "UserGroups" && (string)chat.Attribute("groupOwner") == "false" && (string)chat.Attribute("id") == "G-1" && (string)chat.Attribute("chatroom") == "Recce 2" && ev.MessageId == id && ev.Remarks == "Copy <all>", "groups: our message carries the group's id, name and parent, and says we aren't the owner");
        check((string)chat.Element("chatgrp").Attribute("uid0") == "ME" && (string)chat.Element("chatgrp").Attribute("uid2") == "PH-3" && chat.Element("hierarchy").Descendants("contact").Count() == 3, "groups: sender first in chatgrp, everyone in the hierarchy");
        check(ev.Detail.Element("marti").Elements("dest").Select(d => (string)d.Attribute("callsign")).SequenceEqual(new[] { "Hope", "Ray" }), "groups: one dest for each other member, none for us");
        check(CotWriter.GroupChat("ME", "Lee", g, "x", g.Members.Where(m => m.Uid == "ME"), 1, 2, out _) == null, "groups: with nobody else in it nothing is sent (without a dest a server tells everyone)");

        // --- Taken out, late messages, added again.
        In(log, Atak("PH-1", "Hope", "[KICKED FROM GROUP]", new[] { ("PH-1", "Hope"), ("PH-3", "Ray") }, room: "Recce 2"));
        check(log.Group("G-1").Closed && log.Messages("G-1").Last().Text == "Hope took you out of this group" && !In(log, Atak("PH-3", "Ray", "still there?", all, owner: false)), "groups: taken out: it is closed, and later messages are ignored");
        log.LeaveGroup("G-1"); In(log, Atak("PH-3", "Ray", "late", all, owner: false));
        check(log.Group("G-1").Left && log.Messages("G-1").Count == 0 && log.Conversations().Count == 1, "groups: taken off the list, a late message doesn't bring it back");
        In(log, Atak("PH-1", "Hope", "[UPDATED CONTACTS]", all));
        check(log.Group("G-1").Active && log.Messages("G-1").Last().Text == "Hope added you to this group again", "groups: the owner can add us again");
        log.LeaveGroup("G-1"); In(log, Atak("PH-1", "Hope", "hello", all));
        check(!log.Group("G-1").Active && log.Messages("G-1").Count == 0, "groups: after leaving, even the owner's messages stay away");
        In(log, Atak("PH-1", "Hope", "[KICKED FROM GROUP]", new[] { ("PH-1", "Hope") })); In(log, Atak("PH-1", "Hope", "[UPDATED CONTACTS]", all));
        check(log.Group("G-1").Active, "groups: after leaving, the owner can take us out and add us again");

        // --- A group made here.
        var hq = Log("HQ", "Boss"); var lee = Log("ME", "Lee");
        var mine = new ChatGroup { Id = "G-9", Name = "Alpha & Bravo", Mine = true, UidsFor = "HQ", Members = { new GroupMember("HQ", "Boss"), new GroupMember("ME", "Lee"), new GroupMember("PH-2", "Kim") } };
        hq.PutGroup(mine);
        string made = CotWriter.GroupChat("HQ", "Boss", mine, GroupMessage.Updated, mine.Members, 1, 2, out _);
        check(made.Contains("groupOwner=\"true\"") && made.Contains("name=\"Alpha &amp; Bravo\""), "groups: our own group goes out as its owner");
        In(lee, made);
        check(lee.Group("G-9")?.OwnerUid == "HQ" && lee.Group("G-9").Members.Count == 3 && lee.Group("G-9").Name == "Alpha & Bravo", "groups: another TABTAK reads it");
        var lg = lee.Group("G-9");
        check(In(hq, CotWriter.GroupChat("ME", "Lee", lg, "Ready", lg.Members, 1, 2, out _)) && hq.Messages("G-9").Single().Text == "Ready", "groups: and its answer comes back into the group");
        In(hq, Atak("PH-9", "Eve", "let me in", new[] { ("PH-9", "Eve"), ("HQ", "Boss") }, owner: true, id: "G-9", room: "Alpha"));
        check(hq.Messages("G-9").Count == 1 && hq.Group("G-9").Members.Count == 3 && hq.Group("G-9").Name == "Alpha & Bravo", "groups: nobody else changes our group or writes to it from outside");
        var small = mine.Copy(); small.Members.RemoveAll(m => m.Uid == "ME");
        In(lee, CotWriter.GroupChat("HQ", "Boss", small, GroupMessage.Kicked, new[] { new GroupMember("ME", "Lee") }, 1, 2, out _));
        check(lee.Group("G-9").Closed, "groups: taking somebody out reaches them");

        // --- Rooms and direct messages are not groups.
        check(GroupMessage.Read(CotParser.Parse(Atak("PH-1", "Hope", "x", new[] { ("PH-1", "Hope"), ("Cyan", "") }, id: "Cyan", room: "Cyan", parent: "TeamGroups"))[0].Detail) == null, "groups: a team room isn't a group");
        check(GroupMessage.Read(CotParser.Parse(CotWriter.GeoChat("ME", "Lee", "PH-1", "Hope", "x", 1, 2, out _))[0].Detail) == null, "groups: a direct message isn't a group");

        // --- A group inside a group: everybody around it gets its messages too.
        const string tree = "<hierarchy><group uid=\"UserGroups\" name=\"Groups\"><group uid=\"TOP\" name=\"Company\"><contact uid=\"PH-1\" name=\"Hope\"/><group uid=\"SUB\" name=\"Platoon\"><contact uid=\"ME\" name=\"Lee\"/><group uid=\"DEEP\" name=\"Section\"><contact uid=\"PH-4\" name=\"Max\"/></group></group></group></group></hierarchy>";
        var nested = Log("ME", "Lee");
        In(nested, Atak("PH-1", "Hope", "move", new[] { ("PH-1", "Hope"), ("ME", "Lee") }, id: "SUB", room: "Platoon", parent: "TOP", hierarchy: tree));
        var sub = nested.Group("SUB");
        check(sub.Members.Select(m => m.Name).OrderBy(n => n).SequenceEqual(new[] { "Hope", "Lee", "Max" }), "groups: a sub-group's members include those below it and around it");
        string back = CotWriter.GroupChat("ME", "Lee", sub, "ok", sub.Members, 1, 2, out _);
        check(back.Contains("parent=\"TOP\"") && back.Contains("name=\"Company\"") && back.Contains("name=\"Section\""), "groups: a sub-group's place among the groups goes back unchanged");
        In(nested, Atak("PH-1", "Hope", "Deleted group: Platoon", new[] { ("PH-1", "Hope") }, id: "TOP", room: "Company", extra: " deleteChild=\"SUB\""));
        check(nested.Group("SUB").Closed, "groups: a deleted sub-group is closed");

        // --- Nothing hostile gets through.
        string deep = string.Concat(Enumerable.Repeat("<group uid=\"d\" name=\"d\">", 40)) + string.Concat(Enumerable.Repeat("</group>", 40));
        string many = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<contact uid=\"c{i}\" name=\"n{i}\" evil=\"1\"/>"));
        var big = GroupMessage.Read(CotParser.Parse(Atak("PH-1", "Hope", "x", all, id: "BIG", hierarchy: $"<hierarchy><group uid=\"UserGroups\" name=\"Groups\"><group uid=\"BIG\" name=\"{new string('n', 5000)}\">{many}<script/>{deep}</group></group></hierarchy>"))[0].Detail);
        check(big.Members.Count <= GroupMessage.MaxMembers && !big.Hierarchy.Contains("evil") && !big.Hierarchy.Contains("script") && big.Hierarchy.Length < 20000, "groups: a huge list is cut, and only uids and names are kept");
        var flood = Log("ME", "Lee");
        for (int i = 0; i < 300; i++) In(flood, Atak("PH-1", "Hope", "x", all, id: "F" + i, room: "Flood " + i));
        check(flood.Groups().Count == ChatGroups.MaxGroups, "groups: a flood of groups stops at the limit");

        // --- Saved without messages.
        string file = Path.Combine(Path.GetTempPath(), "tabtak-groups-" + Guid.NewGuid().ToString("N"), "chatgroups.xml");
        var s1 = Log("ME", "Lee"); s1.LoadGroups(file); In(s1, Atak("PH-1", "Hope", "secret words", all)); s1.PutGroup(mine);
        In(s1, Atak("PH-1", "Hope", "move", new[] { ("PH-1", "Hope"), ("ME", "Lee") }, id: "SUB", room: "Platoon", parent: "TOP", hierarchy: tree));
        var s2 = Log("ME", "Lee"); s2.LoadGroups(file);
        check(s2.Groups().Select(x => x.Name).SequenceEqual(new[] { "Recce", "Alpha & Bravo", "Platoon" }) && s2.Group("G-9").Mine && s2.Group("SUB").HierarchyXml() == s1.Group("SUB").HierarchyXml() && !File.ReadAllText(file).Contains("secret"), "groups: kept for next time, without any message");
        check(s2.Conversations().Any(c => c.id == "G-1" && c.last == null), "groups: a saved group is on the Chat page before anyone writes");
        File.WriteAllText(file, "<chatgroups><chatgroup"); var s3 = Log("ME", "Lee"); s3.LoadGroups(file);
        check(s3.Groups().Count == 0 && File.Exists(file + ".bad"), "groups: a damaged file is put aside");
        Directory.Delete(Path.GetDirectoryName(file), true);

        // --- A new mission gives people new uids, and an old uid can be somebody else's.
        var r = s2.Group("G-1");
        var now = new[] { new GroupMember("PH-1", "Zed"), new GroupMember("N-5", "Hope"), new GroupMember("ME2", "Lee") };
        check(r.Resolve("ME2", "Lee", now) && r.Members[0].Uid == "N-5" && r.OwnerUid == "N-5" && r.Members[1].Uid == "ME2" && r.HierarchyXml().Contains("N-5") && !r.HierarchyXml().Contains("PH-1"), "groups: members are found again by callsign");
        check(r.Members[2].Uid == "PH-2", "groups: a member who isn't there keeps their place");
        r.Resolve("ME2", "Lee", now.Concat(new[] { new GroupMember("PH-2", "Other") }));
        check(r.Members[2].Uid.StartsWith("offline-"), "groups: a uid that is now somebody else's isn't written to");
        r.Resolve("ME2", "Lee", now.Concat(new[] { new GroupMember("N-7", "Kim"), new GroupMember("N-8", "Kim") }));
        check(r.Members[2].Uid.StartsWith("offline-"), "groups: with two people of that name neither is taken");
        r.Resolve("ME2", "Lee", now.Concat(new[] { new GroupMember("N-7", "Kim") }));
        check(r.Members[2].Uid == "N-7", "groups: and they are found when they come back");
        r.Resolve("ME2", "Lee", new[] { new GroupMember("N-5", "Hope 2"), new GroupMember("N-7", "Kim") });
        check(r.Members[0].Uid == "N-5", "groups: somebody who changes their callsign in the same mission stays in");

        // --- As ArmaTAK passes it on without a TAK Server (output of its MessageCot).
        var viaArma = Log("kim-uid", "Kim [2]");
        In(viaArma, @"<event version=""2.0"" uid=""GeoChat.lee-uid.Recce,_north.m-77"" type=""b-t-f"" time=""2026-12-23T09:47:50.390Z"" start=""2026-12-23T09:47:50.390Z"" stale=""2026-12-24T09:47:50.390Z"" how=""h-g-i-g-o"" access=""Undefined""><point lat=""37.1"" lon=""-115.2"" hae=""5"" ce=""10.3"" le=""9999999.0""/><detail><__chat parent=""UserGroups"" groupOwner=""true"" messageId=""m-77"" chatroom=""Recce, north"" id=""G-1"" senderCallsign=""Lee""><chatgrp uid0=""lee-uid"" uid1=""kim-uid"" id=""G-1"" /><hierarchy><group uid=""UserGroups"" name=""Groups""><group uid=""G-1"" name=""Recce, north""><contact uid=""lee-uid"" name=""Lee""/><contact uid=""kim-uid"" name=""Kim [2]""/></group></group></hierarchy></__chat><link uid=""lee-uid"" type=""a-f-G-U-C"" relation=""p-p"" /><__serverdestination destinations=""0.0.0.0:0:tcp:lee-uid"" /><remarks source=""ARMATAK.lee-uid"" to=""G-1"" time=""2026-12-23T09:47:50.390Z"">hello [1]</remarks></detail></event>");
        var va = viaArma.Group("G-1");
        check(va != null && va.Name == "Recce, north" && va.IsOwner("lee-uid", "Lee") && va.Members.Select(m => m.Uid).SequenceEqual(new[] { "lee-uid", "kim-uid" }) && viaArma.Messages("G-1").Last().Text == "hello [1]", "groups: a message passed on by ArmaTAK opens the same group");

        // --- Direct messages (faults that group chat needed out of the way).
        string direct = CotWriter.GeoChat("PH-1", "Hope", "ME", "Lee", "psst", 1, 2, out _);
        check(direct.Contains("<marti><dest uid=\"ME\" callsign=\"Lee\"/></marti>") && !CotWriter.GeoChat("PH-1", "Hope", CotWriter.AllChatRooms, null, "hi", 1, 2, out _).Contains("<marti>"), "direct chat: a server is told who it is for; All Chat Rooms goes to everyone");
        var d1 = Log("ME", "Lee"); In(d1, direct);
        check(d1.Messages("PH-1").Count == 1 && d1.Title("PH-1") == "Hope", "direct chat: through a server it is a conversation with the sender, not with ourselves");
        var store = new TrackStore();
        store.Apply(CotParser.Parse("<event version=\"2.0\" uid=\"U-7\" type=\"a-f-G-U-C\" time=\"2026-12-23T06:00:00Z\" start=\"2026-12-23T06:00:00Z\" stale=\"2026-12-23T06:05:00Z\" how=\"m-g\"><point lat=\"1\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail><contact callsign=\"Old\"/></detail></event>")[0], FeedRole.Team);
        store.Chat.AddIncoming(CotParser.Parse(CotWriter.GeoChat("TABTAK-U-7", "Old", "TABTAK-" + Environment.MachineName, "Me", "hi", 1, 2, out _))[0]);
        check(store.Chat.Messages("U-7").Count == 1, "direct chat: an older TABTAK's message belongs to that player's contact");
    }
}
