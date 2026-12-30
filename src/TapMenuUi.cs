using System;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>Which actions the tap menu has for an item (the menu itself is drawn by the map, TapMenu.cs).</summary>
    public partial class MainForm
    {
        void InitTapMenu()
        {
            _map.TapActions = TapItemsFor;
            _map.TapMenuWanted = () => _settings.TapOpens != "details";
        }

        TapItems TapItemsFor(CotEvent ev, Func<GeoPoint> at)
        {
            var t = _store.Snapshot().FirstOrDefault(x => x.Event.Uid == ev.Uid);
            if (t == null) return null;
            string uid = ev.Uid, name = ev.DisplayName;
            bool self = uid == _store.SelfUid, mine = t.Package == MinePackage;
            var items = new TapItems();
            void Slot(string id, string glyph, string label, Action run, bool danger = false)
                => items.Ring.Add(new TapSlot { Id = id, Glyph = glyph, Name = label, Run = run, Danger = danger });

            Slot("details", "info", "Details", () => _map.Select(uid));
            var nav = NavItem(ev);
            if (nav != null) Slot("navigate", nav.Value.Label.StartsWith("Stop", StringComparison.Ordinal) ? "navstop" : "navigate", nav.Value.Label, nav.Value.Run);

            bool message = !self && _settings.Chat && IsContact(ev);
            bool nine = !self && ev.NineLine == null && ev.Medevac == null && !ev.IsDrawing && !ev.IsRoute && !ev.IsMeasure
                && (mine || ev.Type.StartsWith("a-h", StringComparison.Ordinal) || ev.IsSpi || ev.Type.StartsWith("b-m-p-s-m", StringComparison.Ordinal));
            Action write = () => { _store.Chat.SetTitle(uid, name); ShowPage("conv:" + uid); };
            Action brief = () => { NewNineLine(Find(uid) ?? ev); ShowPage("nineline"); };
            string action = ev.Video != null ? "video" : message ? "message" : nine ? "nine" : null;
            if (action == "video") { var v = ev.Video; string title = VideoTitle(ev); Slot("action", "video", "Watch video", () => WatchVideo(v, title, uid)); }
            else if (action == "message") Slot("action", "chat", "Message", write);
            else if (action == "nine") Slot("action", "nineline", "9-line", brief);

            if (!self) Slot("measure", "rangebearing", "Measure from here", () => MeasureFrom(at()));
            // Docked and held on yourself, the map could not go there.
            if (!_map.Docked && !ev.NoPosition) Slot("centre", "locate", "Centre on map", () =>
            {
                if (self) { _map.FollowSelf = true; _map.CenterOnSelf(); return; }
                var now = Find(uid) ?? ev;
                _map.FollowSelf = false; _map.CenterOn(now.Lat, now.Lon);
            });
            if (mine)
            {
                var delete = DeleteQuestion(t);
                Slot("delete", "clear", "Delete", () => { delete.Run(); _askItem = uid; }, danger: true);
            }

            // Under More: the long press's list without what the ring has, and what lost its place in the ring.
            foreach (var item in _map.ContextItems(ev))
            {
                if (item.Label == "Details" || item.Label == "Show 9-line" || item.Label == nav?.Label) continue;
                // These two are tools of their own; here they would give every item a More button.
                if (item.Label == "Line of sight to here" || item.Label == "Viewshed from here") continue;
                if (action == "video" && item.Label == "▶ Watch video") continue;
                if (action == "nine" && item.Label == "9-line on this…") continue;
                items.More.Add(item);
            }
            if (message && action != "message") items.More.Add(("Message " + name + "…", write));
            if (nine && action != "nine" && !items.More.Any(x => x.Label == "9-line on this…")) items.More.Add(("9-line on this…", brief));
            return items;
        }

        /// <summary>Starts a pinned range and bearing line at a place: the next tap on the map ends it.</summary>
        void MeasureFrom(GeoPoint from)
        {
            bool fromSelf = _measureFromSelf;
            _measureFromSelf = false;
            StartMeasure("rbline");
            _measureFromSelf = fromSelf;
            _measure.Tap(from.Lat, from.Lon, false, false);
            ShowPage("measure");
        }
    }
}
