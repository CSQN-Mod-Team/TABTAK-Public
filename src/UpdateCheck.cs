using System;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.37. TABTAK reads a small version file,
    /// latest.json in the root of the TABTAK repository, and says when a newer release is out:
    ///   {"version": "0.9.37", "url": "https://github.com/.../releases", "notes": "What changed"}
    /// A GitHub "latest release" answer (tag_name, html_url, body) is read the same way, so UpdateUrl= can point at
    /// .../releases/latest too (it has no signature, so it counts as unsigned). The check itself downloads nothing else and installs nothing.
    /// v0.9.45: "download" (the release zip), "size" (bytes) and "sha256" let TABTAK install the release when you press
    /// Update now (Updater.cs). Without all three, or with an address that isn't this project's release, only the page is offered.
    /// v0.9.48: "signature" must be there too, made with a key kept off GitHub (UpdateSign.cs). An unsigned or wrongly
    /// signed release is never installed, and the Updates page says so.
    /// The check is https only (http only for this PC, for testing), the answer is capped at 64 KB, and the page it
    /// opens must be https.
    /// </summary>
    public sealed class UpdateInfo
    {
        public string Version = "", Url = "", Notes = "";
        public string Download = "", Sha256 = ""; public long Size;
        public string Signature = "";
        /// <summary>Checked every time it is asked, so nothing can be changed after the check.</summary>
        public bool Signed => UpdateSign.Verify(this, Signature);
        /// <summary>The notes as the Updates page shows them.</summary>
        public string ShortNotes => Notes.Length > 500 ? Notes.Substring(0, 500) + "…" : Notes;
        /// <summary>TABTAK can fetch and check this release itself.</summary>
        public bool CanInstall => HasDownload && Signed;
        public bool HasDownload => Download.Length > 0 && Sha256.Length == 64 && Size > 0 && Size <= UpdateCheck.MaxBytes;
    }

    public static partial class UpdateCheck
    {
        /// <summary>v0.9.51: the repository moved from Roborob1234 to CSQN-Mod-Team. Releases may name either address.</summary>
        public const string Repo = "CSQN-Mod-Team/TABTAK-Public", OldRepo = "Roborob1234/TABTAK-Public";
        public const string DefaultUrl = "https://raw.githubusercontent.com/" + Repo + "/main/latest.json";
        const string OldDefaultUrl = "https://raw.githubusercontent.com/" + OldRepo + "/main/latest.json";
        static readonly string[] ReleaseRoots = { "/" + Repo + "/releases/download/", "/" + OldRepo + "/releases/download/" };
        public const long MaxBytes = 200L * 1024 * 1024;
        public const string DefaultPage = "https://github.com/" + Repo + "/releases";

        /// <summary>Reads a latest.json or a GitHub release answer. Null when it has no usable version.
        /// source is where it came from.</summary>
        public static UpdateInfo Parse(string json, string source = null)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            string ver = Field(json, "version") ?? Field(json, "tag_name");
            if (ver == null) return null;
            ver = ver.Trim().TrimStart('v', 'V');
            if (ParseVersion(ver) == null) return null;
            var u = new UpdateInfo { Version = ver, Url = Field(json, "url") ?? Field(json, "html_url") ?? "", Notes = Field(json, "notes") ?? Field(json, "body") ?? "" };
            if (!SafePage(u.Url)) u.Url = "";
            string down = Field(json, "download") ?? "", sha = Field(json, "sha256") ?? "";
            var size = Regex.Match(json, "\"size\"\\s*:\\s*([0-9]{1,12})\\b");
            if (size.Success && Regex.IsMatch(sha, @"^[0-9a-fA-F]{64}\z") && SafeDownload(down, ver, source))
            {
                u.Download = down; u.Sha256 = sha.ToLowerInvariant();
                u.Size = long.Parse(size.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            u.Signature = Field(json, "signature") ?? "";
            return u;
        }

        /// <summary>A top-level string field of a small JSON object (enough for these two flat shapes).</summary>
        static string Field(string json, string name)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return null;
            try { return Regex.Unescape(m.Groups[1].Value); } catch (ArgumentException) { return m.Groups[1].Value; }
        }

        /// <summary>"0.9.37" -> {0,9,37}; up to four numbers, anything else is null.</summary>
        public static int[] ParseVersion(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            var parts = v.Trim().TrimStart('v', 'V').Split('.');
            if (parts.Length < 1 || parts.Length > 4) return null;
            var n = new int[4];
            for (int i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n[i])) return null;
            return n;
        }

        /// <summary>Below zero when a is older than b, zero when the same, above zero when newer. Unreadable = 0.</summary>
        public static int Compare(string a, string b)
        {
            var x = ParseVersion(a); var y = ParseVersion(b);
            if (x == null || y == null) return 0;
            for (int i = 0; i < 4; i++) if (x[i] != y[i]) return x[i].CompareTo(y[i]);
            return 0;
        }

        public static bool IsNewer(UpdateInfo u, string current) => u != null && Compare(u.Version, current) > 0;

        /// <summary>Only https pages are opened.</summary>
        public static bool SafePage(string url) =>
            Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;

        /// <summary>The check address is https, or http on this PC (tests).</summary>
        public static bool SafeSource(string url) =>
            Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

        /// <summary>settings.ini keeps the address TABTAK had when it was saved: the old default becomes the new one.</summary>
        public static string Moved(string url) => string.Equals(url, OldDefaultUrl, StringComparison.OrdinalIgnoreCase) ? DefaultUrl : url;

        /// <summary>A zip of this project's GitHub release for that version. A test address on this PC is allowed only
        /// when the version file came from this PC too.</summary>
        public static bool SafeDownload(string url, string version, string source)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || !u.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
            if (u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0 && u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                return Array.Exists(ReleaseRoots, r => u.AbsolutePath.StartsWith(r + "v" + version + "/", StringComparison.OrdinalIgnoreCase));
            return u.Scheme == Uri.UriSchemeHttp && u.IsLoopback && Uri.TryCreate(source ?? "", UriKind.Absolute, out var s) && s.Scheme == Uri.UriSchemeHttp && s.IsLoopback;
        }
    }
}
