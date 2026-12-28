using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Xml.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// A video feed riding on a CoT item (v0.9.35):
    /// ATAK's &lt;__video&gt;&lt;ConnectionEntry protocol address port path alias/&gt;&lt;/__video&gt; or the older
    /// &lt;__video url="..."/&gt;. ArmaTAK puts a pilot's TGP stream on their aircraft this way (and UAV feeds).
    /// TABTAK plays it in its own window on the map (v0.9.40, VideoStream and VideoWindow), or opens an external player.
    /// </summary>
    public class VideoFeed
    {
        public string Protocol = "", Address = "", Port = "", Path = "", Alias = "";

        /// <summary>
        /// The stream's read login as it stood in the address (user:password, still percent-encoded), or "". It is for
        /// TABTAK's own decoder and its question to the server only: never shown, logged, copied or given to another
        /// program. Url leaves it out; PlayUrl has it.
        /// </summary>
        public string Login = "";

        /// <summary>Schemes TABTAK will hand to a player. Anything else (file:, a program path ...) is never opened.</summary>
        public static readonly string[] Schemes = { "rtsp", "rtsps", "rtmp", "rtmps", "srt", "udp", "rtp", "http", "https" };

        /// <summary>The stream's address, e.g. rtsp://video.example.org:8554/8d8e30cb.</summary>
        public string Url
        {
            get
            {
                string path = Path ?? "";
                if (path.Length > 0 && !path.StartsWith("/", StringComparison.Ordinal) && !path.StartsWith("?", StringComparison.Ordinal)) path = "/" + path;
                string port = string.IsNullOrEmpty(Port) || Port == "-1" ? "" : ":" + Port;
                return Protocol + "://" + Address + port + path;
            }
        }

        /// <summary>Url with the login, for the decoder's command line. Never for anything a person reads.</summary>
        public string PlayUrl => LoginSafe(Login) ? Protocol + "://" + Login + "@" + Url.Substring(Protocol.Length + 3) : Url;

        /// <summary>Printable ASCII with nothing that could end the quoted command-line argument or the address's host part.</summary>
        static bool LoginSafe(string login)
        {
            if (string.IsNullOrEmpty(login) || login.Length > 200) return false;
            foreach (char c in login)
                if (c <= ' ' || c >= 127 || c == '"' || c == '\'' || c == '<' || c == '>' || c == '\\' || c == '`' || c == '/' || c == '?' || c == '#') return false;
            return true;
        }

        /// <summary>The feed from a &lt;detail&gt;, or null when there is none or it isn't a stream address TABTAK would open.</summary>
        public static VideoFeed FromDetail(XElement det)
        {
            var v = det?.Element("__video");
            if (v == null) return null;
            var ce = v.Element("ConnectionEntry");
            VideoFeed f = null;
            // A read login is only in the url attribute (ConnectionEntry has no place for it), so such a url comes first.
            var withLogin = Parse((string)v.Attribute("url"));
            if (withLogin != null && withLogin.Login.Length > 0 && IsSafe(withLogin))
            {
                f = withLogin;
                f.Alias = ((string)ce?.Attribute("alias") ?? "").Trim();
            }
            else if (ce != null)
            {
                f = new VideoFeed
                {
                    Protocol = ((string)ce.Attribute("protocol") ?? "").Trim().ToLowerInvariant(),
                    Address = ((string)ce.Attribute("address") ?? "").Trim(),
                    Port = ((string)ce.Attribute("port") ?? "").Trim(),
                    Path = ((string)ce.Attribute("path") ?? "").Trim(),
                    Alias = ((string)ce.Attribute("alias") ?? "").Trim(),
                };
                // ATAK writes "raw" for a plain UDP stream.
                if (f.Protocol == "raw") f.Protocol = "udp";
            }
            else
            {
                string url = ((string)v.Attribute("url") ?? "").Trim();
                if (url.Length == 0) return null;
                f = Parse(url);
                if (f == null) return null;
            }
            if (f.Alias.Length > 120) f.Alias = f.Alias.Substring(0, 120);
            return IsSafe(f) ? f : null;
        }

        /// <summary>Splits protocol://[user@]host[:port][/path]. Null when it isn't that shape.</summary>
        public static VideoFeed Parse(string url)
        {
            url = (url ?? "").Trim();
            int sep = url.IndexOf("://", StringComparison.Ordinal);
            if (sep <= 0) return null;
            string protocol = url.Substring(0, sep).ToLowerInvariant();
            string rest = url.Substring(sep + 3);
            int slash = rest.IndexOfAny(new[] { '/', '?' });
            string authority = slash < 0 ? rest : rest.Substring(0, slash);
            string path = slash < 0 ? "" : rest.Substring(slash);
            string login = "";
            int at = authority.LastIndexOf('@');
            if (at >= 0) { login = authority.Substring(0, at); authority = authority.Substring(at + 1); }
            string host = authority, port = "";
            int colon = authority.LastIndexOf(':');
            if (colon > 0 && !authority.EndsWith("]", StringComparison.Ordinal)) { host = authority.Substring(0, colon); port = authority.Substring(colon + 1); }
            return new VideoFeed { Protocol = protocol, Address = host, Port = port, Path = path, Login = LoginSafe(login) ? login : "" };
        }

        /// <summary>
        /// Only network stream addresses: a known scheme, a host name or IP, a numeric port, and a path without spaces,
        /// quotes or control characters (security: the address goes to another program, and comes from the network).
        /// </summary>
        public static bool IsSafe(VideoFeed f)
        {
            if (f == null || Array.IndexOf(Schemes, f.Protocol) < 0) return false;
            if (f.Address.Length == 0 || f.Address.Length > 253) return false;
            foreach (char c in f.Address)
                if (!(char.IsLetterOrDigit(c) && c < 128) && c != '.' && c != '-' && c != '_' && c != ':' && c != '[' && c != ']') return false;
            if (f.Port.Length > 0 && f.Port != "-1" && (!int.TryParse(f.Port, NumberStyles.None, CultureInfo.InvariantCulture, out int p) || p < 1 || p > 65535)) return false;
            if (f.Path.Length > 400) return false;
            foreach (char c in f.Path)
                if (c <= ' ' || c >= 127 || c == '"' || c == '\'' || c == '<' || c == '>' || c == '\\' || c == '`' || c == '^' || c == '|') return false;
            return true;
        }

        /// <summary>ATAK's &lt;__video&gt; for our own PLI (when ArmaTAK gave us one).</summary>
        public string ToDetailXml(string uid, string alias)
        {
            string X(string s) => SecurityElement.Escape(s ?? "");
            return $"<__video><ConnectionEntry protocol=\"{X(Protocol)}\" path=\"{X(Path)}\" address=\"{X(Address)}\" port=\"{X(string.IsNullOrEmpty(Port) ? "-1" : Port)}\" uid=\"{X(uid)}\" alias=\"{X(alias)}\" roverPort=\"-1\" rtspReliable=\"0\" ignoreEmbeddedKLV=\"False\" networkTimeout=\"0\" bufferTime=\"-1\"/></__video>";
        }

        // ---------- the built-in window's decoder (v0.9.40) ----------

        /// <summary>Largest picture the window takes; bigger streams are scaled down by the decoder.</summary>
        public const int MaxWidth = 1280, MaxHeight = 1280, Fps = 25;

        /// <summary>
        /// The ffmpeg the video window runs: the VideoDecoder setting, the one that comes with TABTAK (video\ffmpeg.exe),
        /// then one beside TABTAK.exe or on PATH. Null when there is none. TABTAK's own small build has no SRT.
        /// </summary>
        public static string FindDecoder(string setting, string protocol, string exeDir = null)
        {
            exeDir = exeDir ?? AppDomain.CurrentDomain.BaseDirectory;
            string exe = System.IO.Path.DirectorySeparatorChar == '\\' ? "ffmpeg.exe" : "ffmpeg";
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(setting)) candidates.Add(Environment.ExpandEnvironmentVariables(setting.Trim().Trim('"')));
            if (protocol != "srt") candidates.Add(System.IO.Path.Combine(exeDir, "video", exe));
            candidates.Add(System.IO.Path.Combine(exeDir, exe));
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator))
                // Full paths only: "." or a relative entry would run whatever is in the current folder.
                try { if (dir.Trim().Length > 0 && System.IO.Path.IsPathRooted(dir.Trim())) candidates.Add(System.IO.Path.Combine(dir.Trim(), exe)); } catch { }
            return candidates.FirstOrDefault(c => { try { return File.Exists(c); } catch { return false; } });
        }

        /// <summary>
        /// ffmpeg's arguments: receive with little buffering, scale down to fit, and write each picture to the pipe as a
        /// 32-bit BMP. The whitelist keeps a stream or playlist from making ffmpeg open files on this PC.
        /// </summary>
        public static string DecoderArgs(VideoFeed f)
        {
            if (!IsSafe(f)) throw new ArgumentException("That video address can't be opened.");
            return "-hide_banner -nostdin -nostats -loglevel error -protocol_whitelist rtp,srtp,udp,tcp,tls,http,https,httpproxy,crypto,rtmp,rtmps,srt"
                + " -fflags nobuffer -flags low_delay -probesize 1000000 -analyzeduration 1000000"
                + (f.Protocol == "rtsp" ? " -rtsp_transport tcp" : "")
                + " -i \"" + f.PlayUrl + "\" -an -sn -dn"
                + " -vf \"scale=w='min(iw," + MaxWidth + ")':h='min(ih," + MaxHeight + ")':force_original_aspect_ratio=decrease:force_divisible_by=2,fps=" + Fps + "\""
                + " -c:v bmp -pix_fmt bgra -f image2pipe pipe:1";
        }

        /// <summary>What Explain says for a stream that isn't there (404). Normal, not a fault: a pilot's stream exists only while the pod is in use.</summary>
        public const string NobodySending = "Nobody is sending this stream right now.";

        /// <summary>Why a stream ended or didn't start, in the user's words, from what ffmpeg wrote.</summary>
        public static string Explain(string log, VideoFeed f, bool hadPicture)
        {
            bool Has(string s) => (log ?? "").IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has("401 Unauthorized") || Has("403 Forbidden")) return "The video server wants a login for this stream.";
            if (Has("404 Not Found") || Has("404 (Not Found)")) return NobodySending;
            if (Has("Connection refused")) return "The video server at " + f.Address + " isn't answering.";
            if (Has("Failed to resolve") || Has("Name or service not known") || Has("No such host")) return "Can't find the video server " + f.Address + ".";
            if (Has("timed out")) return "No answer from the video server at " + f.Address + ".";
            if (Has("Protocol not found")) return "TABTAK's decoder can't open " + f.Protocol + " streams.";
            if (Has("Invalid data found") || Has("Decoder not found") || Has("could not find codec")) return "This stream isn't a video TABTAK can show.";
            return hadPicture ? "The stream stopped." : "No picture from " + f.Address + ".";
        }

        /// <summary>
        /// Players looked for, in order: the VideoPlayer setting, VLC, ffplay (beside TABTAK.exe or on PATH).
        /// Null when none is found (then Windows' own handler for the scheme is tried).
        /// </summary>
        public static string FindPlayer(string setting)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(setting)) candidates.Add(Environment.ExpandEnvironmentVariables(setting.Trim().Trim('"')));
            foreach (var env in new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432" })
            {
                string pf = Environment.GetEnvironmentVariable(env);
                if (!string.IsNullOrEmpty(pf)) candidates.Add(System.IO.Path.Combine(pf, "VideoLAN", "VLC", "vlc.exe"));
            }
            candidates.Add(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffplay.exe"));
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator))
            {
                if (dir.Trim().Length == 0) continue;
                try { candidates.Add(System.IO.Path.Combine(dir.Trim(), "vlc.exe")); candidates.Add(System.IO.Path.Combine(dir.Trim(), "ffplay.exe")); } catch { }
            }
            return candidates.FirstOrDefault(c => { try { return File.Exists(c); } catch { return false; } });
        }

        /// <summary>The player's arguments for this stream (quoted; the URL is already checked by IsSafe).</summary>
        public static string PlayerArgs(string player, VideoFeed f, string title)
        {
            string file = (player ?? "").Substring((player ?? "").LastIndexOfAny(new[] { '\\', '/' }) + 1);
            string name = System.IO.Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            string t = new string((title ?? "").Where(c => c >= ' ' && c != '"' && c != '\\').ToArray());
            if (name == "ffplay")
                return (f.Protocol == "rtsp" ? "-rtsp_transport tcp " : "") + "-fflags nobuffer -window_title \"" + t + "\" \"" + f.Url + "\"";
            if (name == "vlc")
                return (f.Protocol == "rtsp" ? "--rtsp-tcp " : "") + "--network-caching=300 --meta-title=\"" + t + "\" \"" + f.Url + "\"";
            return "\"" + f.Url + "\"";
        }

        /// <summary>Opens the stream in an external player. Returns a sentence for the user.</summary>
        public static string Open(VideoFeed f, string playerSetting, string title)
        {
            if (!IsSafe(f)) return "That video address can't be opened.";
            string player = FindPlayer(playerSetting);
            // Another program could put the login on screen (ffplay's console, VLC's media information), so it gets none.
            string note = f.Login.Length > 0 ? " TABTAK doesn't give other players the stream's login." : "";
            try
            {
                if (player != null)
                {
                    Process.Start(new ProcessStartInfo(player, PlayerArgs(player, f, title)) { UseShellExecute = false });
                    return "Opening " + f.Url + " in " + System.IO.Path.GetFileNameWithoutExtension(player) + "." + note;
                }
                Process.Start(new ProcessStartInfo(f.Url) { UseShellExecute = true });
                return "Opening " + f.Url + "." + note;
            }
            catch (Exception ex)
            {
                AppLog.Add("Video: could not open " + AppLog.Name(f.Url) + ": " + ex.Message);
                return "No video player found. Install VLC (videolan.org) or set VideoPlayer= in settings.ini, or copy the address into your player.";
            }
        }
    }
}
