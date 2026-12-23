using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using ArmaTakMap;

/// <summary>Chat groups in the real window: make one, write to it, change it, delete it, and one an ATAK user made.</summary>
static partial class Program
{
    static string GroupFrom(string uid, string name, string msgId, string text, bool owner, params string[][] members) =>
        "<?xml version=\"1.0\"?><event version=\"2.0\" uid=\"GeoChat." + uid + ".Recce." + msgId + "\" type=\"b-t-f\" time=\"2026-12-23T06:00:00.000Z\" start=\"2026-12-23T06:00:00.000Z\" stale=\"2026-12-24T06:00:00.000Z\" how=\"h-g-i-g-o\"><point lat=\"39.85\" lon=\"25.2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail>" +
        "<__chat parent=\"UserGroups\" groupOwner=\"" + (owner ? "true" : "false") + "\" messageId=\"" + msgId + "\" chatroom=\"Recce\" id=\"GRP-ATAK\" senderCallsign=\"" + name + "\"><chatgrp " + string.Join(" ", members.Select((m, i) => "uid" + i + "=\"" + m[0] + "\"")) + " id=\"GRP-ATAK\"/>" +
        "<hierarchy><group uid=\"UserGroups\" name=\"Groups\"><group uid=\"GRP-ATAK\" name=\"Recce\">" + string.Concat(members.Select(m => "<contact uid=\"" + m[0] + "\" name=\"" + m[1] + "\"/>")) + "</group></group></hierarchy></__chat>" +
        "<link uid=\"" + uid + "\" type=\"a-f-G-U-C\" relation=\"p-p\"/><remarks source=\"BAO.F.ATAK." + uid + "\" to=\"GRP-ATAK\">" + text + "</remarks></detail></event>";

    static bool PanelSays(string text) => Map.Side.Items.OfType<TextItem>().Any(t => t.Text.Contains(text));
    static bool HasButton(string startsWith) => Map.Side.Items.OfType<ButtonItem>().Any(b => b.Text.StartsWith(startsWith));

    static void GroupChatChecks()
    {
        const string area = "group chat";
        string Player(string uid, string name, double d, string extra = "") => Ev(uid, "a-f-G-U-C-I", 39.855 + d, 25.206, name, "<__group name=\"Cyan\" role=\"Team Member\"/>" + extra);
        string With(string uid, string name, double d) => Player(uid, name, d).Replace("<contact callsign=\"" + name + "\"/>", "<contact callsign=\"" + name + "\" endpoint=\"127.0.0.1:17013:tcp\"/>");
        Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.853, 25.208, "Me")); WaitFor(() => Store.Self != null);
        Send(TeamPort, With("T-A11", "Alpha 1-1", 0)); Send(TeamPort, With("G-B2", "Bravo 2", 0.001));
        Send(TeamPort, Player("G-SRV", "Server TABTAK", 0.002, "<takv platform=\"TABTAK\" device=\"PC\" os=\"Windows\" version=\"0.9.51\"/>"));
        Send(TeamPort, Player("G-AI", "AI Rifleman", 0.003, "<takv platform=\"ARMATAK\" device=\"x\" os=\"Arma 3\" version=\"1\"/>"));
        WaitFor(() => new[] { "T-A11", "G-B2", "G-SRV", "G-AI" }.All(u => Get(u) != null));

        // --- Make one.
        OpenTile("Chat"); Tap(PanelButton("New group").Rect);
        Check(area, "New group lists the people who get chat, a TABTAK on the TAK Server included, but no AI unit",
            () => Page == "group-edit" && HasButton("○ Alpha 1-1") && HasButton("○ Bravo 2") && HasButton("○ Server TABTAK") && !HasButton("○ AI Rifleman"));
        lock (Sent) Sent.Clear();
        Tap(PanelButton("Create group").Rect);
        Check(area, "without a name it asks for one, sends nothing and stays open", () => Page == "group-edit" && PanelSays("Give the group a name.") && !Sent.Any(x => x.Contains("b-t-f")));
        Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("Fires & air");
        Tap(PanelButton("Create group").Rect);
        Check(area, "without people it asks for them", () => Page == "group-edit" && PanelSays("Pick at least one person."));
        Tap(PanelButton("○ Alpha 1-1").Rect); Tap(PanelButton("○ Bravo 2").Rect);
        Check(area, "tapped people are marked and counted, and the name stays", () => HasButton("● Alpha 1-1") && HasButton("● Bravo 2") && Map.Side.Items.OfType<HeadingItem>().Any(h => h.Text.Contains("(2 picked)")) && Map.Side.Items.OfType<FieldItem>().First().Value == "Fires & air");
        CheckPageRender("group-edit");
        if (Directory.Exists(Path.Combine(Out, "guide"))) Shot("group-edit");
        Tap(PanelButton("Create group").Rect); Pump(200);
        string made = LastSent("b-t-f"); Keep("chat-group-new", made); string id = Attr(made, "__chat", "id");
        Check(area, "Create group tells the members, as the owner, in ATAK's format", () => Attr(made, "__chat", "parent") == "UserGroups" && Attr(made, "__chat", "groupOwner") == "true" && Attr(made, "__chat", "chatroom") == "Fires &amp; air"
            && made.Contains("[UPDATED CONTACTS]") && Attr(made, "chatgrp", "uid0") == "SELF-1" && Attr(made, "chatgrp", "uid2") != null
            && made.Contains("<marti><dest uid=\"T-A11\" callsign=\"Alpha 1-1\"/><dest uid=\"G-B2\" callsign=\"Bravo 2\"/></marti>"));
        Check(area, "the group's chat opens and says who is in it", () => Page == "conv:" + id && Map.Side.Title == "Fires & air" && PanelSays("You added Alpha 1-1, Bravo 2") && HasButton("3 people in this group"));

        // --- Write to it, and read an answer.
        lock (Sent) Sent.Clear();
        Tap(Map.Side.Items.OfType<FieldItem>().First().Rect); Type("Guns ready\r"); Pump(300);
        string msg = LastSent("b-t-f"); Keep("chat-group", msg);
        Check(area, "a typed message goes to the group and shows in it", () => Attr(msg, "__chat", "id") == id && msg.Contains(">Guns ready</remarks>") && msg.Contains("callsign=\"Bravo 2\"/></marti>") && PanelSays("Guns ready"));
        Tap(PanelButton("Roger").Rect); Pump(200);
        Check(area, "the quick messages go to the group too", () => (LastSent("b-t-f") ?? "").Contains(">Roger</remarks>") && Attr(LastSent("b-t-f"), "__chat", "id") == id);
        Call(Form, "ClosePanel"); Pump(100); Map.Toast = null;
        string answer = msg.Replace("groupOwner=\"true\"", "groupOwner=\"false\"").Replace("senderCallsign=\"Me\"", "senderCallsign=\"Bravo 2\"").Replace("uid0=\"SELF-1\"", "uid0=\"G-B2\"").Replace(">Guns ready<", ">Splash out<")
            .Replace("link uid=\"SELF-1\"", "link uid=\"G-B2\"").Replace(Attr(msg, "__chat", "messageId"), "grp-answer-1");
        Send(TeamPort, answer);
        Check(area, "an answer is counted unread and the notice names the group", () => WaitFor(() => Map.Toast == "Bravo 2 to Fires & air: Splash out") && Store.Chat.Unread == 1);
        OpenTile("Chat");
        Check(area, "the Chat page lists the group with its size and the last message", () => HasButton("Fires & air   · 3 people   (1 new)") && PanelSays("Bravo 2: Splash out"));
        CheckPageRender("chat-groups");
        if (Directory.Exists(Path.Combine(Out, "guide"))) Shot("chat-groups");
        Tap(PanelButton("Fires & air").Rect);
        CheckPageRender("group-conversation");
        Check(area, "in a small window the text box and quick messages stay in view", () =>
        {
            Form.ClientSize = new Size(800, 560); Pump(300); Repaint();
            var foot = Map.Side.FooterRect; bool ok = Map.Side.Items.OfType<ButtonItem>().All(b => b.Rect.Bottom <= foot.Bottom + 1) && foot.Bottom <= Map.Height + 1 && Map.Side.ScrollArea.Height > 60;
            Form.ClientSize = new Size(1200, 760); Pump(300); Repaint(); return ok;
        });

        // --- Change who is in it.
        Tap(PanelButton("3 people").Rect);
        Check(area, "the people page lists everyone, with us as the maker", () => Page == "group:" + id && PanelSays("Me (you), made this group") && PanelSays("Bravo 2") && HasButton("Change name or people") && HasButton("Delete group"));
        CheckPageRender("group");
        Tap(PanelButton("Change name or people").Rect);
        Tap(PanelButton("● Alpha 1-1").Rect); Tap(PanelButton("○ Server TABTAK").Rect);
        lock (Sent) Sent.Clear();
        Tap(PanelButton("Save").Rect); Pump(300);
        List<string> changes; lock (Sent) changes = Sent.Where(x => x.Contains("b-t-f")).ToList();
        foreach (var c in changes) Keep("chat-group-change", c);
        Check(area, "Save tells the person taken out, and only them, that they are out", () => changes.Count == 2 && changes[0].Contains("[KICKED FROM GROUP]") && changes[0].Contains("<marti><dest uid=\"T-A11\" callsign=\"Alpha 1-1\"/></marti>") && !changes[0].Contains("<contact uid=\"T-A11\""));
        Check(area, "and everyone else the new list", () => changes.Count == 2 && changes[1].Contains("[UPDATED CONTACTS]") && changes[1].Contains("<contact uid=\"G-SRV\" name=\"Server TABTAK\"") && !changes[1].Contains("T-A11"));
        Check(area, "the chat says what changed", () => Page == "conv:" + id && PanelSays("You added Server TABTAK, removed Alpha 1-1"));
        Check(area, "the group is saved for next time, without its messages", () => { string f = File.ReadAllText(Path.Combine(Settings.UserDir, "chatgroups.xml")); return f.Contains("Fires &amp; air") && f.Contains("G-SRV") && !f.Contains("Splash out"); });

        // --- Nobody left on the feed, then delete it.
        Tap(PanelButton("3 people").Rect); Tap(PanelButton("Delete group").Rect);
        Check(area, "Delete group asks first", () => Page == "group-end:" + id && HasButton("Cancel"));
        lock (Sent) Sent.Clear();
        Tap(PanelButton("Delete group").Rect); Pump(300);
        string gone = LastSent("b-t-f"); Keep("chat-group-delete", gone);
        Check(area, "deleting takes everyone out and drops it from the Chat page", () => gone != null && gone.Contains("[KICKED FROM GROUP]") && gone.Contains("callsign=\"Server TABTAK\"/></marti>") && Page == "chat" && !HasButton("Fires & air"));
        Send(TeamPort, answer.Replace("grp-answer-1", "grp-answer-2")); Pump(400);
        Check(area, "a late message doesn't bring it back", () => !HasButton("Fires & air"));

        // --- One an ATAK user made.
        string[] kay = { "ATAK-K", "Kay" }, me = { "SELF-1", "Me" }, al = { "T-A11", "Alpha 1-1" };
        Call(Form, "ClosePanel"); Pump(100); Map.Toast = null;
        Send(TeamPort, GroupFrom("ATAK-K", "Kay", "ak1", "[UPDATED CONTACTS]", true, kay, me, al));
        Check(area, "added by an ATAK user: a notice says so", () => WaitFor(() => Map.Toast == "Recce: Kay added you to this group"));
        OpenTile("Chat"); Tap(PanelButton("Recce").Rect); Tap(PanelButton("3 people").Rect);
        Check(area, "someone else's group can be left, not changed", () => PanelSays("Kay, made this group, not on the map now") && HasButton("Leave group") && !HasButton("Change name") && !HasButton("Delete group"));
        Tap(PanelButton("Leave group").Rect); lock (Sent) Sent.Clear();
        Tap(PanelButton("Leave group").Rect); Pump(300);
        string left = LastSent("b-t-f"); Keep("chat-group-left", left);
        Check(area, "leaving tells the others and takes it off the page", () => left != null && left.Contains(">left the group</remarks>") && Attr(left, "__chat", "groupOwner") == "false" && Page == "chat" && !HasButton("Recce"));
        Send(TeamPort, GroupFrom("ATAK-K", "Kay", "ak2", "[KICKED FROM GROUP]", true, kay, al)); Send(TeamPort, GroupFrom("ATAK-K", "Kay", "ak3", "[UPDATED CONTACTS]", true, kay, me, al));
        Check(area, "taken out and added again, it is back", () => WaitFor(() => HasButton("Recce")));
        Tap(PanelButton("Recce").Rect);
        Send(TeamPort, GroupFrom("ATAK-K", "Kay", "ak4", "[KICKED FROM GROUP]", true, kay, al));
        Check(area, "taken out while reading it: the messages stay, the text box goes", () => WaitFor(() => PanelSays("You are no longer in this group") && !Map.Side.Items.OfType<FieldItem>().Any() && !HasButton("Send")));
        Tap(PanelButton("Remove from the list").Rect);
        Check(area, "and it can be taken off the list", () => Page == "chat" && !HasButton("Recce"));

        Check(area, "a direct message says who it is for, so a TAK Server doesn't give it to everyone", () =>
        {
            Tap(PanelButton("Bravo 2").Rect); lock (Sent) Sent.Clear(); Tap(PanelButton("Roger").Rect); Pump(200);
            string d = LastSent("b-t-f"); return d.Contains("<marti><dest uid=\"G-B2\" callsign=\"Bravo 2\"/></marti>") && Attr(d, "chatgrp", "uid0") == "SELF-1";
        });
        foreach (var u in new[] { "G-B2", "G-SRV", "G-AI" }) Store.Remove(u);
        Map.Toast = null; foreach (var c in Store.Chat.Conversations()) Store.Chat.MarkRead(c.id);
        Call(Form, "ClosePanel"); Pump(100);
    }
}
