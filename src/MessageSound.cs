using System;
using System.Drawing;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;

namespace ArmaTakMap
{
    public partial class MainForm
    {
        /// <summary>Settings: the message sound. A tap moves to the next choice and plays it.</summary>
        void AddMessageSoundSetting()
        {
            Side.Heading("Messages");
            Side.Button("Message sound: " + MessageSound.Label(_settings.MessageSound), () =>
            {
                _settings.MessageSound = MessageSound.Next(_settings.MessageSound); _settings.Save();
                MessageSound.Play(_settings.MessageSound);
                ShowPage("settings");
            }, MessageSound.Clean(_settings.MessageSound) != MessageSound.Off);
            Side.Text("Played when a chat message arrives. Tap to change and hear it.", Color.Gray, 12);
        }
    }

    /// <summary>The sound a received chat message makes: none, the Windows notification sound, or a phone buzzing.</summary>
    public static class MessageSound
    {
        public const string Off = "off", Ping = "ping", Vibrate = "vibrate";

        /// <summary>A burst of messages (a TAK Server handing over several at once) sounds once.</summary>
        static readonly TimeSpan Gap = TimeSpan.FromSeconds(1.5);
        static DateTime _last = DateTime.MinValue;

        /// <summary>How often a sound was started, and which one last (read by the release check).</summary>
        public static int Played { get; private set; }
        public static string LastPlayed { get; private set; }

        /// <summary>A setting as read from settings.ini: anything unknown is off.</summary>
        public static string Clean(string value)
        {
            value = (value ?? "").Trim().ToLowerInvariant();
            return value == Ping || value == Vibrate ? value : Off;
        }

        public static string Label(string value) => value == Ping ? "Windows ping" : value == Vibrate ? "phone vibrate" : "off";

        public static string Next(string value) => Clean(value) == Off ? Ping : Clean(value) == Ping ? Vibrate : Off;

        /// <summary>A message arrived.</summary>
        public static void Received(string sound)
        {
            var now = DateTime.UtcNow;
            if (Clean(sound) == Off || now - _last < Gap) return;
            _last = now;
            Play(sound);
        }

        /// <summary>Plays the sound now (also the preview when it is chosen). Never throws.</summary>
        public static void Play(string sound)
        {
            sound = Clean(sound);
            if (sound == Off) return;
            Played++; LastPlayed = sound;
            try
            {
                if (sound == Ping) PlayPing();
                else PlayBuzz();
            }
            catch (Exception ex) { AppLog.Add("Message sound: " + ex.Message); }
        }

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern bool PlaySound(string name, IntPtr module, uint flags);
        const uint SndAsync = 0x1, SndNoDefault = 0x2, SndAlias = 0x10000;

        /// <summary>The notification sound chosen in Windows' own sound settings.</summary>
        static void PlayPing()
        {
            bool played = false;
            try { played = PlaySound("Notification.Default", IntPtr.Zero, SndAlias | SndAsync | SndNoDefault); }
            catch (Exception) { } // not Windows
            if (!played) SystemSounds.Asterisk.Play();
        }

        static SoundPlayer _buzz;

        static void PlayBuzz()
        {
            if (_buzz == null)
            {
                var player = new SoundPlayer(new MemoryStream(BuzzWave()));
                player.Load();
                _buzz = player;
            }
            _buzz.Play();
        }

        /// <summary>
        /// Two short buzzes as a WAV file, made here so no recording is shipped. A 165 Hz motor hum with overtones,
        /// so small speakers that can't play the low note are still heard.
        /// </summary>
        public static byte[] BuzzWave()
        {
            const int rate = 22050;
            const double buzz = 0.28, pause = 0.14, fade = 0.02;
            int samples = (int)(rate * (buzz * 2 + pause));
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + samples * 2); w.Write(new[] { 'W', 'A', 'V', 'E' });
            w.Write(new[] { 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(samples * 2);
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate, into = t < buzz ? t : t - buzz - pause, v = 0;
                if (into >= 0 && into < buzz)
                {
                    double envelope = Math.Min(1, Math.Min(into, buzz - into) / fade);
                    double rattle = 0.8 + 0.2 * Math.Sin(2 * Math.PI * 27 * into);   // the case rattling on a table
                    double hum = Math.Sin(2 * Math.PI * 165 * into) + 0.6 * Math.Sin(2 * Math.PI * 330 * into) + 0.35 * Math.Sin(2 * Math.PI * 495 * into) + 0.2 * Math.Sin(2 * Math.PI * 825 * into);
                    v = envelope * rattle * hum / 2.15;
                }
                w.Write((short)(v * 26000));
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
