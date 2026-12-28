using System;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>Asking before something goes for everyone: a card on the map, and the red delete button.</summary>
    public partial class MainForm
    {
        MapPopup _ask;                  // the question that is up, or waiting behind a message
        string _askPage, _askUid;       // where it was asked; it goes when that page or item does

        void Ask(string title, string text, string yes, Action run)
        {
            MapPopup ask = null;
            ask = new MapPopup { Title = title, Text = text, Question = true, OverPanel = true, Asked = true };
            ask.Buttons = new[]
            {
                new PopupButton { Text = yes, Danger = true, Run = () => { if (_ask != ask) return; DropAsk(); run(); } },
                new PopupButton { Text = "Keep", Run = DropAsk },
            };
            _ask = ask;
            _askPage = _page;
            _askUid = _page == "details" ? _map.SelectedUid : null;
            _map.Popup = _notice ?? ask;
            _dirty = true; _map.Invalidate();
        }

        void DropAsk()
        {
            if (_ask == null) return;
            if (_map.Popup == _ask) _map.Popup = _notice;
            _ask = null;
            _dirty = true; _map.Invalidate();
        }

        void AskCheck()
        {
            if (_ask == null) return;
            if (_page != _askPage || (_askUid != null && (_map.SelectedUid != _askUid || !_store.Snapshot().Any(t => t.Event.Uid == _askUid)))) DropAsk();
        }

        /// <summary>A long name would push the card's buttons off a low window.</summary>
        static string AskName(string name) => name.Length > 28 ? name.Substring(0, 27) + "…" : name;

        /// <summary>Red, and apart from the buttons above it.</summary>
        void DangerButton(string text, Action onClick) => Side.Add(new ButtonItem { Text = text, OnClick = onClick, Danger = true, Above = 12 });

        /// <summary>Delete for everyone, on the details page of something made here.</summary>
        void AddDeleteButton(Track t)
        {
            if (t.Package != MinePackage) return;
            var ev = t.Event;
            string name = AskName(ev.DisplayName);
            if (ev.NineLine != null)
                DangerButton("Delete 9-line from all maps", () => Ask("Delete 9-line " + name + " for everyone?", "The target, its IP and egress point go from every map.", "Delete", () => DeleteNineLine(ev)));
            else if (ev.Medevac != null)
                DangerButton("Delete request from all maps", () => Ask("Delete " + name + " for everyone?", "The request goes from every map.", "Delete", () => DeleteMarker(ev)));
            else
                DangerButton(ev.IsDrawing ? "Delete from all maps" : "Delete from both maps",
                    () => Ask("Delete " + name + " for everyone?", "It goes from this map and the Arma map.", "Delete", () => DeleteMarker(ev)));
        }

        void AskClearContacts() => Ask("Clear contacts?", "Removes every contact and the marks received from others. Your own marks stay.", "Clear",
            () => { _store.Clear(); _map.Select(null); });
    }
}
