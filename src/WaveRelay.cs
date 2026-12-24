using System;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// Radios > WaveRelay (v0.9.9): the MPU-5 radio of Cole's Iceman ATAK Enhancements, driven from the tablet.
    /// ArmaTAK keeps the state and applies it to ACRE (Cole's own Wave Relay when it is loaded, ArmaTAK's fork of it
    /// otherwise); this page shows what ArmaTAK reports and sends "wr*" commands back. Nothing changes here until
    /// ArmaTAK answers, so the page always shows what the radio is really doing.
    /// The Wave Relay design (16 talkgroups, TX1-TX4, monitoring with ear and volume, banks, gateway, the mesh) is
    /// Cole's, used with his permission.
    /// On an op with SRS-A3 (radios over SRS instead of ACRE) ArmaTAK sends mode "srs-a3" for SRS-A3's own MPU-5: two
    /// talk keys, TX1 and TX2, and you hear the talkgroups on them. No monitor list, bank or gateway, so those keys go.
    /// The signal between the radios in dB, as a list and as lines on the map, and the named talkgroups are what the
    /// MPU5 operator's manual shows (Neighbor Status, Network Visualization, PTT channels). The layout is ours.
    /// </summary>
    public partial class MainForm
    {
        int _wrTg = 1;          // the talkgroup selected on the grid
        int _wrSlot = 1;        // the TX slot "SET TX" puts it on
        string _wrBankEntry;    // a bank being dialled, until SET BANK
        DateTime _wrMeshAsked;
        bool _wrLines;          // draw the signal between the radios on the map

        /// <summary>Keeps the signal lines on the map up to date, also with the page closed (every 250 ms).</summary>
        void WaveRelayTick()
        {
            var links = _wrLines && WrSrs && Wr.HasRadio && DateTime.UtcNow - Wr.MeshUtc < TimeSpan.FromSeconds(15) && DateTime.UtcNow - Wr.ReceivedUtc < TimeSpan.FromSeconds(30) ? Wr.Links : null;
            if (_map.SignalLinks != links) { _map.SignalLinks = links; _map.Invalidate(); }
            if (!_wrLines || !WrSrs || !Wr.HasRadio) return;
            var note = _radioNote;
            AskWrMesh();
            if (_page != "waverelay-mesh") _radioNote = note;
        }

        /// <summary>ArmaTAK sends the mesh for 30 s after each ask: asks again every 10 s.</summary>
        void AskWrMesh()
        {
            if (DateTime.UtcNow - _wrMeshAsked <= TimeSpan.FromSeconds(10)) return;
            _wrMeshAsked = DateTime.UtcNow;
            SendWr("wrMesh");
        }

        /// <summary>"TG1 Command", or "TG1" when the server gave it no name.</summary>
        string TgName(int tg) => "TG" + tg + (WrSrs && Wr.Name(tg).Length > 0 ? " " + Wr.Name(tg) : "");

        WaveRelayState Wr => _store.WaveRelay;
        bool WrSrs => Wr.Mode == "srs-a3";

        void SendWr(string cmd, string value = "") => SendRadio(cmd, "", value);

        static string Pct(double v) => Math.Round(v * 100).ToString(CultureInfo.InvariantCulture) + " %";

        /// <summary>What the grid writes under a talkgroup: "TX2", "MON L 75%", "EMERG".</summary>
        string WrTags(int tg)
        {
            var parts = new System.Collections.Generic.List<string>();
            int slot = Wr.SlotOf(tg);
            if (slot > 0) parts.Add("TX" + slot);
            var m = Wr.Monitor(tg);
            if (m != null) parts.Add((WrSrs ? "" : "MON ") + (m.Ear == "BOTH" ? "B" : m.Ear) + (m.Volume < 0.995 ? " " + Math.Round(m.Volume * 100) + "%" : ""));
            if (tg == 16 && parts.Count == 0) parts.Add(WrSrs ? "ALL CALL" : "EMERG");
            return parts.Count > 0 ? string.Join(" ", parts) : " ";
        }

        void BuildWaveRelayPage()
        {
            Side.Title = "WaveRelay · MPU-5";
            int version = Wr.Version;
            _refreshPage = () => { if (Wr.Version != version) ShowPageNow("waverelay"); };
            if (!Wr.Received || DateTime.UtcNow - Wr.ReceivedUtc > TimeSpan.FromSeconds(30)) SendWrOnce();

            if (!Wr.Received || Wr.Mode.Length == 0 || !Wr.HasRadio)
            {
                Side.Text(!Wr.Received
                    ? "No MPU-5 data from ArmaTAK yet.\n\nIt needs ArmaTAK with Wave Relay, connected to this tablet, with Addon Options > ArmaTAK > MPU-5 Wave Relay on TABTAK on."
                    : Wr.Mode.Length == 0 ? "The MPU-5 radio isn't loaded. It comes with Cole's Iceman ATAK Enhancements (the ACRE MPU-5 addon)."
                    : "You carry no MPU-5. Take one from the arsenal (" + (WrSrs ? "MPU-5 (SRS-A3)" : "ACRE MPU-5") + "), then it shows here.", Color.Gainsboro, 13);
                Side.Button("Ask ArmaTAK again", () => SendWr("wrGetState"));
                if (_radioNote != null) Side.Text(_radioNote, Color.Orange, 12);
                Side.Button("< Radios", () => ShowPage("radios"));
                return;
            }

            if (WrSrs) { BuildSrsMpu5(); return; }

            // The display: bank, nodes, TX slots, what is on air.
            string Slot(int s) => Wr.Tx[s] > 0 ? $"TX{s + 1} TG{Wr.Tx[s]}" : $"TX{s + 1} --";
            string onAir = Wr.Transmitting && Wr.ActiveSlot > 0 ? $"TX  TG{Wr.ActiveTg} on TX{Wr.ActiveSlot}" : $"TG{Wr.ActiveTg} selected" + (Wr.SlotOf(Wr.ActiveTg) > 0 ? $" (TX{Wr.SlotOf(Wr.ActiveTg)})" : "");
            Side.Add(new KduDisplayItem
            {
                Lines = new[]
                {
                    $"BANK {Wr.Bank}  {Wr.Nodes} NODE{(Wr.Nodes == 1 ? "" : "S")}",
                    $"{Slot(0)}  {Slot(1)}",
                    $"{Slot(2)}  {Slot(3)}",
                    onAir,
                    "GATEWAY " + (Wr.Gateway ? "ON" : "OFF") + (Wr.Mode == "iceman" ? "  ICEMAN WR" : ""),
                },
                Transmitting = Wr.Transmitting,
            });

            // TX slot "SET TX" puts the selected talkgroup on.
            var slots = Side.Add(new KeyGridItem { Columns = 4, KeyHeight = 40 });
            for (int s = 1; s <= 4; s++)
            {
                int slot = s;
                slots.Key("TX" + slot, () => { _wrSlot = slot; ShowPageNow("waverelay"); }, Wr.Tx[slot - 1] > 0 ? "TG" + Wr.Tx[slot - 1] : "–", slot == _wrSlot);
            }

            // The 16 talkgroups.
            var grid = Side.Add(new KeyGridItem { Columns = 4, KeyHeight = 44 });
            for (int tg = 1; tg <= 16; tg++)
            {
                int n = tg;
                var k = grid.Key("TG" + n, () => { _wrTg = n; ShowPageNow("waverelay"); }, WrTags(n), n == _wrTg);
                k.Dim = Wr.SlotOf(n) == 0 && Wr.Monitor(n) == null && n != 16;
            }

            // What the selected talkgroup is doing, and what can change.
            int sel = _wrTg, onSlot = Wr.SlotOf(sel);
            var mon = Wr.Monitor(sel);
            Side.Text($"TG{sel}" + (sel == 16 ? " (emergency all-call, always heard)" : "") + " · "
                      + (onSlot > 0 ? $"on TX{onSlot}" : "on no TX slot") + " · "
                      + (mon != null ? $"monitored, {(mon.Ear == "BOTH" ? "both ears" : mon.Ear == "L" ? "left ear" : "right ear")}, {Pct(mon.Volume)}" : "not monitored"), Color.Gainsboro, 12.5f);
            var keys = Side.Add(new KeyGridItem { Columns = 3, KeyHeight = 40 });
            if (onSlot == _wrSlot) keys.Key($"CLEAR TX{_wrSlot}", () => SendWr("wrSetTx", _wrSlot + ":0"));
            else keys.Key($"SET TX{_wrSlot}", () => SendWr("wrSetTx", _wrSlot + ":" + sel), Wr.Tx[_wrSlot - 1] > 0 ? "replaces TG" + Wr.Tx[_wrSlot - 1] : null);
            keys.Key(mon != null ? "STOP MON" : "MONITOR", () => SendWr("wrMonitor", sel + ":" + (mon != null ? "0" : "1")), null, mon != null);
            keys.Key("GATEWAY", () => SendWr("wrGateway", Wr.Gateway ? "0" : "1"), Wr.Gateway ? "ON" : "OFF", Wr.Gateway);
            foreach (var ear in new[] { "L", "BOTH", "R" })
            {
                string e = ear;
                keys.Key("EAR " + e, () => SendWr("wrEar", sel + ":" + e), null, mon != null && mon.Ear == e);
            }
            double vol = mon?.Volume ?? 1;
            keys.Key("VOL −", () => SendWr("wrVolume", sel + ":" + Math.Max(0.25, vol - 0.25).ToString("0.##", CultureInfo.InvariantCulture)));
            keys.Key("VOLUME", null, mon != null ? Pct(vol) : "not monitored");
            keys.Key("VOL +", () => SendWr("wrVolume", sel + ":" + Math.Min(1, vol + 0.25).ToString("0.##", CultureInfo.InvariantCulture)));

            // Frequency bank: each bank keeps its own TX slots and monitor list.
            double cur = double.TryParse(_wrBankEntry ?? Wr.Bank, NumberStyles.Float, CultureInfo.InvariantCulture, out double b) ? b : 32;
            string Bank(double v) => Math.Max(30, Math.Min(511.5, Math.Round(v, 1))).ToString("0.0", CultureInfo.InvariantCulture);
            var bank = Side.Add(new KeyGridItem { Columns = 4, KeyHeight = 38 });
            foreach (var step in new[] { -1.0, -0.1, 0.1, 1.0 })
            {
                double st = step;
                bank.Key((st > 0 ? "+" : "−") + Math.Abs(st).ToString("0.0", CultureInfo.InvariantCulture), () => { _wrBankEntry = Bank(cur + st); ShowPageNow("waverelay"); });
            }
            if (_wrBankEntry != null && _wrBankEntry != Wr.Bank)
            {
                string entry = _wrBankEntry;
                Side.Button($"Set bank {entry} (now {Wr.Bank})", () => { SendWr("wrBank", entry); _wrBankEntry = null; }, true);
            }
            var others = Wr.Banks.Where(x => x != Wr.Bank).Take(8).ToList();
            if (others.Count > 0)
            {
                var known = Side.Add(new KeyGridItem { Columns = 4, KeyHeight = 34 });
                foreach (var o in others) { string ob = o; known.Key(ob, () => { SendWr("wrBank", ob); _wrBankEntry = null; }, "bank"); }
            }

            if (_radioNote != null) Side.Text(_radioNote, Color.Orange, 12);
            else if (Wr.Error.Length > 0) Side.Text(Wr.Error, Color.Orange, 12);
            Side.Button($"Mesh ({Wr.Nodes} node{(Wr.Nodes == 1 ? "" : "s")} reachable)", () => ShowPage("waverelay-mesh"));
            Side.Text("Talk with your MPU-5 TX1-TX4 keys in Arma (Options > Controls > Configure Addons > ArmaTAK, or Iceman ATAK when Cole's Wave Relay is loaded). " +
                      "Each key talks on its slot's talkgroup; you hear the talkgroups you monitor, and TG16 always.", Color.Gray, 11.5f);
            Side.Text("Wave Relay by Cole (Iceman ATAK Enhancements), used with his permission.", Color.DimGray, 10.5f);
            Side.Button("< Radios", () => ShowPage("radios"));
        }

        /// <summary>SRS-A3's own MPU-5 (mode "srs-a3"): two talk keys, and what is on them is what you hear.</summary>
        void BuildSrsMpu5()
        {
            if (_wrSlot > 2) _wrSlot = 1;
            string Slot(int s) => $"TX{s} " + (Wr.Tx[s - 1] > 0 ? TgName(Wr.Tx[s - 1]) : "OFF");
            var screen = new System.Collections.Generic.List<string> { $"NET {Wr.Bank}  {Wr.Nodes} NODE{(Wr.Nodes == 1 ? "" : "S")}" };
            // A named talkgroup needs a line to itself.
            if (Wr.Name(Wr.Tx[0]).Length + Wr.Name(Wr.Tx[1]).Length > 0) { screen.Add(Slot(1)); screen.Add(Slot(2)); }
            else screen.Add($"{Slot(1)}  {Slot(2)}");
            screen.Add(Wr.Transmitting && Wr.ActiveSlot > 0 ? $"TX  TG{Wr.ActiveTg} on TX{Wr.ActiveSlot}" : Wr.Tx[0] + Wr.Tx[1] > 0 ? "READY" : "OFF");
            Side.Add(new KduDisplayItem
            {
                Lines = screen.ToArray(),
                Transmitting = Wr.Transmitting,
            });

            var slots = Side.Add(new KeyGridItem { Columns = 2, KeyHeight = 40 });
            for (int s = 1; s <= 2; s++)
            {
                int slot = s;
                slots.Key("TX" + slot, () => { _wrSlot = slot; ShowPageNow("waverelay"); }, Wr.Tx[slot - 1] > 0 ? TgName(Wr.Tx[slot - 1]) : "off", slot == _wrSlot);
            }

            // One tap puts the talkgroup on the talk key picked above.
            var grid = Side.Add(new KeyGridItem { Columns = 4, KeyHeight = 44 });
            for (int tg = 1; tg <= 16; tg++)
            {
                int n = tg;
                var k = grid.Key("TG" + n, () => SendWr("wrSetTx", _wrSlot + ":" + n), Wr.SlotOf(n) == 0 && Wr.Name(n).Length > 0 ? Wr.Name(n) : WrTags(n), n == Wr.Tx[_wrSlot - 1]);
                k.Dim = Wr.SlotOf(n) == 0 && n != 16;
            }

            int on = Wr.Tx[_wrSlot - 1];
            var mon = on > 0 ? Wr.Monitor(on) : null;
            Side.Text($"TX{_wrSlot}: " + (on == 0 ? "off" : TgName(on) + (on == 16 ? " (all call: goes to every talkgroup)" : "")
                      + (mon != null ? $", {(mon.Ear == "BOTH" ? "both ears" : mon.Ear == "L" ? "left ear" : "right ear")}, {Pct(mon.Volume)}" : "")), Color.Gainsboro, 12.5f);
            if (on > 0)
            {
                var keys = Side.Add(new KeyGridItem { Columns = 3, KeyHeight = 40 });
                foreach (var ear in new[] { "L", "BOTH", "R" })
                {
                    string e = ear;
                    keys.Key("EAR " + e, () => SendWr("wrEar", on + ":" + e), null, mon != null && mon.Ear == e);
                }
                double vol = mon?.Volume ?? 1;
                keys.Key("VOL −", () => SendWr("wrVolume", on + ":" + Math.Max(0, vol - 0.1).ToString("0.##", CultureInfo.InvariantCulture)));
                keys.Key($"TX{_wrSlot} OFF", () => SendWr("wrSetTx", _wrSlot + ":0"));
                keys.Key("VOL +", () => SendWr("wrVolume", on + ":" + Math.Min(1, vol + 0.1).ToString("0.##", CultureInfo.InvariantCulture)));
            }

            if (_radioNote != null) Side.Text(_radioNote, Color.Orange, 12);
            else if (Wr.Error.Length > 0) Side.Text(Wr.Error, Color.Orange, 12);
            Side.Button($"Mesh ({Wr.Nodes} node{(Wr.Nodes == 1 ? "" : "s")} reachable)", () => ShowPage("waverelay-mesh"));
            SignalLinesButton();
            Side.Text("You hear and talk on the talkgroups on TX1 and TX2. Talk with your SRS-A3 radio keys in Arma. " +
                      "The radio passes others' calls on while either is on.", Color.Gray, 11.5f);
            Side.Button("< Radios", () => ShowPage("radios"));
        }

        void SignalLinesButton() => Side.Button("Signal lines on the map: " + (_wrLines ? "on" : "off"), () =>
        {
            _wrLines = !_wrLines;
            WaveRelayTick();
            ShowPageNow(_page);
        }, _wrLines);

        DateTime _wrAskedState;
        void SendWrOnce()
        {
            if (DateTime.UtcNow - _wrAskedState < TimeSpan.FromSeconds(10)) return;
            _wrAskedState = DateTime.UtcNow;
            SendWr("wrGetState");
        }

        void BuildWaveRelayMeshPage()
        {
            Side.Title = "Wave Relay mesh";
            int version = Wr.Version;
            AskWrMesh();
            _refreshPage = () =>
            {
                if (Wr.Version != version || DateTime.UtcNow - _wrMeshAsked > TimeSpan.FromSeconds(10)) ShowPageNow("waverelay-mesh");
            };
            var nodes = Wr.Mesh;
            if (Wr.MeshUtc == default(DateTime))
            {
                Side.Text("Asking ArmaTAK for the mesh…", Color.Gainsboro, 13);
                if (_radioNote != null) Side.Text(_radioNote, Color.Orange, 12);
                Side.Button("< WaveRelay", () => ShowPage("waverelay"));
                return;
            }
            int reach = nodes.Count(n => n.Reachable && n.Hops > 0);
            int age = (int)Math.Max(0, (DateTime.UtcNow - Wr.MeshUtc).TotalSeconds);
            Side.Text($"{(WrSrs ? "Net" : "Bank")} {Wr.Bank} · {reach} of {Math.Max(0, nodes.Count - 1)} nodes reachable · updated {age} s ago. Tap a node to show it on the map.", Color.Gainsboro, 12.5f);
            // SRS-A3's mesh has no throughput, but the signal of each radio heard directly.
            bool srs = WrSrs;
            var table = Side.Add(srs ? new TableItem { Columns = new[] { "Node", "SNR", "Hops", "Q" }, Weights = new[] { 48f, 18f, 16f, 18f }, Empty = "No nodes yet." }
                                     : new TableItem { Columns = new[] { "Node", "Hops", "Q", "Mbps" }, Weights = new[] { 52f, 14f, 16f, 18f }, Empty = "No nodes." });
            foreach (var n in nodes)
            {
                var node = n;
                string kind = n.Kind == "gsa" ? " (spike)" : n.Kind == "satcom" ? " (SATCOM)" : n.Kind == "aircraft" ? " (air)" : n.Kind == "casualty" ? " (casualty)" : "";
                string name = n.Name + kind + (n.Gateway ? " · GW" : ""), quality = n.Reachable ? n.Quality + "%" : "–";
                string hops = n.Hops == 0 ? "you" : n.Reachable ? n.Hops.ToString(CultureInfo.InvariantCulture) : "–";
                int? db = srs ? Wr.OwnDb(n) : null;
                table.Rows.Add(new TableRow
                {
                    Cells = srs ? new[] { name, db.HasValue ? db + " dB" : "–", hops, quality }
                                : new[] { name, hops, quality, n.Reachable ? n.Mbps.ToString("0.#", CultureInfo.InvariantCulture) : "–" },
                    Color = !n.Reachable ? Color.Gray : n.Quality >= 55 ? Color.FromArgb(80, 220, 120) : Color.Orange,
                    OnClick = () =>
                    {
                        if (node.Lat == 0 && node.Lon == 0) return;
                        _map.FollowSelf = false;
                        _map.CenterOn(node.Lat, node.Lon);
                        _map.Invalidate();
                    },
                });
            }
            Side.Text("Green: good link (quality 55 % or more). Orange: degraded. Grey: out of reach." + (srs ? " Radios left on the ground and the mission's relays count as nodes. SNR is the signal of the radios you hear directly." : " Throughput halves with each relay hop (server setting)."), Color.Gray, 11.5f);
            if (srs)
            {
                SignalLinesButton();
                Side.Text(Wr.Links.Count == 0 && reach > 0
                    ? "No signal figures: the server has radio range off, or its SRS-A3 or your ArmaTAK is older."
                    : "A line joins the radios in direct reach of each other, with the signal in dB. Orange: under 7 dB, near the end of its range.", Color.Gray, 11.5f);
            }
            Side.Button("< WaveRelay", () => ShowPage("waverelay"));
        }
    }
}
