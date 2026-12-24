using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ArmaTakMap;

/// <summary>Bug reports leave without the names of people and markers.</summary>
static class ScrubTests
{
    public static void Run(Action<bool, string> check)
    {
        var s = new Scrub("jane.doe", "DESKTOP-JANE");
        s.AddName("TABTAK"); s.AddName("12");
        string a = s.Clean("New on the map: " + AppLog.Name("Hawg 1") + " (uid " + AppLog.Uid("TABTAK-3f2a") + ")"), b = s.Clean("Hawg 1 did not answer, Hawg 12 did; TABTAK 0.9.52, port 12, uid TABTAK-3f2a");
        check(a == "New on the map: (name 3) (uid (TABTAK 1))", "bug report names: marked names and ids become stand-ins (" + a + ")");
        check(b == "(name 3) did not answer, Hawg 12 did; TABTAK 0.9.52, port 12, uid (TABTAK 1)", "bug report names: the same name unmarked gets the same stand-in, and other text stays (" + b + ")");
        check(s.Clean(@"C:\Users\jane.doe\AppData\x.log C:/Users/Other Person/y /home/bob/z") == @"C:\Users\(user)\AppData\x.log C:/Users/(user)/y /home/(user)/z", "bug report names: Windows names in paths");
        check(s.Clean("on desktop-jane as Jane.Doe, steam 76561198000000001") == "on (PC) as (user), steam (Steam id)", "bug report names: the PC, the Windows name and a Steam id");
        check(s.Clean("cut: «Very long na") == "cut: (name 4)", "bug report names: a name cut off at the end of a line");
        check(AppLog.Unmarked(AppLog.Name("A") + AppLog.Uid("B")) == "AB" && AppLog.Name("a»b") == "«a\"b»", "bug report names: a name can't close its own mark");
        check(s.Clean("") == "" && s.Clean((string)null) == null, "bug report names: empty text");

        byte[] L(string t) => Encoding.UTF8.GetBytes(t);
        var r = new BugReport
        {
            Title = "Hawg 1 is gone", What = "I am Jane", Crash = "TABTAK 0.9.51 crashed\r\n\r\nError for Hawg 1\r\n\r\nRecent log:\r\nNew on the map: Viper 2",
            State = new List<string> { "Map: Altis", "On the server as " + AppLog.Name("jane-tak") }, Log = new[] { "Deleted by sender: " + AppLog.Name("Viper 2") },
            LogFiles = new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("tabtak.log", L(AppLog.Header + "\r\nlost " + AppLog.Name("Hawg 1") + "\r\n")),
                new KeyValuePair<string, byte[]>("tabtak.1.log", L("an old log: Viper 2\r\n")),
            },
            SettingsText = "ChatName=Jane\r\nTakUser=jane-tak\r\nTakPassword=pw\r\nImagery=C:\\Users\\jane.doe\\m.xml\r\nChatPort=17013\r\n",
        };
        new Scrub("jane.doe", "DESKTOP-JANE").Clean(r);
        string all = string.Join("\n", r.State.Concat(r.Log).Concat(r.LogFiles.Select(f => Encoding.UTF8.GetString(f.Value))).Concat(new[] { r.SettingsText, r.Crash }));
        check(!new[] { "Hawg", "Viper", "jane", "Jane", "pw" }.Any(all.Contains), "bug report names: none left in what TABTAK adds (" + all.Replace("\r\n", "|").Replace("\n", "|") + ")");
        check(r.LogFiles.Count == 1 && r.LogFiles[0].Key == "tabtak.log", "bug report names: a log from an older TABTAK, with unmarked names, stays out");
        check(r.Crash.Contains("crashed") && r.Crash.Contains("Error for (name") && !r.Crash.Contains("Recent log"), "bug report names: a crash note from an older TABTAK keeps its error only");
        check(r.SettingsText.Contains("ChatPort=17013") && r.SettingsText.Contains("ChatName=(removed)") && r.State[0] == "Map: Altis", "bug report names: the rest stays");
        check(r.Title == "Hawg 1 is gone" && r.What == "I am Jane", "bug report names: what you typed is yours");
    }
}
