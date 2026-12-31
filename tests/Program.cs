using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using ArmaTakMap;

static partial class T
{
    static int fails, passes;
    static void Check(bool ok, string what) { if (ok) passes++; else { fails++; Console.WriteLine("FAIL: " + what); } }
    static int Count(string s, string part) { int n = 0; for (int i = s.IndexOf(part, StringComparison.Ordinal); i >= 0; i = s.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++; return n; }
    static bool Near(double a, double b, double tol) => Math.Abs(a - b) <= tol;

    static int Main(string[] args)
    {
        string data = args.Length > 0 ? args[0] : "data";

        RouteTests();
        RoadTests();

        // --- MGRS (reference values from NGA/GeoTrans) ---
        Check(Mgrs.FromLatLon(38.8895, -77.0352) == "18S UJ 23486 06483", "MGRS Washington: " + Mgrs.FromLatLon(38.8895, -77.0352));
        Check(Mgrs.FromLatLon(0, 0) == "31N AA 66021 00000", "MGRS 0,0: " + Mgrs.FromLatLon(0, 0));
        Check(Mgrs.FromLatLon(51.5007, -0.1246).StartsWith("30U XC 99"), "MGRS London: " + Mgrs.FromLatLon(51.5007, -0.1246));
        Check(Mgrs.FromLatLon(-33.8568, 151.2153).StartsWith("56H LH 3"), "MGRS Sydney: " + Mgrs.FromLatLon(-33.8568, 151.2153));

        // --- v0.9.33: MGRS back to lat/lon, Go to parsing, grid lines ---
        foreach (var (la0, lo0) in new[] { (38.8895, -77.0352), (32.45, 36.6), (39.8, 25.2), (-33.8568, 151.2153), (0.0005, 0.0005), (-0.2, 36.01), (51.5007, -0.1246), (71.5, -150.3), (-79.5, 10.0), (35.99, 35.999) })
        {
            string g = Mgrs.FromLatLon(la0, lo0);
            var pl = GoToParser.Parse(g, double.NaN, double.NaN, out string perr);
            Check(pl != null && GeoMath.Distance(la0, lo0, pl.Lat, pl.Lon) < 1.5, $"MGRS round trip {la0},{lo0} {g} -> {(pl == null ? perr : pl.Lat + "," + pl.Lon)}");
            int z = Mgrs.ZoneOf(la0, lo0);
            Mgrs.ToUtm(la0, lo0, z, out double ue, out double un);
            Mgrs.FromUtm(z, ue, la0 < 0 ? un - 10000000 : un, out double bla, out double blo);
            Check(Near(bla, la0, 1e-7) && Near(blo, lo0, 1e-7), $"UTM inverse {la0},{lo0}");
        }
        var wash = GoToParser.Parse("18SUJ2348606483", double.NaN, double.NaN, out _);
        Check(wash != null && GeoMath.Distance(38.8895, -77.0352, wash.Lat, wash.Lon) < 1.5 && wash.Precision == 1, "Go to: full grid without spaces");
        var w4 = GoToParser.Parse("18S UJ 23 06", double.NaN, double.NaN, out _);
        Check(w4 != null && w4.Precision == 1000 && w4.Text.StartsWith("18S UJ 23 06") && GeoMath.Distance(38.8895, -77.0352, w4.Lat, w4.Lon) < 1000, "Go to: 4-figure grid is the 1 km square: " + w4?.Text);
        var wsq = GoToParser.Parse("uj 2348 0648", 38.9, -77.1, out _);
        Check(wsq != null && wsq.Precision == 10 && GeoMath.Distance(38.8895, -77.0352, wsq.Lat, wsq.Lon) < 15, "Go to: square letters taken near the reference");
        var wd = GoToParser.Parse("2348 0648", 38.95, -77.2, out _);
        Check(wd != null && GeoMath.Distance(38.8895, -77.0352, wd.Lat, wd.Lon) < 15, "Go to: digits only, square nearest the reference");
        // Digits only near a square edge pick the neighbouring square when it is nearer (ref just west of the UJ/VJ edge).
        string edge = Mgrs.FromLatLon(32.45, 36.6);   // Salkhad
        var sal = GoToParser.Parse(edge.Substring(4).Replace(" ", ""), 32.46, 36.61, out _);
        Check(sal != null && GeoMath.Distance(32.45, 36.6, sal.Lat, sal.Lon) < 2, "Go to: 10 digits near Salkhad: " + edge);
        Check(GoToParser.Parse("18S AJ 123 456", 0, 0, out string bad) == null && bad.Contains("not a 100 km square"), "Go to: wrong column letter refused");
        Check(GoToParser.Parse("18S UJ 123 45", 0, 0, out bad) == null && bad.Contains("as many"), "Go to: odd figures refused");
        Check(GoToParser.Parse("123", 32, 36, out bad) == null, "Go to: odd digits refused");
        Check(GoToParser.Parse("1234", double.NaN, double.NaN, out bad) == null && bad.Contains("zone"), "Go to: partial grid needs a position");
        foreach (var (txt, la1, lo1) in new[] { ("32.4512, 36.6012", 32.4512, 36.6012), ("32.4512 36.6012", 32.4512, 36.6012), ("-33.85 151.21", -33.85, 151.21),
                                               ("32.4512N 36.6012E", 32.4512, 36.6012), ("N32.4512 E36.6012", 32.4512, 36.6012), ("33.85S 70.5W", -33.85, -70.5),
                                               ("32°27'04\"N 36°36'04\"E", 32 + 27 / 60.0 + 4 / 3600.0, 36 + 36 / 60.0 + 4 / 3600.0),
                                               ("32 27 04 N 36 36 04 E", 32 + 27 / 60.0 + 4 / 3600.0, 36 + 36 / 60.0 + 4 / 3600.0),
                                               ("32°27.5'N 36°36.25'E", 32 + 27.5 / 60, 36 + 36.25 / 60), ("36.6E 32.45N", 32.45, 36.6) })
        {
            var pl = GoToParser.Parse(txt, 0, 0, out string le);
            Check(pl != null && pl.Precision == 0 && Near(pl.Lat, la1, 1e-6) && Near(pl.Lon, lo1, 1e-6), $"Go to lat/lon '{txt}' -> {(pl == null ? le : pl.Lat + "," + pl.Lon)}");
        }
        Check(GoToParser.Parse("Alpha 1-1", 32, 36, out _) == null, "Go to: a callsign is not a place");
        Check(GoToParser.Parse("91.0, 10.0", 32, 36, out _) == null, "Go to: latitude over 90 refused");

        Check(MgrsGrid.SpacingFor(1, 70) == 100 && MgrsGrid.SpacingFor(10, 70) == 1000 && MgrsGrid.SpacingFor(100, 70) == 10000
              && MgrsGrid.SpacingFor(1400, 70) == 100000 && MgrsGrid.SpacingFor(5000, 70) == 0, "grid spacing by scale");
        Check(MgrsGrid.EdgeLabel(634000, 1000) == "34" && MgrsGrid.EdgeLabel(634500, 100) == "345" && MgrsGrid.EdgeLabel(630000, 10000) == "3"
              && MgrsGrid.EdgeLabel(3600000, 1000) == "00" && MgrsGrid.EdgeLabel(-120000, 1000) == "80", "grid edge labels");
        Check(MgrsGrid.LevelOf(600000) == 1 && MgrsGrid.LevelOf(630000) == 2 && MgrsGrid.LevelOf(634000) == 3 && MgrsGrid.LevelOf(634500) == 4, "grid line levels");
        {
            // Salkhad, about 12 x 9 km at 1 km spacing.
            var gr = MgrsGrid.Build(32.50, 32.42, 36.55, 36.68, 1000);
            var es = gr.Lines.Where(l => l.Level > 0 && l.Easting).ToList(); var ns = gr.Lines.Where(l => l.Level > 0 && !l.Easting).ToList();
            Check(es.Count >= 11 && es.Count <= 16 && ns.Count >= 8 && ns.Count <= 13, $"grid 1 km lines over Salkhad: {es.Count} eastings, {ns.Count} northings");
            bool onLine = true;
            foreach (var l in es.Concat(ns))
                foreach (var part in l.Parts)
                    foreach (var (pla, plo) in part)
                    {
                        Mgrs.ToUtm(pla, plo, l.Zone, out double ee, out double nn);
                        if (Math.Abs((l.Easting ? ee : nn) - l.Value) > 0.5) onLine = false;
                    }
            Check(onLine, "grid lines stay on their easting/northing");
            Check(gr.Lines.All(l => l.Level == 0 || l.Value % 1000 == 0), "grid lines on whole km");
            Check(gr.Cells.Count == 0, "no square letters at 1 km spacing");
            // Across the 36°E zone edge: zone 36 lines end at it, zone 37 lines start there, and the edge is drawn.
            var gz = MgrsGrid.Build(32.6, 32.3, 35.8, 36.2, 10000);
            Check(gz.Lines.Any(l => l.Level == 0 && l.Easting && l.Value == 36), "zone edge drawn at 36E");
            Check(gz.Lines.Where(l => l.Zone == 36).SelectMany(l => l.Parts).SelectMany(p => p).All(q => q.Lon <= 36 + 1e-6)
                  && gz.Lines.Where(l => l.Zone == 37).SelectMany(l => l.Parts).SelectMany(p => p).All(q => q.Lon >= 36 - 1e-6), "grid lines cut at the zone edge");
            Check(gz.Lines.Any(l => l.Zone == 36) && gz.Lines.Any(l => l.Zone == 37), "both zones have lines");
            var gbig = MgrsGrid.Build(33.5, 31.5, 35, 38, 10000);
            string salSq = Mgrs.FromLatLon(32.45, 36.6).Substring(4, 2);
            Check(gbig.Cells.Any(c => c.Text == salSq && GeoMath.Distance(c.Lat, c.Lon, 32.45, 36.6) < 80000), "100 km square letters at 10 km spacing (" + salSq + ")");
            var gzd = MgrsGrid.Build(40, 25, 30, 45, 0);
            Check(gzd.Cells.Any(c => c.Text == "37S") && gzd.Lines.All(l => l.Level == 0), "grid zone designations when zoomed out");
            var geq = MgrsGrid.Build(0.3, -0.3, 36.2, 36.5, 10000);
            Check(geq.Lines.Any(l => !l.Easting && l.Value == 0) && geq.Lines.Where(l => l.Easting && l.Level > 0).All(l => l.Parts.Count == 1), "grid runs across the equator");
        }

        // --- GARS ---
        {
            // Values from another GARS implementation (pygeodesy), and the published example 006AG39.
            foreach (var (gla, glo, want) in new[] { (-86.96, -177.3, "006AG39"), (39.853, 25.208, "411LV16"), (38.8893, -77.0502, "206LT26"),
                     (-33.8568, 151.2153, "663ES36"), (0.01, 0.01, "361HN37"), (-0.01, -0.01, "360HM23"), (71.3, -156.8, "047PL19") })
                Check(GarsGrid.FromLatLon(gla, glo) == want && GarsGrid.FromLatLon(gla, glo, 15) == want.Substring(0, 6) && GarsGrid.FromLatLon(gla, glo, 30) == want.Substring(0, 5),
                    $"GARS at {gla}, {glo}: {want} (got {GarsGrid.FromLatLon(gla, glo)})");
            Check(GarsGrid.FromLatLon(-90, -180) == "001AA37" && GarsGrid.FromLatLon(90, 179.99) == "720QZ23" && GarsGrid.FromLatLon(0, 180) == GarsGrid.FromLatLon(0, -180), "GARS at the corners of the world");
            Check(GarsGrid.StepFor(100, 80) == 0 && GarsGrid.StepFor(200, 80) == 30 && GarsGrid.StepFor(400, 80) == 15 && GarsGrid.StepFor(1000, 80) == 5, "GARS cell size by scale");
            foreach (int step in GarsGrid.Steps)
            {
                var gg = GarsGrid.Build(40.3, 39.4, 24.7, 25.9, step);
                Check(gg.Cells.Count > 0 && gg.Cells.All(c => c.Text == GarsGrid.FromLatLon((c.North + c.South) / 2, (c.West + c.East) / 2, step) && c.Text == GarsGrid.FromLatLon(c.South, c.West, step)),
                    $"GARS {step} minute cells are named for what is inside them ({gg.Cells.Count})");
                Check(gg.Lines.All(l => l.Step >= step) && gg.Lines.Any(l => l.Meridian && l.Step == 30 && l.Value == 25), $"GARS {step} minute lines, with the 30 minute one at 25E");
            }
            Check(GarsGrid.Build(90, 88, 179, 200, 30).Cells.All(c => c.East <= 180 && c.North <= 90), "GARS cells stop at 180 degrees and the pole");
        }

        // --- Web Mercator round trip ---
        WebMercator.ToPixel(39.8, 25.3, 12.5, out double px, out double py);
        WebMercator.FromPixel(px, py, 12.5, out double la, out double lo);
        Check(Near(la, 39.8, 1e-9) && Near(lo, 25.3, 1e-9), "mercator round trip");

        // --- Emergency alerts (v0.9.32): ATAK's form out, ATAK's (and our own) read back ---
        {
            var tic = Emergency.ByCode("tic");
            string ax = Emergency.AlertCot(tic, "ANDROID-me", "a-f-G-U-C-I", "Alpha 1-1", 32.49, 36.71, 812.4);
            var ae = CotParser.Parse(ax).Single();
            Check(ae.Uid == "ANDROID-me-9-1-1" && ae.Type == "b-a-o-opn" && ae.How == "h-g-i-g-o" && ae.Callsign == "Alpha 1-1-Alert" && ae.ParentUid == "ANDROID-me", "emergency: ATAK uid, type, how, contact, link");
            Check((string)ae.Detail.Element("emergency").Attribute("type") == "In Contact" && ae.Detail.Element("emergency").Value == "Alpha 1-1", "emergency: <emergency type=\"In Contact\">callsign</emergency>");
            Check(Near((ae.Stale - ae.Time).TotalSeconds, 10, 0.01) && Emergency.IsEmergency(ae) && !Emergency.IsCancel(ae), "emergency: 10 s stale, read as an alert");
            var ce = CotParser.Parse(Emergency.CancelCot("ANDROID-me", "a-f-G-U-C-I", "Alpha 1-1", 32.49, 36.71, double.NaN)).Single();
            Check(ce.Uid == "ANDROID-me-9-1-1" && ce.Type == "b-a-o-can" && Emergency.IsCancel(ce) && (string)ce.Detail.Element("emergency").Attribute("cancel") == "true", "emergency: cancel is b-a-o-can, same uid, cancel=true");
            Check(Emergency.ByCode("911").CotType == "b-a-o-tbl" && Emergency.ByCode("bell").CotType == "b-a-o-pan", "emergency: 911 b-a-o-tbl, ring the bell b-a-o-pan");

            var sosStore = new TrackStore();
            int raised = 0, cancelled = 0;
            sosStore.Emergencies.Raised += a => raised++;
            sosStore.Emergencies.Cancelled += a => cancelled++;
            sosStore.Apply(ae, FeedRole.Team);
            sosStore.Apply(CotParser.Parse(ax).Single(), FeedRole.Team);   // the 5-second repeat
            var al = sosStore.Emergencies.Snapshot();
            Check(al.Count == 1 && raised == 1 && al[0].Callsign == "Alpha 1-1" && al[0].Name == "TROOPS IN CONTACT" && Near(al[0].Lat, 32.49, 1e-9), "emergency: board holds one alert, raised once for its repeats");
            Check(sosStore.Snapshot().Count == 0, "emergency: not put on the map as a marker");
            string atak911 = "<event version=\"2.0\" uid=\"ANDROID-x-9-1-1\" type=\"b-a-o-tbl\" how=\"h-g-i-g-o\" time=\"2026-12-16T10:00:00Z\" start=\"2026-12-16T10:00:00Z\" stale=\"2026-12-16T10:00:10Z\"><point lat=\"1\" lon=\"2\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/><detail><link uid=\"ANDROID-x\" type=\"a-f-G-U-C\" relation=\"p-p\"/><contact callsign=\"JUMP-Alert\"/><emergency type=\"911 Alert\">JUMP</emergency></detail></event>";
            sosStore.Apply(CotParser.Parse(atak911).Single(), FeedRole.Team);
            Check(sosStore.Emergencies.Snapshot().Count == 2 && raised == 2 && sosStore.Emergencies.Snapshot().Any(a => a.Name == "911 ALERT" && a.Callsign == "JUMP"), "emergency: an ATAK 911 alert is read");
            sosStore.Apply(ce, FeedRole.Team);
            Check(sosStore.Emergencies.Snapshot().Count == 1 && cancelled == 1, "emergency: the cancel takes it down");
            sosStore.Apply(CotParser.Parse("<event version=\"2.0\" uid=\"d1\" type=\"t-x-d-d\" how=\"h-g-i-g-o\" time=\"2026-12-16T10:00:00Z\" start=\"2026-12-16T10:00:00Z\" stale=\"2026-12-16T10:01:00Z\"><point lat=\"0\" lon=\"0\" hae=\"0\" ce=\"0\" le=\"0\"/><detail><link uid=\"ANDROID-x-9-1-1\" relation=\"none\" type=\"b-a-o-tbl\"/></detail></event>").Single(), FeedRole.Team);
            Check(sosStore.Emergencies.Snapshot().Count == 0, "emergency: a delete for its uid takes it down too");
            sosStore.Emergencies.OwnUid = () => "ANDROID-me-9-1-1";
            sosStore.Apply(CotParser.Parse(ax).Single(), FeedRole.Team);
            Check(sosStore.Emergencies.Snapshot().Count == 0, "emergency: a copy of our own alert coming back is not shown as someone else's");
        }

        // --- Video feeds on items (v0.9.35): a pilot's TGP stream on their aircraft, ATAK's <__video> ---
        {
            string arma = "<event version=\"2.0\" uid=\"pilot-1\" type=\"a-f-A-M-F-A\" how=\"m-g\" time=\"2026-12-17T03:00:00Z\" start=\"2026-12-17T03:00:00Z\" stale=\"2026-12-17T03:05:00Z\"><point lat=\"32.4\" lon=\"36.7\" hae=\"1500\" ce=\"1\" le=\"1\"/><detail><contact callsign=\"Hawg 1 (A-10C)\"/><__video><ConnectionEntry protocol=\"rtsp\" path=\"/8d8e30cb-202b-4772-b50e-687651b317e3\" address=\"video.example.org\" port=\"8554\" uid=\"pilot-1\" alias=\"Hawg 1 (A-10C)\" roverPort=\"-1\" rtspReliable=\"0\" ignoreEmbeddedKLV=\"False\" networkTimeout=\"0\" bufferTime=\"-1\"/></__video></detail></event>";
            var pv = CotParser.Parse(arma).Single();
            Check(pv.Video != null && pv.Video.Url == "rtsp://video.example.org:8554/8d8e30cb-202b-4772-b50e-687651b317e3" && pv.Video.Alias == "Hawg 1 (A-10C)", "video: ArmaTAK's ConnectionEntry gives the stream address");
            var vOld = CotParser.Parse(System.Text.RegularExpressions.Regex.Replace(arma, "<__video>.*</__video>", "<__video url=\"rtsp://user@10.0.0.5:8554/live/tgp\"/>")).Single();
            Check(vOld.Video != null && vOld.Video.Url == "rtsp://10.0.0.5:8554/live/tgp", "video: the older <__video url> form is read too (no login kept in the address)");
            var raw = CotParser.Parse(arma.Replace("protocol=\"rtsp\"", "protocol=\"raw\"").Replace("path=\"/8d8e30cb-202b-4772-b50e-687651b317e3\"", "path=\"\"").Replace("address=\"video.example.org\"", "address=\"239.1.1.1\"").Replace("port=\"8554\"", "port=\"5000\"")).Single();
            Check(raw.Video != null && raw.Video.Url == "udp://239.1.1.1:5000", "video: ATAK's raw UDP stream becomes udp://");
            foreach (var vBad in new[] { "<__video url=\"file:///C:/Windows/notepad.exe\"/>", "<__video url=\"C:\\evil.exe\"/>", "<__video url=\"rtsp://host:8554/a b\"/>", "<__video url=\"rtsp://ho&quot;st:8554/a\"/>", "<__video url=\"rtsp://host:99999/a\"/>", "<__video></__video>" })
                Check(CotParser.Parse(System.Text.RegularExpressions.Regex.Replace(arma, "<__video>.*</__video>", vBad)).Single().Video == null, "video: refused / none: " + vBad);
            var self = new CotEvent { Uid = "SELF-1", Type = "a-f-G-U-C", Lat = 32.4, Lon = 36.7, Video = pv.Video };
            string rep = TakFraming.SelfReport(self, "Hawg 1", "0.9.35");
            var vBack = CotParser.Parse(rep).Single();
            Check(vBack.Video != null && vBack.Video.Url == pv.Video.Url && rep.Contains("uid=\"SELF-1\" alias=\"Hawg 1\""), "video: our own PLI to the TAK Server carries the stream ArmaTAK put on our position");
            Check(!TakFraming.SelfReport(new CotEvent { Uid = "SELF-1", Type = "a-f-G-U-C" }, "Me", "0.9.35").Contains("__video"), "video: no stream, no <__video> on our PLI");
            Check(VideoFeed.PlayerArgs(@"C:\ff\ffplay.exe", pv.Video, "Hawg \"1\"") == "-rtsp_transport tcp -fflags nobuffer -window_title \"Hawg 1\" \"rtsp://video.example.org:8554/8d8e30cb-202b-4772-b50e-687651b317e3\"", "video: ffplay arguments (RTSP over TCP, quotes stripped from the title)");
            Check(VideoFeed.PlayerArgs(@"C:\Program Files\VideoLAN\VLC\vlc.exe", vOld.Video, "T").StartsWith("--rtsp-tcp --network-caching=300"), "video: VLC arguments");

            // v0.9.40: the built-in window's decoder.
            string da = VideoFeed.DecoderArgs(pv.Video);
            Check(da.Contains("-rtsp_transport tcp -i \"" + pv.Video.Url + "\"") && da.EndsWith("-c:v bmp -pix_fmt bgra -f image2pipe pipe:1"), "video: the decoder reads RTSP over TCP and writes BMP pictures to the pipe");
            string white = da.Substring(da.IndexOf("-protocol_whitelist ")).Split(' ')[1];
            Check(!white.Split(',').Any(w => w == "file" || w == "concat" || w == "data" || w == "pipe" || w == "subfile"), "video: a stream can't make the decoder open files on this PC");
            Check(!VideoFeed.DecoderArgs(raw.Video).Contains("rtsp_transport"), "video: RTSP options only for RTSP");
            bool refused = false; try { VideoFeed.DecoderArgs(new VideoFeed { Protocol = "file", Address = "x" }); } catch (ArgumentException) { refused = true; }
            Check(refused, "video: the decoder is never given an address that isn't a stream");
            string vdir = Path.Combine(Path.GetTempPath(), "tabtak-video-" + Guid.NewGuid().ToString("N")), vexe = Path.DirectorySeparatorChar == '\\' ? "ffmpeg.exe" : "ffmpeg";
            Directory.CreateDirectory(Path.Combine(vdir, "video"));
            string own = Path.Combine(vdir, "video", vexe), beside = Path.Combine(vdir, vexe), set = Path.Combine(vdir, "mine.exe");
            foreach (var x in new[] { own, beside, set }) File.WriteAllText(x, "");
            Check(VideoFeed.FindDecoder("", "rtsp", vdir) == own, "video: the ffmpeg that comes with TABTAK is used first");
            Check(VideoFeed.FindDecoder("", "srt", vdir) == beside, "video: SRT needs a full ffmpeg (TABTAK's small one has no SRT)");
            Check(VideoFeed.FindDecoder(set, "rtsp", vdir) == set, "video: VideoDecoder= wins");
            Directory.Delete(vdir, true);
            Check(VideoFeed.Explain("[rtsp @ 0x1] method DESCRIBE failed: 404 Not Found", pv.Video, false) == "Nobody is sending this stream right now.", "video: 404 from the server means nobody is sending");
            Check(VideoFeed.Explain("method DESCRIBE failed: 401 Unauthorized", pv.Video, false).Contains("login"), "video: 401 means a login is needed");
            Check(VideoFeed.Explain("", pv.Video, true) == "The stream stopped.", "video: an ordinary end is said plainly");
            Check(VideoProbe.FromStatusLine("RTSP/1.0 200 OK") == StreamState.Live && VideoProbe.FromStatusLine("HTTP/1.1 404 Not Found") == StreamState.Off
                  && VideoProbe.FromStatusLine("RTSP/1.0 401 Unauthorized") == StreamState.NeedsLogin && VideoProbe.FromStatusLine("garbage") == StreamState.NoAnswer
                  && VideoProbe.FromStatusLine("RTSP/1.0 301 Moved") == StreamState.CannotCheck, "video list: what a server's answer means");
            Check(VideoProbe.Check(raw.Video) == StreamState.CannotCheck, "video list: a UDP stream can't be asked about");

            // A read login: the DCS gateway has it only in the url attribute. It plays, and is never in anything read.
            const string secret = "Zq9-secret";
            var pl = CotParser.Parse(arma.Replace("<__video>", "<__video url=\"rtsp://viewer:" + secret + "%21@video.example.org:8554/8d8e30cb-202b-4772-b50e-687651b317e3\">")).Single().Video;
            Check(pl != null && pl.Login == "viewer:" + secret + "%21" && pl.Alias == "Hawg 1 (A-10C)" && pl.PlayUrl == "rtsp://viewer:" + secret + "%21@video.example.org:8554/8d8e30cb-202b-4772-b50e-687651b317e3",
                  "video login: the url with a login comes before ConnectionEntry, which keeps the name");
            Check(VideoFeed.DecoderArgs(pl).Contains("-i \"" + pl.PlayUrl + "\""), "video login: TABTAK's decoder gets it");
            var seen = new[] { pl.Url, pl.ToDetailXml("u", "a"), VideoFeed.PlayerArgs("vlc.exe", pl, "t"), VideoFeed.PlayerArgs("ffplay.exe", pl, "t"), VideoFeed.PlayerArgs("other.exe", pl, "t"),
                               VideoFeed.Explain("rtsp://viewer:" + secret + "@video.example.org: 401 Unauthorized", pl, false), VideoFeed.Explain("viewer:" + secret + " timed out", pl, false) };
            Check(seen.All(t => !t.Contains(secret)), "video login: not in the shown address, our own PLI, another player's command line or the reasons shown");
            var breaking = VideoFeed.Parse("rtsp://a\" -y out:pw@10.0.0.5:8554/x");
            Check(breaking != null && breaking.Login == "" && breaking.PlayUrl == breaking.Url, "video login: one that could break out of the command line is dropped");
            var stub = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); stub.Start();
            string asked = "";
            var answering = new System.Threading.Thread(() =>
            {
                using (var c = stub.AcceptTcpClient())
                {
                    var s = c.GetStream(); var buf = new byte[2048]; int n = s.Read(buf, 0, buf.Length); asked = System.Text.Encoding.ASCII.GetString(buf, 0, n);
                    var ok = System.Text.Encoding.ASCII.GetBytes("RTSP/1.0 200 OK\r\n\r\n"); s.Write(ok, 0, ok.Length);
                }
            });
            answering.Start();
            var state = VideoProbe.Check(VideoFeed.Parse("rtsp://viewer:" + secret + "%21@127.0.0.1:" + ((System.Net.IPEndPoint)stub.LocalEndpoint).Port + "/pod"));
            answering.Join(5000); stub.Stop();
            Check(state == StreamState.Live && !asked.Contains(secret) && asked.Contains("\r\nAuthorization: Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("viewer:" + secret + "!")) + "\r\n"),
                  "video login: the question to the server carries it in the header, not in the address");
        }

        // --- MEDEVAC / CASEVAC requests (v0.9.34): ATAK's b-r-f-h-c + <_medevac_> out and back in ---
        {
            var med = new Medevac
            {
                Title = "CASEVAC 2", Casevac = true, Callsign = "Dustoff", Freq = "38.90", Urgent = 2, Routine = 1, Hoist = true, Litter = 2, Ambulatory = 1,
                Security = 1, Marking = 2, UsMilitary = 3, Slope = true, SlopeDir = "E", Obstacles = "wires N", Remarks = "smoke on request",
                SenderUid = "ANDROID-me", SenderCallsign = "Alpha 1-1",
            };
            med.ZMists.Add(new Medevac.ZMist { Title = "ZMIST1", Z = "AB1234", M = "GSW", I = "left leg", S = "pale <cold>", T = "TQ 1120" });
            var mev = new CotEvent { Uid = "TABTAK-med-1", Type = Medevac.CotType, Lat = 32.49, Lon = 36.71, Hae = 812.4, Callsign = med.Callsign, Medevac = med };
            string mx = CotWriter.For(mev);
            var mback = CotParser.Parse(mx).Single();
            var mx2 = System.Xml.Linq.XDocument.Parse(mx).Root;
            var mdet = mx2.Element("detail").Element("_medevac_");
            Check(mback.Type == "b-r-f-h-c" && mback.How == "h-g-i-g-o" && mback.Callsign == "Dustoff" && mback.ParentUid == "ANDROID-me" && mback.Medevac != null, "medevac: ATAK type b-r-f-h-c, line 2 call sign as contact callsign, link to the sender");
            Check((string)mdet.Attribute("casevac") == "true" && (string)mdet.Attribute("title") == "CASEVAC 2" && (string)mdet.Attribute("freq") == "38.90"
                  && (string)mdet.Attribute("urgent") == "2" && mdet.Attribute("priority") == null && (string)mdet.Attribute("routine") == "1", "medevac: title, casevac, freq, line 3 counts as ATAK writes them (zero left out)");
            Check((string)mdet.Attribute("hoist") == "true" && mdet.Attribute("equipment_none") == null && (string)mdet.Attribute("litter") == "2" && (string)mdet.Attribute("ambulatory") == "1"
                  && (string)mdet.Attribute("security") == "1" && (string)mdet.Attribute("hlz_marking") == "2" && (string)mdet.Attribute("us_military") == "3", "medevac: lines 4-8 in ATAK's attribute names and indexes");
            Check((string)mdet.Attribute("terrain_slope") == "true" && (string)mdet.Attribute("terrain_slope_dir") == "E" && mdet.Attribute("terrain_none") == null && (string)mdet.Attribute("obstacles") == "wires N", "medevac: line 9 slope with direction, HLZ obstacles");
            var zm = mdet.Element("zMistsMap")?.Element("zMist");
            Check(zm != null && (string)zm.Attribute("title") == "ZMIST1" && (string)zm.Attribute("m") == "GSW" && (string)zm.Attribute("s") == "pale <cold>", "medevac: ZMIST card in <zMistsMap><zMist/>, text escaped");
            var mb = mback.Medevac;
            Check(mb.Title == "CASEVAC 2" && mb.Casevac && mb.Urgent == 2 && mb.Routine == 1 && mb.Hoist && !mb.EquipNone && mb.Litter == 2 && mb.Security == 1 && mb.Marking == 2
                  && mb.UsMilitary == 3 && mb.Slope && mb.SlopeDir == "E" && mb.ZMists.Count == 1 && mb.ZMists[0].T == "TQ 1120" && mb.SenderCallsign == "Alpha 1-1", "medevac: reads back what it wrote");
            Check(mback.DisplayName == "CASEVAC 2" && Near(mback.Hae, 812.4, 0.05) && (mback.Stale - mback.Time).TotalDays > 300, "medevac: labelled with its title, ground height kept, never stale (a mark)");
            var lines = mb.Lines(mback.Lat, mback.Lon, mback.Hae);
            Check(lines.Count >= 9 && lines[0].StartsWith("1  Location: ") && lines[0].Contains("ft MSL") && lines[2] == "3  Precedence: 2 x A Urgent, 1 x C Routine" && lines[5].StartsWith("6  Security: P"), "medevac: readout lines, elevation in ft MSL");
            // ATAK's own form (as MedicalDetailHandler writes it), no TABTAK extras.
            string atakMed = "<event version=\"2.0\" uid=\"8c2a\" type=\"b-r-f-h-c\" how=\"h-g-i-g-o\" time=\"2026-12-16T10:00:00Z\" start=\"2026-12-16T10:00:00Z\" stale=\"2026-12-18T10:00:00Z\"><point lat=\"32.5\" lon=\"36.7\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail><contact callsign=\"Med9Line\"/><link uid=\"ANDROID-x\" type=\"a-f-G-U-C\" parent_callsign=\"JUMP\" relation=\"p-p\"/><_flow-tags_ AndroidMedicalLine=\"2026-12-16T10:00:00Z\"/><_medevac_ casevac=\"false\" title=\"MED.16.100000\" freq=\"0.0\" priority=\"1\" equipment_none=\"true\" ambulatory=\"1\" security=\"0\" hlz_marking=\"3\" nonus_civilian=\"1\" terrain_none=\"true\"/><archive/></detail></event>";
            var amed = CotParser.Parse(atakMed).Single();
            Check(amed.Medevac != null && amed.DisplayName == "MED.16.100000" && amed.Medevac.Priority == 1 && amed.Medevac.EquipNone && amed.Medevac.Marking == 3 && amed.Medevac.NonUsCivilian == 1
                  && amed.Medevac.TerrainNone && amed.Medevac.SenderCallsign == "JUMP" && !amed.IsLive, "medevac: an ATAK request is read (title, counts, defaults), a mark that never goes stale");
            var bare = CotParser.Parse(atakMed.Replace("<_medevac_ casevac=\"false\" title=\"MED.16.100000\" freq=\"0.0\" priority=\"1\" equipment_none=\"true\" ambulatory=\"1\" security=\"0\" hlz_marking=\"3\" nonus_civilian=\"1\" terrain_none=\"true\"/>", "")).Single();
            Check(bare.Medevac != null && bare.DisplayName == "Med9Line", "medevac: a b-r-f-h-c without <_medevac_> still counts as a request");
            var many = new Medevac { Title = "M", Urgent = 1 };
            for (int i = 0; i < 20; i++) many.ZMists.Add(new Medevac.ZMist { Title = "Z" + i, Z = new string('x', 500), M = "m", I = "i", S = "s", T = "t" });
            string big = Medevac.Cot(new CotEvent { Uid = "u", Lat = 1, Lon = 2, Medevac = many });
            Check(big.Length < 8000 && CotParser.Parse(big).Single().Medevac.ZMists.Count == Medevac.MaxZMists, $"medevac: at most {Medevac.MaxZMists} cards, text capped, under ArmaTAK's 8 KB relay limit ({big.Length} bytes)");
        }

        // --- CoT parsing, shaped like ArmaTAK's output ---
        string team = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><event version=\"2.0\" uid=\"ANDROID-abc\" type=\"a-f-G-U-C-I\" how=\"m-g\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:06:00Z\"><point lat=\"39.8123\" lon=\"25.2456\" hae=\"112.5\" ce=\"9999999\" le=\"9999999\"/><detail><contact callsign=\"Alpha 1-1\" endpoint=\"192.168.1.5:17013:tcp\"/><__group name=\"Cyan\" role=\"Team Member\"/><track course=\"87\" speed=\"1.4\"/><takv device=\"Samsung S24\" os=\"Arma 3\" platform=\"ARMATAK\" version=\"0.9.0.0\" /><remarks>ARMATAK | test</remarks></detail></event>";
        var evs = CotParser.Parse(team);
        Check(evs.Count == 1, "one team event");
        var e = evs[0];
        Check(e.Uid == "ANDROID-abc" && e.Type == "a-f-G-U-C-I" && e.Callsign == "Alpha 1-1", "team fields");
        Check(Near(e.Lat, 39.8123, 1e-9) && Near(e.Hae, 112.5, 1e-9) && Near(e.Course, 87, 1e-9) && Near(e.Speed, 1.4, 1e-9), "team numbers");
        Check(e.GroupName == "Cyan" && e.Remarks == "ARMATAK | test" && e.Affiliation == 'f' && !e.IsDrawing, "team detail");
        Check((e.Stale - e.Time).TotalMinutes == 6, "stale");

        string ellipse = "<?xml version=\"1.0\"?><event version=\"2.0\" uid=\"m1\" type=\"u-d-c-e\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:10:00Z\" how=\"h-e\" access=\"Undefined\"><point lat=\"39.8\" lon=\"25.2\" hae=\"0\" ce=\"9999999\" le=\"9999999\"/><detail><shape><ellipse major=\"300\" minor=\"120\" angle=\"45\"/><link uid=\"m1.Style\" type=\"b-x-KmlStyle\" relation=\"p-c\"><Style><LineStyle><color>ffffffff</color></LineStyle></Style></link></shape><contact callsign=\"Objective\"/><strokeColor value=\"-65536\"/><fillColor value=\"1308557312\"/></detail></event>";
        e = CotParser.Parse(ellipse)[0];
        Check(e.HasEllipse && e.EllipseMajor == 300 && e.EllipseMinor == 120 && e.EllipseAngle == 45 && e.IsDrawing, "ellipse");
        Check(e.StrokeArgb == -65536 && e.FillArgb == 1308557312, "colours");

        string rect = "<event version=\"2.0\" uid=\"r1\" type=\"u-d-r\" how=\"h-e\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:10:00Z\"><point lat=\"39.8\" lon=\"25.2\" hae=\"0\"/><detail><link point=\"39.81,25.19\"/><link point=\"39.81,25.21\"/><link point=\"39.79,25.21\"/><link point=\"39.79,25.19\"/><contact callsign=\"Box\"/></detail></event>";
        e = CotParser.Parse(rect)[0];
        Check(e.Points.Count == 4 && e.Closed && e.IsDrawing, "rectangle");

        string del = "<?xml version=\"1.0\" encoding=\"UTF-8\" ?><event type=\"t-x-d-d\" version=\"2.0\" how=\"m-g\" uid=\"r1.delete\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:01:00Z\"><point ce=\"9999999\" le=\"9999999\" hae=\"0\" lat=\"39.8\" lon=\"25.2\"/><detail><link uid=\"r1\" relation=\"none\" type=\"u-d-r\"/><__forcedelete/></detail></event>";
        e = CotParser.Parse(del)[0];
        Check(e.IsDelete && e.DeleteTarget == "r1", "delete target");

        Check(CotParser.Parse("<event uid='x' type='a-f-G'><point lat='1' lon='2'/></event><event uid='y' type='a-h-G'><point lat='3' lon='4'/></event>").Count == 2, "two events in one packet");
        Check(CotParser.Parse("<event uid='x'><point lat=").Count == 0, "truncated packet ignored");
        Check(CotParser.Parse("<!DOCTYPE x [<!ENTITY a 'b'>]><event uid='x' type='a'/>").Count == 0, "DTD refused");

        // --- NMEA ---
        var nm = new NmeaState();
        var ne = nm.Feed("$GPRMC,040000.00,A,3948.7380,N,02514.7360,E,2.0,135.0,061226,,,A*00\r\n$GPGGA,040000.00,3948.7380,N,02514.7360,E,1,12,1.0,85.0,M,0.0,M,,*00");
        Check(ne != null && Near(ne.Lat, 39.81230, 1e-5) && Near(ne.Lon, 25.24560, 1e-5) && Near(ne.Hae, 85, 1e-9) && Near(ne.Course, 135, 1e-9), "NMEA");

        // --- Heading at a standstill: ArmaTAK sends the unit's facing, so it shows; another EUD's GPS course doesn't ---
        {
            var still = CotParser.Parse(team.Replace("speed=\"1.4\"", "speed=\"0\""))[0];
            Check(still.FromArmaTak && still.ShowsHeading, "ArmaTAK contact standing still shows its heading");
            var eud = CotParser.Parse(team.Replace("speed=\"1.4\"", "speed=\"0\"").Replace("platform=\"ARMATAK\"", "platform=\"ATAK-CIV\""))[0];
            Check(!eud.FromArmaTak && !eud.ShowsHeading, "other EUD standing still hides its GPS course");
            var moving = CotParser.Parse(team.Replace("platform=\"ARMATAK\"", "platform=\"ATAK-CIV\""))[0];
            Check(moving.ShowsHeading, "other EUD moving shows its course");

            var hn = new NmeaState();
            var h1 = hn.Feed("$GPRMC,040000.00,A,3948.7380,N,02514.7360,E,0.0,0.0,061226,,,A*00\r\n$GPGGA,040000.00,3948.7380,N,02514.7360,E,1,12,1.0,85.0,M,0.0,M,,*00\r\n$GPHDT,247.0,T*00");
            Check(h1 != null && Near(h1.Course, 247, 1e-9), "NMEA HDT heading used at a standstill: " + h1?.Course);
            var h2 = hn.Feed("$GPRMC,040001.00,A,3948.7380,N,02514.7360,E,0.0,0.0,061226,,,A*00\r\n$GPGGA,040001.00,3948.7380,N,02514.7360,E,1,12,1.0,85.0,M,0.0,M,,*00\r\n$GPHDT,12.0,T*00");
            Check(h2 != null && Near(h2.Course, 12, 1e-9), "NMEA HDT follows a turn in place");
        }

        // --- Store: stale handling uses lifetime, deletes work ---
        var store = new TrackStore();
        store.Apply(CotParser.Parse(team)[0], FeedRole.Team);
        store.Apply(CotParser.Parse(rect)[0], FeedRole.Team);
        Check(store.Snapshot().Count == 2, "store has 2");
        store.Expire();
        Check(store.Snapshot().Count == 2, "old timestamps not expired immediately (clock skew safe)");
        store.Apply(CotParser.Parse(del)[0], FeedRole.Team);
        Check(store.Snapshot().Count == 1 && store.Snapshot()[0].Event.Uid == "ANDROID-abc", "delete removes rectangle");

        MyIcon();
        ManualPosition();
        DcsAircraftTests();

        // --- v0.9.23: marks never go stale; only users/units do ---
        {
            Func<string, string, string, string> ev = (type, how, detail) =>
                $"<event version=\"2.0\" uid=\"u-{type}-{how}-{detail.Length}\" type=\"{type}\" how=\"{how}\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:00:01Z\"><point lat=\"1\" lon=\"2\" hae=\"0\" ce=\"1\" le=\"1\"/><detail>{detail}</detail></event>";
            bool Live(string xml) => CotParser.Parse(xml)[0].IsLive;
            Check(Live(team), "ArmaTAK unit (m-g + track + endpoint) is live");
            Check(Live(ev("a-f-G-U-C", "m-g", "<track course=\"1\" speed=\"0\"/>")), "AI unit / Zeus NPC (m-g + track) is live");
            Check(Live(ev("a-f-G-U-C", "h-e", "<contact callsign=\"x\" endpoint=\"*:-1:stcp\"/>")), "TAK user (endpoint) is live");
            Check(Live(ev("b-m-p-s-p-i", "m-g", "")), "SPI is live");
            Check(!Live(ev("b-m-p-s-m", "h-g-i-g-o", "<archive/>")), "spot marker is a mark");
            Check(!Live(ev("b-m-p-s-m", "m-g", "<takv platform=\"ARMATAK\"/>")), "old ArmaTAK map marker (m-g, no track) is a mark");
            Check(!Live(ev("a-f-G-U-C-I", "h-g-i-g-o", "<track course=\"90\" speed=\"0\"/>")), "Arma unit marker with a direction is a mark");
            Check(!Live(ev("a-h-G", "h-e", "")), "hostile marker is a mark");
            Check(!Live(ev("u-d-f", "m-g", "<link point=\"1,2\"/><link point=\"2,3\"/><track course=\"1\" speed=\"1\"/>")), "a drawing is always a mark");
            var ms = new TrackStore();
            var mark = CotParser.Parse(ev("b-m-p-s-m", "h-g-i-g-o", ""))[0];
            var unit = CotParser.Parse(ev("a-f-G-U-C", "m-g", "<track course=\"1\" speed=\"0\"/>"))[0];
            ms.Apply(mark, FeedRole.Team); ms.Apply(unit, FeedRole.Team);
            var exp = ms.Snapshot().ToDictionary(t => t.Event.Uid, t => t.ExpiresUtc);
            Check(exp[mark.Uid] == DateTime.MaxValue && exp[unit.Uid] < DateTime.UtcNow.AddSeconds(5), "store: the mark never expires, the unit keeps its 1 s life");
            System.Threading.Thread.Sleep(1100);
            ms.Expire();
            Check(ms.Snapshot().Count == 1 && ms.Snapshot()[0].Event.Uid == mark.Uid, "after the stale time only the unit is gone");
            Check(CotWriter.MarkLife >= TimeSpan.FromDays(365), "marks TABTAK sends say a year");
        }

        // --- Marker relay: copies of our own markers don't take them over; deletes of them do ---
        {
            var own = new TrackStore { OwnPackage = "__mine" };
            string deleted = null;
            own.OwnDeleted += u => deleted = u;
            var ownMk = new CotEvent { Uid = "TABTAK-mk-1", Type = "b-m-p-s-m", Lat = 32.5, Lon = 36.7, Callsign = "Marker 1", Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddDays(1) };
            own.ApplyPackage("__mine", new[] { ownMk });
            string echoXml = CotWriter.For(ownMk).Replace("Marker 1", "Changed");
            Check(echoXml.Contains("<__tabtak/>"), "outgoing marker carries <__tabtak/>");
            Check(CotWriter.Delete("x", "b-m-p-s-m").Contains("<__tabtak/>") && CotShapes.Shape(new CotEvent { Uid = "s", Type = "u-d-f", Points = { new GeoPoint(1, 1), new GeoPoint(2, 2) } }).Contains("<__tabtak/>"), "outgoing delete and shape carry <__tabtak/>");
            own.Apply(CotParser.Parse(echoXml)[0], FeedRole.Team);
            var kept = own.Snapshot().Single(t => t.Event.Uid == "TABTAK-mk-1");
            Check(kept.Package == "__mine" && kept.Event.Callsign == "Marker 1", "echo of own marker leaves it ours and unchanged");
            own.Apply(CotParser.Parse(CotWriter.Delete("TABTAK-mk-1", "b-m-p-s-m"))[0], FeedRole.Team);
            Check(own.Snapshot().Count == 0 && deleted == "TABTAK-mk-1", "delete from another device removes own marker and reports it");
            own.Apply(CotParser.Parse(CotWriter.Delete("other", "b-m-p-s-m"))[0], FeedRole.Team);
            Check(deleted == "TABTAK-mk-1", "delete of an unknown uid reports nothing");
            var plainStore = new TrackStore();
            plainStore.ApplyPackage("__mine", new[] { ownMk });
            plainStore.Apply(CotParser.Parse(echoXml)[0], FeedRole.Team);
            Check(plainStore.Snapshot().Single().Package == null, "without OwnPackage a store behaves as before");
        }

        // --- UDP end to end ---
        int selfPort = FreePort(), teamPort = FreePort();
        var s2 = new TrackStore();
        using (var f1 = new UdpFeed(selfPort, FeedRole.Self, s2))
        using (var f2 = new UdpFeed(teamPort, FeedRole.Team, s2))
        using (var tx = new UdpClient())
        {
            f1.Start(); f2.Start();
            Check(f1.Error == null && f2.Error == null, "bind: " + f1.Error + f2.Error);
            string me = team.Replace("ANDROID-abc", "ME-1").Replace("Alpha 1-1", "Me");
            Send(tx, selfPort, me);
            Send(tx, teamPort, team);
            Send(tx, teamPort, ellipse);
            Send(tx, teamPort, "garbage");
            for (int i = 0; i < 50 && s2.Snapshot().Count < 3; i++) Thread.Sleep(20);
            Check(s2.Snapshot().Count == 3, "udp delivered 3 items, got " + s2.Snapshot().Count);
            Check(s2.SelfUid == "ME-1", "self uid from GNSS port");
            Check(f2.Rejected == 1, "garbage counted as rejected");
            using (var dup = new UdpFeed(teamPort, FeedRole.Team, s2)) { dup.Start(); Check(dup.Error != null, "second listener on same port reports an error"); }
        }

        // --- Rasters ---
        foreach (var name in new[] { "dem_none.tif", "dem_deflate.tif", "dem_lzw_pred.tif", "dem.asc" })
        {
            try
            {
                var g = ElevationGrid.Load(System.IO.Path.Combine(data, name));
                bool okSize = g.Width == 40 && g.Height == 30;
                bool okVals = g.At(0, 0) == 100 && g.At(39, 29) == 100 + 390 + 29 && g.At(7, 3) == 100 + 70 + 3;
                // centre of pixel (7,3): lon 25.075, lat 40 - 0.035
                double z = g.Sample(40 - 0.035, 25.075);
                Check(okSize && okVals && Near(z, 173, 1e-3), $"{name}: size/vals/sample ({g.At(7, 3)}, {z})");
                Check(g.GeoRef.Crs == Crs.Wgs84 && g.Min == 100 && g.Max == 519, $"{name}: crs/range {g.Min}..{g.Max}");
                g.RenderRelief(16, true, out int w, out int h, out int step);
                Check(w == 14 && h == 10 && step == 3, $"{name}: relief downsample {w}x{h} step {step}");
            }
            catch (Exception ex) { Check(false, name + ": " + ex.Message); }
        }

        // --- Shaded relief: however it is worked out, the picture is the hillshade that slope and aspect give for light
        // from the north-west, with holes, sea and steep ground; and a large cell needs no trigonometry for every pixel.
        {
            ElevationGrid Ground(int w, int h, Func<int, int, double> height)
            {
                var g = new ElevationGrid { Width = w, Height = h, Data = new float[w * h], GeoRef = new GeoRef { OriginX = 36, OriginY = 33, PixelW = 1 / 3600.0, PixelH = -1 / 3600.0, Crs = Crs.Wgs84 } };
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) g.Data[y * w + x] = (float)height(x, y);
                g.ComputeRange();
                return g;
            }
            int[] ByAngles(ElevationGrid g, bool tint, int step)
            {
                int w = (g.Width + step - 1) / step, h = (g.Height + step - 1) / step;
                g.GeoRef.PixelToLatLon(g.Width / 2.0, g.Height / 2.0, out double clat, out _);
                double mx = Math.Abs(g.GeoRef.PixelW) * 111320 * Math.Cos(clat * Math.PI / 180) * step, my = Math.Abs(g.GeoRef.PixelH) * 110574 * step;
                var stops = new[] { new[] { 0.0, 110, 150, 90 }, new[] { 0.35, 190, 185, 120 }, new[] { 0.7, 160, 120, 85 }, new[] { 1.0, 245, 245, 240 } };
                int Byte(double v) => (int)Math.Max(0, Math.Min(255, v));
                var px = new int[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int c = x * step, r = y * step;
                        float z = g.At(c, r);
                        if (float.IsNaN(z)) continue;
                        float Next(int cc, int rr) { float v = g.At(cc, rr); return float.IsNaN(v) ? z : v; }
                        double dzdx = (Next(c + step, r) - Next(c - step, r)) / (2 * mx), dzdy = (Next(c, r + step) - Next(c, r - step)) / (2 * my);
                        double slope = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy)), aspect = Math.Atan2(dzdy, -dzdx);
                        // North-west is 135 degrees the way the aspect is counted here: from the east, against the clock.
                        double shade = Math.Cos(Math.PI / 4) * Math.Cos(slope) + Math.Sin(Math.PI / 4) * Math.Sin(slope) * Math.Cos(135 * Math.PI / 180 - aspect);
                        shade = Math.Max(0, Math.Min(1, shade));
                        if (!tint) { px[y * w + x] = Byte((int)(Math.Max(0, 0.75 - shade) * 220)) << 24; continue; }
                        double t = (z - g.Min) / Math.Max(1, g.Max - g.Min), k = 0.45 + 0.75 * shade;
                        int s = t <= stops[1][0] ? 1 : t <= stops[2][0] ? 2 : 3;
                        double f = (t - stops[s - 1][0]) / (stops[s][0] - stops[s - 1][0]);
                        double Ch(int i) => (z <= 0 ? new[] { 0.0, 120, 160, 200 }[i] : stops[s - 1][i] + (stops[s][i] - stops[s - 1][i]) * f) * k;
                        px[y * w + x] = 255 << 24 | Byte(Ch(1)) << 16 | Byte(Ch(2)) << 8 | Byte(Ch(3));
                    }
                return px;
            }
            int Off(int[] a, int[] b) => a.Length != b.Length ? 999 : a.Zip(b, (p, q) => new[] { 24, 16, 8, 0 }.Max(i => Math.Abs((p >> i & 255) - (q >> i & 255)))).Max();
            var rnd = new Random(5);
            var rough = Ground(61, 47, (x, y) => rnd.Next(12) == 0 ? double.NaN : rnd.Next(5) == 0 ? -rnd.Next(4) : rnd.Next(120));
            foreach (int size in new[] { 4096, 16 })
                foreach (bool tint in new[] { true, false })
                {
                    var made = rough.RenderRelief(size, tint, out _, out _, out int step);
                    var want = ByAngles(rough, tint, step);
                    Check(Off(made, want) <= 1 && want.Distinct().Count() > 20, $"relief at 1:{step}, {(tint ? "tinted" : "shade only")}: the hillshade by slope and aspect, off by {Off(made, want)}");
                }
            // Light from the upper left, as on other maps: lit from below, a hill looks like a hollow.
            var hill = Ground(41, 41, (x, y) => 10 + Math.Max(0, 100 - 5 * Math.Sqrt((x - 20) * (x - 20) + (y - 20) * (y - 20))));
            foreach (bool tint in new[] { true, false })
            {
                var lit = hill.RenderRelief(4096, tint, out _, out _, out _);
                int Side(int east, int south) { int p = lit[(20 + 7 * south) * 41 + 20 + 7 * east]; return tint ? p >> 8 & 255 : 255 - (p >> 24 & 255); }
                int upLeft = Side(-1, -1), upRight = Side(1, -1), downLeft = Side(-1, 1), downRight = Side(1, 1);
                Check(upLeft > Math.Max(upRight, downLeft) && downRight < Math.Min(upRight, downLeft),
                    $"relief, {(tint ? "tinted" : "shade only")}: a hill is lightest on its north-west side and darkest on its south-east side (NW {upLeft}, NE {upRight}, SW {downLeft}, SE {downRight})");
            }
            var hills = Ground(1500, 1500, (x, y) => Math.Round(800 + 400 * Math.Sin(x / 170.0) * Math.Cos(y / 230.0) + 60 * Math.Sin(x / 17.0 + y / 23.0)));
            double Best(Action a) => Enumerable.Range(0, 5).Min(_ => { var sw = System.Diagnostics.Stopwatch.StartNew(); a(); return sw.Elapsed.TotalMilliseconds; });
            double sum = 0;
            double angles = Best(() => { foreach (var z in hills.Data) { double v = z * 0.001, a = Math.Atan(v), b = Math.Atan2(v, 1 - v); sum += Math.Cos(a) + Math.Sin(a) * Math.Cos(b); } });
            double relief = Best(() => hills.RenderRelief(4096, false, out _, out _, out _));
            Check(relief < angles / 2 && sum != 0, $"shading a large cell takes less than half the time that working out its slopes and aspects alone would: {relief:0} ms, against {angles:0} ms");
        }

        // --- Data packages ---
        try
        {
            var pkg = DataPackage.Load(System.IO.Path.Combine(data, "test_package.zip"));
            Check(pkg.Name == "OBJ Iron package" && pkg.Uid == "pkg-test-1", "package manifest: " + pkg.Name + " " + pkg.Uid);
            Check(pkg.Events.Count == 5, "package items: " + pkg.Events.Count + " " + string.Join(",", pkg.Events.Select(x => x.Type + ":" + x.Callsign)));
            var cp = pkg.Events.FirstOrDefault(x => x.Uid == "m-checkpoint-1");
            Check(cp != null && cp.Type == "a-h-G" && cp.Callsign == "CP Enemy", "package CoT marker");
            var route = pkg.Events.FirstOrDefault(x => x.Type == "b-m-r");
            Check(route != null && route.Points.Count == 3 && route.IsDrawing, "package route");
            var poly = pkg.Events.FirstOrDefault(x => x.Callsign == "OBJ Iron");
            Check(poly != null && poly.Closed && poly.Points.Count == 5 && poly.StrokeArgb == unchecked((int)0xFFFF0000) && poly.FillArgb == 0x40FF0000, $"KML polygon + StyleMap colours {poly?.StrokeArgb:X} {poly?.FillArgb:X}");
            var hlz = pkg.Events.FirstOrDefault(x => x.Callsign == "HLZ Crow");
            Check(hlz != null && Near(hlz.Lat, 39.848, 1e-9) && Near(hlz.Lon, 25.205, 1e-9) && hlz.Remarks == "Landing zone", "KML point");
            Check(pkg.Events.Any(x => x.Callsign == "Phase line" && !x.Closed && x.Points.Count == 2), "KML line");
            Check(pkg.MapSources.Count == 1 && pkg.Skipped.Any(x => x.Contains("photo.jpg")), "map source found, photo skipped");
            var st = new TrackStore();
            st.ApplyPackage(pkg.Uid, pkg.Events);
            st.Clear(); st.Expire();
            Check(st.Snapshot().Count == 5, "package items survive Clear and Expire");
            st.RemovePackage(pkg.Uid);
            Check(st.Snapshot().Count == 0, "remove package");
        }
        catch (Exception ex) { Check(false, "package: " + ex); }

        // --- Outbound CoT round-trips through our own parser; chat log de-duplicates.
        var gx = CotWriter.GeoChat("me-uid", "Me & you", "T-1", "Alpha <1>", "Hi \"there\" & bye", 39.8, 25.2, out string gid);
        var ge = CotParser.Parse(gx).FirstOrDefault();
        Check(ge != null && ge.IsChat && ge.ChatId == "T-1" && ge.ChatRoom == "Alpha <1>" && ge.Remarks == "Hi \"there\" & bye" && ge.MessageId == gid && ge.ChatSender == "Me & you", "GeoChat round trip (escaping)");
        Check(!gx.Contains("source=\"ARMATAK."), "GeoChat not tagged as ArmaTAK's own");
        var log = new ChatLog();
        Check(log.AddIncoming(ge) && !log.AddIncoming(ge) && log.Unread == 1 && log.Messages("T-1").Count == 1, "chat log drops duplicates");
        log.MarkRead("T-1");
        Check(log.Unread == 0 && log.Conversations()[0].id == CotWriter.AllChatRooms, "chat log read state and order");
        var mk = new CotEvent { Uid = "mk1", Type = "b-m-p-s-m", Lat = 39.81, Lon = 25.21, Callsign = "OBJ <A>", StrokeArgb = -16776961 };
        var me2 = CotParser.Parse(CotWriter.Marker(mk)).FirstOrDefault();
        Check(me2 != null && me2.Uid == "mk1" && me2.Callsign == "OBJ <A>" && me2.StrokeArgb == -16776961 && Near(me2.Lat, 39.81, 1e-6), "marker round trip");
        var de = CotParser.Parse(CotWriter.Delete("mk1", "b-m-p-s-m")).FirstOrDefault();
        Check(de != null && de.IsDelete && de.DeleteTarget == "mk1", "delete round trip");
        var st2 = new TrackStore();
        st2.Apply(ge, FeedRole.Team);
        Check(st2.Snapshot().Count == 0 && st2.Chat.Unread == 1, "chat goes to the chat log, not the map");

        // --- What ArmaTAK's player chat relay sends (its own MessageCot::to_xml output).
        var room = CotParser.Parse(File.ReadAllText(System.IO.Path.Combine(data, "armatak-room.xml"))).FirstOrDefault();
        Check(room != null && room.IsChat && (room.ChatId ?? CotWriter.AllChatRooms) == CotWriter.AllChatRooms && room.ChatSender == "Alpha 1-2 <Lee>" && room.Remarks == "Moving to \"OBJ\" & holding", "ArmaTAK relay: room message parses");
        var dm = CotParser.Parse(File.ReadAllText(System.IO.Path.Combine(data, "armatak-direct.xml"))).FirstOrDefault();
        var log2 = new ChatLog();
        Check(dm != null && log2.AddIncoming(dm) && log2.Messages("ARMA-UID-LEE").Count == 1 && log2.Title("ARMA-UID-LEE") == "Alpha 1-2 <Lee>", "ArmaTAK relay: direct message is a conversation with the sender");
        var old = System.IO.Path.GetTempFileName();
        File.WriteAllText(old, "SettingsVersion=6\nChat=False\nToolbar=basemap,contacts\n");
        var olds = Settings.LoadFrom(old);
        Check(olds.Chat && olds.Toolbar.Split(',').Contains("chat"), "v0.6 settings turn chat on and pin it once");
        File.Delete(old);

        // --- 2525C tactical graphics, exactly as ArmaTAK's tactical.rs sends them (and the APP-28 CoT builder).
        var tg = CotParser.Parse(File.ReadAllText(System.IO.Path.Combine(data, "armatak-tactical-graphics.xml"))).ToDictionary(x => x.Uid);
        Check(tg.Count == 6, "six tactical graphics parse: " + tg.Count);
        var axis = tg["tg-axis"];
        Check(axis.Sidc == "GFGPOLAGM-----X" && axis.Mod("T") == "1 BG" && axis.Points.Count == 2 && axis.MilsymPoint.HasValue, "axis: SIDC, T, two vertices, width point kept apart from the vertices");
        Check(axis.Points[0].Lat > axis.Points[1].Lat && axis.MilsymPoint.Value.Lat < axis.Points[0].Lat, "axis: tip first, width point behind the tip");
        var rfa = tg["tg-rfa"];
        Check(rfa.HasEllipse && rfa.Mod("AM") == "150" && rfa.Mod("T") == "CHURCH" && rfa.Sidc == "GFFPACRC-------", "RFA circle carries AM radius and T");
        var dp = tg["tg-dp"];
        Check(dp.Type == "a-u-G" && dp.Sidc == "GFGPGPPD-------" && !dp.IsDrawing, "decision point is a marker");
        Check(tg["tg-block"].Points.Count == 3 && !tg["tg-block"].Closed, "block task: three open control points");
        var nai = tg["tg-nai"];
        Check(nai.Closed && nai.Dashed && nai.Mod("T") == "3", "NAI: closed, dashed (anticipated)");
        Check(tg["tg-pl"].Mod("T") == "GOLD" && !tg["tg-pl"].Dashed, "phase line: T, solid");
        var plain = CotParser.Parse(rect)[0];
        Check(plain.Sidc == null && !plain.Dashed && plain.Modifiers.Count == 0, "plain drawings carry no 2525C");

        // --- A 2525C graphic made here (support by fire) goes out with its code and texts.
        var sbf = new CotEvent { Uid = "sbf-1", Type = "u-d-f", Sidc = "GFGPOAS--------", Callsign = "Support by fire 1",
                                 Points = { new GeoPoint(32.4, 36.7), new GeoPoint(32.4, 36.71), new GeoPoint(32.41, 36.698), new GeoPoint(32.41, 36.712) } };
        sbf.Modifiers["T"] = "A <1>";
        var sbfBack = CotParser.Parse(CotWriter.For(sbf))[0];
        Check(sbfBack.Sidc == sbf.Sidc && sbfBack.Mod("T") == "A <1>" && sbfBack.Points.Count == 4 && !sbfBack.Closed, "support by fire: the 2525C code and texts go out with the shape");
        Check(!CotShapes.Shape(new CotEvent { Uid = "s", Type = "u-d-f", Points = { new GeoPoint(1, 1), new GeoPoint(2, 2) } }).Contains("__milsym"), "plain shapes go out without a 2525C code");

        // --- Arma marker symbols (v0.9.12), exactly as ArmaTAK's map_symbol.rs writes them.
        var am = CotParser.Parse(File.ReadAllText(System.IO.Path.Combine(data, "armatak-marker-symbols.xml"))).ToDictionary(x => x.Uid);
        Check(am.Count == 4, "four Arma marker symbols parse: " + am.Count);
        Check(am["am-metis"].Sidc == "SFGPUCI---AE---" && am["am-metis"].Mod("M") == "A COY" && am["am-metis"].Mod("F") == "(+)" && am["am-metis"].ArmaMarker == "mts_blu_frameshape",
            "Metis unit: SIDC with HQ + echelon, modifiers, Arma class");
        Check(am["am-obj"].IconsetPath == "2c3115af-09a8-553e-b202-f91dcaab7889/Draw/hd_objective.png" && am["am-obj"].ArmaMarker == "hd_objective" && am["am-obj"].StrokeArgb == unchecked((int)0xFFE50000),
            "iconset marker: icon path, Arma class, colour");
        Check(am["am-cp"].Sidc == "GFGPGPPK------X" && !am["am-cp"].IsDrawing, "NATO Markers+ check point is a 2525C point graphic");
        var mine = new CotEvent { Uid = "TABTAK-mk-1", Type = "b-m-p-s-m", Lat = 1, Lon = 2, Callsign = "Obj", StrokeArgb = -65536, ArmaMarker = "mil_objective",
            IconsetPath = "2c3115af-09a8-553e-b202-f91dcaab7889/Draw/mil_objective.png" };
        var back = CotParser.Parse(CotWriter.Marker(mine))[0];
        Check(back.ArmaMarker == "mil_objective" && back.IconsetPath == mine.IconsetPath, "a tablet marker carries its Arma class and icon both ways");
        Check(CotParser.Parse(CotWriter.Marker(new CotEvent { Uid = "x", Type = "b-m-p-s-m", Callsign = "x" }))[0].ArmaMarker == null, "plain markers carry no Arma class");

        // --- Heights: feet above mean sea level. Reference values from ArmaTAK's own egm96 crate (exact model).
        const double ALTIS_N = 40.38, SALKHAD_N = 22.95;
        Check(Geoid.Available && Math.Abs(Geoid.Undulation(39.85, 25.2) - ALTIS_N) < 1.0, $"EGM96 geoid at Altis {Geoid.Undulation(39.85, 25.2):0.0} m (ArmaTAK's model: {ALTIS_N} m)");
        Check(Math.Abs(Geoid.Undulation(32.49, 36.71) - SALKHAD_N) < 1.5, $"EGM96 geoid at Salkhad {Geoid.Undulation(32.49, 36.71):0.0} m (ArmaTAK's model: {SALKHAD_N} m)");
        Check(Units.FtMsl(304.8) == "1,000 ft MSL" && Units.Ft(0) == "0 ft", "metres shown as feet MSL");
        var gga = new NmeaState().Feed("$GPGGA,123456.00,3229.4000,N,03642.6600,E,1,12,0.8,500.0,M,20.0,M,,*00");
        Check(gga != null && Math.Abs(gga.Hae - 520.0) < 0.01, "NMEA GGA altitude plus geoid separation is HAE");
        var armaGga = new NmeaState().Feed("$GPGGA,123456.00,3229.4000,N,03642.6600,E,1,12,0.8,520.0,M,0.0,M,,*00");
        Check(armaGga != null && Math.Abs(armaGga.Hae - 520.0) < 0.01, "ArmaTAK's GGA (its HAE, separation 0) stays HAE");

        TakServerChecks();

        // --- CAS 9-lines (v0.9.15): TAK's <nineline> form, as ArmaTAK's ninelines.rs reads it ---
        // Magnetic declination: WMM2025, reference values from the world_magnetic_model crate ArmaTAK uses (8 Dec 2026, sea level).
        var wmmDay = new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
        foreach (var (la9, lo9, dec) in new[] { (39.933, 25.214, 5.560), (32.4, 36.66, 5.019), (37.27, -115.8, 11.335), (49.69, -99.27, 4.364), (-33.86, 151.21, 12.827), (64.0, -20.0, -9.955), (0.0, 0.0, -3.777), (-60.0, 140.0, 30.614) })
            Check(Near(Magnetic.Declination(la9, lo9, wmmDay), dec, 0.01), $"WMM2025 declination at {la9},{lo9}: {Magnetic.Declination(la9, lo9, wmmDay):0.000} (crate {dec})");
        Check(Near(Magnetic.ToMagnetic(5, 39.933, 25.214, wmmDay), 359.44, 0.01), "true 005 is 359.4 magnetic where declination is 5.6 E");
        // v0.9.22: the model is picked by date the way DCS World does (its Data\MagVar\COF files, WMM 1985-2025, newest epoch
        // at or before the date). Reference values: pygeomag 1.1 run on DCS's own COF files (Salkhad 32.40 36.70, Batumi 41.6 41.6).
        foreach (var (y9, mo9, d9, ep9, sal9, bat9) in new[] { (2026, 12, 9, 2025, 5.018, 6.920), (2016, 6, 21, 2015, 4.627, 6.420), (2020, 1, 1, 2020, 4.866, 6.699),
                     (2009, 7, 2, 2005, 4.040, 5.853), (1987, 7, 2, 1985, 3.087, 4.809), (1944, 6, 6, 1985, 0.619, 3.237), (2034, 1, 1, 2025, 5.115, 7.087) })
        {
            var day9 = new DateTime(y9, mo9, d9, 12, 0, 0, DateTimeKind.Utc);
            Check(Magnetic.ModelName(day9) == "WMM-" + ep9, $"{day9:yyyy-MM-dd} uses WMM-{ep9} like DCS (got {Magnetic.ModelName(day9)})");
            Check(Near(Magnetic.Declination(32.40, 36.70, day9), sal9, 0.01) && Near(Magnetic.Declination(41.6, 41.6, day9), bat9, 0.01),
                $"{day9:yyyy-MM-dd} declination Salkhad {Magnetic.Declination(32.40, 36.70, day9):0.000} (ref {sal9}), Batumi {Magnetic.Declination(41.6, 41.6, day9):0.000} (ref {bat9})");
        }
        // Bearings setting: true by default; magnetic subtracts the declination on the MagneticDate.
        {
            var bs = new Settings();
            bs.ApplyBearings();
            Check(!Bearings.UseMagnetic && Magnetic.ModelDate == null && Bearings.Format(90, 32.4, 36.7) == "090°T", "bearings are true by default: " + Bearings.Format(90, 32.4, 36.7));
            bs.Bearings = "magnetic"; bs.MagneticDate = "2016-06-21"; bs.ApplyBearings();
            Check(Bearings.UseMagnetic && Magnetic.ModelName() == "WMM-2015" && Bearings.Format(90, 32.40, 36.70) == "085°M", "magnetic on 2016-06-21 at Salkhad: 090°T reads " + Bearings.Format(90, 32.40, 36.70));
            Check(Bearings.Format(2, 32.40, 36.70) == "357°M" && Bearings.Format(double.NaN, 0, 0) == "---°", "magnetic wraps below 000, unknown course shows ---°");
            Check(Settings.TryMagneticDate("2016-06-21", out _) && !Settings.TryMagneticDate("21/06/2016", out _) && !Settings.TryMagneticDate("", out _), "magnetic date is YYYY-MM-DD");
            bs.Bearings = "true"; bs.MagneticDate = ""; bs.ApplyBearings();
            Check(Bearings.Format(90, 32.40, 36.70) == "090°T" && Magnetic.ModelDate == null, "and back to true");
            bs.AzimuthUnit = "mils"; bs.ApplyBearings();
            Check(Bearings.Format(90, 32.40, 36.70) == "1600 mils T" && Bearings.Format(359.99, 32.40, 36.70) == "0000 mils T" && Bearings.Format(-90, 32.40, 36.70) == "4800 mils T"
                && Bearings.Format(double.NaN, 0, 0) == "---- mils", "azimuths in NATO mils: 090° reads " + Bearings.Format(90, 32.40, 36.70));
            bs.AzimuthUnit = "degrees"; bs.ApplyBearings();
            Check(Bearings.Format(90, 32.40, 36.70) == "090°T", "and back to degrees");
        }
        foreach (var ok9 in new[] { "1111", "1511", "1788", "1688" }) Check(NineLine.ValidLaserCode(ok9), "laser code " + ok9);
        foreach (var bad9 in new[] { "1110", "1789", "1811", "2111", "151", "15111", "abcd", "" }) Check(!NineLine.ValidLaserCode(bad9), "bad laser code " + bad9);
        Check(NineLine.KeyholeIndex("Keyhole C") == 2 && NineLine.KeyholeIndex("keyhole a") == 0 && NineLine.KeyholeIndex("Park") == -1, "keyhole names");
        Check(NineLine.TargetName(new DateTime(2026, 11, 21, 4, 5, 22, DateTimeKind.Utc)) == "TGT.21.040522", "target named like TAK (TGT.21.040522)");

        // The captured TAK 9-line reads back with every line.
        var cap = CotParser.Parse(File.ReadAllText(Path.Combine(data, "tak_target_nineline.xml")))[0];
        var c9 = cap.NineLine;
        Check(c9 != null && c9.Toc == 2 && c9.Moc == "BOT" && c9.IpName == "Park" && c9.IpUid == "a32c5218-8d22-4a95-ac32-d1907fbe8727", "TAK 9-line: game plan and line 1");
        Check(c9 != null && c9.Line2.StartsWith("35.88") && c9.Line3.StartsWith("4692.86") && c9.Mark == 2 && c9.LaserCode == "1511", "TAK 9-line: lines 2, 3, 7");
        Check(c9 != null && c9.DistanceText() == "4692.9 NM", "TAK 9-line: line 3 from a point is NM, however far: " + c9?.DistanceText());
        Check(c9 != null && c9.EgressName == "Pumphouse" && c9.EgressHeading == "322.0" && c9.Pull == "R Pull" && c9.UseBlock && c9.BlockLow == 12000 && c9.BlockHigh == 15000, "TAK 9-line: egress");
        Check(c9 != null && c9.Munition == "GBU-12" && c9.MunitionCount == 10 && c9.MunitionCategory == "GBU" && c9.Threats.Count == 1 && c9.CreatorCallsign == "ZU1" && !c9.HasFah && c9.FahOffset == 25, "TAK 9-line: munition, threat, creator, FAH");
        var capLines = c9 == null ? new System.Collections.Generic.List<string>() : c9.Lines(cap, u => null);
        Check(capLines.Count >= 11 && capLines[0] == "Game plan: Type 2, BOT, GBU-12 x10" && capLines[2] == "2  Heading: 036°M" && capLines[7] == "7  Mark: LASER 1511"
              && capLines.Any(l => l.Contains("Threat SA-2f (Interrupted)")), "TAK 9-line shown as lines: " + string.Join(" / ", capLines));

        // A 9-line built here: IP 4 km south-west, egress 3 km north, keyhole maths.
        double tLat = 32.40, tLon = 36.66;
        var built = new NineLine { Toc = 1, Moc = "BOC", IpName = "IP Red", Description = "T-72 in the open", Mark = 2, LaserCode = "1688", EgressName = "Egress Blue", Pull = "L Pull",
                                   UseBlock = true, BlockLow = 8000, BlockHigh = 10000, HasFah = true, FahOffset = 20, FahWidth = 40, Dci = "RH", CreatorUid = "ANDROID-me", CreatorCallsign = "Hammer 1",
                                   ClosestUid = "ANDROID-me", Munition = "2.75\" Flechette (M255)", MunitionCategory = "Rotary", MunitionDescription = "(range: 1000m)", MunitionCount = 6 };
        double m1 = 1 / 111320.0, m1lon = 1 / (111320.0 * Math.Cos(tLat * Math.PI / 180));
        var ipPt = new GeoPoint(tLat - 2828 * m1, tLon - 2828 * m1lon);
        var egPt = new GeoPoint(tLat + 3000 * m1, tLon);
        built.Compute(tLat, tLon, ipPt, egPt, 0, wmmDay);
        double l2 = double.Parse(built.Line2, System.Globalization.CultureInfo.InvariantCulture), l3 = double.Parse(built.Line3, System.Globalization.CultureInfo.InvariantCulture);
        Check(Near(l2, 45 - 5.019, 0.3) && Near(l3, 4, 0.015), $"line 2 is the magnetic heading IP -> target ({built.Line2}, wanted ~{45 - 5.019:0.0}) and line 3 km for rotary wing ({built.Line3})");
        Check(built.EgressHeading == "355.0" && Near(double.Parse(built.EgressDistance, System.Globalization.CultureInfo.InvariantCulture), 3, 0.01), $"egress heading magnetic ({built.EgressHeading}) and distance in km for rotary wing ({built.EgressDistance})");
        var fixedWing = built.Clone(); fixedWing.Munition = "GBU-12"; fixedWing.MunitionCategory = "GBU";
        fixedWing.Compute(tLat, tLon, ipPt, egPt, 0, wmmDay);
        Check(Near(double.Parse(fixedWing.Line3, System.Globalization.CultureInfo.InvariantCulture), 4000 / 1852.0, 0.01) && Near(double.Parse(fixedWing.EgressDistance, System.Globalization.CultureInfo.InvariantCulture), 3000 / 1852.0, 0.01)
              && fixedWing.DistanceText() == "2.2 NM" && built.DistanceText() == "4.0 km", $"fixed wing: line 3 and egress in NM, as TAK writes them ({fixedWing.Line3}, {fixedWing.EgressDistance})");
        var kh = built.Clone(); kh.IpName = "Keyhole C"; kh.IpUid = "";
        kh.Compute(tLat, tLon, null, egPt, 8, wmmDay);
        Check(kh.Line2 == "0.0" && kh.Line3 == "8.0" && kh.DistanceText() == "8.0 km", $"Keyhole C: heading 0.0, 8.0 km for rotary wing, as TAK writes it ({kh.Line2}, {kh.Line3})");
        var oh = built.Clone(); oh.IpName = NineLine.OverheadIp; oh.IpUid = ""; oh.EgressName = NineLine.OverheadEgress; oh.EgressUid = "";
        oh.Compute(tLat, tLon, ipPt, egPt, 8, wmmDay);
        var ohLines = oh.Lines(new CotEvent { Uid = "t", Lat = tLat, Lon = tLon, Hae = double.NaN }, u => null);
        Check(oh.IsOverheadIp && oh.IsOverheadEgress && oh.Line2 == "" && oh.Line3 == "" && oh.EgressHeading == "" && oh.EgressDistance == ""
              && ohLines[1] == "1-3  From the overhead" && ohLines[2].StartsWith("4  Elevation") && ohLines.Any(l => l.StartsWith("9  Egress: Overhead, L Pull")),
              "from the overhead: no heading or distance, egress Overhead: " + string.Join(" / ", ohLines));
        var tev = new CotEvent { Uid = "TABTAK-9l-test", Type = "a-h-G", Lat = tLat, Lon = tLon, Hae = 900 + Geoid.Undulation(tLat, tLon), Callsign = "TGT.08.034500", NineLine = built };
        built.IpUid = "TABTAK-9l-test-ip"; built.EgressUid = "TABTAK-9l-test-cp";
        string x9 = CotWriter.For(tev);
        Check(x9.Contains("type=\"a-h-G\"") && x9.Contains("<nineline cas_moc=\"BOC\"") && x9.Contains("line_1_uid=\"TABTAK-9l-test-ip\"") && x9.Contains("line_9_uid=\"TABTAK-9l-test-cp\"")
              && x9.Contains("name=\"2.75&quot; Flechette (M255)[6]\"") && x9.Contains("<creator uid=\"ANDROID-me\" callsign=\"Hammer 1\"") && x9.Contains("<contact callsign=\"TGT.08.034500\"/>")
              && x9.IndexOf("<nineline ") < x9.IndexOf("<contact ") && !x9.Contains("<takv"), "the target goes out in TAK's layout");
        var back9 = CotParser.Parse(x9)[0];
        Check(back9.NineLine != null && back9.NineLine.Line2 == built.Line2 && back9.NineLine.Dci == "RH" && back9.NineLine.FahWidth == 40 && back9.NineLine.HasFah && back9.NineLine.LaserCode == "1688"
              && back9.NineLine.Munition == "2.75\" Flechette (M255)" && back9.NineLine.MunitionCount == 6 && back9.NineLine.BlockHigh == 10000 && Near(back9.Hae, tev.Hae, 0.06) && back9.Callsign == "TGT.08.034500",
              "the 9-line reads back unchanged (it is how mymarkers.cot keeps it)");
        // TABTAK up to 0.12 sent metres from a point; those marks are still on servers and in mymarkers.cot.
        string old9 = x9.Replace($"line_3=\"{built.Line3}\"", "line_3=\"4000.0\"").Replace($"line_9_distance=\"{built.EgressDistance}\"", "line_9_distance=\"3000.0\"");
        var o9 = CotParser.Parse(old9)[0].NineLine;
        Check(old9 != x9 && o9.Line3 == "4.0" && o9.EgressDistance == "3.0", $"an older TABTAK's metres are read as km for rotary wing ({o9.Line3}, {o9.EgressDistance})");
        var o9f = CotParser.Parse(old9.Replace("category name=\"Rotary\"", "category name=\"GBU\""))[0].NineLine;
        Check(o9f.DistanceText() == "2.2 NM", "and as NM for fixed wing: " + o9f.DistanceText());
        string near9 = x9.Replace($"line_3=\"{built.Line3}\"", "line_3=\"400.0\"").Replace($"line_9_distance=\"{built.EgressDistance}\"", "line_9_distance=\"300.0\"");
        var n9 = CotParser.Parse(near9)[0].NineLine;
        Check(near9 != x9 && n9.Line3 == "0.4" && n9.EgressDistance == "0.3", $"an older TABTAK's short distances are metres too ({n9.Line3}, {n9.EgressDistance})");
        var tak9 = CotParser.Parse(old9.Replace("<__tabtak/>", ""))[0].NineLine;
        Check(tak9.Line3 == "4000.0", "another program's line 3 is never converted: " + tak9.Line3);
        var bl = back9.NineLine.Lines(back9, u => u == "ANDROID-me" ? new CotEvent { Uid = u, Callsign = "Hammer 1", Lat = tLat - 500 * m1, Lon = tLon } : null);
        Check(bl[4] == "4  Elevation: 2,953 ft MSL" && bl[8].StartsWith("8  Friendlies: Hammer 1, 175°M ") && bl[9].Contains("L Pull") && bl[9].Contains("block 8,000-10,000 ft"), "9-line lines: " + string.Join(" / ", bl));
        Check(CotWriter.For(new CotEvent { Uid = "m", Type = "b-m-p-s-m", Lat = 1, Lon = 1 }).IndexOf("<nineline") < 0, "plain markers carry no 9-line");

        // Send to one contact: <marti><dest> on the target and on its points, none for everyone.
        Check(x9.IndexOf("<marti") < 0 && back9.NineLine.DestUid == "" && !back9.NineLine.HasDest, "a 9-line to everyone carries no <marti>");
        var to9 = built.Clone(); to9.DestUid = "DCS-Hog_1-1"; to9.DestCallsign = "Hog 1-1 <A&B>";
        Check(to9.HasDest && !built.HasDest, "Clone keeps the recipient apart from the original");
        var tev2 = new CotEvent { Uid = "TABTAK-9l-test", Type = "a-h-G", Lat = tLat, Lon = tLon, Callsign = "TGT.08.034500", NineLine = to9 };
        string x9d = CotWriter.For(tev2);
        Check(x9d.Contains("<marti><dest uid=\"DCS-Hog_1-1\" callsign=\"Hog 1-1 &lt;A&amp;B&gt;\"/></marti></detail></event>") && Count(x9d, "<marti>") == 1, "a 9-line to one contact names it in <marti><dest>");
        var back9d = CotParser.Parse(x9d)[0];
        Check(back9d.NineLine.DestUid == "DCS-Hog_1-1" && back9d.NineLine.DestCallsign == "Hog 1-1 <A&B>" && back9d.DestUid == "DCS-Hog_1-1", "the recipient reads back, for editing and Send again");
        string ip9 = CotWriter.For(new CotEvent { Uid = "TABTAK-9l-test-ip", Type = "b-m-p-c-ip", Lat = 1, Lon = 1, Callsign = "IP Red", DestUid = "DCS-Hog_1-1", DestCallsign = "Hog 1-1" });
        Check(ip9.Contains("<marti><dest uid=\"DCS-Hog_1-1\" callsign=\"Hog 1-1\"/></marti></detail>") && CotParser.Parse(ip9)[0].DestCallsign == "Hog 1-1", "its IP and egress points carry the same recipient");
        Check(CotWriter.Dest("", "") == "" && CotWriter.Dest(null, " ") == "" && CotWriter.Dest("", "HOG11") == "<marti><dest callsign=\"HOG11\"/></marti>" && CotWriter.Dest("u1", "") == "<marti><dest uid=\"u1\"/></marti>", "dest written from a uid, a callsign or both");
        string m9 = TakFraming.ToMission(x9d, "Blue & Co");
        Check(Count(m9, "<marti>") == 1 && m9.Contains("callsign=\"Hog 1-1 &lt;A&amp;B&gt;\"/><dest mission=\"Blue &amp; Co\"/></marti>") && CotParser.Parse(m9)[0].NineLine.DestUid == "DCS-Hog_1-1", "published to a mission, the addressed 9-line keeps one <marti> with both dests");
        Check(CotParser.Parse(TakFraming.ToMission(x9, "Blue"))[0].NineLine.HasDest == false, "a mission dest alone is not a recipient");
        Check(to9.IsReplyFrom("DCS-Hog_1-1", "anyone") && to9.IsReplyFrom("other-uid", "hog1-1 <a&b>") && !to9.IsReplyFrom("other-uid", "Hog 1-2") && !built.IsReplyFrom("DCS-Hog_1-1", "Hog 1-1"), "a direct chat from the recipient is the 9-line's reply");
        var cs9 = new NineLine { DestCallsign = "Hog 1-1" };
        Check(cs9.IsReplyFrom("x", "HOG11") && cs9.IsReplyFrom("x", "hog_1-1") && !cs9.IsReplyFrom("x", ""), "reply matched by callsign, spaces, dashes and case ignored");

        // --- Report a bug (v0.9.24) ---
        Check(BugReport.Redact("TakUser=bob\nTakPassword=hunter2\nApiKey = abc\nTakHost=h\nTakPassword=\n").Split('\n') is var rl
              && rl[0] == "TakUser=bob" && rl[1] == "TakPassword=(removed)" && rl[2] == "ApiKey =(removed)" && rl[3] == "TakHost=h" && rl[4] == "TakPassword=", "bug report: passwords and keys taken out of the settings");
        Check(BugReport.ValidRepo("Roborob1234/TABTAK") && !BugReport.ValidRepo("x/../y?z") && !BugReport.ValidRepo("evil.com/a/b") && !BugReport.ValidRepo(""), "bug report: repo names checked");
        var br = new BugReport { Title = "Map goes black", What = "After zooming in past 19 the map is black & white noise.", Steps = "1. Open Salkhad 2. zoom in", Expected = "Imagery", Reporter = "Alpha 1-1",
            CreatedUtc = new DateTime(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc), State = { "Feed: UDP 4349", "TAK Server: Connected" },
            Log = Enumerable.Range(0, 300).Select(i => "12:00:00Z  line " + i + " " + new string('x', 60)).ToArray(), SettingsText = "TakPassword=(removed)" };
        string bmd = br.Markdown(true);
        Check(bmd.StartsWith(BugReport.Marker) && bmd.Contains("### What happened\nAfter zooming".Replace("\n", Environment.NewLine)) && bmd.Contains("Alpha 1-1") && bmd.Contains("Version: TABTAK ")
              && bmd.Contains("TAK Server: Connected") && bmd.Contains("line 299") && bmd.Contains("line 0 ") && bmd.Contains("TakPassword=(removed)"), "bug report: full report has every part");
        Check(br.IssueTitle == "[Bug] Map goes black" && new BugReport { What = new string('a', 200) }.IssueTitle.Length <= 77, "bug report: issue title");
        string burl = br.IssueUrl("Roborob1234/TABTAK");
        Check(burl.StartsWith("https://github.com/Roborob1234/TABTAK/issues/new?labels=bug&title=%5BBug%5D%20Map%20goes%20black&body=") && burl.Length < 6000
              && Uri.UnescapeDataString(burl.Substring(burl.IndexOf("&body=") + 6)).Contains("After zooming in past 19 the map is black & white noise.")
              && !Uri.UnescapeDataString(burl).Contains("line 0 ") && !Uri.UnescapeDataString(burl).Contains("TakPassword"), "bug report: GitHub link is short, keeps the description, leaves out settings (" + burl.Length + " chars)");
        Check(br.IssueUrl("evil.com/x/y").StartsWith("https://github.com/" + BugReport.DefaultRepo + "/"), "bug report: a bad repo setting falls back to TABTAK");
        var bdir = Path.Combine(Path.GetTempPath(), "tabtak-bugtest-" + Guid.NewGuid().ToString("N"));
        string bzip = br.Save(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bdir);
        string bzip2 = br.Save(null, bdir);
        using (var za = System.IO.Compression.ZipFile.OpenRead(bzip))
            Check(Path.GetFileName(bzip) == "TABTAK-bug-20261215-200000.zip" && za.Entries.Select(x => x.FullName).OrderBy(x => x).SequenceEqual(new[] { "report.md", "screenshot.png" })
                  && new StreamReader(za.GetEntry("report.md").Open()).ReadToEnd() == bmd, "bug report: zip holds report.md and screenshot.png");
        Check(bzip2 != bzip && Path.GetFileName(bzip2) == "TABTAK-bug-20261215-200000-2.zip", "bug report: a second report the same second gets its own name");
        Directory.Delete(bdir, true);
        // The log file: kept between runs as tabtak.1.log, rolled when too big, shared for reading while open.
        var ldir = Path.Combine(Path.GetTempPath(), "tabtak-logtest-" + Guid.NewGuid().ToString("N"));
        AppLog.Start(ldir); AppLog.Info("first run line"); AppLog.Warn("a warning"); AppLog.Error("an error", new InvalidOperationException("boom"));
        AppLog.Start(ldir); AppLog.Info("second run line");
        var lf = AppLog.ReadFiles();
        string cur = lf.Count > 0 ? Encoding.UTF8.GetString(lf[0].Value) : "", prev = lf.Count > 1 ? Encoding.UTF8.GetString(lf[1].Value) : "";
        Check(lf.Count == 2 && lf[0].Key == "tabtak.log" && lf[1].Key == "tabtak.1.log" && cur.Contains("INFO  second run line") && !cur.Contains("first run line")
              && prev.Contains("INFO  first run line") && prev.Contains("WARN  a warning") && prev.Contains("ERROR an error: InvalidOperationException: boom") && prev.Contains(" log started."),
              "log: this run in tabtak.log, the last run in tabtak.1.log, with levels");
        Check(System.Text.RegularExpressions.Regex.IsMatch(cur, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}Z INFO  ", System.Text.RegularExpressions.RegexOptions.Multiline), "log: lines carry a UTC date and time");
        AppLog.Info("same"); AppLog.Info("same"); AppLog.Info("same"); AppLog.Info("different");
        cur = Encoding.UTF8.GetString(AppLog.ReadFiles()[0].Value);
        Check(System.Text.RegularExpressions.Regex.Matches(cur, "INFO  same").Count == 1 && cur.Contains("(last line repeated 2 more times)"), "log: a repeated line is counted, not repeated");
        AppLog.MaxBytes = 4000; for (int i = 0; i < 100; i++) AppLog.Info("filler " + i + " " + new string('y', 80));
        Check(new FileInfo(AppLog.FilePath).Length <= 4200 && File.Exists(AppLog.PreviousPath) && Encoding.UTF8.GetString(AppLog.ReadFiles()[0].Value).Contains("filler 99"), "log: a log that grows too big rolls over to tabtak.1.log");
        AppLog.MaxBytes = 2 * 1024 * 1024;
        br.LogFiles = AppLog.ReadFiles();
        string lzip = br.Save(null, ldir);
        using (var za = System.IO.Compression.ZipFile.OpenRead(lzip))
            Check(za.GetEntry("logs/tabtak.log") != null && za.GetEntry("logs/tabtak.1.log") != null && new StreamReader(za.GetEntry("logs/tabtak.log").Open()).ReadToEnd().Contains("filler 99")
                  && new StreamReader(za.GetEntry("report.md").Open()).ReadToEnd().Contains("- Log files: logs/tabtak.log ("), "bug report: the log files go into the zip under logs/");
        AppLog.Stop(); Directory.Delete(ldir, true);
        AppLog.Clear(); for (int i = 0; i < 400; i++) AppLog.Add("event " + i); AppLog.Add("event 399");
        Check(AppLog.Lines().Length == 300 && AppLog.Lines()[299].EndsWith("event 399") && AppLog.Lines()[0].EndsWith("event 100") && AppLog.Lines(5).Length == 5, "bug report: log keeps the last 300 lines, repeats dropped");
        var bset = Path.Combine(Path.GetTempPath(), "tabtak-bugset-" + Guid.NewGuid().ToString("N") + ".ini");
        var bst = Settings.LoadFrom(bset); Check(bst.BugReportRepo == "CSQN-Mod-Team/TABTAK-Public", "bug report: default repo");
        bst.BugReportRepo = "someone/tabtak-bugs"; bst.Save(); Check(Settings.LoadFrom(bset).BugReportRepo == "someone/tabtak-bugs", "bug report: BugReportRepo= saved and read");
        Check(Settings.LoadFrom(bset).AutoPublish, "auto-publish: on by default (markers go into the TAK mission as before)");
        bst.AutoPublish = false; bst.Save(); Check(!Settings.LoadFrom(bset).AutoPublish && File.ReadAllText(bset).Contains("AutoPublish=false"), "auto-publish: AutoPublish=false saved and read");
        File.WriteAllText(bset, "BugReportRepo=https://evil/x\n"); Check(Settings.LoadFrom(bset).BugReportRepo == "CSQN-Mod-Team/TABTAK-Public", "bug report: bad BugReportRepo= ignored");
        File.Delete(bset);

        // --- v0.9.46: range and bearing objects, line weight, telestration, marker outlines, digital pointer ---
        { var df = Path.Combine(Path.GetTempPath(), "tabtak-dock-" + Guid.NewGuid().ToString("N") + ".ini"); var ds = Settings.LoadFrom(df); bool dWas = ds.DockedFollow; ds.DockedFollow = false; ds.Save();
          Check(dWas && !Settings.LoadFrom(df).DockedFollow, "docked tablet: staying on yourself is on by default, off is saved and read"); File.Delete(df); }
        { var hf = Path.Combine(Path.GetTempPath(), "tabtak-hold-" + Guid.NewGuid().ToString("N") + ".ini"); var hs = Settings.LoadFrom(hf); bool hWas = hs.HoldToPoint; hs.HoldToPoint = true; hs.Save();
          Check(!hWas && Settings.LoadFrom(hf).HoldToPoint && File.ReadAllText(hf).Contains("HoldToPoint=true"), "hold to point: off by default, HoldToPoint=true saved and read"); File.Delete(hf); }
        GeoMath.Destination(32.45, 36.6, 73, 1850, out double dla, out double dlo);
        Check(Near(GeoMath.Distance(32.45, 36.6, dla, dlo), 1850, 0.01) && Near(GeoMath.Bearing(32.45, 36.6, dla, dlo), 73, 0.001), "Destination: 1850 m at 073 reads back as that range and bearing");
        string Wrap(string uid, string type, string lat, string lon, string detail) =>
            $"<event version=\"2.0\" uid=\"{uid}\" type=\"{type}\" how=\"h-e\" time=\"2026-02-01T10:00:00Z\" start=\"2026-02-01T10:00:00Z\" stale=\"2027-02-01T10:00:00Z\"><point lat=\"{lat}\" lon=\"{lon}\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail>{detail}</detail></event>";
        var rbl = CotParser.Parse(Wrap("rb-1", "u-rb-a", "32.4500", "36.6000", "<range value=\"1200.5\"/><bearing value=\"135\"/><strokeColor value=\"-256\"/><strokeWeight value=\"4.0\"/><contact callsign=\"Leg 1\"/>"))[0];
        Check(rbl.IsRbLine && rbl.IsDrawing && rbl.IsMeasure && !rbl.IsLive && rbl.StrokeWeight == 4 && Near(GeoMath.Distance(32.45, 36.6, rbl.Points[1].Lat, rbl.Points[1].Lon), 1200.5, 0.05)
              && Near(GeoMath.Bearing(32.45, 36.6, rbl.Points[1].Lat, rbl.Points[1].Lon), 135, 0.01), "R&B line: range and bearing become its end point");
        string rblOut = CotWriter.For(rbl); var rbl2 = CotParser.Parse(rblOut)[0];
        Check(rblOut.Contains("type=\"u-rb-a\"") && rblOut.Contains("<range value=\"1200.5\"/>") && rblOut.Contains("<strokeWeight value=\"4.0\"/>") && !rblOut.Contains("<link point") && !rblOut.Contains("fillColor")
              && rbl2.IsRbLine && GeoMath.Distance(rbl.Points[1].Lat, rbl.Points[1].Lon, rbl2.Points[1].Lat, rbl2.Points[1].Lon) < 0.05 && rbl2.Callsign == "Leg 1" && rbl2.StrokeArgb == -256, "R&B line: written as range and bearing, and reads back the same");
        foreach (string badRb in new[] { "<range value=\"0\"/><bearing value=\"10\"/>", "<range value=\"NaN\"/><bearing value=\"10\"/>", "<range value=\"500\"/>", "<range value=\"1e30\"/><bearing value=\"10\"/>", "<range value=\"500\"/><bearing value=\"Infinity\"/>" })
        {
            var b = CotParser.Parse(Wrap("rb-bad", "u-rb-a", "32.45", "36.6", badRb));
            Check(b.Count == 1 && !b[0].IsRbLine && !b[0].IsDrawing, "R&B line: a bad range or bearing leaves a plain point: " + badRb);
        }

        var rc = CotParser.Parse(Wrap("rc-1", "u-r-b-c-c", "32.45", "36.6", "<shape><ellipse major=\"750\" minor=\"750\" angle=\"360\"/><ellipse major=\"250\" minor=\"250\" angle=\"360\"/><ellipse major=\"500\" minor=\"500\" angle=\"360\"/><link type=\"b-x-KmlStyle\" relation=\"p-c\"/></shape><strokeColor value=\"-1\"/><fillColor value=\"0\"/>"))[0];
        Check(rc.IsRangeCircle && rc.IsMeasure && rc.HasEllipse && rc.EllipseMajor == 750 && rc.Rings.SequenceEqual(new[] { 250.0, 500.0, 750.0 }), "range rings: one ring per <ellipse>, smallest first; the outer one is the shape");
        string rcOut = CotWriter.For(rc); var rc2 = CotParser.Parse(rcOut)[0];
        Check(System.Text.RegularExpressions.Regex.Matches(rcOut, "<ellipse ").Count == 3 && rc2.IsRangeCircle && rc2.Rings.SequenceEqual(rc.Rings) && rc2.FillArgb == 0, "range rings: written with every ring, and read back the same");
        var one = CotParser.Parse(Wrap("rc-2", "u-r-b-c-c", "32.45", "36.6", "<shape><ellipse major=\"400\" minor=\"400\" angle=\"360\"/></shape>"))[0];
        var plainC = CotParser.Parse(Wrap("c-1", "u-d-c-c", "32.45", "36.6", "<shape><ellipse major=\"400\" minor=\"400\" angle=\"360\"/></shape>"))[0];
        var plainRings = CotParser.Parse(Wrap("c-2", "u-d-c-c", "32.45", "36.6", "<shape><ellipse major=\"100\" minor=\"100\" angle=\"360\"/><ellipse major=\"200\" minor=\"200\" angle=\"360\"/></shape>"))[0];
        Check(one.IsRangeCircle && one.Rings.Count == 1 && plainC.Rings == null && !plainC.IsMeasure && plainRings.Rings != null && plainRings.Rings.Count == 2 && !plainRings.IsMeasure && plainRings.EllipseMajor == 200,
            "range rings: one ring is still a range circle; a drawn circle stays a drawing, with its inner rings when it has them");
        var manyRings = CotParser.Parse(Wrap("rc-3", "u-r-b-c-c", "32.45", "36.6", "<shape>" + string.Concat(Enumerable.Range(1, 60).Select(i => $"<ellipse major=\"{i * 10}\" minor=\"{i * 10}\" angle=\"360\"/>")) + "</shape>"))[0];
        Check(manyRings.Rings.Count == CotParser.MaxRings, "range rings: at most " + CotParser.MaxRings + " are kept");

        var bz = CotParser.Parse(Wrap("be-1", "u-r-b-bullseye", "32.45", "36.6", "<bullseye mils=\"true\" distance=\"1500\" bearingRef=\"M\" bullseyeUID=\"be-1\" distanceUnits=\"m\" edgeToCenter=\"true\" rangeRingVisible=\"false\" title=\"ROCK\" hasRangeRings=\"false\"/><contact callsign=\"ROCK\"/>"))[0];
        Check(bz.Bullseye != null && bz.IsMeasure && bz.IsDrawing && !bz.IsLive && bz.Bullseye.Distance == 1500 && bz.Bullseye.BearingRef == "M" && bz.Bullseye.Mils && bz.Bullseye.EdgeToCenter && bz.Bullseye.Title == "ROCK", "bullseye: radius, north reference, mils and direction are read");
        var bz2 = CotParser.Parse(CotWriter.For(bz))[0];
        Check(bz2.Bullseye != null && bz2.Bullseye.Distance == 1500 && bz2.Bullseye.BearingRef == "M" && bz2.Bullseye.Mils && bz2.Bullseye.EdgeToCenter && bz2.Bullseye.Title == "ROCK" && bz2.Callsign == "ROCK" && bz2.Type == "u-r-b-bullseye", "bullseye: written and read back the same");
        var bzBad = CotParser.Parse(Wrap("be-2", "u-r-b-bullseye", "32.45", "36.6", "<bullseye distance=\"-5\" bearingRef=\"X\" title=\"" + new string('A', 300) + "\"/>"))[0];
        Check(bzBad.Bullseye != null && bzBad.Bullseye.Distance == 1000 && bzBad.Bullseye.BearingRef == "M" && bzBad.Bullseye.Title.Length == 80, "bullseye: bad values fall back, a long title is cut");
        Check(CotParser.Parse(Wrap("be-3", "u-r-b-bullseye", "32.45", "36.6", ""))[0].Bullseye == null, "bullseye: without its <bullseye> it is a plain point");


        var sw = CotParser.Parse(Wrap("sw-1", "u-d-f", "32.45", "36.6", "<link point=\"32.45,36.6\"/><link point=\"32.46,36.6\"/><strokeWeight value=\"6.5\"/>"))[0];
        Check(sw.StrokeWeight == 6.5 && CotWriter.For(sw).Contains("<strokeWeight value=\"6.5\"/>") && CotParser.Parse(CotWriter.For(sw))[0].StrokeWeight == 6.5, "line weight: read, and written back as it was");
        var sw0 = CotParser.Parse(Wrap("sw-2", "u-d-f", "32.45", "36.6", "<link point=\"32.45,36.6\"/><link point=\"32.46,36.6\"/><strokeWeight value=\"-2\"/>"))[0];
        Check(double.IsNaN(sw0.StrokeWeight) && CotWriter.For(sw0).Contains("<strokeWeight value=\"3.0\"/>"),
            "line weight: a bad weight is ignored (3 is written)");

        string Seg(string a, string b) => System.Security.SecurityElement.Escape($"<event version='2.0' uid='p' type='u-d-f' how='h-e'><point lat='0' lon='0' hae='0' ce='0' le='0'/><detail><link point='{a}'/><link point='{b}'/></detail></event>");
        var tl = CotParser.Parse(Wrap("tl-1", "u-d-f-m", "0.0", "0.0", $"<link line=\"{Seg("32.4501,36.6001", "32.4502,36.6002")}\"/><link line=\"{Seg("32.4511,36.6011", "32.4512,36.6012")}\"/><link line=\"not xml at all\"/><link line=\"{Seg("32.45,36.6", "95,400")}\"/><strokeColor value=\"-65536\"/>"))[0];
        Check(tl.Strokes != null && tl.Strokes.Count == 2 && Near(tl.Lat, 32.4501, 1e-9) && Near(tl.Lon, 36.6001, 1e-9) && tl.IsDrawing && Near(tl.Strokes[1][1].Lat, 32.4512, 1e-9),
            "telestration: each stroke is read, a broken one is skipped, and the item sits at its first point (not 0,0)");
        var tlBig = CotParser.Parse(Wrap("tl-2", "u-d-f-m", "0", "0", string.Concat(Enumerable.Range(0, 400).Select(i => $"<link line=\"{Seg("32.45,36.6", "32.46,36.61")}\"/>"))))[0];
        Check(tlBig.Strokes.Count == CotParser.MaxStrokes, "telestration: at most " + CotParser.MaxStrokes + " strokes are kept");
        Check(CotParser.Parse(Wrap("tl-3", "u-d-f-m", "0", "0", "<link line=\"&lt;!DOCTYPE x [&lt;!ENTITY a 'b'&gt;]&gt;&lt;event/&gt;\"/>"))[0].Strokes == null, "telestration: a stroke with a DTD is refused");

        var ol = CotParser.Parse(Wrap("ol-1", "b-m-p-s-m", "32.45", "36.6", "<shape><polyline closed=\"true\" color=\"#80FF0000\" fillColor=\"#00FF00\"><vertex lat=\"32.45\" lon=\"36.6\"/><vertex lat=\"32.46\" lon=\"36.6\"/><vertex lat=\"32.46\" lon=\"36.61\"/><vertex lat=\"200\" lon=\"36.61\"/></polyline></shape><contact callsign=\"Yard\"/>"))[0];
        Check(ol.Outline != null && ol.Outline.Count == 3 && ol.OutlineClosed && ol.OutlineArgb == unchecked((int)0x80FF0000) && ol.OutlineFillArgb == unchecked((int)0xFF00FF00) && !ol.IsDrawing && ol.Points.Count == 0,
            "marker outline: its corners and colours are read, a corner off the Earth is dropped, and it stays a marker");
        Check(CotParser.Colour("-65536") == -65536 && CotParser.Colour("#FFFFFF") == -1 && CotParser.Colour("#12") == null && CotParser.Colour("red") == null && CotParser.Colour("") == null, "marker outline: colours as a number, #RRGGBB or #AARRGGBB");

        string dpXml = CotWriter.Pointer("ME-1", "a-f-G-U-C-I", "Alpha 1", 32.45, 36.6, 812.3);
        var dpe = CotParser.Parse(dpXml)[0];
        Check(dpe.Uid == "ME-1.SPI1" && dpe.Type == "b-m-p-s-p-i" && dpe.IsSpi && dpe.IsLive && dpe.ParentUid == "ME-1" && dpe.Callsign == "Alpha 1.DP1" && Near(dpe.Hae, 812.3, 0.01)
              && Near((dpe.Stale - dpe.Time).TotalSeconds, 20, 0.01) && dpXml.Contains("type=\"a-f-G-U-C-I\" relation=\"p-p\""), "digital pointer: a sensor point of interest tied to its owner, alive for 20 s");
        Check(CotWriter.Pointer("ME-1", null, "A<B", 1, 2, double.NaN).Contains("hae=\"9999999.0\"") && CotParser.Parse(CotWriter.Pointer("ME-1", null, "A<B\"", 1, 2, double.NaN))[0].Callsign == "A<B\".DP1", "digital pointer: no height when unknown, and the name is escaped");


        Console.WriteLine($"{passes} passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    // --- TAK Server link: account from ArmaTAK, enrollment, TLS streaming, against a stand-in TAK Server ---
    static void TakServerChecks()
    {
        var acct = CotParser.Parse("<event version=\"2.0\" uid=\"ARMATAK-TAKSERVER\" type=\"y-a-t-s\" how=\"m-g\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:05:00Z\"><point lat=\"0\" lon=\"0\"/><detail><__takserver host=\"tak.example\" enrollPort=\"8446\" streamPort=\"8089\" username=\"zeus\" password=\"p&amp;w\" role=\"zeus\"/></detail></event>");
        var prof = acct.Count == 1 ? TakServerProfile.FromEvent(acct[0]) : null;
        Check(prof != null && prof.Host == "tak.example" && prof.Username == "zeus" && prof.Password == "p&w" && prof.StreamPort == 8089 && prof.RoleLabel == "Zeus", "TAK Server account from ArmaTAK");
        var accStore = new TrackStore(); CotEvent got = null; accStore.TakServerAccount += ev => got = ev;
        accStore.Apply(acct[0], FeedRole.Team);
        Check(got != null && accStore.Snapshot().Count == 0, "account event raised, not drawn");
        // Security review S9: packages nested more than 2 deep are not opened.
        byte[] Zip(string name, byte[] content)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                using (var es = z.CreateEntry(name).Open()) es.Write(content, 0, content.Length);
                return ms.ToArray();
            }
        }
        var inner = Encoding.UTF8.GetBytes("<event version=\"2.0\" uid=\"deep\" type=\"a-h-G\" how=\"h-e\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T05:00:00Z\"><point lat=\"1\" lon=\"1\"/><detail/></event>");
        var nested = Zip("a.cot", inner);
        for (int i = 0; i < 4; i++) nested = Zip("p" + i + ".zip", nested);
        var deepFile = Path.Combine(Path.GetTempPath(), "tabtak-s9-" + Guid.NewGuid().ToString("N") + ".zip");
        File.WriteAllBytes(deepFile, nested);
        try { var dp = DataPackage.Load(deepFile); Check(dp.Events.Count == 0 && dp.Skipped.Any(x => x.Contains("nested too deep")), "data packages nested too deep are not opened"); }
        finally { File.Delete(deepFile); }
        // Security review S10: live contacts and chat ids are bounded.
        var flood = new TrackStore();
        for (int i = 0; i < TrackStore.MaxTracks + 300; i++)
            flood.Apply(new CotEvent { Uid = "flood-" + i, Type = "a-h-G", Lat = 1, Lon = 1, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) }, FeedRole.Team);
        Check(flood.Snapshot().Count <= TrackStore.MaxTracks && flood.Snapshot().Any(t => t.Event.Uid == "flood-" + (TrackStore.MaxTracks + 299)), "contacts capped at " + TrackStore.MaxTracks + ", newest kept");
        // Security review S11: an account decides where TABTAK sends everything, so only from this PC or our own ArmaTAK.
        UdpFeed.SelfSource = null;
        Check(UdpFeed.TrustedForAccount(System.Net.IPAddress.Loopback), "TAK account accepted from this PC");
        Check(!UdpFeed.TrustedForAccount(System.Net.IPAddress.Parse("192.168.1.50")), "TAK account refused from another LAN host");
        UdpFeed.SelfSource = System.Net.IPAddress.Parse("192.168.1.20");
        Check(UdpFeed.TrustedForAccount(System.Net.IPAddress.Parse("192.168.1.20")), "TAK account accepted from the ArmaTAK that sends our position");
        Check(!UdpFeed.TrustedForAccount(System.Net.IPAddress.Parse("192.168.1.50")), "TAK account still refused from others");
        UdpFeed.SelfSource = null;
        // Security review S3: only this PC, unless another computer is allowed.
        UdpFeed.AllowedSources = new string[0];
        Check(UdpFeed.SourceAllowed(System.Net.IPAddress.Loopback), "CoT from this PC accepted");
        Check(!UdpFeed.SourceAllowed(System.Net.IPAddress.Parse("192.0.2.77")), "CoT from another computer refused by default");
        UdpFeed.AllowedSources = new[] { "192.0.2.77" };
        Check(UdpFeed.SourceAllowed(System.Net.IPAddress.Parse("192.0.2.77")) && !UdpFeed.SourceAllowed(System.Net.IPAddress.Parse("192.0.2.78")), "AllowedSources lets in just the listed computer");
        UdpFeed.AllowedSources = new[] { "any" };
        Check(UdpFeed.SourceAllowed(System.Net.IPAddress.Parse("192.0.2.78")), "AllowedSources=any lets everyone in");
        UdpFeed.AllowedSources = new string[0];
        var big = new StringBuilder("<event version=\"2.0\" uid=\"big\" type=\"u-d-f\" how=\"h-e\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T05:00:00Z\"><point lat=\"1\" lon=\"1\"/><detail>");
        for (int i = 0; i < 3000; i++) big.Append($"<link point=\"1.{i:0000},1.0\"/>");
        big.Append("</detail></event>");
        var bigEv = CotParser.Parse(big.ToString());
        Check(bigEv.Count == 1 && bigEv[0].Points.Count == CotParser.MaxPoints, "drawing points capped at " + CotParser.MaxPoints);
        Check(CotWriter.TakLinkStatus(true, "me-1").Contains("type=\"y-a-t-l\"") && CotWriter.TakLinkStatus(true, "me-1").Contains("linked=\"true\" uid=\"me-1\""), "TAK link status for ArmaTAK (y-a-t-l)");
        // Security review S1: terrain names are plain identifiers only.
        Check(CotParser.CleanWorld(" Salkhad ") == "salkhad" && CotParser.CleanWorld("chernarus_summer") == "chernarus_summer", "plain terrain names kept");
        Check(CotParser.CleanWorld("altis\nImagery=\\\\evil\\share") == null && CotParser.CleanWorld("../x") == null && CotParser.CleanWorld("") == null, "terrain names with line breaks or paths refused");
        // Hardening: coordinates the drawing code cannot draw, a map list that names a path, deep JSON, a slow regex.
        {
            string bad = "<event version='2.0' uid='BAD-1' type='u-d-f' time='2026-01-01T00:00:00Z' start='2026-01-01T00:00:00Z' stale='2026-01-01T01:00:00Z' how='h-e'>"
                + "<point lat='NaN' lon='1e30' hae='0' ce='0' le='0'/><detail><link point='10,1e30'/><link point='Infinity,5'/><link point='10,20'/>"
                + "<shape><ellipse major='1e30' minor='5' angle='0'/></shape></detail></event>";
            var be = CotParser.Parse(bad);
            Check(be.Count == 1 && be[0].Lat == 0 && be[0].Lon == 0 && be[0].Points.Count == 1 && be[0].Points[0].Lon == 20 && !be[0].HasEllipse,
                "CoT with NaN, infinite or huge coordinates is drawn nowhere it cannot be");
            Check(CotParser.OnEarth(32.5, 36.6) && !CotParser.OnEarth(double.NaN, 0) && !CotParser.OnEarth(0, double.PositiveInfinity) && !CotParser.OnEarth(91, 0), "OnEarth takes real coordinates only");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            CotParser.Parse(string.Concat(System.Linq.Enumerable.Repeat("<?xml ", 11000)));
            Check(sw.ElapsedMilliseconds < 2000, "a packet of unfinished XML declarations is refused quickly (" + sw.ElapsedMilliseconds + " ms)");
        }
        var inj = CotParser.Parse("<event version=\"2.0\" uid=\"s\" type=\"a-f-G\" how=\"m-g\" time=\"2026-12-06T04:00:00Z\" start=\"2026-12-06T04:00:00Z\" stale=\"2026-12-06T04:05:00Z\"><point lat=\"1\" lon=\"1\"/><detail><__armatak world=\"altis&#10;Imagery=x\"/></detail></event>");
        Check(inj.Count == 1 && inj[0].World == null, "CoT terrain name with &#10; ignored");

        var buf = new StringBuilder("<?xml version=\"1.0\"?><event uid=\"a\"><detail/></event><event uid=\"b\"/><event uid=\"c\"><det");
        var fr = TakFraming.TakeEvents(buf);
        Check(fr.Count == 2 && fr[0].EndsWith("</event>") && fr[1] == "<event uid=\"b\"/>" && buf.ToString() == "<event uid=\"c\"><det", "TAK Server framing");
        Check(TakFraming.JsonString("{\"signedCert\":\"QUJD\\n\",\"ca0\":\"x\"}", "signedCert") == "QUJD\n", "enrollment JSON");
        var ne = TakFraming.NameEntries("<ns2:certificateConfig><nameEntries><nameEntry name=\"O\" value=\"TAK\"/><nameEntry name=\"OU\" value=\"Arma\"/></nameEntries></ns2:certificateConfig>");
        Check(ne.Count == 2 && ne[0].Value == "TAK" && ne[1].Key == "OU", "enrollment name entries");
        var subj = new System.Security.Cryptography.X509Certificates.X500DistinguishedName(TakFraming.CsrSubject("builtin-blufor", ne));
        var rdn = new System.Security.Cryptography.X509Certificates.X500DistinguishedName(subj.RawData).Format(false);
        Check(subj.RawData.Length > 0 && TakFraming.CsrSubject("a,b", ne) == "OU=Arma, O=TAK, CN=a_b", "CSR subject: CN first when encoded (" + rdn + ")");
        var pemCsr = TakFraming.CsrPem(new byte[] { 1, 2, 3 });
        Check(pemCsr == "-----BEGIN CERTIFICATE REQUEST-----\nAQID\n-----END CERTIFICATE REQUEST-----\n", "CSR sent as PEM text");

        var mnames = TakFraming.MissionNames("{\"version\":\"3\",\"data\":[{\"name\":\"ArmaTAK OPFOR\",\"uids\":[{\"data\":\"u\",\"details\":{\"name\":\"nested\"}}]},{\"name\":\"ArmaTAK BLUFOR\",\"keywords\":[]}]}");
        Check(mnames.Count == 2 && mnames[0] == "ArmaTAK BLUFOR" && mnames[1] == "ArmaTAK OPFOR", "Data Sync mission names (" + string.Join("|", mnames) + ")");
        Check(TakFraming.PickMission(mnames, "west", "BLUFOR") == "ArmaTAK BLUFOR" && TakFraming.PickMission(mnames, "east", "OPFOR") == "ArmaTAK OPFOR", "markers go into the side's mission");
        Check(TakFraming.PickMission(mnames, "zeus", "Zeus") == null && TakFraming.PickMission(new[] { "Zeus notes" }, "zeus", "Zeus") == "Zeus notes", "Zeus never writes into a side's mission");
        Check(TakFraming.PickMission(new[] { "Op X" }, "west", "BLUFOR") == "Op X" && TakFraming.PickMission(new string[0], "west", "BLUFOR") == null, "only mission used; none, none");
        var tg = TakFraming.PublishTargets(new[] { "Alpha plan", "ArmaTAK BLUFOR", "ArmaTAK OPFOR", "Zeus notes" }, "west", "BLUFOR");
        Check(tg.Count == 4 && tg[0] == "ArmaTAK BLUFOR", "package publish: side's mission offered first (" + string.Join("|", tg) + ")");
        Check(string.Join("|", TakFraming.PublishTargets(new[] { "ArmaTAK BLUFOR", "Zeus notes" }, "zeus", "Zeus")) == "Zeus notes", "package publish: Zeus only into Zeus missions");
        Check(TakFraming.PublishTargets(new string[0], "west", "BLUFOR").Count == 0, "package publish: no missions, no choice");
        Check(TakFraming.UploadName("Op <x>/y?.zip") == "Op _x__y_.zip" && TakFraming.UploadName("") == "package.zip", "package publish: file name safe for the TAK Server");
        Check(TakFraming.UploadMime("a.KMZ") == "application/vnd.google-earth.kmz" && TakFraming.UploadMime("a.dpk") == "application/x-zip-compressed", "package publish: file types");
        var kmlEv = new CotEvent { Uid = "k1", Type = "b-m-p-s-m", Lat = 1, Lon = 2, Callsign = "From KML" };
        Check(TakFraming.PackageItemCot(kmlEv, DateTime.UtcNow).Contains("uid=\"k1\""), "package publish: KML item written as a marker");
        Check(TakFraming.ToMission("<event><detail><x/></detail></event>", "A&B") == "<event><detail><x/><marti><dest mission=\"A&amp;B\"/></marti></detail></event>", "mission tag added to the detail");
        var ms = new TrackStore(); ms.OwnPackage = "mine";
        ms.ApplyPackage("mine", new[] { new CotEvent { Uid = "own", Type = "b-m-p-s-m", Lat = 1, Lon = 1 } });
        ms.ApplyMission("M", new[] { new CotEvent { Uid = "own", Type = "b-m-p-s-m", Lat = 2, Lon = 2 }, new CotEvent { Uid = "g1", Type = "u-d-r", Lat = 1, Lon = 1 } });
        Check(ms.Snapshot().Find(t => t.Event.Uid == "own").Package == "mine" && ms.Snapshot().Find(t => t.Event.Uid == "g1").Package == "mission:M", "mission copy of our own marker stays ours");
        ms.ApplyMission("M", new CotEvent[0]);
        Check(ms.Snapshot().Find(t => t.Event.Uid == "g1") == null && ms.Snapshot().Find(t => t.Event.Uid == "own") != null, "removed from the mission, removed here");

        // v0.9.20: which account. In Arma, ArmaTAK's (even "none for your slot") wins; outside, the built-in one.
        var arma = new TakServerProfile { Host = "h", Username = "armatak-opfor", Role = "east" };
        var noAcct = new TakServerProfile { Role = "east" };
        var manual = new TakServerProfile { Host = "h", Username = "typed", Role = "manual" };
        var bi = new TakServerProfile { Host = "h", Username = "builtin-blufor", Role = "west", BuiltIn = true };
        var empty = new TakServerProfile();
        TakServerProfile C(bool on, TakServerProfile a, bool fresh, bool inArma, TakServerProfile m, string mode, bool silent = false) => TakServerProfile.Choose(on, a, fresh, inArma, silent, m, bi, mode);
        Check(C(true, null, false, false, empty, "outside") == bi, "TAK account: built-in at start, not in Arma");
        Check(C(true, arma, true, true, empty, "outside") == arma, "TAK account: ArmaTAK's slot account wins in a mission");
        Check(C(true, noAcct, true, true, empty, "outside").IsEmpty && C(true, noAcct, false, true, empty, "always").IsEmpty, "TAK account: 'no account for your slot' never falls back to BLUFOR");
        Check(C(true, null, false, true, empty, "outside").IsEmpty, "TAK account: joining a mission, the built-in one waits for ArmaTAK's (outside)");
        Check(C(true, null, false, true, empty, "outside", true) == bi, "TAK account: a mission that hands out none falls back to the built-in one");
        Check(C(true, null, false, true, empty, "off", true).IsEmpty && C(true, null, false, true, manual, "outside", true) == manual, "TAK account: no fallback when it is set to never, and a typed one goes first");
        Check(C(true, noAcct, true, true, empty, "outside", true).IsEmpty && C(true, arma, true, true, empty, "outside", true) == arma, "TAK account: whatever ArmaTAK says still beats the fallback");
        MissionAccountTests.Run((ok, what) => Check(ok, what));
        ChatGroupTests.Run((ok, what) => Check(ok, what));
        Check(C(true, null, false, true, empty, "always") == bi, "TAK account: in a mission without accounts, built-in kept (always)");
        Check(C(true, arma, false, false, empty, "outside") == bi, "TAK account: back to built-in after leaving the mission");
        Check(C(true, null, false, false, manual, "outside") == manual && C(true, arma, true, true, manual, "outside") == arma, "TAK account: typed account over built-in, Arma's over typed");
        Check(C(true, null, false, false, empty, "off").IsEmpty && C(false, arma, true, true, manual, "always").IsEmpty, "TAK account: built-in off; link off");
        var shipped = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "Resources");
        if (!File.Exists(Path.Combine(shipped, BuiltInTak.P12Name))) Console.WriteLine("SKIP: shipped built-in TAK account (no private extras in this tree)");
        else try
        {
            var sp = BuiltInTak.Load(File.ReadAllBytes(Path.Combine(shipped, BuiltInTak.P12Name)), File.ReadAllBytes(Path.Combine(shipped, BuiltInTak.InfoName)), File.ReadAllBytes(Path.Combine(shipped, BuiltInTak.CaName)));
            Check(sp != null && !string.IsNullOrEmpty(sp.Username) && !string.IsNullOrEmpty(sp.Host) && sp.StreamPort > 0 && sp.MissionPort > 0 && sp.Role == "west"
                && sp.Cert.HasPrivateKey && sp.Ca != null && sp.Cert.NotAfter > DateTime.Now.AddDays(60),
                $"TAK account: shipped built-in account {sp?.Username}@{sp?.Host}, valid to {sp?.Cert.NotAfter:yyyy-MM-dd}, CA {sp?.Ca.GetNameInfo(X509NameType.SimpleName, false)}");
        }
        catch (Exception ex) { Check(false, "TAK account: shipped built-in account: " + ex.Message); }

        // v0.9.37: update check reads latest.json and GitHub release answers, compares versions as numbers.
        var ui = UpdateCheck.Parse("{\"version\": \"0.9.40\", \"url\": \"https://github.com/x/y/releases\", \"notes\": \"Line \\\"one\\\"\"}");
        Check(ui != null && ui.Version == "0.9.40" && ui.Url == "https://github.com/x/y/releases" && ui.Notes == "Line \"one\"", "update: latest.json read");
        var gr = UpdateCheck.Parse("{\"tag_name\":\"v1.0.0\",\"html_url\":\"https://github.com/x/y/releases/tag/v1.0.0\",\"body\":\"n\"}");
        Check(gr != null && gr.Version == "1.0.0" && gr.Url.EndsWith("v1.0.0"), "update: GitHub release answer read");
        Check(UpdateCheck.Parse("{\"version\":\"0.9.40\",\"url\":\"javascript:alert(1)\"}").Url == "" && UpdateCheck.Parse("{\"version\":\"0.9.40\",\"url\":\"http://x\"}").Url == "", "update: only https pages kept");
        Check(UpdateCheck.Parse("{\"version\":\"latest\"}") == null && UpdateCheck.Parse("") == null && UpdateCheck.Parse("<html>") == null, "update: no version, no answer");
        Check(UpdateCheck.Compare("0.9.10", "0.9.9") > 0 && UpdateCheck.Compare("0.9.36", "0.9.36") == 0 && UpdateCheck.Compare("0.9.36", "1.0") < 0 && UpdateCheck.Compare("1.0", "1.0.0") == 0, "update: versions compared as numbers");
        Check(UpdateCheck.IsNewer(ui, "0.9.37") && !UpdateCheck.IsNewer(ui, "0.9.40") && !UpdateCheck.IsNewer(null, "0.9.37"), "update: newer only when higher");
        Check(UpdateCheck.Compare("0.10.0", "0.9.99") > 0 && UpdateCheck.Compare("0.10.1", "0.10.0") > 0, "update: 0.10.0 is newer than any 0.9.x");
        const string oldLatest = "https://raw.githubusercontent.com/Roborob1234/TABTAK-Public/main/latest.json";
        Check(UpdateCheck.DefaultUrl == "https://raw.githubusercontent.com/CSQN-Mod-Team/TABTAK-Public/main/latest.json" && UpdateCheck.DefaultPage == "https://github.com/CSQN-Mod-Team/TABTAK-Public/releases", "update: reads the repository at its new address");
        string movedIni = Path.GetTempFileName();
        File.WriteAllText(movedIni, "UpdateUrl=" + oldLatest + "\nBugReportRepo=Roborob1234/TABTAK-Public\n"); var mv = Settings.LoadFrom(movedIni);
        Check(mv.UpdateUrl == UpdateCheck.DefaultUrl && mv.BugReportRepo == BugReport.DefaultRepo, "update: the old addresses saved in settings.ini become the new ones");
        File.WriteAllText(movedIni, "UpdateUrl=https://example.org/latest.json\nBugReportRepo=someone/fork\n"); mv = Settings.LoadFrom(movedIni);
        Check(mv.UpdateUrl == "https://example.org/latest.json" && mv.BugReportRepo == "someone/fork", "update: an address you set yourself stays");
        File.Delete(movedIni);
        Check(UpdateCheck.SafeSource(UpdateCheck.DefaultUrl) && UpdateCheck.SafeSource("http://127.0.0.1:5/latest.json") && !UpdateCheck.SafeSource("http://example.com/latest.json") && !UpdateCheck.SafeSource("file:///c:/x.json"), "update: check address https or this PC only");
        var repoLatest = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "latest.json");
        var rl = File.Exists(repoLatest) ? UpdateCheck.Parse(File.ReadAllText(repoLatest)) : null;
        Check(rl != null && UpdateCheck.SafePage(rl.Url), "update: repository latest.json readable (" + rl?.Version + ")");
        Check(rl != null && (rl.CanInstall || !File.ReadAllText(repoLatest).Contains("\"download\"")), "update: a download in latest.json is one TABTAK accepts (right version, address, size, SHA-256 and signature)");

        MissionReread();
        TakHealthTests.Run(Check);
        UsageTests.Run(Check);
        BundleTests.Run(Check);
        ExCheckTests.Run(Check);
        LineOfSightTests.Run(Check);
        ViewshedTests.Run(Check);
        HaloTests.Run(Check);
        JumpScreenTests.Run(Check);
        ScrubTests.Run(Check);
        MissionPaceTests.Run(Check);
        UnitSymbolTests.Run(Check);
        MissionRemovalTests.Run(Check);
        ServerTrackingTests.Run(Check);
        try { TakStandIn.Run(Check); }
        catch (Exception ex) { Check(false, "TAK Server stand-in: " + ex); }
    }

    /// <summary>A Data Sync mission read again holds what was last stored there, which can be older than what came live.</summary>
    static void MissionReread()
    {
        var t0 = DateTime.UtcNow.AddMinutes(-10);
        CotEvent At(double lat, int minute) => new CotEvent { Uid = "m-1", Type = "b-m-p-s-m", How = "h-g-i-g-o", Callsign = "RP", Lat = lat, Lon = 25.2, Time = t0.AddMinutes(minute), Stale = t0.AddDays(1) };
        var st = new TrackStore();
        double Lat() => st.Snapshot().Single().Event.Lat;
        st.ApplyMission("A", new[] { At(1, 0) });
        st.Apply(At(2, 1), FeedRole.Team, fromServer: true);
        st.ApplyMission("A", new[] { At(1, 0) });
        Check(Lat() == 2, "mission re-read: an old position does not come back over a newer live one");
        st.ApplyMission("A", new[] { At(3, 2) });
        Check(Lat() == 3, "mission re-read: a newer position in the mission is taken");
        st.Apply(At(4, 3), FeedRole.Team, fromServer: true);
        st.ApplyMission("A", new[] { At(3, 2) });
        st.ApplyMission("A", new CotEvent[0]);
        Check(st.Snapshot().Count == 0, "mission re-read: a mark moved live still goes when it is removed from the mission");
    }

    /// <summary>Our own team colour and role (TrackStore.SetMyIcon).</summary>
    static void MyIcon()
    {
        CotEvent Gps() => new CotEvent { Uid = "ME", Type = "a-f-G-U-C-I", Callsign = "Hawg 1", Lat = 32, Lon = 36.7, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddMinutes(5) };
        var st = new TrackStore();
        st.Apply(Gps(), FeedRole.Self);
        st.SetMyIcon("darkblue", "medic");
        Check(st.Self.Event.GroupName == "Dark Blue" && st.Self.Event.GroupRole == "Medic", "own icon: put on the position we already have, in ATAK's spelling");
        st.Apply(Gps(), FeedRole.Self);
        string rep = TakFraming.SelfReport(st.Self.Event, "Hawg 1", "0.9.53");
        Check(rep.Contains("<__group name=\"Dark Blue\" role=\"Medic\"/>"), "own icon: it goes out with every report");
        st.Apply(new CotEvent { Uid = "OTHER", Type = "a-f-G-U-C-I", GroupName = "Red", GroupRole = "HQ", Lat = 32, Lon = 36.7 }, FeedRole.Team);
        Check(st.Snapshot().Single(t => t.Event.Uid == "OTHER").Event.GroupName == "Red", "own icon: nobody else's changes");
        st.SetMyIcon("", "RTO");
        st.Apply(Gps(), FeedRole.Self);
        Check(st.Self.Event.GroupName == "Cyan" && st.Self.Event.GroupRole == "RTO", "own icon: a role alone goes with ATAK's default colour");
        st.SetMyIcon("nonsense", "");
        st.Apply(Gps(), FeedRole.Self);
        Check(st.Self.Event.GroupName == "" && st.Self.Event.GroupRole == "", "own icon: automatic leaves reports as they come");
        string cmd = CotWriter.MyIcon("Dark Blue", "Forward Observer");
        Check(cmd.Contains("type=\"y-a-t-m\"") && cmd.Contains("<__tabtak_icon team=\"Dark Blue\" role=\"Forward Observer\"/>"), "own icon: what ArmaTAK is told");
    }

    /// <summary>A position entered by hand, for a user with no GPS (TrackStore.SetManual).</summary>
    static void ManualPosition()
    {
        CotEvent Me(string uid, double lat, int life = 300) => new CotEvent { Uid = uid, Type = "a-f-A-M-H", How = "m-g", Callsign = "Hawg 1", GroupName = "Cyan", GroupRole = "Team Lead", Lat = lat, Lon = 36.7, Course = 90, Speed = 5, Time = DateTime.UtcNow, Stale = DateTime.UtcNow.AddSeconds(life) };
        var st = new TrackStore(); int back = 0; st.ManualReplaced += () => back++;
        Check(!st.ManualActive && st.Self == null && !st.GpsLive, "manual position: none at start");
        Check(!st.SetManual(double.NaN, 1, double.NaN, "TABTAK-PC", "Tablet") && !st.SetManual(95, 1, double.NaN, "TABTAK-PC", "Tablet") && !st.ManualActive, "manual position: a point off the Earth is refused");
        Check(st.SetManual(32.4, 36.7, 1000, "TABTAK-PC", "Tablet") && st.ManualActive && st.Self?.Event.Lat == 32.4 && st.SelfUid == "TABTAK-PC" && st.GpsUid == null, "manual position: it is our own position");
        st.Expire(); st.Clear();
        Check(st.Self?.Event.Lat == 32.4, "manual position: never goes stale, and Clear contacts keeps it");
        Check(st.SetManual(32.5, 36.7, double.NaN, "other", "Tablet") && st.Self.Event.Lat == 32.5 && st.SelfUid == "TABTAK-PC" && st.Snapshot().Count == 1, "manual position: moved");

        // What goes to the TAK Server: marked as entered by hand, and read back as a user that goes stale.
        string rep = TakFraming.SelfReport(st.Self.Event, "Alpha 1", "0.9.50");
        var read = CotParser.Parse(rep).Single();
        Check(rep.Contains("how=\"h-e\"") && rep.Contains("geopointsrc=\"USER\"") && read.Remarks == TrackStore.ManualRemark && read.ManualFix && read.IsLive && !rep.Contains("<track"), "manual position: reported as entered by hand, still a live user");
        Check(read.Type == "a-f-G-U-H" && read.DrawnSidc == "SFGPU-----A----" && st.Self.Event.DrawnSidc == "SFGPU-----A----" && read.Affiliation == 'f' && read.Callsign == "Alpha 1" && read.Uid == st.SelfUid, "manual position: a headquarters for others and for us, same user and side");
        var team = Me("S", 32); team.ManualFix = true;
        string teamRep = TakFraming.SelfReport(team, "Hawg 1", "0.9.50");
        Check(teamRep.Contains("<__group name=\"Cyan\" role=\"HQ\"/>") && !rep.Contains("<__group"), "manual position: role HQ, team colour kept, no team made up");
        string gpsRep = TakFraming.SelfReport(Me("S", 32), "Hawg 1", "0.9.50");
        Check(CotParser.Parse(gpsRep).Single() is CotEvent gr2 && gr2.DrawnSidc == null && gr2.Type == Me("S", 32).Type && !gpsRep.Contains("role=\"HQ\""), "manual position: with GPS the normal symbol and role");
        Check(gpsRep.Contains("how=\"m-g\"") && !gpsRep.Contains("precisionlocation") && !gpsRep.Contains("<remarks"), "manual position: a GPS report is unchanged");
        Check(!CotParser.Parse(rep.Replace("<takv", "<x").Replace(" endpoint=\"*:-1:stcp\"", "")).Single().IsLive, "manual position: a hand-placed marker (no takv) is still a mark");
        st.Apply(read, FeedRole.Team);
        Check(st.ManualActive && st.Self.ExpiresUtc == DateTime.MaxValue, "manual position: our own report coming back changes nothing");
        st.Apply(new CotEvent { Uid = "x", Type = "t-x-d-d", DeleteTarget = "TABTAK-PC" }, FeedRole.Team);
        Check(st.Self != null, "manual position: nor does its removal by the server");

        // Real GPS takes over.
        st.Apply(Me("ARMA-1", 33), FeedRole.Self);
        Check(!st.ManualActive && back == 1 && st.SelfUid == "ARMA-1" && st.Self.Event.Lat == 33 && st.Snapshot().Count == 1 && st.GpsLive && st.GpsUid == "ARMA-1", "manual position: GPS replaces it");
        Check(!st.SetManual(32, 36, double.NaN, "TABTAK-PC", "Tablet") && !st.ManualActive, "manual position: refused while GPS is arriving");
        st.Self.ReceivedUtc = DateTime.UtcNow.AddSeconds(-11);
        Check(st.SetManual(32, 36, double.NaN, "TABTAK-PC", "Tablet") && st.SelfUid == "ARMA-1" && st.Self.Event.Callsign == "Hawg 1" && st.Self.Event.Type == "a-f-A-M-H" && st.Self.Event.GroupName == "Cyan" && double.IsNaN(st.Self.Event.Course), "manual position: after GPS is lost we stay the same user, without its course");
        st.CancelManual();
        Check(!st.ManualActive && st.Self?.Event.Lat == 33 && back == 1, "manual position: cancelling shows the last GPS position again");
        st.SetManual(32, 36, double.NaN, "TABTAK-PC", "Tablet"); st.Apply(Me("ARMA-1", 34), FeedRole.Self);
        Check(!st.ManualActive && back == 2 && st.Self.Event.Lat == 34 && st.Self.Trail.Count == 1, "manual position: GPS with the same uid replaces it, and no trail joins the two");
        var gone = new TrackStore(); gone.SetManual(1, 2, double.NaN, "TABTAK-PC", "Tablet"); gone.CancelManual();
        Check(gone.Self == null && gone.SelfUid == null && gone.Snapshot().Count == 0, "manual position: cancelled with no GPS before, there is no own position");
    }

    // --- v0.9.51: DCS aircraft ---
    static CotEvent Dcs(bool own, double lat, double lon, double speed = 200, string extra = "", int life = 10)
    {
        string z(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        var n = DateTime.UtcNow;
        string F(double d) => d.ToString("0.0000000", System.Globalization.CultureInfo.InvariantCulture);
        return CotParser.Parse($"<event version=\"2.0\" uid=\"DCS-Hog_1-1\" type=\"a-f-A-M-F-A\" how=\"m-g\" time=\"{z(n)}\" start=\"{z(n)}\" stale=\"{z(n.AddSeconds(life))}\"><point lat=\"{F(lat)}\" lon=\"{F(lon)}\" hae=\"3000\" ce=\"10\" le=\"10\"/><detail><contact callsign=\"HOG11\"{(own ? " endpoint=\"*:-1:stcp\"" : "")}/><track course=\"90\" speed=\"{F(speed)}\"/>"
            + (own ? "<takv platform=\"DCS World\" device=\"A-10C II\" os=\"1\" version=\"1\"/>" : "<takv platform=\"ARMATAK\" device=\"x\" os=\"1\" version=\"1\"/>") + extra + "</detail></event>").Single();
    }

    static void DcsAircraftTests()
    {
        const string uid = "DCS-Hog_1-1"; const FeedRole T = FeedRole.Team;
        var own = Dcs(true, 32, 36); var stand = Dcs(false, 32, 36.01, life: 360);
        Check(own.FromDcs && own.IsDcsAircraft && own.DcsAirframe == "A-10C II" && own.IsLive, "DCS: a jet's own report is read");
        Check(!stand.FromDcs && stand.IsDcsAircraft && stand.IsLive, "DCS: so is ArmaTAK's stand-in");
        var spi = own.Copy(); spi.Uid += ".SPI"; spi.Type = "b-m-p-s-p-i";
        var arma = stand.Copy(); arma.Uid = "3:14";
        Check(!spi.IsDcsAircraft && !arma.IsDcsAircraft, "DCS: a jet's sensor point and Arma's own aircraft are not DCS aircraft");

        TrackStore Both() { var s = new TrackStore(); s.Apply(Dcs(false, 32, 36.01, life: 360), T); s.Apply(Dcs(true, 32, 36), T, true); return s; }
        Track Jet(TrackStore s) => s.Snapshot().SingleOrDefault(t => t.Event.Uid == uid);
        var st = Both();
        Check(st.Snapshot().Count == 1 && Jet(st).Event.FromDcs, "DCS: both reports are one contact, its own report shown");
        st.Apply(Dcs(false, 32, 36.02, life: 360, extra: "<__video url=\"rtsp://example.invalid:8554/hog\"/>"), T);
        Check(Jet(st).Event.FromDcs && Jet(st).Event.Lon == 36 && Jet(st).Trail.Count == 2, "DCS: the stand-in doesn't pull it back");
        st.Apply(Dcs(true, 32, 36.001), T, true);
        Check(Jet(st).Event.Video != null && Jet(st).Event.Lon == 36.001, "DCS: the stand-in's video goes with it");

        st.Apply(new CotEvent { Uid = uid, Type = "t-x-d-d", DeleteTarget = uid }, T, true);
        Check(Jet(st)?.Event.FromDcs == false && Jet(st).Event.Endpoint == null, "DCS: its server link closing leaves the stand-in");
        st.Apply(new CotEvent { Uid = uid, Type = "t-x-d-d", DeleteTarget = uid }, T);
        Check(Jet(st) == null, "DCS: gone from Arma too, it is gone");
        st = Both(); st.Apply(new CotEvent { Uid = uid, Type = "t-x-d-d", DeleteTarget = uid }, T);
        Check(Jet(st)?.Event.FromDcs == true, "DCS: the stand-in's delete leaves the jet's own report");
        st = new TrackStore(); st.Apply(Dcs(true, 32, 36), T, true); st.Apply(new CotEvent { Uid = uid, Type = "t-x-d-d", DeleteTarget = uid }, T, true);
        Check(Jet(st) == null, "DCS: a jet with one report goes with its delete");

        st = new TrackStore(); st.Apply(Dcs(false, 32, 36, life: 360), T); st.Apply(Dcs(true, 32, 36, life: 1), T, true);
        Check(Jet(st).Event.FromDcs, "DCS: own report first");
        Thread.Sleep(1100);
        Check(st.Expire() && Jet(st)?.Event.FromDcs == false && !st.Expire(), "DCS: when its own report goes stale the stand-in shows");
        st.Clear(); Check(Jet(st) == null && !st.Expire(), "DCS: cleared with the rest");

        st = Both();   // the gateway hub's own delete, as it sends it when a pilot leaves the slot
        st.Apply(CotParser.Parse("<event version=\"2.0\" uid=\"DCS-Hog_1-1.delete\" type=\"t-x-d-d\" how=\"m-g\"><point lat=\"0.0\" lon=\"0.0\" hae=\"9999999.0\" ce=\"9999999.0\" le=\"9999999.0\"/><detail><link uid=\"DCS-Hog_1-1\" type=\"a-f-A-M-F-A\" relation=\"none\"/><__forcedelete/></detail></event>").Single(), T, true);
        Check(Jet(st)?.Event.FromDcs == false, "DCS: the hub's delete takes its own report away, and only that");

        st = Both(); st.Apply(Dcs(false, 35, 40, life: 360), T);
        Check(!Jet(st).Event.FromDcs && Jet(st).Event.Lat == 35, "DCS: placed elsewhere in Arma, the place in the mission counts");
        st.Apply(Dcs(true, 32, 36), T, true);
        Check(Jet(st).Event.Lat == 35, "DCS: and stays shown there");

        var rep = new DcsReports(); var t0 = DateTime.UtcNow;
        rep.Add(own, t0, TimeSpan.FromSeconds(10), true); rep.Add(stand, t0, TimeSpan.FromSeconds(360), false);
        Check(rep.Choose(t0.AddSeconds(5)) == rep.Own && rep.Choose(t0.AddSeconds(7)) == rep.StandIn && rep.Choose(t0.AddSeconds(400)) == null, "DCS: its own report wins for 6 seconds, then the stand-in");

        // Between reports: 200 m/s due east.
        var mo = new DcsMotion();
        GeoPoint At(CotEvent e, double got, double at) { var p = mo.Place(new System.Collections.Generic.List<Track> { new Track { Event = e, ReceivedUtc = t0.AddSeconds(got) } }, t0.AddSeconds(at))[0].Event; return new GeoPoint(p.Lat, p.Lon); }
        double East(GeoPoint p) => GeoMath.Distance(32, 36, p.Lat, p.Lon);
        Check(East(At(own, 0, 0)) < 1 && Near(East(At(own, 0, 1)), 200, 3) && Near(East(At(own, 0, 5)), 1000, 10) && Near(East(At(own, 0, 60)), 1000, 10), "DCS: flies on along its course, 5 seconds at most");
        Check(own.Lon == 36, "DCS: the report itself is not changed");
        mo = new DcsMotion(); At(own, 0, 0); double before = East(At(own, 0, 2));
        var next = Dcs(true, 32, 36.003);   // about 283 m on, where it was drawn at 400 m
        double joined = East(At(next, 2, 2)), later = East(At(next, 2, 3.01));
        Check(Near(joined, before, 1) && Near(later, 283 + 202, 8), $"DCS: a new report is steered to, not jumped to ({before:0} {joined:0} {later:0})");
        var same = Dcs(true, 32, 36.003);
        Check(Near(East(At(same, 4, 4)), 283 + 400, 8), "DCS: a repeated position doesn't pull it back");
        Check(Near(East(At(Dcs(true, 33, 36), 5, 5)), GeoMath.Distance(32, 36, 33, 36), 30), "DCS: moved far away, it is there at once");
        mo = new DcsMotion(); var parked = Dcs(true, 32, 36, 0);
        At(parked, 0, 0); Check(East(At(parked, 0, 4)) < 0.1, "DCS: parked, it stands still");
    }

    static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    static void Send(UdpClient c, int port, string s) { var b = Encoding.UTF8.GetBytes(s); c.Send(b, b.Length, "127.0.0.1", port); }
}
