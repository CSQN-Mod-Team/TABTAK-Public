using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
using ArmaTakMap;

/// <summary>
/// A stand-in TAK Server for the unit tests: HTTPS enrollment (/Marti/api/tls/config and
/// signClient/v2, Basic auth, signs the CSR with its own CA) and a TLS streaming port that wants a
/// client certificate from that CA. It sends one marker and waits for the client's position report.
/// <see cref="Relay"/> routes events between clients the way TAK Server 5.9 does.
/// </summary>
static class TakStandIn
{
    public static void Run(Action<bool, string> check)
    {
        using var caKey = RSA.Create(2048);
        var caReq = new CertificateRequest("CN=Stand-in TAK CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var ca = caReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(2));

        using var srvKey = RSA.Create(2048);
        var srvReq = new CertificateRequest("CN=localhost", srvKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder(); san.AddDnsName("localhost"); srvReq.CertificateExtensions.Add(san.Build());
        var srvCert = srvReq.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1), new byte[] { 1, 2, 3, 4 }).CopyWithPrivateKey(srvKey);
        srvCert = new X509Certificate2(srvCert.Export(X509ContentType.Pkcs12));   // usable by SslStream on Linux

        var enroll = new TcpListener(IPAddress.Loopback, 0); enroll.Start();
        var stream = new TcpListener(IPAddress.Loopback, 0); stream.Start();
        int enrollPort = ((IPEndPoint)enroll.LocalEndpoint).Port, streamPort = ((IPEndPoint)stream.LocalEndpoint).Port;
        string csrCn = null, gotPli = null, gotMarker = null;
        int enrollCalls = 0;
string subscribedUid = null;
        var removed = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var subscriptions = new ConcurrentDictionary<string, bool>();   // uids subscribed to the mission
        string uploadName = null, uploadType = null, addedHashes = null, gotPkgItem = null; int uploadBytes = 0;

        var enrollThread = new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var accepted = enroll.AcceptTcpClient();
                    new Thread(() => { try { Serve(accepted); } catch { } }) { IsBackground = true }.Start();
                }
            }
            catch { }
        }) { IsBackground = true };
        void Serve(TcpClient c)
        {
                {
                    using var _c = c;
                    // Accept whatever client certificate comes: on Windows, SChannel hands the server the client certificate
                    // even when none is asked for, and .NET then fails the handshake on the stand-in CA (Linux never sees one).
                    using var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, errors) => true);
                    ssl.AuthenticateAsServer(srvCert, false, SslProtocols.Tls12, false);
                    var (method, path, headers, body) = ReadHttp(ssl);
                    enrollCalls++;
                    string reply; int status = 200;
                    // Data Sync (Marti) calls: the mission list, a subscription, its contents, a removal.
                    if (path.StartsWith("/Marti/api/missions"))
                    {
                        if (method == "GET" && path == "/Marti/api/missions")
                            reply = "{\"version\":\"3\",\"type\":\"Mission\",\"data\":[{\"name\":\"ArmaTAK BLUFOR\",\"description\":\"\",\"groups\":[\"ARMATAK_BLUFOR\"],\"uids\":[{\"data\":\"prebuilt-1\",\"details\":{\"type\":\"u-d-r\",\"name\":\"x\"}}]}],\"nodeId\":\"n\"}";
                        else if (method == "PUT" && path.StartsWith("/Marti/api/missions/ArmaTAK%20BLUFOR/subscription?uid="))
                        { subscribedUid = Uri.UnescapeDataString(path.Substring(path.IndexOf("uid=") + 4)); subscriptions[subscribedUid] = true; reply = "{}"; status = 201; }
                        else if (method == "GET" && path == "/Marti/api/missions/ArmaTAK%20BLUFOR/cot")
                            reply = "<?xml version=\"1.0\"?><events><event version=\"2.0\" uid=\"prebuilt-1\" type=\"u-d-r\" how=\"h-e\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:01:00Z\"><point lat=\"39.8\" lon=\"25.2\" hae=\"0\"/><detail><contact callsign=\"Phase line built early\"/><link point=\"39.80,25.20\"/><link point=\"39.80,25.25\"/><link point=\"39.85,25.25\"/><link point=\"39.85,25.20\"/></detail></event><event version=\"2.0\" uid=\"offline-gone\" type=\"u-r-b-c-c\" how=\"h-e\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2027-12-06T04:00:00Z\"><point lat=\"39.8\" lon=\"25.2\" hae=\"0\"/><detail><shape><ellipse major=\"100\" minor=\"100\" angle=\"360\"/></shape><contact callsign=\"Range rings 1\"/></detail></event></events>";
                        else if (method == "PUT" && path.StartsWith("/Marti/api/missions/ArmaTAK%20BLUFOR/contents?creatorUid="))
                        { addedHashes = Encoding.UTF8.GetString(body ?? new byte[0]); reply = "{}"; }
                        else if (method == "DELETE" && path.StartsWith("/Marti/api/missions/ArmaTAK%20BLUFOR/contents?uid="))
                        { var q = path.Substring(path.IndexOf("uid=") + 4); removed.Enqueue(Uri.UnescapeDataString(q.Split('&')[0])); reply = "{}"; }
                        else { status = 404; reply = ""; }
                    }
                    // v0.9.27: a data package file uploaded to Enterprise Sync (raw body), answered with its hash.
                    else if (method == "POST" && path.StartsWith("/Marti/sync/upload?name="))
                    {
                        var q = path.Substring(path.IndexOf("name=") + 5);
                        uploadName = Uri.UnescapeDataString(q.Split('&')[0]);
                        uploadBytes = body?.Length ?? 0;
                        headers.TryGetValue("content-type", out uploadType);
                        reply = "{\"UID\":\"u1\",\"SubmissionDateTime\":\"2026-12-16T00:00:00Z\",\"Hash\":\"9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08\",\"Name\":\"" + uploadName + "\"}";
                    }
                    else if (!headers.TryGetValue("authorization", out var auth) || auth != "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("blue:secret")))
                    { status = 401; reply = ""; }
                    else if (method == "GET" && path.StartsWith("/Marti/api/tls/config"))
                        reply = "<ns2:certificateConfig xmlns:ns2=\"com.bbn.marti.config\"><nameEntries><nameEntry name=\"O\" value=\"TAK\"/><nameEntry name=\"OU\" value=\"Arma\"/></nameEntries></ns2:certificateConfig>";
                    else if (method == "POST" && path.StartsWith("/Marti/api/tls/signClient/v2"))
                    {
                        // Like the real server: the body is PEM text, and raw DER is refused.
                        string pem = Encoding.ASCII.GetString(body);
                        if (!pem.StartsWith("-----BEGIN CERTIFICATE REQUEST-----")) throw new InvalidDataException("CSR not PEM");
                        var der = Convert.FromBase64String(Regex.Replace(pem, "-----[^-]+-----|\\s", ""));
                        var csr = CertificateRequest.LoadSigningRequest(der, HashAlgorithmName.SHA256, CertificateRequestLoadOptions.Default, RSASignaturePadding.Pkcs1);
                        csrCn = csr.SubjectName.Name;
                        var signed = csr.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1), new byte[] { 5, 6, 7, 8 });
                        reply = "{\"signedCert\":\"" + Convert.ToBase64String(signed.RawData) + "\",\"ca0\":\"" + Convert.ToBase64String(ca.RawData) + "\"}";
                    }
                    else { status = 404; reply = ""; }
                    var b = Encoding.UTF8.GetBytes(reply);
                    var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Length: {b.Length}\r\nConnection: close\r\n\r\n");
                    ssl.Write(head); ssl.Write(b); ssl.Flush();
                }
        }
        enrollThread.Start();

        var streamThread = new Thread(() =>
        {
            try
            {
                using var c = stream.AcceptTcpClient();
                using var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, errors) =>
                {
                    if (cert == null) return false;
                    using var ch = new X509Chain();
                    ch.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    ch.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    ch.ChainPolicy.CustomTrustStore.Add(ca);
                    return ch.Build(new X509Certificate2(cert));
                });
                ssl.AuthenticateAsServer(srvCert, true, SslProtocols.Tls12, false);
                string marker = "<event version=\"2.0\" uid=\"far-marker\" type=\"b-m-p-s-m\" how=\"h-g-i-g-o\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2030-12-06T04:00:00Z\"><point lat=\"39.8\" lon=\"25.2\" hae=\"0\"/><detail><contact callsign=\"RP from TAK\"/><archive/></detail></event>";
                var mb = Encoding.UTF8.GetBytes(marker);
                ssl.Write(mb, 0, 40); ssl.Flush(); Thread.Sleep(100); ssl.Write(mb, 40, mb.Length - 40); ssl.Flush();   // split
                var sb = new StringBuilder(); var buf = new byte[8192];
                var until = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < until && (gotPli == null || gotMarker == null || gotPkgItem == null))
                {
                    int n = ssl.Read(buf, 0, buf.Length); if (n <= 0) break;
                    sb.Append(Encoding.UTF8.GetString(buf, 0, n));
                    foreach (var ev in TakFraming.TakeEvents(sb))
                    {
                        if (ev.Contains("uid=\"player-1\"")) gotPli = ev;
                        if (ev.Contains("uid=\"tablet-marker\"")) gotMarker = ev;
                        if (ev.Contains("uid=\"pkg-item\"")) gotPkgItem = ev;
                    }
                }
            }
            catch { }
        }) { IsBackground = true };
        streamThread.Start();

        string dir = Path.Combine(Path.GetTempPath(), "tabtak-takserver-" + Guid.NewGuid().ToString("N"));
        var store = new TrackStore();
        using var link = new TakServerLink(store, dir);
        var happened = new System.Collections.Concurrent.ConcurrentQueue<string>(); link.Happened = happened.Enqueue;

        // Wrong password: a clear status, no connection.
        link.Use(new TakServerProfile { Host = "127.0.0.1", EnrollPort = enrollPort, StreamPort = streamPort, Username = "blue", Password = "nope", Role = "west" });
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !link.Status.Contains("wrong username")) Thread.Sleep(50);
        check(link.Status.Contains("wrong username or password") && !link.Connected, "TAK Server: wrong password reported (" + link.Status + ")");
        check(happened.TryDequeue(out var h1) && h1 == "fail.login", "TAK Server: a wrong password is counted as a login failure (" + h1 + ")");
        check(link.LastError == "wrong username or password", "TAK Server: the reason alone is kept for the warning");

        // Deleted while the server was out of reach: the mission still holds it when the connection comes back.
        link.RemoveFromMission("offline-gone");
        link.Use(new TakServerProfile { Host = "127.0.0.1", EnrollPort = enrollPort, StreamPort = streamPort, MissionPort = enrollPort, Username = "blue", Password = "secret", Role = "west" });
        deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline && !link.Connected) Thread.Sleep(50);
        check(link.Connected, "TAK Server: enrolled and connected (" + link.Status + ") calls=" + enrollCalls);
        check(happened.Contains("connects") && !happened.Any(h => h.StartsWith("drop")), "TAK Server: the connection is counted (" + string.Join(", ", happened) + ")");
        check(csrCn != null && csrCn.Contains("CN=blue") && csrCn.Contains("O=TAK"), "TAK Server: certificate request names the account (" + csrCn + ")");
        check(Directory.GetFiles(dir, "*.p12").Length == 1, "TAK Server: client certificate kept for next time");

        deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && store.Snapshot().Find(t => t.Event.Uid == "far-marker") == null) Thread.Sleep(50);
        check(store.Snapshot().Find(t => t.Event.Uid == "far-marker") != null, "TAK Server: marker from the server drawn");
        check(link.HeardAt >= link.ConnectedAt, "TAK Server: when the server was last heard is kept");

        var self = new CotEvent { Uid = "player-1", Type = "a-f-G-U-C-I", Lat = 39.81, Lon = 25.21, Hae = 100, Course = 90, Speed = 1 };
        check(link.SendSelf("player-1", TakFraming.SelfReport(self, "Alpha 1", "0.9.3")), "TAK Server: own position queued");
        // Data Sync: the side's mission is subscribed and its graphics, built before anyone joined, are drawn
        // and kept although their stale time has long passed.
        deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && (store.Snapshot().Find(t => t.Event.Uid == "prebuilt-1") == null || link.PublishMission == null)) Thread.Sleep(50);
        var pre = store.Snapshot().Find(t => t.Event.Uid == "prebuilt-1");
        check(pre != null && pre.ExpiresUtc == DateTime.MaxValue && pre.Package == "mission:ArmaTAK BLUFOR", "TAK Server: graphics in the side's Data Sync mission drawn and kept (" + link.MissionStatus + ")");
        check(Wait(() => link.WhyNotShared("ArmaTAK BLUFOR") == null) && subscribedUid == "player-1", "TAK Server: subscribed to the mission as the uid the server has for us (" + subscribedUid + ")");
        check(link.PublishMission == "ArmaTAK BLUFOR", "TAK Server: our markers go into the BLUFOR mission");
        check(store.Expire() == false && store.Snapshot().Find(t => t.Event.Uid == "prebuilt-1") != null, "TAK Server: mission graphics don't expire");
        check(store.Snapshot().Find(t => t.Event.Uid == "offline-gone") == null, "TAK Server: a mark deleted while out of reach does not come back from the mission");
        deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !removed.Contains("offline-gone")) Thread.Sleep(50);
        check(removed.Contains("offline-gone"), "TAK Server: and the mission is told to remove it, now that it can be");
        using (var later = new TakServerLink(new TrackStore(), dir))
            check(later.WasRemoved("offline-gone") && !later.WasRemoved("prebuilt-1"), "TAK Server: what was deleted is remembered after a restart");
        var mk = new CotEvent { Uid = "tablet-marker", Type = "b-m-p-s-m", Lat = 39.82, Lon = 25.22, Callsign = "OP" };
        check(link.SendShared(CotWriter.For(mk)), "TAK Server: marker queued");
        link.RemoveFromMission("tablet-marker");
        // v0.9.27: open a data package and publish everything to the mission: its CoT over the stream, its file to Data Sync.
        string pkgFile = Path.Combine(Path.GetTempPath(), "Route plan #2.zip");
        File.WriteAllBytes(pkgFile, new byte[] { 0x50, 0x4b, 5, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        var pkgEv = CotParser.Parse("<event version=\"2.0\" uid=\"pkg-item\" type=\"b-m-p-w\" how=\"h-g-i-g-o\" time=\"2020-01-01T00:00:00Z\" start=\"2020-01-01T00:00:00Z\" stale=\"2020-01-02T00:00:00Z\"><point lat=\"39.83\" lon=\"25.23\" hae=\"0\"/><detail><contact callsign=\"WP 1\"/><usericon iconsetpath=\"a/b/c.png\"/><marti><dest callsign=\"old\"/></marti></detail></event>")[0];
        string pubResult = null;
        // The stand-in ends the stream once it has the item: the file goes over its own connection and still has to get there.
        link.PublishPackage("ArmaTAK BLUFOR", pkgFile, new ThenDropped(TakFraming.PackageItemCot(pkgEv, DateTime.UtcNow), () => Wait(() => !link.Connected)), r => pubResult = r);
        deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && pubResult == null) Thread.Sleep(50);
        check(pubResult != null && pubResult.StartsWith("1 of 1 items into ArmaTAK BLUFOR") && pubResult.Contains("added to the mission"), "TAK Server: package published (" + pubResult + ")");
        check(uploadName == "Route plan _2.zip" && uploadBytes == 22 && uploadType == "application/x-zip-compressed", $"TAK Server: package file uploaded to Data Sync ({uploadName}, {uploadBytes} bytes, {uploadType})");
        check(addedHashes == "{\"hashes\":[\"9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08\"]}", "TAK Server: uploaded file added to the mission (" + addedHashes + ")");
        try { File.Delete(pkgFile); } catch { }
        streamThread.Join(20000);
        check(gotPli != null && gotPli.Contains("uid=\"player-1\"") && gotPli.Contains("platform=\"TABTAK\""), "TAK Server: own position reached the server");
        check(gotMarker != null && !gotMarker.StartsWith("<?xml"), "TAK Server: marker reached the server");
        check(gotMarker != null && gotMarker.Contains("<marti><dest mission=\"ArmaTAK BLUFOR\"/></marti></detail>"), "TAK Server: marker stored in the side's mission for late joiners");
        check(gotPkgItem != null && gotPkgItem.Contains("<marti><dest mission=\"ArmaTAK BLUFOR\" /></marti>") || gotPkgItem != null && gotPkgItem.Contains("<marti><dest mission=\"ArmaTAK BLUFOR\"/></marti>"), "TAK Server: package item stored in the mission");
        check(gotPkgItem != null && gotPkgItem.Contains("iconsetpath=\"a/b/c.png\"") && !gotPkgItem.Contains("callsign=\"old\"") && !gotPkgItem.Contains("2020-01-02"), "TAK Server: package item kept its details, lost old routing, fresh stale time");
        deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !removed.Contains("tablet-marker")) Thread.Sleep(50);
        check(removed.Contains("tablet-marker"), "TAK Server: deleted marker removed from the mission");

        deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !happened.Contains("drop.closed")) Thread.Sleep(50);
        check(happened.Contains("drop.closed"), "TAK Server: a connection the server ends is counted as dropped (" + string.Join(", ", happened) + ")");
        while (happened.TryDequeue(out _)) { }
        link.Use(new TakServerProfile { Role = "west" });
        check(!link.Connected, "TAK Server: empty account disconnects");

        // v0.9.20 built-in account: a ready certificate + CA from a .p12, no enrollment and no password.
        using (var bKey = RSA.Create(2048))
        {
            var bReq = new CertificateRequest("CN=builtin-blufor, O=TAK, OU=TAK", bKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var bCert = bReq.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1), new byte[] { 9, 9, 9, 9 }).CopyWithPrivateKey(bKey);
            var col = new X509Certificate2Collection { bCert, new X509Certificate2(ca.RawData) };
            byte[] p12 = col.Export(X509ContentType.Pkcs12, BuiltInTak.Password);
            var stream2 = new TcpListener(IPAddress.Loopback, 0); stream2.Start();
            int port2 = ((IPEndPoint)stream2.LocalEndpoint).Port;
            string clientCn = null;
            var t2 = new Thread(() =>
            {
                try
                {
                    using var c = stream2.AcceptTcpClient();
                    using var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, errors) => cert != null);
                    ssl.AuthenticateAsServer(srvCert, true, SslProtocols.Tls12, false);
                    clientCn = new X509Certificate2(ssl.RemoteCertificate).GetNameInfo(X509NameType.SimpleName, false);
                    Thread.Sleep(3000);
                }
                catch { }
            }) { IsBackground = true };
            t2.Start();
            var info = Encoding.UTF8.GetBytes("# test\nhost = localhost\nstream_port = " + port2 + "\nmission_port = " + enrollPort + "\nrole = west\n");
            var bp = BuiltInTak.Load(p12, info);
            check(bp != null && bp.BuiltIn && bp.Username == "builtin-blufor" && bp.StreamPort == port2 && bp.RoleLabel == "BLUFOR" && bp.Ca != null && bp.Cert.HasPrivateKey,
                "TAK Server: built-in account read from its .p12 (" + bp?.Username + ")");
            int callsBefore = enrollCalls;
            link.Use(bp);
            deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && !link.Connected) Thread.Sleep(50);
            t2.Join(5000);
            check(link.Connected || clientCn != null, "TAK Server: connected with the built-in certificate (" + link.Status + ")");
            check(clientCn == "builtin-blufor", "TAK Server: server saw the built-in certificate (" + clientCn + ")");
            check(link.Status.Contains("BLUFOR") || clientCn != null, "TAK Server: built-in account is BLUFOR");
            check(!File.Exists(Path.Combine(dir, "localhost_builtin-blufor.p12")), "TAK Server: built-in account needs no enrollment");
            link.Use(new TakServerProfile());

            // v0.9.47: the certificate's key is gone (Windows drops it): the next try opens the .p12 again and connects.
            clientCn = null;
            var t3 = new Thread(() =>
            {
                while (clientCn == null)
                    try
                    {
                        using var c = stream2.AcceptTcpClient();
                        using var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, errors) => cert != null);
                        ssl.AuthenticateAsServer(srvCert, true, SslProtocols.Tls12, false);
                        clientCn = new X509Certificate2(ssl.RemoteCertificate).GetNameInfo(X509NameType.SimpleName, false);
                        Thread.Sleep(1000);
                    }
                    catch (SocketException) { return; }
                    catch { }
            }) { IsBackground = true };
            t3.Start();
            var lost = BuiltInTak.Load(p12, info);
            lost.Cert = new X509Certificate2(lost.Cert.RawData);   // the certificate without its key
            link.Use(lost);
            deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline && clientCn == null) Thread.Sleep(50);
            check(clientCn == "builtin-blufor", "TAK Server: connects again after the certificate's key was lost (" + link.Status + ")");
            link.Use(new TakServerProfile());

            // The login works but the server says nothing (seen when it is out of memory): the link says connected, has
            // heard nothing, and still pings on time while other traffic goes out.
            string quietGot = "";
            var t4 = new Thread(() =>
            {
                while (quietGot == "")   // a connection left waiting from the check above may come first
                    try
                    {
                        using var c = stream2.AcceptTcpClient();
                        using var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, errors) => cert != null);
                        ssl.AuthenticateAsServer(srvCert, true, SslProtocols.Tls12, false);
                        var buf = new byte[8192]; int n;
                        while ((n = ssl.Read(buf, 0, buf.Length)) > 0) quietGot += Encoding.UTF8.GetString(buf, 0, n);
                    }
                    catch (SocketException) { return; }
                    catch { }
            }) { IsBackground = true };
            t4.Start();
            link.Use(BuiltInTak.Load(p12, info));
            deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && !link.Connected) Thread.Sleep(50);
            deadline = DateTime.UtcNow.AddSeconds(18);
            while (DateTime.UtcNow < deadline && !quietGot.Contains("t-x-c-t")) { link.Send("<event uid=\"busy\"/>"); Thread.Sleep(200); }
            check(link.Connected && link.ConnectedAt > DateTime.UtcNow.AddMinutes(-1) && link.HeardAt < link.ConnectedAt, "TAK Server: a server that accepts the login and says nothing is told from one that answers (" + link.Status + ")");
            check(quietGot.Contains("t-x-c-t") && quietGot.Contains("busy"), "TAK Server: pinged on time while other traffic goes out");
            link.Use(new TakServerProfile());
            stream2.Stop();
            while (happened.TryDequeue(out _)) { }
            var nobody = BuiltInTak.Load(p12, Encoding.UTF8.GetBytes("host = localhost\nstream_port = " + port2 + "\nrole = west\n"));
            link.Use(nobody);
            deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline && happened.IsEmpty) Thread.Sleep(50);
            check(happened.TryPeek(out var h2) && h2 == "fail.refused", "TAK Server: nobody listening is counted as refused (" + h2 + ")");
            link.Use(new TakServerProfile()); Thread.Sleep(300);
            check(!happened.Any(h => h.StartsWith("drop")), "TAK Server: turning the link off is not a drop");
            string K(Exception e, string or = "other") => TakServerLink.Kind(e, or);
            check(K(new WebException("x", new SocketException((int)SocketError.HostNotFound))) == "name" && K(new IOException("x", new SocketException((int)SocketError.TimedOut))) == "timeout"
                && K(new SocketException((int)SocketError.NetworkUnreachable)) == "network" && K(new AuthenticationException("tak.example.com")) == "tls" && K(new IOException("tak.example.com"), "tls") == "tls" && K(new Exception("tak.example.com")) == "other"
                && K(new CryptographicException("x")) == "certificate", "TAK Server: every failure is told by its kind, never by its text");
            check(nobody.Kind == "ready" && new TakServerProfile { Role = "manual" }.Kind == "typed" && new TakServerProfile { Role = "west" }.Kind == "mission", "TAK Server: where the account came from");
            check(TakServerLink.Explain(new AuthenticationException("A call to SSPI failed, see inner exception.", new Exception("the real reason."))) == "the secure connection failed (the real reason)"
                && TakServerLink.Explain(new IOException("timed out connecting")) == "timed out connecting", "TAK Server: a failed secure connection says why");
        }
        Registration(check, srvCert, ca, dir, enrollPort, subscriptions);
        enroll.Stop(); stream.Stop();
        try { Directory.Delete(dir, true); } catch { }
    }

    static bool Wait(Func<bool> done, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until && !done()) Thread.Sleep(25);
        return done();
    }

    /// <summary>
    /// The server learns a connection's uid from its first event whose contact has an endpoint and a callsign, and
    /// never changes it. A mission address counts only from a uid it knows and that is subscribed to the mission, and
    /// then reaches the mission's subscribers; a contact address reaches the connection with that uid.
    /// </summary>
    static void Registration(Action<bool, string> check, X509Certificate2 srvCert, X509Certificate2 ca, string dir, int enrollPort, ConcurrentDictionary<string, bool> subscriptions)
    {
        const string Mission = "ArmaTAK BLUFOR";
        using var relay = new Relay(srvCert, subscriptions);
        var profile = new TakServerProfile { Host = "127.0.0.1", EnrollPort = enrollPort, StreamPort = relay.Port, MissionPort = enrollPort, Username = "blue", Password = "secret", Role = "west" };
        string uidA = "uid-a";
        var storeA = new TrackStore(); var storeB = new TrackStore();
        using var a = new TakServerLink(storeA, dir) { ClientUid = () => uidA };
        using var b = new TakServerLink(storeB, dir) { ClientUid = () => "uid-b" };
        var happened = new ConcurrentQueue<string>(); a.Happened = happened.Enqueue;
        string Report(string uid) => TakFraming.SelfReport(new CotEvent { Uid = uid, Type = "a-f-G-U-C", Lat = 39.8, Lon = 25.2 }, "Call " + uid, "0.9.52");
        string Mark(string uid, double lat, string to = "") => CotWriter.For(new CotEvent { Uid = uid, Type = "b-m-p-s-m", Lat = lat, Lon = 25.2, Callsign = uid, DestUid = to });
        bool BHas(string uid, double lat) => Wait(() => storeB.Snapshot().Find(t => t.Event.Uid == uid && Math.Abs(t.Event.Lat - lat) < 1e-6) != null, 5);

        var parsed = CotParser.Parse(Report("uid-a"))[0];
        check(parsed.Endpoint == "*:-1:stcp" && parsed.Callsign == "Call uid-a", "TAK registration: our position report has a contact endpoint and callsign (" + parsed.Endpoint + ")");

        b.Use(profile);
        check(Wait(() => b.Connected), "TAK registration: the other player connects (" + b.Status + ")");
        b.SendSelf("uid-b", Report("uid-b"));
        check(Wait(() => relay.Knows("uid-b") && b.WhyNotShared(Mission) == null), "TAK registration: the server knows the other player and they are in the mission");
        a.Use(profile);
        check(Wait(() => a.Connected && a.PublishMission == Mission && subscriptions.ContainsKey("uid-a")), "TAK registration: connected, no position yet (" + a.Status + ")");

        // Without a position the server does not know us: a marker goes live, and is not remembered as in the mission.
        var inMission = new HashSet<string>();
        check(a.RegisteredUid == null && a.WhyNotShared(Mission) != null, "TAK registration: no uid before the first position report");
        check(a.SendShared(Mark("early", 39.1), out var into) && into == null, "TAK registration: a marker before our position is not addressed to the mission (" + into + ")");
        check(BHas("early", 39.1) && !relay.Dropped.Contains("early"), "TAK registration: and reaches the other player");
        check(a.SendMark("move-1", Mark("move-1", 39.2), false, inMission, out into) && into == null && BHas("move-1", 39.2), "TAK publish (no position): a placed mark arrives");
        check(a.SendMark("move-1", Mark("move-1", 39.21), true, inMission, out into) && into == null && BHas("move-1", 39.21) && inMission.Count == 0, "TAK publish (no position): moved and published, it arrives and is not recorded as in the mission");
        check(a.SendMark("move-1", Mark("move-1", 39.22), true, inMission, out into) && into == null && BHas("move-1", 39.22), "TAK publish (no position): and again");
        // An entry written by an older TABTAK, which recorded marks the server had dropped.
        inMission.Add("old-1");
        check(a.SendMark("old-1", Mark("old-1", 39.3), false, inMission, out into) && into == null && BHas("old-1", 39.3), "TAK publish (no position): a mark already listed by an older version still arrives");

        // A data package item carrying someone's endpoint must not become our identity.
        var item = CotParser.Parse("<event version=\"2.0\" uid=\"pkg-user\" type=\"a-f-G-U-C\" how=\"h-e\" time=\"2026-01-01T00:00:00Z\" start=\"2026-01-01T00:00:00Z\" stale=\"2026-01-01T00:01:00Z\"><point lat=\"39.4\" lon=\"25.2\" hae=\"0\"/><detail><contact callsign=\"Someone\" endpoint=\"*:-1:stcp\"/></detail></event>")[0];
        string published = null;
        a.PublishPackage(Mission, null, new[] { TakFraming.PackageItemCot(item, DateTime.UtcNow) }, r => published = r);
        check(Wait(() => published != null) && published.StartsWith("0 of 1 items into " + Mission) && published.Contains("1 sent live only"), "TAK publish (no position): a package says it did not go into the mission (" + published + ")");
        check(BHas("pkg-user", 39.4) && !relay.Knows("pkg-user"), "TAK registration: a package item does not register its uid");

        check(a.SendSelf("uid-a", Report("uid-a")) && a.RegisteredUid == "uid-a", "TAK registration: the first position report registers us");
        check(Wait(() => relay.Knows("uid-a") && a.WhyNotShared(Mission) == null), "TAK registration: the server has our uid and we are in the mission");
        check(a.SendMark("move-2", Mark("move-2", 39.5), false, inMission, out into) && into == null && BHas("move-2", 39.5), "TAK publish: a placed mark arrives");
        check(a.SendMark("move-2", Mark("move-2", 39.51), true, inMission, out into) && into == Mission && BHas("move-2", 39.51) && relay.Stored.Contains("move-2") && inMission.Contains("move-2"), "TAK publish: moved and published, it goes into the mission and reaches the user in it");
        check(a.SendMark("move-2", Mark("move-2", 39.52), true, inMission, out into) && into == Mission && BHas("move-2", 39.52), "TAK publish: moved and published again");
        check(a.SendMark("move-2", Mark("move-2", 39.53), false, inMission, out into) && into == Mission && BHas("move-2", 39.53), "TAK publish: a later move of a published mark follows it into the mission");
        check(a.SendMark("old-1", Mark("old-1", 39.31), false, inMission, out into) && into == Mission && BHas("old-1", 39.31) && relay.Stored.Contains("old-1"), "TAK publish: a mark listed by an older version goes into the mission now");
        check(a.SendShared(Mark("direct", 39.6, "uid-b"), out into) && BHas("direct", 39.6), "TAK registration: something sent to one contact reaches them");

        // Our uid changes (joining or leaving an Arma mission): connect again so the server learns it.
        int before = relay.Connections;
        uidA = "uid-a2";
        var started = DateTime.UtcNow;
        check(!a.SendSelf("uid-a2", Report("uid-a2")), "TAK registration: a changed uid is not sent over the old registration");
        check(Wait(() => relay.Connections == before + 1 && a.Connected && a.RegisteredUid == null), "TAK registration: the link connects again");
        check((DateTime.UtcNow - started).TotalSeconds < 1.8, "TAK registration: at once, without the retry wait");
        check(a.SendSelf("uid-a2", Report("uid-a2")) && Wait(() => relay.Knows("uid-a2") && subscriptions.ContainsKey("uid-a2") && a.WhyNotShared(Mission) == null), "TAK registration: the new uid is registered and subscribed");
        check(a.SendMark("move-2", Mark("move-2", 39.54), false, inMission, out into) && into == Mission && BHas("move-2", 39.54), "TAK registration: markers go into the mission under the new uid");
        check(a.LastError == "" && !happened.Any(h => h.StartsWith("drop") || h.StartsWith("fail")) && happened.Count(h => h == "connects") == 1, "TAK registration: not counted as a failure or a new connection (" + string.Join(", ", happened) + ")");

        // Flipping straight back: no second reconnect yet, and nothing is lost meanwhile.
        uidA = "uid-a";
        for (int i = 0; i < 3; i++) a.SendSelf("uid-a", Report("uid-a"));
        Thread.Sleep(1500);
        check(relay.Connections == before + 1 && a.Connected && a.RegisteredUid == "uid-a2", "TAK registration: a uid flipping back does not reconnect again at once");
        check(a.SendMark("move-2", Mark("move-2", 39.55), false, inMission, out into) && into == Mission && BHas("move-2", 39.55), "TAK registration: markers still arrive meanwhile");
        check(relay.Dropped.IsEmpty, "TAK registration: the server dropped nothing (" + string.Join(", ", relay.Dropped) + ")");

        // A full unit: after the connection drops, the missions are loaded some time later. A mark published
        // meanwhile arrives at once, and goes into the mission as soon as we have joined it.
        for (int i = 0; i < 70; i++) b.Send(Report("uid-other-" + i));
        check(Wait(() => storeA.Snapshot().Count(t => t.Event.Uid.StartsWith("uid-other-")) == 70), "TAK waiting: the others are heard");
        before = relay.Connections;
        relay.Kick("uid-a2");
        check(Wait(() => relay.Connections == before + 1 && a.Connected && a.RegisteredUid == null, 20), "TAK waiting: connected again after a drop (" + a.Status + ")");
        check(a.SendSelf("uid-a", Report("uid-a")) && a.WhyNotShared(Mission) != null, "TAK waiting: registered, the mission not joined yet");
        check(a.SendMark("waiting-1", Mark("waiting-1", 39.7), true, inMission, out into) && into == Mission && inMission.Contains("waiting-1"), "TAK waiting: a published mark is told it goes into the mission (" + into + ")");
        check(BHas("waiting-1", 39.7), "TAK waiting: and reaches the other player at once");
        check(Wait(() => relay.Stored.Contains("waiting-1")), "TAK waiting: and is stored once the mission is joined");
        check(relay.Dropped.IsEmpty, "TAK waiting: the server dropped nothing (" + string.Join(", ", relay.Dropped) + ")");
        a.Stop();
        check(a.RegisteredUid == null, "TAK registration: forgotten with the connection");
    }

    /// <summary>The streaming side of TAK Server 5.9, as far as registration and addressing go.</summary>
    /// <summary>One item to publish; whoever asks for the next one waits until the link is down.</summary>
    sealed class ThenDropped : System.Collections.ObjectModel.Collection<string>, IEnumerable<string>
    {
        readonly Action _dropped;
        public ThenDropped(string item, Action dropped) { Add(item); _dropped = dropped; }
        IEnumerator<string> IEnumerable<string>.GetEnumerator() { yield return this[0]; _dropped(); }
    }

    sealed class Relay : IDisposable
    {
        class Client { public TcpClient Tcp; public SslStream Ssl; public string Uid; }
        readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
        readonly List<Client> _clients = new List<Client>();
        readonly ConcurrentDictionary<string, bool> _subscriptions;
        public readonly ConcurrentQueue<string> Stored = new ConcurrentQueue<string>(), Dropped = new ConcurrentQueue<string>();
        public int Connections;
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public bool Knows(string uid) { lock (_clients) return _clients.Any(c => c.Uid == uid); }

        /// <summary>Ends a player's connection, as a server does.</summary>
        public void Kick(string uid) { lock (_clients) foreach (var c in _clients.Where(c => c.Uid == uid)) c.Tcp.Close(); }

        public Relay(X509Certificate2 cert, ConcurrentDictionary<string, bool> subscriptions)
        {
            _subscriptions = subscriptions;
            _listener.Start();
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var tcp = _listener.AcceptTcpClient();
                        new Thread(() => { try { Serve(tcp, cert); } catch { } }) { IsBackground = true }.Start();
                    }
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        void Serve(TcpClient tcp, X509Certificate2 cert)
        {
            using var _tcp = tcp;
            using var ssl = new SslStream(tcp.GetStream(), false, (s, c, chain, errors) => c != null);
            ssl.AuthenticateAsServer(cert, true, SslProtocols.Tls12, false);
            var me = new Client { Tcp = tcp, Ssl = ssl };
            lock (_clients) { _clients.Add(me); Connections++; }
            try
            {
                var sb = new StringBuilder(); var buf = new byte[8192]; int n;
                while ((n = ssl.Read(buf, 0, buf.Length)) > 0)
                {
                    sb.Append(Encoding.UTF8.GetString(buf, 0, n));
                    foreach (var xml in TakFraming.TakeEvents(sb)) Route(me, xml);
                }
            }
            finally { lock (_clients) _clients.Remove(me); }
        }

        void Route(Client from, string xml)
        {
            var e = XElement.Parse(xml);
            if ((string)e.Attribute("type") == "t-x-c-t") return;
            string uid = (string)e.Attribute("uid");
            var contact = e.Element("detail")?.Element("contact");
            var dests = e.Element("detail")?.Element("marti")?.Elements("dest").ToList() ?? new List<XElement>();
            lock (_clients)
            {
                if (from.Uid == null && contact?.Attribute("endpoint") != null && contact.Attribute("callsign") != null) from.Uid = uid;
                IEnumerable<Client> to = _clients.Where(c => c != from);
                if (dests.Any(d => d.Attribute("mission") != null))
                {
                    if (from.Uid == null || !_subscriptions.ContainsKey(from.Uid)) { Dropped.Enqueue(uid); return; }
                    Stored.Enqueue(uid);
                    to = to.Where(c => c.Uid != null && _subscriptions.ContainsKey(c.Uid));
                }
                else if (dests.Count > 0)
                {
                    to = to.Where(c => dests.Any(d => (string)d.Attribute("uid") == c.Uid)).ToList();
                    if (!to.Any()) { Dropped.Enqueue(uid); return; }
                }
                var bytes = Encoding.UTF8.GetBytes(xml);
                foreach (var c in to.ToList()) try { c.Ssl.Write(bytes); c.Ssl.Flush(); } catch { }
            }
        }

        public void Dispose() => _listener.Stop();
    }

    static (string, string, Dictionary<string, string>, byte[]) ReadHttp(Stream s)
    {
        var head = new List<byte>();
        while (true)
        {
            int b = s.ReadByte(); if (b < 0) break; head.Add((byte)b);
            int n = head.Count;
            if (n >= 4 && head[n - 4] == 13 && head[n - 3] == 10 && head[n - 2] == 13 && head[n - 1] == 10) break;
        }
        var lines = Encoding.ASCII.GetString(head.ToArray()).Split("\r\n");
        var first = lines[0].Split(' ');
        var headers = new Dictionary<string, string>();
        foreach (var l in lines[1..]) { int i = l.IndexOf(':'); if (i > 0) headers[l[..i].Trim().ToLowerInvariant()] = l[(i + 1)..].Trim(); }
        byte[] body = Array.Empty<byte>();
        if (headers.TryGetValue("content-length", out var cl) && int.TryParse(cl, out int len) && len > 0)
        {
            body = new byte[len]; int read = 0;
            while (read < len) { int r = s.Read(body, read, len - read); if (r <= 0) break; read += r; }
        }
        return (first[0], first.Length > 1 ? first[1] : "", headers, body);
    }
}
