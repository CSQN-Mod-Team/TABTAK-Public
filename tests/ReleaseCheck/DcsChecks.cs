using System;
using System.Linq;
using ArmaTakMap;

static partial class Program
{
    /// <summary>v0.9.51: aircraft flown in DCS World: one contact, moving between reports, a layer of their own.</summary>
    static void DcsChecks()
    {
        const string area = "dcs", uid = "DCS-Hog_1-1";
        const double lat = 39.8900, lon = 25.2600;
        Call(Form, "ClosePanel"); Pump(100);
        Map.FollowSelf = false; Map.CenterOn(lat, lon); Map.View.Zoom = 14; Repaint();
        const string track = "<track course=\"90\" speed=\"200\"/>";
        // The stand-in over the team feed, the jet's own report as the TAK Server link hands it on.
        Send(TeamPort, Ev(uid, "a-f-A-M-F-A", lat, lon - 0.01, "HOG11", track + "<takv platform=\"ARMATAK\" device=\"Arma\" os=\"1\" version=\"1\"/>"));
        Check(area, "ArmaTAK's stand-in for a DCS jet arrives", () => WaitFor(() => Get(uid) != null));
        void Own(double at) => Store.Apply(CotParser.Parse(Ev(uid, "a-f-A-M-F-A", lat, at, "HOG11", track + "<takv platform=\"DCS World\" device=\"A-10C II\" os=\"1\" version=\"1\"/>", 10)).Single(), FeedRole.Team, true);
        Own(lon - 0.005); Repaint();
        Check(area, "with its own report from the TAK Server it is one contact", () => Store.Snapshot().Count(t => t.Event.Uid == uid) == 1 && Get(uid).Event.FromDcs);
        Check(area, "it counts as a DCS pilot's aircraft, not as AI or a player", () => LayerFilter.KindOf(Get(uid), Store.OwnPackage) == "dcs");
        Check(area, "its details name the aircraft", () => Map.DetailLines(Get(uid), null).Contains("DCS World aircraft: A-10C II"));

        // It moves on by itself: found under the pointer where it has flown to, not where it reported.
        // Zoomed out until a pixel is 0.3 s of flight: at zoom 14 it is 0.04 s, less than a slow PC takes to draw.
        Map.View.Zoom = 11; Repaint();
        System.Threading.Thread.Sleep(1000);
        Check(area, "a second later it has moved and asks to be drawn again", () => Map.DcsMoved());
        Repaint();
        Check(area, "drawn, it does not ask again at once", () => !Map.DcsMoved());
        Map.View.Zoom = 14;
        Own(lon); Repaint(); Pump(1500);
        double mLon = 111320 * Math.Cos(lat * Math.PI / 180);
        double flown = (DateTime.UtcNow - Get(uid).ReceivedUtc).TotalSeconds * 200;
        TapAt(lat, lon + flown / mLon); Pump(200);
        Check(area, "tapping it where it is now selects it", () => Map.SelectedUid == uid);
        Check(area, "the store keeps the reported position", () => Math.Abs(Get(uid).Event.Lon - lon) < 1e-6);
        Map.SelectedUid = null; Call(Form, "ClosePanel"); Pump(100);

        LayerFilter.Set("dcs", false); Repaint();
        Check(area, "the layer filter hides it with its own switch", () => !Map.Visible(Store.Snapshot()).Any(t => t.Event.Uid == uid) && !Map.DcsMoved());
        LayerFilter.ShowAll();
        Store.Remove(uid); Repaint();
    }
}
