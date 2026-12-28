using System;
using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>What a video server says about a stream right now.</summary>
    public enum StreamState { Live, Off, NeedsLogin, NoAnswer, CannotCheck }

    /// <summary>
    /// Asks the server whether a stream is being sent, without playing it: RTSP DESCRIBE, or an HTTP GET of which only
    /// the status line is read. A video feed on an item says where its stream would be, not that somebody is sending:
    /// a pilot's stream exists only while the pod is in use.
    /// </summary>
    public static class VideoProbe
    {
        /// <summary>Longest wait for the connection, and again for each answer.</summary>
        public static int TimeoutMs = 4000;

        /// <summary>RTSP and HTTP servers can be asked. RTMP, SRT, UDP and RTP can't without playing the stream.</summary>
        public static bool CanCheck(string protocol)
            => protocol == "rtsp" || protocol == "rtsps" || protocol == "http" || protocol == "https";

        /// <summary>Blocks for up to a few seconds: call it off the window's thread. Never throws.</summary>
        public static StreamState Check(VideoFeed f)
        {
            if (!VideoFeed.IsSafe(f) || !CanCheck(f.Protocol)) return StreamState.CannotCheck;
            bool rtsp = f.Protocol.StartsWith("rtsp", StringComparison.Ordinal), tls = f.Protocol == "rtsps" || f.Protocol == "https";
            int port = f.Protocol == "rtsp" ? 554 : f.Protocol == "rtsps" ? 322 : tls ? 443 : 80;
            if (f.Port.Length > 0 && f.Port != "-1") port = int.Parse(f.Port, CultureInfo.InvariantCulture);
            // The path as it goes on the request line: what follows host[:port] in the address.
            string url = f.Url, rest = url.Substring(f.Protocol.Length + 3);
            int slash = rest.IndexOfAny(new[] { '/', '?' });
            string path = slash < 0 ? "/" : rest.Substring(slash);
            if (path[0] == '?') path = "/" + path;
            // The read login goes in the header, as the player sends it, never in the address.
            string auth = f.Login.Length == 0 ? "" : "Authorization: Basic "
                + Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(f.Login.Contains(":") ? f.Login : f.Login + ":"))) + "\r\n";
            string request = rtsp
                ? "DESCRIBE " + url + " RTSP/1.0\r\nCSeq: 1\r\nUser-Agent: TABTAK\r\nAccept: application/sdp\r\n" + auth + "\r\n"
                : "GET " + path + " HTTP/1.1\r\nHost: " + f.Address + ":" + port + "\r\nUser-Agent: TABTAK\r\nAccept: */*\r\n" + auth + "Connection: close\r\n\r\n";
            try
            {
                using (var client = new TcpClient())
                {
                    var connect = client.ConnectAsync(f.Address.Trim('[', ']'), port);
                    if (!connect.Wait(TimeoutMs)) return StreamState.NoAnswer;
                    client.ReceiveTimeout = client.SendTimeout = TimeoutMs;
                    Stream s = client.GetStream();
                    if (tls)
                    {
                        var ssl = new SslStream(s, false);
                        s = ssl;
                        ssl.AuthenticateAsClient(f.Address.Trim('[', ']'));
                    }
                    using (s)
                    {
                        var bytes = Encoding.ASCII.GetBytes(request);
                        s.Write(bytes, 0, bytes.Length);
                        return FromStatusLine(ReadLine(s));
                    }
                }
            }
            catch { return StreamState.NoAnswer; }
        }

        /// <summary>"RTSP/1.0 200 OK": 200 is being sent, 404 is not, 401 and 403 want a login.</summary>
        public static StreamState FromStatusLine(string line)
        {
            var parts = (line ?? "").Split(' ');
            if (parts.Length < 2 || !(parts[0].StartsWith("RTSP/", StringComparison.Ordinal) || parts[0].StartsWith("HTTP/", StringComparison.Ordinal)))
                return StreamState.NoAnswer;
            switch (parts[1])
            {
                case "200": return StreamState.Live;
                case "404": return StreamState.Off;
                case "401": case "403": return StreamState.NeedsLogin;
                default: return StreamState.CannotCheck;
            }
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            for (int c; sb.Length < 200 && (c = s.ReadByte()) >= 0 && c != '\n';) if (c != '\r') sb.Append((char)c);
            return sb.ToString();
        }
    }
}
