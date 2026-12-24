using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using ArmaTakMap;

/// <summary>Anonymous usage data: what is counted, what is sent, and that nothing is before the user says Yes.</summary>
static class UsageTests
{
    public static void Run(Action<bool, string> check)
    {
        string dir = Path.Combine(Path.GetTempPath(), "tabtak-usage-" + Guid.NewGuid().ToString("N"));
        var t0 = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        try
        {
            check(new Settings().UsageData == "ask", "usage: a new install has not said yes");
            string ini = Path.GetTempFileName();
            File.WriteAllText(ini, "UsageData=perhaps\n"); check(Settings.LoadFrom(ini).UsageData == "ask", "usage: anything but on or off in settings.ini is no answer");
            File.WriteAllText(ini, "UsageData=On\n"); check(Settings.LoadFrom(ini).UsageData == "on", "usage: the answer is read back");
            File.WriteAllText(ini, "SelfPort=4349\n"); check(Settings.LoadFrom(ini).UsageData == "ask", "usage: settings from an older TABTAK have not said yes");
            File.Delete(ini);

            var u = new Usage(dir, "0.9.52");
            u.Count("chat"); u.Drew(10); u.Tick(t0, "altis"); u.Save();
            check(!u.On && !Directory.Exists(dir), "usage: nothing is counted or written before Yes");

            u.Start(t0, crashed: true);
            u.Count("chat"); u.Count("chat"); u.Count("marker"); u.Count("Hawg 1"); u.Count(null);
            for (int i = 1; i <= 4 * 60 * 12; i++) u.Tick(t0.AddMilliseconds(250 * i), i < 1000 ? "Altis" : "Bad Name!", i <= 2400 ? "mission" : i <= 2500 ? "typed" : i <= 2600 ? "tak.example.com" : null);
            u.CountTak("connects"); u.CountTak("connects"); u.CountTak("drop.closed"); u.CountTak("fail.refused"); u.CountTak("silent"); u.CountTak("fail.tak.example.com"); u.CountTak("zeus"); u.CountTak(null);
            u.Tick(t0.AddHours(6), "altis");
            for (int i = 0; i < 95; i++) u.Drew(18); for (int i = 0; i < 10; i++) u.Drew(300);
            string json = u.Today.Json();
            using (var d = JsonDocument.Parse(json))
            {
                var r = d.RootElement;
                check(string.Join(",", r.EnumerateObject().Select(p => p.Name)) == "v,day,version,minutes,starts,crashes,terrains,features,takserver,draw_ms", "usage: the summary has these fields and no other");
                check(r.GetProperty("day").GetString() == "2026-03-01" && r.GetProperty("version").GetString() == "0.9.52" && r.GetProperty("starts").GetInt32() == 1 && r.GetProperty("crashes").GetInt32() == 1, "usage: day, version, starts, crashes");
                check(r.GetProperty("minutes").GetInt32() == 10, "usage: time in steps of five minutes; a PC that slept is not time in TABTAK (" + r.GetProperty("minutes") + ")");
                check(string.Join(",", r.GetProperty("terrains").EnumerateObject().Select(p => p.Name)) == "altis", "usage: a terrain name that could be free text is left out");
                check(r.GetProperty("features").GetRawText() == "{\"chat\":2,\"marker\":1}", "usage: only tools from the list are counted");
                check(r.GetProperty("takserver").GetRawText() == "{\"minutes\":{\"mission\":10,\"typed\":5},\"connects\":2,\"drops\":{\"closed\":1},\"failed\":{\"refused\":1},\"silent\":1}", "usage: the TAK Server link in numbers, without a server or account name (" + r.GetProperty("takserver") + ")");
                check(r.GetProperty("draw_ms").GetRawText() == "{\"typical\":20,\"slow\":500}", "usage: drawing time (" + r.GetProperty("draw_ms") + ")");
            }
            u.Save();
            var again = new Usage(dir, "0.9.52"); again.Start(t0.AddHours(7));
            check(again.Today.Starts == 2 && again.Today.Used["chat"] == 2 && again.Today.Json().Contains("\"typed\":5},\"connects\":2,\"drops\":{\"closed\":1}") && again.Today.Json().Contains("\"typical\":20"), "usage: a second start on the same day adds to it");
            check(Usage.PageFeature("conv:Hawg 1") == "chat" && Usage.PageFeature("group-end:x") == "chat" && Usage.PageFeature("mapsterrain:altis") == "basemap" && Usage.PageFeature("harris-ch") == "harris"
                && Usage.PageFeature("plugin:my secret") == "plugin" && Usage.PageFeature("plugins") == "plugins" && Usage.PageFeature("menu") == null && Usage.PageFeature("something:else") == null && Usage.PageFeature(null) == null, "usage: a page counts as its tool, without the name in it");
            check(new[] { "contacts", "basemap", "goto", "bugreport-done", "nineline-dest", "medevac-zmist:1", "emergency-confirm:x", "packages", "import-choice" }.All(p => Usage.Features.Contains(Usage.PageFeature(p))), "usage: every page's tool is on the list");

            var bad = Usage.Day.Read("day=2026-03-01\nversion=0.9.52\nname=Rob\nfeature.hello=3\nfeature.chat=1\nterrain.my pc=60\nstarts=-4\ndraw.7=2\ntak.host=1\ntak.fail.example=2\ntak.connects=x\n");
            check(bad != null && bad.Json() == "{\"v\":1,\"day\":\"2026-03-01\",\"version\":\"0.9.52\",\"minutes\":5,\"starts\":0,\"crashes\":0,\"terrains\":{},\"features\":{\"chat\":1},\"takserver\":{\"minutes\":{},\"connects\":0,\"drops\":{},\"failed\":{},\"silent\":0},\"draw_ms\":{\"typical\":0,\"slow\":0}}", "usage: a changed file can't add anything to the summary");
            check(Usage.Day.Read("day=2026-03-01\",\"x\":\"\nversion=0.9.52") == null && Usage.Day.Read("day=2026-03-01\nversion=\"") == null && Usage.Day.Read("") == null, "usage: a broken file is not a summary");
            check(Usage.SafeUrl(Usage.DefaultUrl) && Usage.SafeUrl("http://127.0.0.1:5/v1/day") && !Usage.SafeUrl("http://example.com/v1/day") && !Usage.SafeUrl("https://a:b@example.com/") && !Usage.SafeUrl(""), "usage: sent over https only");

            // The day after: the first day is finished, today's is not.
            again.Tick(t0.AddDays(1), "altis"); again.Count("measure"); again.Save();
            check(Directory.GetFiles(dir, "*.txt").Length == 2 && again.Today.Date == "2026-03-02" && again.Today.Starts == 0, "usage: midnight (UTC) starts a new day");
            var utc = t0.AddDays(1);
            using (var s = new Server())
            {
                s.Status = 503;
                check(Usage.SendWaiting(dir, s.Url, utc, () => true, out string e1) == 0 && e1.Contains("503") && Directory.GetFiles(dir, "*.txt").Length == 2, "usage: a server that is down gets it later");
                check(Usage.SendWaiting(dir, s.Url, utc, () => false, out _) == 0 && s.Got.Count == 1, "usage: turned off while sending, nothing more goes out");
                s.Status = 302;
                check(Usage.SendWaiting(dir, s.Url, utc, () => true, out _) == 0 && s.Got.Count == 2 && Directory.GetFiles(dir, "*.txt").Length == 2, "usage: it does not follow the server to another address");
                s.Status = 204; s.Got.Clear();
                check(Usage.SendWaiting(dir, s.Url, utc, () => true, out string e2) == 1 && e2 == null && s.Got.Count == 1, "usage: a finished day is sent once");
                s.Got.TryPeek(out var g);
                check(g.Body.StartsWith("{\"v\":1,\"day\":\"2026-03-01\"") && g.Method == "POST" && g.Path == "/v1/day", "usage: what arrives is the summary");
                check(g.Headers.All(h => new[] { "host", "content-type", "content-length", "user-agent", "connection" }.Contains(h.ToLowerInvariant())) && g.Agent == "TABTAK", "usage: and nothing beside it (" + string.Join(", ", g.Headers) + ")");
                check(Directory.GetFiles(dir, "*.txt").Select(Path.GetFileName).Single() == "2026-03-02_0.9.52.txt", "usage: then it is deleted here, and today stays");
                s.Got.Clear(); s.Status = 400;
                check(Usage.SendWaiting(dir, s.Url, utc.AddDays(1), () => true, out _) == 0 && Directory.GetFiles(dir, "*.txt").Length == 0, "usage: a summary the server refuses is not tried for ever");
                s.Got.Clear(); s.Status = 204;
                File.WriteAllText(Path.Combine(dir, "2026-01-01_0.9.52.txt"), "day=2026-01-01\nversion=0.9.52\nseconds=600\n");
                Usage.SendWaiting(dir, s.Url, utc, () => true, out _);
                check(s.Got.Count == 0 && Directory.GetFiles(dir, "*.txt").Length == 0, "usage: older than 30 days is deleted, not sent");
            }
            again.Count("chat"); again.Save(); again.Stop();
            check(!again.On && !Directory.Exists(dir), "usage: turning it off deletes what was not sent");
            again.Count("chat"); again.Save(); again.Tick(utc, "altis");
            check(!Directory.Exists(dir), "usage: and nothing is counted after that");
        }
        catch (Exception ex) { check(false, "usage: " + ex); }
        finally { Usage.DeleteAll(dir); }
    }

    /// <summary>A stand-in for the receiving server on this PC.</summary>
    class Server : IDisposable
    {
        public class Request { public string Method, Path, Body, Agent; public string[] Headers; }
        public readonly ConcurrentQueue<Request> Got = new ConcurrentQueue<Request>();
        public volatile int Status = 204;
        public readonly string Url;
        readonly HttpListener _l = new HttpListener();
        public Server()
        {
            var p = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); p.Start(); int port = ((IPEndPoint)p.LocalEndpoint).Port; p.Stop();
            _l.Prefixes.Add("http://127.0.0.1:" + port + "/"); _l.Start();
            Url = "http://127.0.0.1:" + port + "/v1/day";
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = _l.GetContext();
                        Got.Enqueue(new Request { Method = c.Request.HttpMethod, Path = c.Request.Url.AbsolutePath, Agent = c.Request.UserAgent, Headers = c.Request.Headers.AllKeys, Body = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd() });
                        c.Response.StatusCode = Status;
                        if (Status == 302) c.Response.RedirectLocation = Url + "?again";
                        c.Response.Close();
                    }
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
        public void Dispose() => _l.Close();
    }
}
