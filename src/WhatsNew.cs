using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>The changelog built into TABTAK.exe, for the What's new page of a copy that came with a mod.</summary>
    public static class WhatsNew
    {
        public sealed class Section
        {
            public string Version;
            public readonly List<string> Bullets = new List<string>();
        }

        /// <summary>CHANGELOG.md as this EXE was built with it, or empty.</summary>
        public static string Text()
        {
            using (var s = typeof(WhatsNew).Assembly.GetManifestResourceStream("ArmaTakMap.changelog.md"))
            {
                if (s == null) return "";
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        /// <summary>The "## x.y.z (date)" sections in the file's order, each bullet on one line and without markup.</summary>
        public static List<Section> Sections(string text)
        {
            var all = new List<Section>();
            Section now = null; StringBuilder bullet = null;
            void End()
            {
                if (bullet != null) now.Bullets.Add(Plain(bullet.ToString()));
                bullet = null;
            }
            foreach (var raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (raw.StartsWith("#", StringComparison.Ordinal))
                {
                    End();
                    var m = Regex.Match(line, @"^## (\d+(?:\.\d+)+)");
                    now = null;
                    if (m.Success) all.Add(now = new Section { Version = m.Groups[1].Value });
                }
                else if (now == null) continue;
                else if (line.StartsWith("- ", StringComparison.Ordinal)) { End(); bullet = new StringBuilder(line.Substring(2).Trim()); }
                else if (line.Length == 0) End();
                else if (bullet != null) bullet.Append(' ').Append(line);
            }
            End();
            return all;
        }

        static string Plain(string s) => Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1").Replace("**", "").Replace("`", "");

        /// <summary>Number by number: 0.10.0 is newer than 0.9.54.</summary>
        static int Compare(string a, string b)
        {
            var x = (a ?? "").Split('.'); var y = (b ?? "").Split('.');
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int m = 0, n = 0;
                if (i < x.Length) int.TryParse(x[i], out m);
                if (i < y.Length) int.TryParse(y[i], out n);
                if (m != n) return m.CompareTo(n);
            }
            return 0;
        }

        /// <summary>The sections newer than old, up to and including current.</summary>
        public static List<Section> Since(string text, string old, string current) =>
            Sections(text).Where(s => Compare(s.Version, old) > 0 && Compare(s.Version, current) <= 0).ToList();

        /// <summary>What the What's new page shows: everything since the version before, or this version's section only when
        /// that one is not known (null or empty) or nothing lies between.</summary>
        public static List<Section> Page(string text, string before, string current)
        {
            var since = string.IsNullOrEmpty(before) ? new List<Section>() : Since(text, before, current);
            return since.Count > 0 ? since : Sections(text).Where(s => s.Version == current).ToList();
        }
    }
}
