using System;
using System.Collections.Generic;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// Takes what was removed from a Data Sync mission off the map as soon as the server says so. Its "a mission
    /// changed" message (t-x-m-c) names each item, so nobody has to read the mission again for that: the next look
    /// (<see cref="MissionPace"/>) can be most of a minute away, and only makes sure.
    /// </summary>
    public sealed class MissionRemovals
    {
        readonly object _lock = new object();
        /// <summary>Removed since the look now running began: what it reads may be from before that.</summary>
        readonly HashSet<string> _gone = new HashSet<string>();

        static string Key(string mission, string uid) => mission + "\n" + uid;

        /// <summary>The mission a change message is about, and what it says of each item: true = removed.</summary>
        public static (string Mission, Dictionary<string, bool> Items) Read(CotEvent ev)
        {
            var items = new Dictionary<string, bool>();
            var mission = ev.Detail?.Elements().FirstOrDefault(e => e.Name.LocalName == "mission");
            string name = (string)mission?.Attribute("name");
            if (string.IsNullOrEmpty(name)) return (null, items);
            foreach (var change in mission.Descendants().Where(e => e.Name.LocalName == "MissionChange"))
            {
                string Value(string tag) => change.Elements().FirstOrDefault(e => e.Name.LocalName == tag)?.Value.Trim();
                string uid = Value("contentUid"), type = Value("type");
                if (string.IsNullOrEmpty(uid)) continue;
                if (type == "REMOVE_CONTENT") items[uid] = true;
                else if (type == "ADD_CONTENT") items[uid] = false;
            }
            return (name, items);
        }

        /// <summary>A change message was received.</summary>
        public void Changed(CotEvent ev, TrackStore store)
        {
            var (mission, items) = Read(ev);
            if (items.Count == 0) return;
            lock (_lock)
            {
                foreach (var i in items)
                    if (i.Value) _gone.Add(Key(mission, i.Key)); else _gone.Remove(Key(mission, i.Key));
                store.RemoveFromMission(mission, items.Where(i => i.Value).Select(i => i.Key));
            }
        }

        /// <summary>A look at the missions begins: everything it reads is from now on.</summary>
        public void LookStarted() { lock (_lock) _gone.Clear(); }

        /// <summary>Shows what the look read, without what was removed while it ran.</summary>
        public void Apply(string mission, IEnumerable<CotEvent> events, TrackStore store)
        {
            lock (_lock) store.ApplyMission(mission, events.Where(e => !_gone.Contains(Key(mission, e.Uid))).ToList());
        }
    }
}
