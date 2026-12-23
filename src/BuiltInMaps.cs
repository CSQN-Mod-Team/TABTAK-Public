using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.21: the mapsources XMLs (when present in the tree) are built into the EXE and written to
    /// UserDir\mapsources on every start, so a copy of TABTAK.exe alone still lists those maps.
    /// A public build has none: maps come from a plugin, or are added by the user.
    /// </summary>
    public static class BuiltInMaps
    {
        const string Prefix = "ArmaTakMap.mapsources.";

        public static string[] Names => typeof(BuiltInMaps).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .Select(n => n.Substring(Prefix.Length)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();

        public static byte[] Read(string fileName)
        {
            using (var s = typeof(BuiltInMaps).Assembly.GetManifestResourceStream(Prefix + fileName))
            {
                if (s == null) return null;
                var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
            }
        }

        /// <summary>Writes each built-in XML into dir when it is missing or differs. Returns how many files were written.</summary>
        public static int Install(string dir = null)
        {
            int written = 0;
            try
            {
                dir = dir ?? Path.Combine(Settings.UserDir, "mapsources");
                Directory.CreateDirectory(dir);
                foreach (var name in Names)
                {
                    try
                    {
                        var bytes = Read(name);
                        if (bytes == null) continue;
                        string path = Path.Combine(dir, name);
                        if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes)) continue;
                        File.WriteAllBytes(path, bytes);
                        written++;
                    }
                    catch { /* a locked or read-only file: keep what is there */ }
                }
            }
            catch { }
            return written;
        }

        // ---------- v0.9.38: extra map lists ----------

        static string Text(string resource)
        {
            using (var s = typeof(BuiltInMaps).Assembly.GetManifestResourceStream(resource))
                return s == null ? null : new StreamReader(s, Encoding.UTF8).ReadToEnd();
        }

        /// <summary>Extra map list URLs this build carries (catalogs.txt, optional private extras).</summary>
        public static string[] ExtraCatalogs => (Text("ArmaTakMap.catalogs.txt") ?? "")
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal)).ToArray();
    }
}
