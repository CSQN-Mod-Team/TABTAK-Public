using System;
using System.IO;
using System.Net;
using System.Text;

namespace ArmaTakMap
{
    /// <summary>Gets the version file over the network. Kept apart so that tools/sign can use the rest of UpdateCheck.</summary>
    public static partial class UpdateCheck
    {
        /// <summary>Fetches and reads the version file. Throws on network errors or a refused address.</summary>
        public static UpdateInfo Fetch(string url)
        {
            if (!SafeSource(url)) throw new InvalidOperationException("the update address must be https");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "TABTAK/" + Settings.AppVersion + " (update check)";
            req.Accept = "application/json";
            req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            using (var resp = req.GetResponse())
            using (var s = resp.GetResponseStream())
            {
                var ms = new MemoryStream(); var buf = new byte[8192]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > 64 * 1024) throw new InvalidDataException("the version file is too big");
                }
                var u = Parse(Encoding.UTF8.GetString(ms.ToArray()), url);
                if (u == null) throw new InvalidDataException("no version in the answer");
                return u;
            }
        }
    }
}
