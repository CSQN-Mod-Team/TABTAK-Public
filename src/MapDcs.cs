using System;
using System.Collections.Generic;
using System.Linq;

namespace ArmaTakMap
{
    public partial class MapView
    {
        readonly DcsMotion _dcsMotion = new DcsMotion();
        readonly Dictionary<string, System.Drawing.PointF> _dcsDrawn = new Dictionary<string, System.Drawing.PointF>();

        /// <summary>What is on the map now, with DCS aircraft moved on since their last report. UI thread only.</summary>
        List<Track> TracksNow() => Store == null ? new List<Track>() : _dcsMotion.Place(Store.Snapshot(), DateTime.UtcNow);

        void DcsDrawn(List<Track> tracks)
        {
            _dcsDrawn.Clear();
            foreach (var t in tracks.Where(t => t.Event.IsDcsAircraft && Drawable(t.Event))) _dcsDrawn[t.Event.Uid] = View.ToScreen(t.Event.Lat, t.Event.Lon);
        }

        /// <summary>A DCS aircraft in view has moved a pixel since it was drawn: worth a repaint.</summary>
        public bool DcsMoved()
        {
            if (_dcsDrawn.Count == 0) return false;
            foreach (var t in TracksNow())
            {
                if (!_dcsDrawn.TryGetValue(t.Event.Uid, out var was)) continue;
                var p = View.ToScreen(t.Event.Lat, t.Event.Lon);
                bool inView = p.X > -50 && p.Y > -50 && p.X < VW + 50 && p.Y < Height + 50;
                if (inView && (Math.Abs(p.X - was.X) >= 1 || Math.Abs(p.Y - was.Y) >= 1)) return true;
            }
            return false;
        }
    }
}
