using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ArmaTakMap;

namespace TabtakSign
{
    /// <summary>
    /// TABTAK-Sign.exe: makes the keys that TABTAK releases are signed with, and signs a release.
    ///   TABTAK-Sign.exe                    first time: makes the keys. After that: asks for the release folder and signs it
    ///   TABTAK-Sign.exe &lt;release folder&gt;   signs the latest.json in that folder, next to the TABTAK zip it names
    ///   TABTAK-Sign.exe &lt;product&gt; &lt;version&gt; &lt;file&gt;   signs another program's release; writes &lt;file&gt;.sig.json
    /// The private keys are kept in TABTAK-signing in your user folder, each locked with a passphrase only you know.
    /// Nothing here uses the network.
    /// </summary>
    static class Program
    {
        static string Home => Environment.GetEnvironmentVariable("TABTAK_SIGN_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "TABTAK-signing");
        const string Main1 = "release-key.txt", Spare = "spare-key.txt", Public = "PUBLIC-KEYS.txt";
        const int MinPassphrase = 14;

        sealed class Stop : Exception { public Stop(string m) : base(m) { } }

        static int Main(string[] a)
        {
            int code = 1;
            try { code = Run(a); }
            catch (Stop ex) { Say("\nSTOPPED: " + ex.Message); }
            catch (Exception ex) { Say("\nSTOPPED: " + ex.Message); }
            if (!Console.IsInputRedirected) { Say("\nPress Enter to close."); Console.ReadLine(); }
            return code;
        }

        static void Say(string s) => Console.WriteLine(s);

        static int Run(string[] a)
        {
            Say("TABTAK release signing\n");
            if (!File.Exists(Path.Combine(Home, Main1)))
            {
                if (File.Exists(Path.Combine(Home, Public))) throw new Stop("your keys were made before, but " + Path.Combine(Home, Main1) + " is missing. Copy it back from your USB stick. Don't make new keys: TABTAK would not accept them.");
                MakeKeys(); return 0;
            }
            if (a.Length == 3) return SignOther(a[0], a[1], a[2]);
            if (a.Length > 1) throw new Stop("use: TABTAK-Sign.exe <release folder>   or   TABTAK-Sign.exe <product> <version> <file>");
            string dir = a.Length > 0 ? a[0] : Ask("Drag the release folder onto this window and press Enter: ");
            return SignRelease(dir.Trim().Trim('"'));
        }

        // ---------- keys ----------

        static void MakeKeys()
        {
            Say("No keys yet, so this makes them. You choose two passphrases:\n"
                + "  1. for the release key, which you use for every release\n"
                + "  2. for the spare key, which you use only if the first is lost\n"
                + "Use at least " + MinPassphrase + " characters each (four or five unrelated words work well), and make them different.\n"
                + "Write both down on paper. Nobody can recover them, and they are never sent anywhere.\n");
            string p1 = NewPassphrase("Release key"), p2 = NewPassphrase("Spare key");
            if (p1 == p2) throw new Stop("the two passphrases are the same. Nothing was made; start again.");
            Say("\nMaking the keys. This takes a few seconds...");
            Directory.CreateDirectory(Home);
            string k1 = MakeKey(Path.Combine(Home, Main1), p1), k2 = MakeKey(Path.Combine(Home, Spare), p2);
            File.WriteAllText(Path.Combine(Home, Public), "These two lines are public. They go into TABTAK (src/UpdateSign.cs).\r\n\r\nrelease " + k1 + "\r\nspare   " + k2 + "\r\n");
            Say("\nDone. The keys are in " + Home + "\n"
                + "  release key " + UpdateSign.Fingerprint(k1) + "\n  spare key   " + UpdateSign.Fingerprint(k2) + "\n\n"
                + "Now:\n"
                + "  1. Copy the whole folder to a USB stick and keep it somewhere safe.\n"
                + "  2. Then delete " + Spare + " from this PC, so that only the USB stick has it.\n"
                + "  3. Never send " + Main1 + " or " + Spare + " to anyone. " + Public + " is the only file that may be shared.");
        }

        static string MakeKey(string file, string passphrase)
        {
            using (var rsa = new RSACryptoServiceProvider(3072))
            {
                rsa.PersistKeyInCsp = false;
                var p = rsa.ExportParameters(false);
                if (p.Modulus.Length != 384 || !p.Exponent.SequenceEqual(new byte[] { 1, 0, 1 })) throw new Stop("this PC made a key of an unexpected kind");
                string locked = KeyFile.Lock(rsa.ToXmlString(true), passphrase);
                using (var f = new FileStream(file, FileMode.CreateNew)) { var b = Encoding.ASCII.GetBytes(locked); f.Write(b, 0, b.Length); }
                using (Open(file, passphrase)) { }   // it can be opened again
                return Convert.ToBase64String(p.Modulus);
            }
        }

        static RSACryptoServiceProvider Open(string file, string passphrase)
        {
            string xml = KeyFile.Unlock(File.ReadAllText(file), passphrase);
            if (xml == null) throw new Stop("that is not the passphrase of " + Path.GetFileName(file) + ", or the file is damaged");
            var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false };
            rsa.FromXmlString(xml);
            return rsa;
        }

        // ---------- sign ----------

        static int SignRelease(string dir)
        {
            string json = Path.Combine(dir, "latest.json");
            if (!File.Exists(json)) throw new Stop("there is no latest.json in " + dir);
            string text = File.ReadAllText(json);
            var u = UpdateCheck.Parse(text, UpdateCheck.DefaultUrl);
            if (u == null || !u.HasDownload || u.Url.Length == 0) throw new Stop("latest.json does not describe a release TABTAK can install (address, size or SHA-256)");
            string zip = Path.Combine(dir, Path.GetFileName(new Uri(u.Download).AbsolutePath));
            if (!File.Exists(zip)) throw new Stop("the release zip is missing: " + zip);
            // Held open while it is checked, so that the file that is checked is the file that is read.
            using (var f = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                using (var sha = SHA256.Create())
                    if (f.Length != u.Size || string.Concat(sha.ComputeHash(f).Select(b => b.ToString("x2"))) != u.Sha256) throw new Stop("the zip is not the file latest.json describes (size or SHA-256)");
                string v = VersionInside(f);
                if (UpdateCheck.Compare(v, u.Version) != 0) throw new Stop("the zip holds TABTAK " + v + ", but latest.json says " + u.Version);
            }
            Say("You are about to sign:\n\n  TABTAK " + u.Version + "\n  " + Path.GetFileName(zip) + ", " + (u.Size / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB\n  SHA-256 " + u.Sha256 + "\n  " + u.Notes + "\n\n"
                + "Every TABTAK that finds this release will accept it. Sign it only if you expected this version.\n");
            using (var rsa = OpenReleaseKey(out string pub))
            {
                string signed = UpdateSign.Put(text, UpdateSign.Sign(u, rsa));
                if (!UpdateCheck.Parse(signed, UpdateCheck.DefaultUrl).CanInstall) throw new Stop("the signature did not check out");
                File.WriteAllText(json, signed, new UTF8Encoding(false));
                Say("\nSIGNED TABTAK " + u.Version + " with key " + UpdateSign.Fingerprint(pub) + ".\nThe signature is in " + json);
            }
            return 0;
        }

        static RSACryptoServiceProvider OpenReleaseKey(out string pub)
        {
            var rsa = Open(Path.Combine(Home, Main1), Secret("Passphrase of the release key: "));
            pub = Convert.ToBase64String(rsa.ExportParameters(false).Modulus);
            // This program is usually older than the key; when it does know the keys, a wrong one is caught here.
            if (UpdateSign.Trusted.Length > 0 && !KeyFile.Testing && !UpdateSign.Trusted.Contains(pub)) throw new Stop("TABTAK does not know this key (" + UpdateSign.Fingerprint(pub) + ")");
            UpdateSign.Trusted = new[] { pub };
            return rsa;
        }

        /// <summary>Another program's release: name, version, size and SHA-256 are signed.</summary>
        static int SignOther(string product, string version, string file)
        {
            if (!Regex.IsMatch(product, @"^[a-z0-9][a-z0-9\-]{1,40}\z")) throw new Stop("the product name must be small letters, digits and hyphens");
            if (product == UpdateSign.Product) throw new Stop("a TABTAK release is signed by its folder, so that the zip and latest.json are checked");
            if (!Regex.IsMatch(version, @"^[0-9]+(\.[0-9]+){1,3}\z")) throw new Stop("the version must be numbers with points, like 1.2.0");
            if (!File.Exists(file)) throw new Stop("there is no file " + file);
            long size; string hash;
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create()) { size = f.Length; hash = string.Concat(sha.ComputeHash(f).Select(b => b.ToString("x2"))); }
            Say("You are about to sign:\n\n  " + product + " " + version + "\n  " + Path.GetFileName(file) + ", " + size + " bytes\n  SHA-256 " + hash + "\n");
            using (var rsa = OpenReleaseKey(out string pub))
            {
                string text = UpdateSign.Text(product, version, size, hash);
                string sig = UpdateSign.Sign(text, rsa);
                if (!UpdateSign.Verify(text, sig)) throw new Stop("the signature did not check out");
                File.WriteAllText(file + ".sig.json", "{\n  \"product\": \"" + product + "\",\n  \"version\": \"" + version + "\",\n  \"size\": " + size + ",\n  \"sha256\": \"" + hash + "\",\n  \"signature\": \"" + sig + "\"\n}\n", new UTF8Encoding(false));
                Say("\nSIGNED " + product + " " + version + " with key " + UpdateSign.Fingerprint(pub) + ".\nThe signature is in " + file + ".sig.json");
            }
            return 0;
        }

        static string VersionInside(Stream zip)
        {
            zip.Position = 0;
            string tmp = Path.GetTempFileName();
            try
            {
                using (var z = new ZipArchive(zip, ZipArchiveMode.Read, true))
                {
                    var all = z.Entries.Where(e => e.FullName.Equals("TABTAK.exe", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (all.Count != 1) throw new Stop("the zip must hold one TABTAK.exe");
                    using (var i = all[0].Open()) using (var o = File.Create(tmp)) i.CopyTo(o);
                }
                var n = AssemblyName.GetAssemblyName(tmp);
                if (n.Name != "TABTAK") throw new Stop("the TABTAK.exe in the zip is another program (" + n.Name + ")");
                return n.Version.ToString();
            }
            finally { File.Delete(tmp); }
        }

        // ---------- typing ----------

        static string Ask(string q) { Console.Write(q); return Console.ReadLine() ?? throw new Stop("nothing was typed"); }

        static string NewPassphrase(string what)
        {
            while (true)
            {
                string p = Secret(what + ", new passphrase: ");
                if (p.Length < MinPassphrase) { Say("  Too short: use at least " + MinPassphrase + " characters."); continue; }
                if (Secret(what + ", the same again:  ") == p) return p;
                Say("  Those two were not the same.");
            }
        }

        static string Secret(string q)
        {
            Console.Write(q);
            if (Console.IsInputRedirected) return Console.ReadLine() ?? throw new Stop("nothing was typed");
            var s = new StringBuilder();
            while (true)
            {
                var k = Console.ReadKey(true);
                if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); return s.ToString(); }
                if (k.Key == ConsoleKey.Backspace) { if (s.Length > 0) { s.Length--; Console.Write("\b \b"); } }
                else if (!char.IsControl(k.KeyChar)) { s.Append(k.KeyChar); Console.Write('*'); }
            }
        }
    }

    /// <summary>A text locked with a passphrase: PBKDF2 (SHA-256) makes one key for AES-256-CBC and one for HMAC-SHA256
    /// over everything before it, so a wrong passphrase and a damaged file are both refused.</summary>
    static class KeyFile
    {
        const string Head = "TABTAK signing key 1";
        /// <summary>The automatic tests set both of these, and use throwaway keys that TABTAK does not know. A signature
        /// made that way is worth nothing: TABTAK itself checks the key.</summary>
        public static bool Testing => Environment.GetEnvironmentVariable("TABTAK_SIGN_HOME") != null && Environment.GetEnvironmentVariable("TABTAK_SIGN_ROUNDS") != null;

        /// <summary>Written in the file. Only a test folder (TABTAK_SIGN_HOME) may ask for fewer.</summary>
        static int Rounds => Environment.GetEnvironmentVariable("TABTAK_SIGN_HOME") != null && int.TryParse(Environment.GetEnvironmentVariable("TABTAK_SIGN_ROUNDS"), out int n) ? n : 600000;

        public static string Lock(string text, string passphrase)
        {
            var salt = new byte[16]; var iv = new byte[16];
            using (var r = RandomNumberGenerator.Create()) { r.GetBytes(salt); r.GetBytes(iv); }
            int rounds = Rounds; byte[] keys = Keys(passphrase, salt, rounds), data;
            using (var aes = Cipher(keys, iv)) using (var e = aes.CreateEncryptor()) { var b = Encoding.UTF8.GetBytes(text); data = e.TransformFinalBlock(b, 0, b.Length); }
            string body = Head + "\n" + rounds + "\n" + Convert.ToBase64String(salt) + "\n" + Convert.ToBase64String(iv) + "\n" + Convert.ToBase64String(data) + "\n";
            return body + Convert.ToBase64String(Mac(keys, body)) + "\n";
        }

        /// <summary>Null when the passphrase is wrong or the file was changed.</summary>
        public static string Unlock(string file, string passphrase)
        {
            var l = file.Replace("\r", "").TrimEnd('\n').Split('\n');
            if (l.Length != 6 || l[0] != Head || !int.TryParse(l[1], out int rounds) || rounds < 1 || rounds > 10000000) return null;
            try
            {
                byte[] keys = Keys(passphrase, Convert.FromBase64String(l[2]), rounds), mac = Mac(keys, string.Join("\n", l.Take(5)) + "\n"), was = Convert.FromBase64String(l[5]);
                int diff = mac.Length ^ was.Length;
                for (int i = 0; i < mac.Length && i < was.Length; i++) diff |= mac[i] ^ was[i];
                if (diff != 0) return null;
                byte[] data = Convert.FromBase64String(l[4]);
                using (var aes = Cipher(keys, Convert.FromBase64String(l[3]))) using (var d = aes.CreateDecryptor()) return Encoding.UTF8.GetString(d.TransformFinalBlock(data, 0, data.Length));
            }
            catch (FormatException) { return null; }
            catch (CryptographicException) { return null; }
        }

        static byte[] Keys(string passphrase, byte[] salt, int rounds)
        {
            using (var k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(passphrase.Normalize(NormalizationForm.FormC)), salt, rounds, HashAlgorithmName.SHA256)) return k.GetBytes(64);
        }

        static Aes Cipher(byte[] keys, byte[] iv)
        {
            var a = Aes.Create(); a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7; a.Key = keys.Take(32).ToArray(); a.IV = iv; return a;
        }

        static byte[] Mac(byte[] keys, string body) { using (var h = new HMACSHA256(keys.Skip(32).ToArray())) return h.ComputeHash(Encoding.UTF8.GetBytes(body)); }
    }
}
