using System;
using System.Linq;
using System.Text;
using ArmaTakMap;

/// <summary>Sound on a received chat message: off unless chosen, chosen in Settings, one per burst.</summary>
static partial class Program
{
    static void MessageSoundChecks()
    {
        const string area = "message sound";
        Check(area, "off unless chosen, and an unknown value reads as off", () => new Settings().MessageSound == "off" && MessageSound.Clean("Vibrate") == "vibrate" && MessageSound.Clean("loud") == "off");
        Check(area, "the buzz is a WAV of its own, under a second long", () =>
        {
            var w = MessageSound.BuzzWave();
            return Encoding.ASCII.GetString(w, 0, 4) == "RIFF" && BitConverter.ToInt32(w, 40) == w.Length - 44 && w.Length > 20000 && w.Length < 44100 && w.Skip(44).Any(b => b != 0);
        });

        Send(SelfPort, Ev("SELF-1", "a-f-G-U-C", 39.853, 25.208, "Me")); WaitFor(() => Store.Self != null);
        // To All Chat Rooms, as another TABTAK writes it. Each call of Written is a new message.
        string Written() => CotWriter.GeoChat("SND-1", "Sound 1", CotWriter.AllChatRooms, CotWriter.AllChatRooms, "Radio check", 39.853, 25.208, out _);
        void Message(string xml = null) => Send(TeamPort, xml ?? Written());
        string first = Written();

        if (Page != null) { Call(Form, "ClosePanel"); Pump(100); }
        int before = MessageSound.Played;
        Message(); Pump(2000);
        Check(area, "while off a message makes no sound", () => MessageSound.Played == before);

        Call(Form, "ShowPage", "settings"); Pump(200);
        Tap(PanelButton("Message sound: off").Rect);
        Check(area, "one tap picks the Windows ping, saves it and plays it", () => Cfg.MessageSound == "ping" && Settings.LoadFrom(Cfg.Path).MessageSound == "ping" && MessageSound.LastPlayed == "ping" && MessageSound.Played == before + 1);
        Tap(PanelButton("Message sound: Windows ping").Rect);
        Check(area, "the next tap picks the phone vibrate and plays it", () => Cfg.MessageSound == "vibrate" && MessageSound.LastPlayed == "vibrate" && MessageSound.Played == before + 2);
        Call(Form, "ClosePanel"); Pump(100);

        before = MessageSound.Played;
        Message(first); Message(); Pump(2000);
        Check(area, "two messages at once sound once", () => MessageSound.Played == before + 1 && MessageSound.LastPlayed == "vibrate");
        Message(first); Pump(2000);
        Check(area, "a message received twice does not sound again", () => MessageSound.Played == before + 1);
        Call(Form, "ShowPage", "conv:" + CotWriter.AllChatRooms); Pump(200);
        Message(); WaitFor(() => MessageSound.Played == before + 2);
        Check(area, "it sounds with that chat open too", () => MessageSound.Played == before + 2);

        Call(Form, "ShowPage", "settings"); Pump(200);
        Tap(PanelButton("Message sound: phone vibrate").Rect);
        Check(area, "the third tap turns it off without a sound", () => Cfg.MessageSound == "off" && MessageSound.Played == before + 2);
        Call(Form, "ClosePanel"); Pump(100);
        Store.Chat.MarkRead(CotWriter.AllChatRooms); Map.Toast = null;
    }
}
