using System;
using System.Collections.Generic;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>The header arrow goes one level up: to a sub-page's parent, or to where a page was opened from.</summary>
    public partial class MainForm
    {
        /// <summary>Where each open page was entered from. Empty for a page opened from the map or the top bar.</summary>
        readonly Dictionary<string, string> _below = new Dictionary<string, string>();
        bool _mapTap;               // the tap being handled is on the map or the top bar, not on the panel
        string _detailsUid;         // the item the details page showed last
        string _backTo;             // the page being gone back to, until it is built
        /// <summary>Where the two long lists of settings were scrolled to when they were left, until the panel closes.</summary>
        readonly Dictionary<string, float> _scrollKept = new Dictionary<string, float>();

        void InitPageBack()
        {
            _map.MouseDown += (s, e) => _mapTap = !Side.Contains(e.Location);
            _map.MouseUp += (s, e) => _mapTap = false;
        }

        /// <summary>A sub-page's parent, or null for a page that can be opened from several places.</summary>
        string ParentOf(string page)
        {
            string After(string prefix) => page.StartsWith(prefix, StringComparison.Ordinal) ? page.Substring(prefix.Length) : null;
            switch (page)
            {
                case "bearings": case "imageryscaling": case "iconpacks": return "set-map";
                case "update": case "modupdate": case "whatsnew": return "set-about";
                case "set-map": case "set-tablet": case "set-about": case "symbols": case "plugins":
                case "usage": return "settings";
                case "mapsadvanced": case "mapsterrains": return "basemap";
                case "harris": case "waverelay": return "radios";
                case "harris-ch": return "harris";
                case "waverelay-mesh": return "waverelay";
                case "nineline-mark": case "nineline-dest": case "nineline-munition": return "nineline";
                case "excheck-templates": return "excheck";
                case "import-choice": return "packages";
                case "bugreport-done": return "bugreport";
                case "group-edit": return _groupDraft != null && CurrentGroup(_groupDraft.Id)?.Active == true ? "group:" + _groupDraft.Id : "chat";
            }
            if (After("conv:") != null) return "chat";
            if (After("group:") is string g) return "conv:" + g;
            if (After("group-end:") is string ge) return "group:" + ge;
            if (After("emergency-confirm:") != null) return "emergency";
            if (After("mapsterrain:") != null) return "mapsterrains";
            if (After("medevac-zmist:") != null) return "medevac";
            if (After("plugin:") != null) return "plugins";
            if (After("excheck-tpl:") != null) return "excheck-templates";
            if (After("excheck-cl:") != null) return "excheck";
            if (After("excheck-task:") is string task) return "excheck-cl:" + task.Split('|')[0];
            if (HarrisStandIn(out _) is Plugins.Plugin p && page.StartsWith("pp:" + p.Id + ":", StringComparison.Ordinal)) return "radios";
            return null;
        }

        string Above(string page) => ParentOf(page) ?? (_below.TryGetValue(page, out var from) ? from : null);

        /// <summary>Called as a page is about to replace the one showing.</summary>
        void NoteFrom(string page)
        {
            if (page == _page) return;
            _backTo = null;
            if (page == "menu") return;
            // The menu leaves out the tools on the top bar, so a tap there with the menu open counts as from the menu.
            if (_page == null || _mapTap && _page != "menu") { _below.Clear(); return; }
            string up = _page;
            for (int i = 0; i < 8 && up != null; i++)
                if ((up = Above(up)) == page) { _backTo = page; return; }   // going back up
            _below[page] = _page;
        }

        /// <summary>
        /// Called as a page is built in place of another. Going back to Settings or Map screen returns to the row
        /// that was left; a page opened afresh starts at the top.
        /// </summary>
        float ScrollFor(string page)
        {
            if (_builtPage == "settings" || _builtPage == "set-map") _scrollKept[_builtPage] = Side.Scroll;
            bool back = _backTo == page;
            _backTo = null;
            return back && _scrollKept.TryGetValue(page, out float kept) ? kept : 0;
        }

        void GoUp()
        {
            if (_page == "menu")
            {
                if (_editToolbar) { _editToolbar = _hideTools = false; ShowPage("menu"); } else ClosePanel();
                return;
            }
            string up = _page == null ? null : Above(_page);
            if (up == "details")
            {
                // The item is no longer selected once its page was left; if it has gone too, go on up.
                if (_store.Snapshot().Any(t => t.Event.Uid == _detailsUid)) _map.SelectedUid = _detailsUid;
                else up = Above(up);
            }
            if (up == null) ClosePanel();
            else if (IsExCheckPage(up)) ExOpen(up);
            else ShowPage(up);
        }
    }
}
