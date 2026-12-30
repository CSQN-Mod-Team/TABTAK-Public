using System;

namespace ArmaTakMap
{
    public partial class MainForm
    {
        readonly TakHealth _takHealth = new TakHealth();
        TakHealth.Fault _loggedFault;

        /// <summary>On the 250 ms timer: puts the TAK Server warning up when the link stops working, and takes it down.</summary>
        void TakHealthTick()
        {
            AskCheck();
            var p = _tak.Profile;
            bool on = _settings.TakServer && p != null && !p.IsEmpty;
            bool over = _takHealth.Update(DateTime.UtcNow, on ? p.Key : null, _tak.Connected, _tak.ConnectedAt, _tak.HeardAt, _tak.DataSyncTimeouts);
            if (_takHealth.Current != _loggedFault)
            {
                _loggedFault = _takHealth.Current;
                if (_loggedFault == TakHealth.Fault.Silent || _loggedFault == TakHealth.Fault.NoDataSync) _usage.CountTak("silent");
                if (_loggedFault != TakHealth.Fault.None) AppLog.Warn("TAK Server warning: " + _takHealth.Title + ". " + TakFault.Replace("\n", " "));
            }
            if (over) Toast("The TAK Server is working again.");

            // The TAK Server page says the same, so the warning is not also put over the map while it is open.
            MapPopup want = null;
            if (_takHealth.Warn && _page != "takserver")
                want = new MapPopup
                {
                    Title = _takHealth.Title, Text = TakFault,
                    Buttons = new[]
                    {
                        new PopupButton { Text = "TAK Server page", Run = () => { CloseTakWarning(); ShowPage("takserver"); } },
                        new PopupButton { Text = "Close", Run = CloseTakWarning },
                    },
                };
            want = _exitAsk ?? _notice ?? _ask ?? want ?? UsageQuestion();   // a message waiting for OK comes first, then a question just asked
            if (want?.Title == _map.Popup?.Title && want?.Text == _map.Popup?.Text) return;
            _map.Popup = want;
            _dirty = true;
        }

        void CloseTakWarning() { _takHealth.Dismiss(); _map.Popup = _notice; _dirty = true; }

        /// <summary>What is wrong with the TAK Server link, or "".</summary>
        string TakFault => _takHealth.Describe(_tak.Profile?.Host, _tak.LastError);
    }
}
