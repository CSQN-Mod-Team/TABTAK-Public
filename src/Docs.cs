using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>The two documents Settings can open (v0.9.46): the user manual, which is inside TABTAK.exe and is
    /// written out when asked for, and the PDF button guide, which sits beside TABTAK.exe.</summary>
    public static class Docs
    {
        const string ManualResource = "ArmaTakMap.manual.pdf";

        /// <summary>Opens a file in whatever Windows uses for it. The release check swaps this out.</summary>
        public static Action<string> Open = path =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });

        public static string ManualName(string version) => "TABTAK-" + version + "-User-Manual.pdf";

        /// <summary>Writes the manual into folder (if it isn't there already, whole) and returns its path.</summary>
        public static string ExtractManual(string folder, string version)
        {
            using (var s = typeof(Docs).Assembly.GetManifestResourceStream(ManualResource))
            {
                if (s == null) throw new FileNotFoundException("This TABTAK.exe has no manual inside it.");
                string path = Path.Combine(folder, ManualName(version));
                if (File.Exists(path) && new FileInfo(path).Length == s.Length) return path;
                Directory.CreateDirectory(folder);
                string tmp = path + ".tmp";
                using (var o = File.Create(tmp)) s.CopyTo(o);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return path;
            }
        }

        /// <summary>The button guide beside TABTAK.exe: this version's, else the newest one there, else null.</summary>
        public static string FindGuide(string exeFolder, string version)
        {
            try
            {
                string mine = Path.Combine(exeFolder, "TABTAK-" + version + "-Guide.pdf");
                if (File.Exists(mine)) return mine;
                return Directory.GetFiles(exeFolder, "TABTAK-*-Guide.pdf")
                    .Where(f => Regex.IsMatch(Path.GetFileName(f), @"^TABTAK-[0-9.]+-Guide\.pdf\z"))
                    .OrderByDescending(f => GuideVersion(f)).FirstOrDefault();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static Version GuideVersion(string file)
        {
            var m = Regex.Match(Path.GetFileName(file), @"^TABTAK-([0-9]+(\.[0-9]+){1,3})-Guide\.pdf\z");
            return m.Success && Version.TryParse(m.Groups[1].Value, out var v) ? v : new Version(0, 0);
        }
    }
}
