using System;
using System.Drawing;
using System.Threading;

namespace ArmaTakMap
{
    /// <summary>v0.9.52: the question, the switch and the page about anonymous usage data (Usage.cs does the counting).</summary>
    public partial class MainForm
    {
        readonly Usage _usage = new Usage(Usage.DefaultDir, Settings.AppVersion);
        volatile bool _usageOn, _usageSending;
        DateTime _usageNext = DateTime.MaxValue, _usedAt;
        string _used;
        /// <summary>What happened on the TAK Server link since the last tick (the link has its own thread).</summary>
        readonly System.Collections.Concurrent.ConcurrentQueue<string> _takHappened = new System.Collections.Concurrent.ConcurrentQueue<string>();

        bool UsageAsk => _settings.UsageData == "ask" && Usage.Url.Length > 0;

        /// <summary>The question, once, the first time a version with this in it runs. It comes back at the next start until
        /// it is answered, and never after that. Yes and No are the same size and colour, and nothing is counted before Yes.</summary>
        MapPopup UsageQuestion()
        {
            if (!UsageAsk || _page == "usage" || _dock.Docked) return null;
            return new MapPopup
            {
                Title = "Share anonymous usage data?", Question = true, OverPanel = true,
                Text = "Once a day TABTAK would send which tools you used, for how long, on which terrain, how well the TAK Server connection worked, how fast the map draws and whether TABTAK crashed. "
                     + "No names, callsigns, positions, chat or server addresses. You can change this in Settings at any time.",
                Buttons = new[]
                {
                    new PopupButton { Text = "Yes", Run = () => AnswerUsage(true) },
                    new PopupButton { Text = "No", Run = () => AnswerUsage(false) },
                    new PopupButton { Text = "What is sent", Run = () => { _map.Popup = null; ShowPage("usage"); } },
                },
            };
        }

        void AnswerUsage(bool on)
        {
            _settings.UsageData = on ? "on" : "off"; _settings.Save();
            AppLog.Info("Anonymous usage data " + _settings.UsageData);
            if (on) StartUsage(false); else { _usageOn = false; _usage.Stop(); }
            if (_map.Popup != null && _map.Popup.Question) _map.Popup = null;
            _dirty = true;
            if (_page == "usage" || _page == "settings") ShowPage(_page);
        }

        void StartUsage(bool crashed)
        {
            if (_settings.UsageData != "on" || Usage.Url.Length == 0) return;
            _usage.Start(DateTime.UtcNow, crashed);
            _usageOn = true;
            _usageNext = DateTime.UtcNow.AddMinutes(1);
        }

        /// <summary>Counts one use. A tool that opens its page is one use, not two.</summary>
        void CountUse(string feature)
        {
            if (feature == null || !_usage.On) return;
            var now = DateTime.UtcNow;
            bool same = feature == _used && Math.Abs((now - _usedAt).TotalSeconds) < 2;
            _used = feature; _usedAt = now;
            if (!same) _usage.Count(feature);
        }

        /// <summary>On the timer: counts the time, and sends finished days a minute after the start and then every hour.</summary>
        void UsageTick()
        {
            if (!_usage.On) { while (_takHappened.TryDequeue(out _)) { } return; }
            var now = DateTime.UtcNow;
            while (_takHappened.TryDequeue(out string what)) _usage.CountTak(what);
            _usage.Tick(now, CurrentWorld, _tak.Connected ? _tak.Profile?.Kind : null);
            if (now < _usageNext || _usageSending) return;
            _usageNext = now.AddHours(1);
            _usageSending = true;
            string url = Usage.Url;
            new Thread(() =>
            {
                try
                {
                    int sent = Usage.SendWaiting(Usage.DefaultDir, url, now, () => _usageOn, out string error);
                    if (sent > 0) AppLog.Info("Anonymous usage data: " + sent + (sent == 1 ? " day sent." : " days sent."));
                    if (error != null) AppLog.Info("Anonymous usage data not sent, trying again later: " + error);
                }
                catch (Exception ex) { AppLog.Info("Anonymous usage data not sent: " + ex.Message); }
                finally { _usageSending = false; }
            }) { IsBackground = true, Name = "usage" }.Start();
        }

        void AddUsageSwitch()
        {
            if (Usage.Url.Length == 0) return;
            Side.Heading("Privacy");
            bool on = _settings.UsageData == "on";
            Side.Button("Share anonymous usage data: " + (on ? "on" : "off"), () => AnswerUsage(!on), on);
            Side.Button("What is sent  ›", () => ShowPage("usage"));
        }

        void BuildUsagePage()
        {
            bool on = _settings.UsageData == "on";
            Side.Title = "Anonymous usage data";
            Side.Text("It shows us which tools are worth working on and where TABTAK is slow. TABTAK works the same with it on or off.", Color.White, 13);
            if (UsageAsk)
            {
                Side.Button("Yes, share it", () => AnswerUsage(true), half: true);
                Side.Button("No", () => AnswerUsage(false), half: true);
            }
            else Side.Button("Share anonymous usage data: " + (on ? "on" : "off"), () => AnswerUsage(!on), on);
            Side.Heading("Sent once a day");
            Side.Text("•  The date and the TABTAK version\n•  How long TABTAK was open and how often it was started\n•  Which tools were used, and how often\n•  The names of the terrains you were on\n•  TAK Server: how long you were connected, whether the account came from the mission, a plugin or was typed in, how often the connection was made, failed or dropped, and the kind of error\n•  How long the map takes to draw\n•  How often TABTAK crashed", Color.Silver, 13);
            Side.Heading("Never sent");
            Side.Text("•  Names, callsigns or accounts\n•  Positions, markers or shapes\n•  Chat or anything else you type\n•  Which server you use, or its address\n•  Log files (they only leave this PC when you use Report a bug)\n•  A number that stands for you or this PC", Color.Silver, 13);
            Side.Heading("Who gets it");
            Side.Text("The makers of TABTAK, on their own server (" + UsageHost + "). Your IP address reaches the server while it sends, as with any website, but the server does not write it down. "
                + "Daily summaries are kept for 12 months and then deleted. As there is no name or number in them, we can't tell which ones were yours. Questions: github.com/" + BugReport.DefaultRepo + ".", Color.Silver, 13);
            Side.Heading("Turning it off");
            Side.Text("Nothing more is counted or sent, and what was not sent yet is deleted at once. A summary that could not be sent for " + Usage.KeepDays + " days is deleted too.", Color.Silver, 13);
            if (_usage.On)
            {
                Side.Heading("Today so far, as it will be sent");
                Side.Text(_usage.Today.Json().Replace(",\"", ", \""), Color.Gray, 12);
            }
            Side.Button("Back to Settings", () => ShowPage("settings"));
        }

        static string UsageHost => Uri.TryCreate(Usage.Url, UriKind.Absolute, out var u) ? u.Host : "";
    }
}
