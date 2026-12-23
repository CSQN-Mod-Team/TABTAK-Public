using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.48: releases are signed. TABTAK installs a release only when latest.json carries a signature made with a key
    /// that is kept off GitHub, so somebody who gets into the GitHub account still can't send out an update.
    ///
    /// The signature covers the version, size, SHA-256, page address and notes together: none of them can be changed,
    /// and a signed old release can't be announced as a newer one. It is RSA (3072 bits) with SHA-256, PKCS#1 v1.5.
    /// The product's name is signed too, so that the same key can sign other programs' releases and none of those can pass
    /// for a TABTAK release. Only the public halves of the keys are here. tools/sign makes the keys and signs.
    /// </summary>
    public static class UpdateSign
    {
        /// <summary>The keys a release may be signed with: the one in use, and a spare in case that one is lost. Each is
        /// the RSA modulus in base64; the exponent is always 65537. There is no setting that changes this list.</summary>
        public static string[] Trusted =
        {
            "ttkJgQi09weZ03yrPZh8VZET/WJylIN5/cg+b8tIncR5YRsfIbkUMGztZsaT6KuKbuOwu9q9h8PPPa4fYMmZotGlZKEIklBKI3OzjI3p3zag5K+jfj6RLp3ifZ2kbR0hb85xMwlODRU99f+YtZ0Y+sNlx8uEj5AzdlGtud8GJuC73aoSwHYhPcV+TOzL4aT4BNWQtzOF1EwGUHXq5lDVin0w6j4iCks+lNuwOEj7hN1W5WYZA4nvAWJC/lxHsXlSK0sRQYyNCI+XxsaOC+7N0/zim0CBanPBXidwzLCCrfGzgtRlDLhQhvXinMHvcHCmrHRlQ/qKgJ8gutd6bhUXQ3qJFLXaS43mBOO/vECCWu7zueOkwAM8/O5Ab0nNHg7F5hJivcxaTrzqBJ8f/vHa/oXeWAnLkq4hFFjLDXzDspZgEwVV0qQz5cAnDblu1X+LUFb3awTNN+Js7fnc77EVqy90wM+qQcYl0sy6EzTH48AohYN+KS1uTsw6apCitPxt",   // release key
            "mugDQh7f71PDqAWxSUIMU4p3F0ZBQxipiXNsEtxn0sUXpHMa9HtxoTombF9VFiRJ3+L5Ze+9TXQdc05nvE2hrtMYsIs1Zn1oZ9+N8eIBbtZtMlEbQhuTyhKPtFlIKu6rzvxKE7vQ4nQEJnCBX3WFDsIx9/8NkeUp63Z/sRHoOlqrNYlkuNLBC5IiCYe7v2vracGa7S0tvNQY7eaI91cD5An0QnRdFowazGjQ2HgnrwKWPF5D7iVfyts+FNH+x3bcpfYP+EnYLGTmKczFXOL5RA021zYh5mI0P8fh5k73ic6++YZ3t6PVW97CKscxbpZrBbP5wSexxknLYdNgNTJJ/238gZFCUoQS1dOca6U4tTsU1F9nwVliyhfpuETGHb3TwzVtVYtGWQenThv5ZKiJKPjZMYzOonlAnuHM7ub+wRLKYU3YkKk0LmD/8lh8kmYJFGab11KwsHbwcmPtaRqeog3hQpRbgs09IJiRrCToPpjkd4TlJckiXxPI4m1qJAnt",   // spare key
        };

        const int KeyBytes = 384;

        /// <summary>This program's name in what is signed.</summary>
        public const string Product = "tabtak";

        /// <summary>What is signed for any program: four lines in UTF-8, each ended with a line feed. tools/sign/README.md
        /// describes this for other programs.</summary>
        public static string Text(string product, string version, long size, string sha256) =>
            "product=" + product + "\nversion=" + version + "\nsize=" + size.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\nsha256=" + sha256 + "\n";

        /// <summary>TABTAK signs its page address and notes as well. Notes come last, so nothing in them can pass for another field.</summary>
        static string Text(UpdateInfo u) => Text(Product, u.Version, u.Size, u.Sha256) + "url=" + u.Url + "\nnotes=" + u.Notes + "\n";

        /// <summary>True when one of the trusted keys signed exactly this release.</summary>
        public static bool Verify(UpdateInfo u, string signature)
        {
            return Verify(Text(u), signature);
        }

        public static bool Verify(string text, string signature)
        {
            byte[] sig;
            try { sig = Convert.FromBase64String(signature ?? ""); } catch (FormatException) { return false; }
            if (sig.Length != KeyBytes) return false;
            return Trusted.Any(k => VerifyWith(k, new UTF8Encoding(false).GetBytes(text), sig));
        }

        static bool VerifyWith(string key, byte[] text, byte[] sig)
        {
            try
            {
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    byte[] n = Convert.FromBase64String(key);
                    if (n.Length != KeyBytes) return false;
                    rsa.ImportParameters(new RSAParameters { Modulus = n, Exponent = new byte[] { 1, 0, 1 } });
                    return rsa.VerifyData(text, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch (Exception ex) when (ex is CryptographicException || ex is FormatException) { return false; }
        }

        /// <summary>For the signing tool and the tests; TABTAK itself never has a private key.</summary>
        public static string Sign(UpdateInfo u, RSA key) => Sign(Text(u), key);
        public static string Sign(string text, RSA key) => Convert.ToBase64String(key.SignData(new UTF8Encoding(false).GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

        /// <summary>latest.json with this signature in it, in place of any earlier one.</summary>
        public static string Put(string json, string signature)
        {
            json = Regex.Replace(json, ",\\s*\"signature\"\\s*:\\s*\"[^\"]*\"", "");
            int end = json.LastIndexOf('}');
            if (end < 0) throw new FormatException("this is not a JSON object");
            return json.Substring(0, end).TrimEnd() + ",\n  \"signature\": \"" + signature + "\"\n" + json.Substring(end);
        }

        /// <summary>A short name for a public key, to compare by eye.</summary>
        public static string Fingerprint(string key)
        {
            using (var sha = SHA256.Create())
                return string.Join("-", Enumerable.Range(0, 4).Select(i => BitConverter.ToString(sha.ComputeHash(Convert.FromBase64String(key)), i * 2, 2).Replace("-", "")));
        }
    }
}
