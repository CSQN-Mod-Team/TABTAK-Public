using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>The map: basemap layers, CoT drawings and contacts, on-map buttons for tablet use.</summary>
    public partial class MapView : Control
    {
        public readonly Viewport View = new Viewport { CenterLat = 39.85, CenterLon = 25.2, Zoom = 10 };
        public readonly List<IMapLayer> Layers = new List<IMapLayer>();
        public TrackStore Store;
        public IElevationSource Elevation;
        public bool ShowLabels = true, ShowTrails = true;
        /// <summary>For the picture in a bug report: nothing with a name in it is drawn.</summary>
        public bool NoNames;
        bool _followSelf;
        /// <summary>The map stays on yourself. Setting it either way also ends following the video's target.</summary>
        public bool FollowSelf
        {
            get => _docked || _followSelf;
            set { if (_docked) return; _followSelf = value; _followTarget = false; }
        }

        /// <summary>The terrain changed: a view saved at docking is on the old one, so undocking stays on yourself instead.</summary>
        public void ForgetUndockedView()
        {
            if (!_docked) return;
            _followSelf = true; _followTarget = false; _undockedLat = double.NaN;
        }

        bool _docked;
        double _undockedLat, _undockedLon, _undockedZoom;
        /// <summary>
        /// The tablet is docked: the map stays on yourself whatever is dragged or tapped (zoom still works). Undocking
        /// brings back the view from before, and what the map followed then.
        /// </summary>
        public bool Docked
        {
            get => _docked;
            set
            {
                if (value == _docked) return;
                if (value) { _undockedLat = View.CenterLat; _undockedLon = View.CenterLon; _undockedZoom = View.Zoom; }
                _docked = value;
                if (!value && !double.IsNaN(_undockedLat)) { View.CenterLat = _undockedLat; View.CenterLon = _undockedLon; View.Zoom = _undockedZoom; }
                Invalidate();
                ViewChanged?.Invoke();
            }
        }
        public string SelectedUid;

        public event Action<double, double> CursorMoved;
        public event Action SelectionChanged;
        public event Action ViewChanged;
        public event Action MenuClicked;
        /// <summary>v0.9.31: the "N hidden" pill of the layer filter was tapped.</summary>
        public event Action FilterClicked;
        /// <summary>v0.9.31: items the layer filter hid on the last paint (0 = nothing hidden, no pill).</summary>
        public int FilterHiddenCount { get; private set; }
        public RectangleF FilterPillRect { get; private set; }
        /// <summary>Items hidden that are not tracks (plugin layers' items).</summary>
        public Func<int> HiddenElsewhere;

        /// <summary>How many map items the layer filter hides right now (tracks and plugin items).</summary>
        public int CountHidden()
        {
            if (LayerFilter.Hidden.Count == 0) return 0;
            var all = Store?.Snapshot() ?? new List<Track>();
            return all.Count(t => Drawable(t.Event)) - Visible(all).Count(t => Drawable(t.Event)) + (HiddenElsewhere?.Invoke() ?? 0);
        }

        /// <summary>The tracks the layer filter lets through (self and the selected item always).</summary>
        public List<Track> Visible(List<Track> tracks)
        {
            if (LayerFilter.Hidden.Count == 0) return tracks;
            string self = Store?.SelfUid, own = Store?.OwnPackage;
            return tracks.Where(t => LayerFilter.Shown(t, self, SelectedUid, own)).ToList();
        }

        /// <summary>Tools pinned to the top bar, left to right (the menu button is always last).</summary>
        public List<ToolDef> TopTools = new List<ToolDef>();
        public bool ShowPanPad = true;

        /// <summary>
        /// The tablet pointer. Inside Rabbit Field Tablet with the mission bridge, Arma keeps focus and the tablet
        /// draws its own pointer in its page, which sits behind a hosted Windows app, and passes mouse input on
        /// without moving the Windows cursor. So the map draws a pointer itself: "auto" when the input does not
        /// come from the real cursor or Arma has focus, "on" always, "off" never.
        /// </summary>
        public string PointerMode = "auto";
        /// <summary>Range and bearing line from own position to the cursor, like ATAK's R&amp;B line.</summary>
        public bool ShowRangeBearing;
        /// <summary>The world basemap (Natural Earth) behind the imagery, and the outline of the imagery's coverage.</summary>
        public bool ShowWorld = true, ShowImageryOutline = true;
        /// <summary>v0.9.33: MGRS grid lines with labels, their colour, and the place "Go to" found (drawn until cleared).</summary>
        public bool ShowMgrsGrid;
        /// <summary>GARS grid lines with cell names, in the same colour. The form shows this or the MGRS grid, not both.</summary>
        public bool ShowGarsGrid;
        public Color GridColor = Color.White;
        public GoToParser.Place GotoMark;
        /// <summary>v0.9.33: tapping the grid readout (bottom left) opens Go to.</summary>
        public event Action GotoClicked;
        /// <summary>The button on the own-position box (bottom right) that sets, moves or cancels a manual position.</summary>
        public event Action ManualClicked;
        /// <summary>That button where it was drawn last; empty while GPS is arriving.</summary>
        public RectangleF ManualRect;
        /// <summary>The grid drawn last (for the release check): its spacing, lines and edge labels.</summary>
        public MgrsGrid.Result LastGrid;
        public GarsGrid.Result LastGars;
        public readonly List<(string Text, RectangleF Rect)> GridLabels = new List<(string, RectangleF)>();
        /// <summary>Shown when the view misses the imagery (zoomed out past it, or looking elsewhere); tapping it zooms to the imagery.</summary>
        public string ImageryHint;
        RectangleF _imageryHintRect;
        public RectangleF ImageryHintRect => _imageryHintRect;
        /// <summary>Where the R&amp;B readout goes: "corner" (bottom left, above the grid readout) or "cursor" (beside the cursor).</summary>
        public string RbLabelPlace = "corner";
        /// <summary>The last range/bearing drawn (metres, degrees true), for checks; NaN when none.</summary>
        public double RbRange = double.NaN, RbBearing = double.NaN;
        public RectangleF RbLabelRect;
        public static Func<Point> RealCursor = () => Control.MousePosition;
        public static Func<bool> GameHasFocus = ArmaInForeground;
        /// <summary>v0.9.51: the Windows cursor can be seen over this window (the newer tablet lets the real mouse through).</summary>
        public static Func<IntPtr, bool> RealCursorOver = CursorShownOver;
        public bool PointerShown => _ptrShown;
        public Point PointerAt => _ptr;
        Point _ptr; bool _ptrShown;
        /// <summary>Shown at the top of the map in orange, e.g. a port that couldn't be opened.</summary>
        public string Warning;
        /// <summary>
        /// v0.9.32 emergency banners under the top bar (red, flashing): our own alert while it is being sent, and each
        /// alert someone else raised. Set by MainForm; drawn above the warning and toast.
        /// </summary>
        public List<AlertBanner> AlertBanners = new List<AlertBanner>();
        /// <summary>Where emergencies are: a pulsing red ring and a label on the map.</summary>
        public List<(double Lat, double Lon, string Label)> AlertMarks = new List<(double, double, string)>();
        readonly List<(RectangleF Rect, RectangleF Dismiss, AlertBanner Banner)> _alertRects = new List<(RectangleF, RectangleF, AlertBanner)>();
        /// <summary>Where each banner was drawn (release checks).</summary>
        public List<(RectangleF Rect, RectangleF Dismiss, string Text)> AlertBannerRects => _alertRects.Select(x => (x.Rect, x.Dismiss, x.Banner.Text)).ToList();
        /// <summary>A short notice under the top bar (new chat message ...), shown until ToastUntil.</summary>
        public string Toast; public DateTime ToastUntil; public Action ToastClicked;
        /// <summary>When set, the next tap on the map calls PlaceAt instead of selecting.</summary>
        public Action<double, double> PlaceAt;
        public string PlaceHint = "Tap the map to place a marker";
        /// <summary>While set, taps on the map draw this shape (Shapes tool).</summary>
        public ShapeTool Drawing;
        /// <summary>Escape with nothing drawn yet ends drawing.</summary>
        public Action DrawingEnded;
        bool _freeDrag;
        RectangleF _toastRect;
        /// <summary>Where the mouse was last seen over the map, in pixels; null once it has left.</summary>
        Point? _cursorAt;

        /// <summary>
        /// The ground under the mouse, null when it is not over the map. Worked out when it is asked for, because the
        /// map also moves while the mouse stays where it is.
        /// </summary>
        GeoPoint? UnderCursor
        {
            get
            {
                if (!(_cursorAt is Point p) || !new Rectangle(0, 0, VW, Height).Contains(p)) return null;
                View.FromScreen(p.X, p.Y, out double lat, out double lon);
                return new GeoPoint(lat, lon);
            }
        }

        Point _down, _last;
        bool _dragging, _mouseDown;
        DateTime _downUtc;

        /// <summary>
        /// Right-click (or a long press, for the tablet) on a contact or marker: the items for its context menu, or null
        /// for none (v0.9.15: "9-line on this…" on hostiles). The menu is drawn by the map like the rest of the UI.
        /// </summary>
        public Func<CotEvent, List<(string Label, Action Run)>> ContextItems;
        /// <summary>v0.9.28: right-click / long press on an empty spot: plugins' entries for that spot, or null.</summary>
        public Func<double, double, List<(string Label, Action Run)>> MapContextItems;
        /// <summary>v0.9.28: plugins' map layers, drawn over drawings and under contacts.</summary>
        public Action<Graphics, Viewport, float> PluginOverlay;
        /// <summary>The signal between the MPU-5s on the player's mesh, drawn as lines (Radios > WaveRelay). Null for none.</summary>
        public List<WaveRelayLink> SignalLinks;
        /// <summary>v0.9.28: a tap on a plugin's map item (true when one took it).</summary>
        public Func<Point, Viewport, float, bool> PluginTap;
        List<(string Label, Action Run)> _ctxItems;
        PointF _ctxAt;
        readonly List<RectangleF> _ctxRects = new List<RectangleF>();
        public string ContextUid { get; private set; }
        /// <summary>The open context menu's items (label and where it is drawn), for the release check.</summary>
        public List<(string Label, RectangleF Rect)> ContextMenu => _ctxItems == null ? null : _ctxItems.Select((x, i) => (x.Label, i < _ctxRects.Count ? _ctxRects[i] : RectangleF.Empty)).ToList();
        public static double LongPressSeconds = 0.6;
        /// <summary>v0.9.46 hold to point: with this on, pressing and holding on an empty spot of the map calls
        /// HoldPoint with where the pointer is (again as it moves), and HoldPointEnd on release. The map does not
        /// pan meanwhile, and no menu opens afterwards. Holding on an item still opens its menu.</summary>
        public bool HoldToPoint;
        public Action<double, double> HoldPoint;
        public Action HoldPointEnd;
        /// <summary>The PlaceAt the Digital pointer tool sets (v0.9.53). While the tool is armed, a hold points at once
        /// and follows, as it does without the tool, instead of only placing on release.</summary>
        public Action<double, double> PointerTool;
        /// <summary>True while a hold is pointing.</summary>
        public bool HoldPointing { get; private set; }
        System.Windows.Forms.Timer _holdTimer;

        void HoldWatch(bool on)
        {
            if (!on) { _holdTimer?.Stop(); return; }
            if (_holdTimer == null) { _holdTimer = new System.Windows.Forms.Timer { Interval = 50 }; _holdTimer.Tick += (s, a) => HoldCheck(); }
            _holdTimer.Start();
        }

        /// <summary>Starts pointing once the press has lasted as long as a long press, still where it began.</summary>
        public void HoldCheck()
        {
            if (!_mouseDown || _dragging || HoldPointing || !HoldToPoint) { if (!_mouseDown) HoldWatch(false); return; }
            if ((DateTime.UtcNow - _downUtc).TotalSeconds < LongPressSeconds) return;
            HoldWatch(false);
            bool armed = PlaceAt != null && PlaceAt == PointerTool;
            if (_holdButton != MouseButtons.Left || _sideDrag || _videoDown || Drawing != null || (PlaceAt != null && !armed) || _ctxItems != null || OnTapMenu(_down) || !OverMap(_down) || (!armed && NearestAt(_down) != null)) return;
            if (armed) PlaceAt = null;
            HoldPointing = true;
            View.FromScreen(_last.X, _last.Y, out double lat, out double lon);
            HoldPoint?.Invoke(lat, lon);
            Invalidate();
        }
        MouseButtons _holdButton;
        readonly List<(Rectangle rect, string id)> _buttons = new List<(Rectangle, string)>();
        float _dpi = 1f;

        static readonly Color Bg = Color.FromArgb(28, 34, 44);
        static readonly Color FriendlyFill = Color.FromArgb(128, 224, 255);
        static readonly Color HostileFill = Color.FromArgb(255, 128, 128);
        static readonly Color NeutralFill = Color.FromArgb(170, 255, 170);
        static readonly Color UnknownFill = Color.FromArgb(255, 255, 128);

        public MapView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Bg;
            TabStop = true;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (var g = CreateGraphics()) _dpi = g.DpiX / 96f;
            Side.Dpi = _dpi;
        }

        float S(float v) => v * _dpi;

        /// <summary>Size of the buttons on the map screen against their first design (v0.9.50: 10% smaller).</summary>
        const float ButtonScale = 0.9f;
        /// <summary>And 10% smaller again while the tablet or the R25 is docked.</summary>
        const float DockedButtonScale = 0.9f;
        bool _smallButtons;
        /// <summary>The tablet is docked, whether or not the map is set to stay on yourself (Docked).</summary>
        public bool SmallButtons
        {
            get => _smallButtons;
            set { if (value == _smallButtons) return; _smallButtons = value; Invalidate(); }
        }
        float Shrink => _smallButtons ? ButtonScale * DockedButtonScale : ButtonScale;
        float B(float v) => S(v * Shrink);

        /// <summary>A button's tap area: what is drawn plus the edge the smaller size took off, so it is as easy to hit as before.</summary>
        /// <param name="gap">The design space to the next button; two tap areas never grow past its middle.</param>
        Rectangle TapArea(RectangleF r, float designSize, float gap = 12)
        {
            float edge = Math.Min(S(designSize * (1 - Shrink) / 2), B(gap) / 2);
            return Rectangle.Round(RectangleF.Inflate(r, edge, edge));
        }

        // The left column, top to bottom: north, locate, zoom pill (2 high), then the pan pad.
        float ZoomPillBottom => B(10 + 48 + 12 + 48 + 12 + 48 * 2);
        /// <summary>Too low for the zoom pill under the other two buttons (the docked R25 phone): it goes beside them.</summary>
        bool Low => ZoomPillBottom > Height - S(66);
        float PanPadTop => B(10 + 48 * 4 + 24 + 20);
        float PanPadBottom => PanPadTop + B(3 * 36 + 2 * 4);
        bool PanPadFits => PanPadBottom <= Height - S(80);
        /// <summary>Screen pixels per unscaled pixel (96 dpi = 1).</summary>
        public float DpiScale => _dpi;

        /// <summary>The side panel, drawn on the right of this control. The map uses the rest.</summary>
        public readonly SidePanel Side = new SidePanel();
        public int SideWidth => Side.Open ? OpenSideWidth : 0;
        int UsualSideWidth => Math.Min(Math.Max((int)S(300), (int)(Width * 0.36)), Math.Max((int)S(240), Width - (int)S(160)));
        int OpenSideWidth => Math.Min(Side.Wide > 0 ? Math.Max(UsualSideWidth, (int)S(Side.Wide)) : UsualSideWidth, Side.Half ? Width / 2 : int.MaxValue);
        /// <summary>Width left of the side panel: the map and, when docked, the video beside it.</summary>
        int UW => Math.Max(1, Width - SideWidth);
        /// <summary>Width of the map area.</summary>
        int VW => Math.Max(1, UW - VideoDockWidth);
        bool _sideDrag;

        // ---------- view control ----------

        public void ZoomBy(double delta, Point? about = null)
        {
            var p = about ?? new Point(VW / 2, Height / 2);
            View.FromScreen(p.X, p.Y, out double lat, out double lon);
            View.Zoom = Math.Max(1, Math.Min(22, View.Zoom + delta));
            _zoomClock.Restart();
            // keep the point under the cursor fixed
            var after = View.ToScreen(lat, lon);
            Pan(after.X - p.X, after.Y - p.Y);
            if (ScreenMode && FollowSelf) CenterOnSelf();   // you stay where you are drawn
        }

        public void Pan(double dx, double dy)
        {
            View.FromScreen(VW / 2.0 + dx, Height / 2.0 + dy, out double lat, out double lon);
            View.CenterLat = Math.Max(-85, Math.Min(85, lat));
            View.CenterLon = ((lon + 540) % 360) - 180;
            Invalidate();
            ViewChanged?.Invoke();
        }

        public void CenterOn(double lat, double lon)
        {
            View.CenterLat = lat; View.CenterLon = lon;
            Invalidate();
            ViewChanged?.Invoke();
        }

        public void FitBounds(double n, double s, double e, double w)
        {
            View.CenterLat = (n + s) / 2; View.CenterLon = (e + w) / 2;
            for (double z = 20; z >= 1; z -= 0.25)
            {
                WebMercator.ToPixel(n, w, z, out double x0, out double y0);
                WebMercator.ToPixel(s, e, z, out double x1, out double y1);
                if (Math.Abs(x1 - x0) <= VW * 0.9 && Math.Abs(y1 - y0) <= Height * 0.9) { View.Zoom = z; break; }
            }
            Invalidate();
            ViewChanged?.Invoke();
        }

        public bool CenterOnSelf()
        {
            var self = Store?.Self;
            if (self == null) return false;
            CenterOnOwn(self.Event.Lat, self.Event.Lon);
            Invalidate();
            ViewChanged?.Invoke();
            return true;
        }

        public bool FitAll()
        {
            var tracks = Store == null ? null : Visible(Store.Snapshot()).Where(t => t.Event.Type.StartsWith("a-", StringComparison.Ordinal) || t.Event.IsDrawing).ToList();
            if (tracks != null && tracks.Count > 0)
            {
                double n = tracks.Max(t => t.Event.Lat), s = tracks.Min(t => t.Event.Lat);
                double e = tracks.Max(t => t.Event.Lon), w = tracks.Min(t => t.Event.Lon);
                double pad = Math.Max(0.005, Math.Max(n - s, e - w) * 0.1);
                FitBounds(n + pad, s - pad, e + pad, w - pad);
                return true;
            }
            var b = Layers.Select(l => l.Bounds).FirstOrDefault(x => x != null);
            if (b != null) { FitBounds(b[0], b[1], b[2], b[3]); return true; }
            return false;
        }

        // ---------- input ----------

        /// <summary>The keys that zoom, as set on the Map screen page (ZoomKeys.cs).</summary>
        public Keys ZoomInKey = ZoomKeys.DefaultIn, ZoomOutKey = ZoomKeys.DefaultOut;
        /// <summary>True while the zoom keys are watched rather than typed to the map.</summary>
        public Func<bool> KeysWatched;
        /// <summary>Set while a new key is being asked for; true when it took the key.</summary>
        public Func<Keys, bool> KeyWanted;

        protected override bool IsInputKey(Keys keyData)
            => keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up || keyData == Keys.Down || base.IsInputKey(keyData);

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (Side.Open && Side.KeyChar(e.KeyChar))
            {
                // The tablet gives the keyboard back to Arma on Enter, so the box must not look ready for more.
                if (e.KeyChar == '\r' && TabletHost.GameKeepsFocus(this)) Side.Focused = null;
                e.Handled = true; Invalidate(); return;
            }
            base.OnKeyPress(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (KeyWanted != null && KeyWanted(e.KeyData)) { e.Handled = true; return; }
            if (Side.Open && Side.Focused != null) { base.OnKeyDown(e); return; } // typing goes to the field
            if (e.KeyData != Keys.None && (e.KeyData == ZoomInKey || e.KeyData == ZoomOutKey))
            {
                // Watched keys (MainForm, ZoomKeys.cs) have zoomed already.
                if (KeysWatched?.Invoke() != true) ZoomBy(e.KeyData == ZoomInKey ? 1 : -1);
                e.Handled = true; return;
            }

            int step = Math.Max(VW, Height) / 6;
            switch (e.KeyCode)
            {
                case Keys.Left: FollowSelf = false; Pan(-step, 0); break;
                case Keys.Right: FollowSelf = false; Pan(step, 0); break;
                case Keys.Up: FollowSelf = false; Pan(0, -step); break;
                case Keys.Down: FollowSelf = false; Pan(0, step); break;
                case Keys.Add: case Keys.Oemplus: ZoomBy(1); break;
                case Keys.Subtract: case Keys.OemMinus: ZoomBy(-1); break;
                case Keys.F7: CenterOnSelf(); break;
                case Keys.Escape:
                    if (_tap != null) CloseTapMenu();
                    else if (_ctxItems != null) CloseContextMenu();
                    else if (PlaceAt != null) { PlaceAt = null; Invalidate(); }
                    else if (Drawing != null) { if (Drawing.Pts.Count > 0) Drawing.Reset(); else DrawingEnded?.Invoke(); Invalidate(); }
                    else Select(null);
                    break;
                default: base.OnKeyDown(e); return;
            }
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            TrackPointer(e.Location);
            _pressedWhileTyping = Side.Open && Side.Focused != null;
            bool gameTypes = TabletHost.GameKeepsFocus(this);
            if (!gameTypes) Focus();
            _sideDrag = Side.Contains(e.Location) && !OnPopup(e.Location);
            if (_sideDrag) Side.Grab(e.Location);
            if (gameTypes && !_sideDrag) Side.Focused = null;   // the tablet gives the keyboard back to Arma: show it
            _videoDown = !_sideDrag && OnVideo(e.Location); _videoDrag = false;
            _down = _last = e.Location; _dragging = false; _mouseDown = true; _downUtc = DateTime.UtcNow;
            _tapClosed = false;
            _holdButton = e.Button; if (HoldToPoint && !OnPopup(e.Location)) HoldWatch(true);
            TapHover();
            base.OnMouseDown(e);
        }

        void TrackPointer(Point p)
        {
            bool show = PointerMode == "on";
            if (PointerMode == "auto")
            {
                try
                {
                    var real = PointToClient(RealCursor());
                    show = Math.Abs(real.X - p.X) > 3 || Math.Abs(real.Y - p.Y) > 3 || GameHasFocus() && !RealCursorOver(Handle);
                }
                catch { show = false; }
            }
            if (_ptrShown) Invalidate(PointerRect(_ptr));
            _ptr = p; _ptrShown = show;
            if (show) Invalidate(PointerRect(p));
        }

        public void HidePointer() { if (_ptrShown) { _ptrShown = false; Invalidate(PointerRect(_ptr)); } }

        Rectangle PointerRect(Point p) => Rectangle.Union(new Rectangle(p.X - 2, p.Y - 2, (int)S(18) + 6, (int)S(26) + 6),
            new Rectangle(p.X - (int)S(12), p.Y - (int)S(12), (int)S(24) + 2, (int)S(24) + 2));

        /// <summary>The point is over the map itself, not the side panel or a button.</summary>
        public bool OverMap(Point p) => !Side.Contains(p) && p.X < VW && !VideoRect.Contains(p) && !(_video != null && _videoHandle.Contains(p)) && !_buttons.Any(b => b.rect.Contains(p));

        /// <summary>v0.8.8: over the map the pointer is a small black + crosshair.</summary>
        public static readonly Color CrosshairColor = Color.Black;

        static void DrawCrosshair(Graphics g, float x, float y, float arm, float width)
        {
            var st = g.Save();
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            // A thin white edge keeps the black cross visible on dark imagery and the world map's sea.
            using (var halo = new Pen(Color.FromArgb(200, 255, 255, 255), width + 2))
            using (var pen = new Pen(CrosshairColor, width))
            {
                g.DrawLine(halo, x - arm - 1, y, x + arm + 1, y); g.DrawLine(halo, x, y - arm - 1, x, y + arm + 1);
                g.DrawLine(pen, x - arm, y, x + arm, y); g.DrawLine(pen, x, y - arm, x, y + arm);
            }
            g.Restore(st);
        }

        static Cursor _cross;
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref ICONINFO icon);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO info);

        /// <summary>The Windows cursor over the map: the same small black +, hot spot in the middle.</summary>
        Cursor CrossCursor()
        {
            if (_cross != null) return _cross;
            try
            {
                int n = (int)Math.Round(S(17)) | 1, c = n / 2;
                using (var bmp = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp)) DrawCrosshair(g, c, c, c - 1, Math.Max(1, (int)Math.Round(S(1.4f))));
                    IntPtr h = bmp.GetHicon();
                    GetIconInfo(h, out var info);
                    info.fIcon = false; info.xHotspot = c; info.yHotspot = c;
                    _cross = new Cursor(CreateIconIndirect(ref info));
                }
            }
            catch { _cross = Cursors.Cross; }
            return _cross;
        }

        void UpdateCursor(Point p)
        {
            var want = OverMap(p) ? CrossCursor() : Cursors.Default;
            if (Cursor != want) Cursor = want;
        }

        void DrawPointer(Graphics g)
        {
            if (OverMap(_ptr)) { DrawCrosshair(g, _ptr.X, _ptr.Y, (int)S(7), Math.Max(1, (int)Math.Round(S(1.6f)))); return; }
            float k = S(1);
            var pts = new[] { new PointF(0, 0), new PointF(0, 19), new PointF(4.6f, 14.8f), new PointF(7.8f, 22), new PointF(11, 20.6f), new PointF(7.9f, 13.6f), new PointF(14, 13.6f) }
                .Select(q => new PointF(_ptr.X + q.X * k, _ptr.Y + q.Y * k)).ToArray();
            var st = g.Save();
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.Black, Math.Max(1.5f, 1.5f * k)) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
            { g.FillPolygon(Brushes.White, pts); g.DrawPolygon(pen, pts); }
            g.Restore(st);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        static uint _fgPid; static bool _fgArma;

        /// <summary>Arma (arma3_x64 / arma3) is the foreground window, as with the tablet's mission bridge.</summary>
        static bool ArmaInForeground()
        {
            try
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                if (pid != _fgPid)
                {
                    _fgPid = pid;
                    string n = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
                    _fgArma = n.StartsWith("arma3", StringComparison.OrdinalIgnoreCase);
                }
                return _fgArma;
            }
            catch { return false; }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public Point At; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO info);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);

        static bool CursorShownOver(IntPtr window)
        {
            try
            {
                var c = new CURSORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(CURSORINFO)) };
                return GetCursorInfo(ref c) && c.Flags == 1 /* CURSOR_SHOWING */ && WindowFromPoint(c.At) == window;
            }
            catch { return false; }
        }

        const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
        const int WM_MOUSEMOVE = 0x0200, MK_LBUTTON = 0x0001, MK_RBUTTON = 0x0002;
        int _moveKeys;

        /// <summary>
        /// v0.9.17. With Arma in the foreground the tablet
        /// posts WM_MOUSEMOVE to TABTAK with the held buttons in wParam, but WinForms builds e.Button from
        /// this thread's key state, which never sees the real button. Keep the message's own buttons.
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEMOVE) _moveKeys = (int)(m.WParam.ToInt64() & 0xFFFF);
            // v0.9.51: over the game a click works without bringing the tablet to the front.
            if (m.Msg == WM_MOUSEACTIVATE && TabletHost.GameKeepsFocus(this)) { m.Result = new IntPtr(MA_NOACTIVATE); return; }
            base.WndProc(ref m);
        }

        /// <summary>Buttons held for this move: the real ones, or those the tablet put in the posted message.</summary>
        public static MouseButtons HeldButtons(MouseButtons real, int moveKeys)
        {
            var b = real;
            if ((moveKeys & MK_LBUTTON) != 0) b |= MouseButtons.Left;
            if ((moveKeys & MK_RBUTTON) != 0) b |= MouseButtons.Right;
            return b;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            TrackPointer(e.Location);
            UpdateCursor(e.Location);
            if (_mouseDown && _sideDrag)
            {
                if (Side.DragHeld(_down, _last, e.Location, ref _dragging)) { _last = e.Location; Invalidate(); return; }
                if (!_dragging && Math.Abs(e.Y - _down.Y) > 6) _dragging = true;
                if (_dragging) { Side.DragScroll(e.Y - _last.Y); Invalidate(); }
                _last = e.Location;
                return;
            }
            if (_mouseDown && _videoDown) { VideoMouseMove(e.Location); return; }
            if (Side.Contains(e.Location)) { base.OnMouseMove(e); return; }
            if (!_mouseDown && OnVideo(e.Location))
            {
                if (_cursorAt != null) { _cursorAt = null; Invalidate(); }
                base.OnMouseMove(e); return;
            }
            _cursorAt = e.Location;
            TapHover();
            View.FromScreen(e.X, e.Y, out double lat, out double lon);
            if (HoldPointing)
            {
                // The pointer follows the finger; the map stays put.
                _last = e.Location;
                if (OverMap(e.Location)) HoldPoint?.Invoke(lat, lon);
                Invalidate(); base.OnMouseMove(e); return;
            }
            if (_mouseDown && (HeldButtons(e.Button, _moveKeys) & (MouseButtons.Left | MouseButtons.Right)) != 0)
            {
                if (!_dragging && (Math.Abs(e.X - _down.X) > 4 || Math.Abs(e.Y - _down.Y) > 4))
                {
                    _dragging = true;
                    // Free draw with a drag draws instead of panning.
                    if (Drawing != null && Drawing.Kind == "free" && !Drawing.Following && OverMap(_down))
                    {
                        View.FromScreen(_down.X, _down.Y, out double dlat, out double dlon);
                        Drawing.DragStart(dlat, dlon); _freeDrag = true;
                    }
                    else FollowSelf = false;
                }
                if (_dragging && !_freeDrag) { Pan(_last.X - e.X, _last.Y - e.Y); View.FromScreen(e.X, e.Y, out lat, out lon); }
            }
            _last = e.Location;
            CursorMoved?.Invoke(lat, lon);
            if (Drawing != null) { Drawing.Move(lat, lon, View.MetersPerPixel * S(3)); Invalidate(); }
            else if (ShowRangeBearing && Store?.Self != null) Invalidate();
            else if (!_dragging) Invalidate(new Rectangle(0, Height - (int)S(90), (int)S(520), (int)S(90)));
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            HoldWatch(false);
            if (HoldPointing)
            {
                HoldPointing = false; _mouseDown = false; _dragging = false; _sideDrag = _videoDown = _videoDrag = false;
                HoldPointEnd?.Invoke(); Invalidate(); base.OnMouseUp(e); return;
            }
            bool click = _mouseDown && !_dragging && !_videoDrag;
            if (_freeDrag && Drawing != null) { View.FromScreen(e.X, e.Y, out double ulat, out double ulon); Drawing.DragEnd(ulat, ulon); Invalidate(); }
            _freeDrag = false;
            if (_sideDrag) Side.ReleaseHeld(_dragging);
            _mouseDown = false; _dragging = false;
            bool longPress = click && e.Button == MouseButtons.Left && (DateTime.UtcNow - _downUtc).TotalSeconds >= LongPressSeconds;
            if (click && _ctxItems != null && e.Button == MouseButtons.Left)
            {
                // A tap while the context menu is open runs the item under it, or just closes the menu.
                int i = _ctxRects.FindIndex(r => r.Contains(e.Location));
                var items = _ctxItems; CloseContextMenu();
                if (i >= 0 && i < items.Count) items[i].Run();
            }
            else if (click && !_sideDrag && e.Button == MouseButtons.Right && OverMap(e.Location) && !OnPopup(e.Location) && CancelMeasure()) { }
            else if (click && !_sideDrag && !OnPopup(e.Location) && TapMenuClick(e.Location, e.Button == MouseButtons.Left && (!longPress || OnTapMenu(e.Location)))) { }
            else if (click && !_sideDrag && !OnPopup(e.Location) && (e.Button == MouseButtons.Right || longPress) && OpenContextMenu(e.Location)) { }
            else if (click && e.Button == MouseButtons.Left)
            {
                if (_sideDrag) { Side.Click(e.Location); Invalidate(); }
                else if (_videoDown) VideoClick(e.Location);
                else HandleClick(e.Location);
            }
            if (_videoDown) VideoDragEnd(e.Location);
            _sideDrag = _videoDown = _videoDrag = false;
            base.OnMouseUp(e);
        }

        /// <summary>
        /// v0.9.17. A move posted by the tablet
        /// makes WinForms track mouse-leave, and as the real cursor is not over TABTAK, Windows answers with
        /// WM_MOUSELEAVE straight away, which hid the drawn pointer after every move. While Arma is in front,
        /// keep the pointer unless it was last seen at the window's edge (it really left).
        /// </summary>
        public bool KeepPointerOnLeave()
        {
            if (!_ptrShown || PointerMode == "off") return false;
            bool tabletInput;
            try { tabletInput = GameHasFocus(); } catch { tabletInput = false; }
            if (!tabletInput) return false;
            int edge = (int)S(12);
            return _ptr.X > edge && _ptr.Y > edge && _ptr.X < Width - edge && _ptr.Y < Height - edge;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (KeepPointerOnLeave()) { base.OnMouseLeave(e); return; }
            _cursorAt = null;
            HidePointer();
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (OnPopup(e.Location)) return;
            if (Side.Contains(e.Location)) { Side.Click(e.Location); Invalidate(); return; }
            if (OnVideo(e.Location)) return;
            if (_buttons.Any(b => b.rect.Contains(e.Location)) || OnTapMenu(e.Location)) return;
            FollowSelf = false;
            ZoomBy(1, e.Location);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Side.Contains(e.Location)) { if (!Side.WheelHeld(e.Location, e.Delta)) Side.Wheel(e.Delta); Invalidate(); return; }
            if (OnVideo(e.Location)) return;
            ZoomBy(e.Delta / 120.0 * 0.5, e.Location);
        }

        void HandleClick(Point p)
        {
            if (PopupClick(p)) return;
            foreach (var (rect, id) in _buttons)
            {
                if (!rect.Contains(p)) continue;
                switch (id)
                {
                    case "in": ZoomBy(1); break;
                    case "out": ZoomBy(-1); break;
                    case "self": FollowSelf = !FollowSelf; if (FollowSelf && !CenterOnSelf()) FollowSelf = false; break;
                    case "north": break; // the map is always north-up
                    case "menu": MenuClicked?.Invoke(); break;
                    case "filter": FilterClicked?.Invoke(); break;
                    case "goto": GotoClicked?.Invoke(); break;
                    case "manualpos": ManualClicked?.Invoke(); break;
                    case "left": FollowSelf = false; Pan(-VW / 3, 0); break;
                    case "right": FollowSelf = false; Pan(VW / 3, 0); break;
                    case "up": FollowSelf = false; Pan(0, -Height / 3); break;
                    case "down": FollowSelf = false; Pan(0, Height / 3); break;
                    default:
                        if (NavButton(id)) break;
                        if (id.StartsWith("tool:", StringComparison.Ordinal)) TopTools.FirstOrDefault(t => t.Id == id.Substring(5))?.Run();
                        break;
                }
                Invalidate();
                return;
            }
            foreach (var (rect, dismiss, banner) in _alertRects)
            {
                if (!rect.Contains(p)) continue;
                if (!dismiss.IsEmpty && dismiss.Contains(p)) banner.Dismiss?.Invoke(); else banner.Click?.Invoke();
                Invalidate();
                return;
            }
            if (!_imageryHintRect.IsEmpty && _imageryHintRect.Contains(p)) { ZoomToImagery(); return; }
            if (Toast != null && DateTime.UtcNow < ToastUntil && _toastRect.Contains(p)) { Toast = null; ToastClicked?.Invoke(); Invalidate(); return; }
            if (p.X >= VW) return; // between the tools over the docked video
            if (Drawing != null)
            {
                View.FromScreen(p.X, p.Y, out double dlat, out double dlon);
                bool Near(GeoPoint q) { var sp = View.ToScreen(q.Lat, q.Lon); return Math.Abs(sp.X - p.X) <= S(14) && Math.Abs(sp.Y - p.Y) <= S(14); }
                var pts = Drawing.Pts;
                Drawing.Tap(dlat, dlon, pts.Count > 0 && Near(pts[0]), pts.Count > 0 && Near(pts[pts.Count - 1]));
                Invalidate();
                return;
            }
            if (PlaceAt != null)
            {
                View.FromScreen(p.X, p.Y, out double plat, out double plon);
                var place = PlaceAt; PlaceAt = null;
                place(plat, plon);
                Invalidate();
                return;
            }
            var near = NearestAt(p);
            if (_tapClosed && near == null && MeasureAt(p) == null && RouteAt(p) == null) return;
            if (near == null && PluginTap != null && PluginTap(p, View, _dpi)) return;
            if (OpenTapMenu(p)) return;
            string pick = (near ?? MeasureAt(p) ?? RouteAt(p))?.Uid;
            if (_pressedWhileTyping && pick != null)
            {   // while typing, a tap only marks the item: the page stays
                SelectedUid = pick; Side.Focused = null; Invalidate();
                return;
            }
            Select(pick);
        }

        /// <summary>The nearest contact or marker within reach of a screen point, or null.</summary>
        CotEvent NearestAt(Point p)
        {
            return NearestAt(p, S(18), null);
        }

        CotEvent NearestAt(Point p, double reach, string but)
        {
            CotEvent best = null; double bestD = reach;
            foreach (var t in Visible(TracksNow()))
            {
                if (!Drawable(t.Event) || (but != null && t.Event.Uid == but)) continue;
                var sp = View.ToScreen(t.Event.Lat, t.Event.Lon);
                double d = Math.Sqrt((sp.X - p.X) * (sp.X - p.X) + (sp.Y - p.Y) * (sp.Y - p.Y));
                if (d < bestD) { bestD = d; best = t.Event; }
            }
            return best;
        }

        /// <summary>Opens the context menu for what is under the point. False when nothing there has one.</summary>
        bool OpenContextMenu(Point p)
        {
            if (Drawing != null || PlaceAt != null || ContextItems == null || !OverMap(p)) return false;
            var ev = NearestAt(p) ?? RouteAt(p);
            var items = ev != null ? ContextItems(ev) : null;
            if (ev == null && MapContextItems != null) { View.FromScreen(p.X, p.Y, out double clat, out double clon); items = MapContextItems(clat, clon); }
            if (items == null || items.Count == 0) return false;
            _ctxItems = items; _ctxAt = p; ContextUid = ev?.Uid; _ctxRects.Clear();
            Invalidate();
            return true;
        }

        public void CloseContextMenu() { _ctxItems = null; ContextUid = null; _ctxRects.Clear(); Invalidate(); }

        void DrawContextMenu(Graphics g)
        {
            if (_ctxItems == null) return;
            using (var f = new Font("Segoe UI", S(14), GraphicsUnit.Pixel))
            {
                float w = _ctxItems.Max(x => g.MeasureString(x.Label, f).Width) + S(28), h = S(38);
                float x0 = Math.Min(_ctxAt.X + S(6), VW - w - S(4)), y0 = Math.Min(_ctxAt.Y + S(6), Height - h * _ctxItems.Count - S(4));
                x0 = Math.Max(S(4), x0); y0 = Math.Max(S(4), y0);
                var all = new RectangleF(x0, y0, w, h * _ctxItems.Count);
                using (var path = RoundRect(all, S(5)))
                using (var b = new SolidBrush(Color.FromArgb(240, 24, 26, 30)))
                using (var pen = new Pen(Color.FromArgb(60, 64, 72), S(1))) { g.FillPath(b, path); g.DrawPath(pen, path); }
                _ctxRects.Clear();
                for (int i = 0; i < _ctxItems.Count; i++)
                {
                    var r = new RectangleF(x0, y0 + i * h, w, h);
                    _ctxRects.Add(r);
                    if (i > 0) using (var pen = new Pen(Color.FromArgb(60, 64, 72), S(1))) g.DrawLine(pen, r.X + S(6), r.Y, r.Right - S(6), r.Y);
                    using (var fmt = new StringFormat { LineAlignment = StringAlignment.Center })
                        g.DrawString(_ctxItems[i].Label, f, Brushes.White, new RectangleF(r.X + S(14), r.Y, r.Width - S(14), r.Height), fmt);
                }
            }
        }

        public void Select(string uid)
        {
            if (uid != null) CloseTapMenu();
            SelectedUid = uid;
            _bringIn = uid != null;
            Invalidate();
            SelectionChanged?.Invoke();
        }

        public static bool Drawable(CotEvent e)
            => !e.Type.StartsWith("b-t-f", StringComparison.Ordinal) && !e.Type.StartsWith("t-", StringComparison.Ordinal) && !(e.Lat == 0 && e.Lon == 0);

        // ---------- painting ----------

        /// <summary>Drawings that failed since start, and the last failure (for the release check).</summary>
        public int PaintErrors { get; private set; }
        public Exception LastPaintError { get; private set; }
        /// <summary>Paints that arrived in the middle of another one and were done after it (for the release check).</summary>
        public int PaintsPutOff { get; private set; }
        /// <summary>Told once when drawing keeps failing (the third time in a row).</summary>
        public Action<Exception> PaintFailing;
        bool _painting, _paintAgain;
        int _paintFailures;   // in a row
        System.Windows.Forms.Timer _repaintTimer;

        /// <summary>
        /// An error that leaves OnPaint makes Windows Forms show a white area with a red X until the program is restarted.
        /// So a failed drawing is logged and tried again. A paint must not start in the middle of another either, as both
        /// use the same basemap and tiles: waits while painting let no messages in (QuietWaits), and a paint that arrives
        /// all the same is done after the first.
        /// </summary>
        protected override void OnPaint(PaintEventArgs pe)
        {
            if (_painting) { _paintAgain = true; PaintsPutOff++; pe.Graphics.Clear(Bg); return; }
            _painting = true;
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(QuietWaits.Shared);
            _paintedMap = false;
            var took = System.Diagnostics.Stopwatch.StartNew();
            try { PaintMap(pe); _paintFailures = 0; if (_paintedMap) Drawn?.Invoke(took.Elapsed.TotalMilliseconds); }
            catch (Exception ex) { PaintFailed(pe.Graphics, ex); }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
                _painting = false;
                if (_paintAgain) { _paintAgain = false; Invalidate(); }
            }
        }

        /// <summary>
        /// On the window's thread, .NET handles some window messages while it waits for a lock or for other threads
        /// (Parallel.For in ScaleCanvas). A tablet changing the window's size could so start a second paint in the middle
        /// of the first, on a tile still locked by it. While this context is set, waits just wait.
        /// </summary>
        sealed class QuietWaits : SynchronizationContext
        {
            public static readonly QuietWaits Shared = new QuietWaits();
            QuietWaits() { SetWaitNotificationRequired(); }
            public override int Wait(IntPtr[] handles, bool waitAll, int ms)
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT) return WaitHelper(handles, waitAll, ms);
                // Windows' own wait: WaitHelper lets messages in too (seen on Windows, .NET Framework 4.8).
                int got = WaitForMultipleObjectsEx(handles.Length, handles, waitAll, ms, false);
                if (got == -1) throw new System.ComponentModel.Win32Exception();
                return got;
            }
            [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
            static extern int WaitForMultipleObjectsEx(int count, IntPtr[] handles, bool waitAll, int ms, bool alertable);
        }

        void PaintFailed(Graphics g, Exception ex)
        {
            PaintErrors++; _paintFailures++; LastPaintError = ex;
            AppLog.Warn("Drawing the map failed at " + Width + "x" + Height + ", trying again: " + ex);
            // Draw the basemap afresh: it may be what is broken.
            try { _base?.Dispose(); } catch { }
            _base = null;
            try { g.ResetClip(); g.CompositingMode = CompositingMode.SourceOver; g.Clear(Bg); } catch { }
            if (_repaintTimer == null)
            {
                _repaintTimer = new System.Windows.Forms.Timer();
                _repaintTimer.Tick += (o, e) => { _repaintTimer.Stop(); Invalidate(); };
            }
            _repaintTimer.Stop(); _repaintTimer.Interval = _paintFailures < 3 ? 50 : 1000; _repaintTimer.Start();
            if (_paintFailures == 3) PaintFailing?.Invoke(ex);
        }

        /// <summary>The map was drawn, and how many milliseconds that took (not for a new video picture alone).</summary>
        public Action<double> Drawn;
        bool _paintedMap;

        void PaintMap(PaintEventArgs pe)
        {
            var g = pe.Graphics;
            if (PaintVideoOnly(g, pe.ClipRectangle)) return;
            _selfBoxRect = RectangleF.Empty;   // set again only where the box is drawn
            _paintedMap = true;
            View.Width = VW; View.Height = Height;
            if (!CacheBase || Side.Open) g.Clear(Bg); // the cached basemap covers the whole map area
            var mapState = g.Save();
            g.SetClip(new Rectangle(0, 0, VW, Height));

            var all = TracksNow();
            var tracks = Visible(all);
            DcsDrawn(tracks);
            FilterHiddenCount = all.Count(t => MapView.Drawable(t.Event)) - tracks.Count(t => MapView.Drawable(t.Event)) + (HiddenElsewhere?.Invoke() ?? 0);
            if (FollowSelf)
            {
                var self = tracks.FirstOrDefault(t => t.Event.Uid == Store.SelfUid);
                if (self != null) CenterOnOwn(self.Event.Lat, self.Event.Lon);
            }
            else if (FollowTarget)
            {
                var target = VideoTarget();
                if (target != null) { View.CenterLat = target.Lat; View.CenterLon = target.Lon; }
            }

            BringSelectedIn(tracks);
            DrawBase(g);
            if (ScreenMode) { Darken(g, BaseShade); ScreenNames.Clear(); ScreenSymbols.Clear(); _screenNames.Clear(); _blocked.Clear(); }
            if (Layers.Count == 0 && !ShowMgrsGrid && !ShowGarsGrid) DrawGrid(g);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            GridLabels.Clear();
            if (ShowMgrsGrid) DrawMgrsGrid(g); else LastGrid = null;
            if (ShowGarsGrid) DrawGarsGrid(g); else LastGars = null;

            MeasureLabels.Clear();
            foreach (var t in tracks.Where(t => t.Event.IsDrawing && Drawable(t.Event))) DrawShape(g, t.Event);
            foreach (var t in tracks.Where(t => t.Event.Outline != null && !t.Event.IsDrawing && Drawable(t.Event))) DrawOutline(g, t.Event);
            if (PluginOverlay != null && !NoNames) { var st = g.Save(); PluginOverlay(g, View, _dpi); g.Restore(st); }
            DrawSignalLinks(g);
            if (Drawing != null) DrawDraft(g);
            if (ShowTrails)
                foreach (var t in tracks.Where(t => t.Trail.Count > 1 && t.Event.Type.StartsWith("a-", StringComparison.Ordinal)))
                {
                    // A plain line: on Windows the dots of 100 trails took 4 to 5 ms more at every repaint.
                    var pts = ViewClip.Trail(t.Trail.Select(p => View.ToScreen(p.Lat, p.Lon)), new RectangleF(0, 0, VW, Height), S(2));
                    if (pts == null) continue;
                    using (var pen = new Pen(Color.FromArgb(80, AffColor(t.Event.Affiliation)), S(1.5f)) { LineJoin = LineJoin.Bevel })
                        g.DrawLines(pen, pts);
                }
            DrawSpiLines(g, tracks);
            DrawNineLineLines(g, tracks);
            var now = DateTime.UtcNow;
            foreach (var t in tracks.Where(t => !t.Event.IsDrawing && Drawable(t.Event) && t.Event.Uid != Store.SelfUid)
                                    .OrderBy(t => t.Event.Type.StartsWith("a-", StringComparison.Ordinal) ? 1 : 0))
                DrawTrack(g, t, now);
            var me = tracks.FirstOrDefault(t => t.Event.Uid == Store?.SelfUid);
            if (!NoNames) DrawViewshed(g);
            if (!NoNames) DrawLos(g);
            if (!NoNames) DrawNav(g, me, all);
            if (!NoNames) DrawHalo(g, me);
            if (me != null) DrawSelf(g, me);
            DrawAlertMarks(g);
            if (GotoMark != null) DrawGotoMark(g);
            if (ScreenMode) { DrawScreenChrome(g, me, all); g.Restore(mapState); return; }

            FlushLabels(g);
            DrawRangeBearing(g, me);
            _buttons.Clear();
            g.SetClip(new Rectangle(0, 0, UW, Height));
            DrawVideoStrip(g);
            DrawTopBar(g);
            g.SetClip(new Rectangle(0, 0, VW, Height));
            DrawLeftControls(g);
            if (ShowPanPad && !CleanDocked) DrawPanPad(g);
            if (CleanDocked) DrawCleanLine(g, me);
            else
            {
                DrawPositionReadout(g);
                DrawImageryHint(g);
                DrawSelfBox(g, me);
                DrawFilterPill(g);
            }
            if (!NoNames) DrawNavPills(g, me);
            if (all.Count == 0) DrawHint(g);
            g.SetClip(new Rectangle(0, 0, UW, Height));
            DrawVideo(g);
            g.SetClip(new Rectangle(0, 0, VW, Height));
            bool oneLine = OneLine;
            DrawEdgeArrow(g, me, tracks);
            if (oneLine) DrawLine(g);
            float alertsBottom = NoNames || oneLine ? 0 : DrawAlertBanners(g);
            if (!oneLine && !string.IsNullOrEmpty(Warning))
                using (var f = new Font("Segoe UI", S(13), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var sz = g.MeasureString(Warning, f, (int)Math.Max(S(160), VW - S(24)));
                    var r = new RectangleF((VW - sz.Width) / 2 - S(8), S(62) + alertsBottom, sz.Width + S(16), sz.Height + S(6));
                    using (var path = RoundRect(r, S(6))) using (var b = new SolidBrush(Color.FromArgb(200, 60, 30, 0))) g.FillPath(b, path);
                    using (var tb = new SolidBrush(Color.Orange)) g.DrawString(Warning, f, tb, new RectangleF(r.X + S(8), r.Y + S(3), sz.Width + S(2), sz.Height));
                }
            float popupTop = S(62) + alertsBottom + (string.IsNullOrEmpty(Warning) ? 0 : S(34));
            string banner = PlaceAt != null ? PlaceHint : Drawing != null ? Drawing.Hint : (Toast != null && DateTime.UtcNow < ToastUntil && !NoNames ? Toast : null);
            if (oneLine)
            {
                banner = null;   // drawn by DrawLine; a card goes below it, or below the bar
                popupTop = !LineRect.IsEmpty && LineRect.Y < Height / 2 ? LineRect.Bottom + S(6) : S(50);
            }
            if (banner != null)
                using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var sz = g.MeasureString(banner, f, (int)Math.Max(S(200), VW - S(140)));
                    var r = new RectangleF((VW - sz.Width) / 2 - S(10), S(62) + alertsBottom + (string.IsNullOrEmpty(Warning) ? 0 : S(34)), sz.Width + S(20), sz.Height + S(10));
                    _toastRect = r;
                    using (var path = RoundRect(r, S(6)))
                    using (var b = new SolidBrush(PlaceAt != null ? Color.FromArgb(220, 30, 90, 45) : Color.FromArgb(220, 30, 58, 95)))
                    using (var pen = new Pen(Chrome, S(1.5f))) { g.FillPath(b, path); g.DrawPath(pen, path); }
                    g.DrawString(banner, f, Brushes.White, new RectangleF(r.X + S(10), r.Y + S(5), sz.Width + S(2), sz.Height));
                    popupTop = r.Bottom + S(6);
                }
            if (!NoNames)
            {
                DrawTapMenu(g, me, tracks);
                if (!PopupOverPanel) DrawPopup(g, popupTop);
                DrawContextMenu(g);
            }
            g.Restore(mapState);
            if (Side.Open)
            {
                Side.Dpi = _dpi;
                Side.Paint(g, new Rectangle(UW, 0, Width - UW, Height));
            }
            if (PopupOverPanel) DrawPopup(g, S(8));
            if (_ptrShown) DrawPointer(g);   // last, over the map and the panel
        }

        // ---------- basemap cache ----------
        // The world map, imagery, imagery outline and relief only change when the view moves, a layer changes
        // or a tile arrives, yet the map repaints several times a second (contacts, follow-self, pointer).
        // Drawing them is the part that costs more the bigger the window, so they are drawn once into a
        // bitmap a little larger than the view and copied 1:1 on each paint. Panning or following yourself
        // only shifts the copy until the view leaves the margin; zooming or a new tile draws it again.
        // While the user is zooming, the last drawing is stretched to the new zoom instead, and the sharp one is
        // drawn when the wheel stops: drawing it at every notch made a fast zoom stutter.

        /// <summary>Bumped whenever a tile layer gets a new tile in the background (online sources).</summary>
        public static int TileGeneration;
        /// <summary>Basemap redraws since start (for the release check).</summary>
        public int BaseRenders { get; private set; }
        /// <summary>Off draws the basemap straight onto the screen each paint, as before 0.9.5 (for comparison).</summary>
        public bool CacheBase = true;
        Bitmap _base;
        double _baseLeft, _baseTop, _baseZoom;
        int _baseGen = -1;
        IMapLayer[] _baseLayers = new IMapLayer[0];
        bool[] _baseVisible = new bool[0];
        bool _baseWorld, _baseOutline;
        DateTime _baseAt;

        /// <summary>Off draws the basemap sharp at every zoom step, as before 0.9.44 (for comparison).</summary>
        public bool SmoothZoom = true;
        /// <summary>Paints that stretched the last basemap instead of drawing it again (for the release check).</summary>
        public int BasePreviews { get; private set; }
        /// <summary>The zoom counts as finished this long after the last step.</summary>
        const int ZoomSettleMs = 150;
        readonly Stopwatch _zoomClock = new Stopwatch();   // since the last zoom step
        readonly Stopwatch _baseClock = new Stopwatch();   // since the basemap was last drawn
        double _baseCost;                                  // how long that took, ms
        System.Windows.Forms.Timer _baseTimer;

        /// <summary>Whether the last basemap will do for this paint although it is out of date: the user is still zooming,
        /// or it was drawn only a moment ago and all that is new is a tile. Asks for another paint when it won't any more.</summary>
        bool BaseCanWait(double left, double top, bool onlyTiles)
        {
            if (!SmoothZoom || _base == null) return false;
            // Whatever makes drawing slow (big window, slow PC), it never takes more than about a quarter of the time.
            double rest = Math.Max(200, _baseCost * 3) - _baseClock.Elapsed.TotalMilliseconds;
            double wait;
            if (_zoomClock.IsRunning && _zoomClock.ElapsedMilliseconds < ZoomSettleMs)
            {
                double k = Math.Pow(2, View.Zoom - _baseZoom);
                bool covers = _baseLeft * k <= left + 1 && _baseTop * k <= top + 1
                              && (_baseLeft + _base.Width) * k >= left + VW - 1 && (_baseTop + _base.Height) * k >= top + Height - 1;
                wait = ZoomSettleMs - _zoomClock.ElapsedMilliseconds;
                if (!covers || k > 4.01) wait = Math.Min(wait, rest);   // edges missing, or very coarse: refresh it on the way
            }
            else if (onlyTiles) wait = rest;
            else return false;
            if (wait <= 0) return false;
            if (_baseTimer == null)
            {
                _baseTimer = new System.Windows.Forms.Timer();
                _baseTimer.Tick += (o, e) => { _baseTimer.Stop(); Invalidate(); };
            }
            _baseTimer.Stop(); _baseTimer.Interval = Math.Max(1, (int)Math.Ceiling(wait)); _baseTimer.Start();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _base?.Dispose(); _base = null; _baseTimer?.Dispose(); _baseTimer = null; _repaintTimer?.Dispose(); _repaintTimer = null; _ageTimer?.Dispose(); _ageTimer = null; _holdTimer?.Dispose(); _holdTimer = null; SmoothZoom = false; LetAllPicturesGo(); }
            base.Dispose(disposing);
        }

        /// <summary>The last basemap stretched to the view as it is now.</summary>
        void DrawBasePreview(Graphics g, double left, double top)
        {
            double k = Math.Pow(2, View.Zoom - _baseZoom);
            // The part of the view the bitmap covers, and only that part of the bitmap.
            double x0 = Math.Max(0, _baseLeft * k - left), y0 = Math.Max(0, _baseTop * k - top);
            double x1 = Math.Min(VW, (_baseLeft + _base.Width) * k - left), y1 = Math.Min(Height, (_baseTop + _base.Height) * k - top);
            var to = Rectangle.FromLTRB((int)Math.Round(x0), (int)Math.Round(y0), (int)Math.Round(x1), (int)Math.Round(y1));
            if (to.Width < VW || to.Height < Height) g.Clear(Bg);
            if (to.Width > 0 && to.Height > 0)
                g.DrawImage(_base, to, (float)((left + to.X) / k - _baseLeft), (float)((top + to.Y) / k - _baseTop), (float)(to.Width / k), (float)(to.Height / k), GraphicsUnit.Pixel);
            BasePreviews++;
        }

        void DrawBase(Graphics g)
        {
            int w = VW, h = Height;
            if (!CacheBase) { RenderBase(g, View); BaseRenders++; return; }
            WebMercator.ToPixel(View.CenterLat, View.CenterLon, View.Zoom, out double cx, out double cy);
            double left = cx - w / 2.0, top = cy - h / 2.0;
            int gen = Volatile.Read(ref TileGeneration);
            bool same = _base != null && _baseWorld == ShowWorld && _baseOutline == ShowImageryOutline && _baseLayers.Length == Layers.Count;
            for (int i = 0; same && i < Layers.Count; i++) same = ReferenceEquals(_baseLayers[i], Layers[i]) && _baseVisible[i] == Layers[i].Visible;
            bool sameContent = same;
            same = same && _baseZoom == View.Zoom && _baseGen == gen;
            int dx = 0, dy = 0;
            // An online source still waiting for tiles (queued or to be retried): look again every 2 s.
            if (same && DateTime.UtcNow - _baseAt > TimeSpan.FromSeconds(2) && Layers.Any(l => l.Visible && l is OnlineTileLayer o && (ScreenMode ? o.SecondIncomplete : o.Incomplete))) same = false;
            if (same)
            {
                dx = (int)Math.Round(_baseLeft - left); dy = (int)Math.Round(_baseTop - top);
                same = dx <= 0 && dy <= 0 && dx + _base.Width >= w && dy + _base.Height >= h
                       && (long)_base.Width * _base.Height <= 3L * (w + 64) * (h + 64); // don't keep a far bigger bitmap after shrinking
            }
            bool preview = false;
            if (!same && sameContent)
            {
                bool inside = _baseZoom == View.Zoom && _baseLeft <= left && _baseTop <= top && _baseLeft + _base.Width >= left + w && _baseTop + _base.Height >= top + h;
                if (BaseCanWait(left, top, inside && _baseGen != gen))
                {
                    if (inside) { same = true; dx = (int)Math.Round(_baseLeft - left); dy = (int)Math.Round(_baseTop - top); }
                    else preview = true;
                }
            }
            if (!same && !preview)
            {
                var took = Stopwatch.StartNew();
                int m = (int)Math.Max(S(96), Math.Max(w, h) * 0.12);
                int bw = w + 2 * m, bh = h + 2 * m;
                if (_base == null || _base.Width != bw || _base.Height != bh)
                {
                    _base?.Dispose(); _base = null;   // stays empty if there is no memory for the new one
                    _base = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
                }
                var vp = new Viewport { CenterLat = View.CenterLat, CenterLon = View.CenterLon, Zoom = View.Zoom, Width = bw, Height = bh };
                using (var bg = Graphics.FromImage(_base))
                {
                    bg.Clear(Bg);
                    RenderBase(bg, vp);
                }
                BaseRenders++; _baseAt = DateTime.UtcNow; _baseCost = took.Elapsed.TotalMilliseconds; _baseClock.Restart();
                _baseLeft = cx - bw / 2.0; _baseTop = cy - bh / 2.0; _baseZoom = View.Zoom; _baseGen = gen;
                _baseWorld = ShowWorld; _baseOutline = ShowImageryOutline;
                _baseLayers = Layers.ToArray(); _baseVisible = Layers.Select(l => l.Visible).ToArray();
                dx = -m; dy = -m;
            }
            // A plain 1:1 copy. Set back by hand: Mono's Graphics.Restore does not restore the compositing mode.
            var im = g.InterpolationMode; var po = g.PixelOffsetMode;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.None;
            if (preview) DrawBasePreview(g, left, top);
            else g.DrawImage(_base, new Rectangle(dx, dy, _base.Width, _base.Height), 0, 0, _base.Width, _base.Height, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
            g.InterpolationMode = im; g.PixelOffsetMode = po;
        }

        /// <summary>World map, imagery, imagery outline and relief, in that order, for the given view.</summary>
        void RenderBase(Graphics g, Viewport vp)
        {
            if (ShowWorld) WorldLayer.Shared.Draw(g, vp, _dpi);
            bool hasImagery = Layers.Any(l => l.Visible && !(l is ReliefLayer));
            foreach (var l in Layers.Where(l => !(l is ReliefLayer)))
            {
                if (l is TileLayerBase tl) tl.FillBackground = !ShowWorld; // the world shows where the imagery has no tiles
                if (l is OnlineTileLayer ot) ot.SecondView = ScreenMode;
                l.Draw(g, vp);
            }
            if (ShowImageryOutline) DrawImageryOutline(g, vp);
            foreach (var l in Layers.OfType<ReliefLayer>()) { l.OverImagery = hasImagery; l.Draw(g, vp); }
        }

        void DrawGrid(Graphics g)
        {
            // Lat/lon lines so an empty map still shows movement.
            View.FromScreen(0, 0, out double n, out double w);
            View.FromScreen(VW, Height, out double s, out double e);
            double span = Math.Max(e - w, n - s);
            double step = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-6, span / 4))));
            using (var pen = new Pen(Color.FromArgb(50, 255, 255, 255)))
            {
                for (double lon = Math.Floor(w / step) * step; lon <= e; lon += step) { var p = View.ToScreen(0, lon); g.DrawLine(pen, p.X, 0, p.X, Height); }
                for (double lat = Math.Floor(s / step) * step; lat <= n; lat += step) { var p = View.ToScreen(lat, 0); g.DrawLine(pen, 0, p.Y, VW, p.Y); }
            }
        }

        // ---------- MGRS grid (v0.9.33) ----------

        MgrsGrid.Result _gridCache; string _gridKey;

        /// <summary>
        /// MGRS grid lines over the imagery, under drawings and contacts: grid zone edges thickest, 100 km lines next,
        /// then the lines at the current spacing (100 km / 10 km / 1 km / 100 m, the finest at least 70 px apart).
        /// Eastings are labelled under the top bar and northings at the right edge; 100 km square letters sit in
        /// each square's middle at 100 km and 10 km spacing.
        /// </summary>
        void DrawMgrsGrid(Graphics g)
        {
            View.FromScreen(0, 0, out double n, out double w);
            View.FromScreen(VW, Height, out double s, out double e);
            double spacing = MgrsGrid.SpacingFor(View.MetersPerPixel, S(70));
            string key = $"{View.CenterLat:R}|{View.CenterLon:R}|{View.Zoom:R}|{VW}|{Height}|{spacing}";
            if (key != _gridKey) { _gridCache = MgrsGrid.Build(n, s, w, e, spacing); _gridKey = key; }
            var grid = _gridCache; LastGrid = grid;
            var c = GridColor;
            bool dark = c.GetBrightness() < 0.35f;
            var shadow = dark ? Color.FromArgb(110, 255, 255, 255) : Color.FromArgb(120, 0, 0, 0);
            var sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            int fine = spacing >= 100000 ? 1 : spacing >= 10000 ? 2 : spacing >= 1000 ? 3 : 4;
            foreach (var line in grid.Lines.OrderByDescending(l => l.Level))
            {
                float width = line.Level == 0 ? S(2.8f) : line.Level == 1 ? S(2.1f) : line.Level < fine ? S(1.6f) : S(1.2f);
                int alpha = line.Level == 0 ? 240 : line.Level < fine ? 230 : 205;
                using (var sp = new Pen(shadow, width + S(1.6f)))
                using (var pen = new Pen(Color.FromArgb(alpha, c), width))
                    foreach (var part in line.Parts)
                    {
                        var pts = part.Select(q => View.ToScreen(q.Lat, q.Lon)).ToArray();
                        if (pts.Length < 2) continue;
                        g.DrawLines(sp, pts); g.DrawLines(pen, pts);
                    }
            }
            // Edge labels: eastings under the top bar (clear of the left buttons), northings at the right edge.
            using (var f = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fb = new Font("Segoe UI", S(15), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                float topY = S(62), rightX = VW - S(6);
                float minX = S(70), maxX = VW - S(60), minY = S(80), maxY = Height - S(96);
                var used = new List<RectangleF>();
                foreach (var line in grid.Lines.Where(l => l.Level > 0).OrderBy(l => l.Level))
                {
                    string text = MgrsGrid.EdgeLabel(line.Value, spacing);
                    if (text.Length == 0) continue;
                    foreach (var part in line.Parts)
                    {
                        var pts = part.Select(q => View.ToScreen(q.Lat, q.Lon)).ToArray();
                        PointF? at = line.Easting ? CrossY(pts, topY) : CrossX(pts, rightX - S(20));
                        if (at == null) continue;
                        var sz = g.MeasureString(text, f);
                        RectangleF r = line.Easting
                            ? new RectangleF(at.Value.X - sz.Width / 2, topY, sz.Width, sz.Height)
                            : new RectangleF(rightX - sz.Width, at.Value.Y - sz.Height / 2, sz.Width, sz.Height);
                        if (line.Easting ? (r.Left < minX || r.Right > maxX) : (r.Top < minY || r.Bottom > maxY)) continue;
                        if (used.Any(u => u.IntersectsWith(RectangleF.Inflate(r, S(3), S(1))))) continue;
                        used.Add(r);
                        HaloText(g, text, f, r.X, r.Y, c, dark);
                        GridLabels.Add((text, r));
                        break;
                    }
                }
                foreach (var cell in grid.Cells)
                {
                    var p = View.ToScreen(cell.Lat, cell.Lon);
                    var sz = g.MeasureString(cell.Text, fb);
                    var r = new RectangleF(p.X - sz.Width / 2, p.Y - sz.Height / 2, sz.Width, sz.Height);
                    if (r.Left < minX || r.Right > VW - S(10) || r.Top < S(60) || r.Bottom > Height - S(70)) continue;
                    HaloText(g, cell.Text, fb, r.X, r.Y, c, dark);
                    GridLabels.Add((cell.Text, r));
                }
            }
            g.SmoothingMode = sm;
        }

        /// <summary>
        /// GARS cells over the imagery, under drawings and contacts: 30-minute cells, their 15-minute quadrants and
        /// 5-minute keypad squares, the finest at least 80 px wide, each named in its middle. A cell bigger than
        /// the view is named at the top of the part in view, so there is always a name to read.
        /// </summary>
        void DrawGarsGrid(Graphics g)
        {
            View.FromScreen(0, 0, out double n, out double w);
            View.FromScreen(VW, Height, out double s, out double e);
            int step = GarsGrid.StepFor(View.ToScreen(0, 1).X - View.ToScreen(0, 0).X, S(80));
            var grid = LastGars = GarsGrid.Build(n, s, w, e, step);
            var c = GridColor;
            bool dark = c.GetBrightness() < 0.35f;
            var area = RectangleF.FromLTRB(S(70), S(60), VW - S(10), Height - S(70));   // clear of the buttons and readouts
            var sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            var shadow = dark ? Color.FromArgb(110, 255, 255, 255) : Color.FromArgb(120, 0, 0, 0);
            foreach (var line in grid.Lines.OrderBy(l => l.Step))
            {
                float width = line.Step == 30 ? S(2.4f) : line.Step == 15 ? S(1.7f) : S(1.1f);
                int alpha = line.Step == 30 ? 240 : line.Step == 15 ? 220 : 190;
                var p = line.Meridian ? View.ToScreen(View.CenterLat, line.Value) : View.ToScreen(line.Value, View.CenterLon);
                PointF a = line.Meridian ? new PointF(p.X, 0) : new PointF(0, p.Y), b = line.Meridian ? new PointF(p.X, Height) : new PointF(VW, p.Y);
                // Cells just outside the view have edges far off screen when zoomed in.
                if (line.Meridian ? p.X < -S(4) || p.X > VW + S(4) : p.Y < -S(4) || p.Y > Height + S(4)) continue;
                using (var sp = new Pen(shadow, width + S(1.6f))) g.DrawLine(sp, a, b);
                using (var pen = new Pen(Color.FromArgb(alpha, c), width)) g.DrawLine(pen, a, b);
            }
            using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                if (step == 0)
                {
                    const string far = "GARS grid: zoom in to see it";
                    var sz = g.MeasureString(far, f);
                    var r = new RectangleF((VW - sz.Width) / 2, area.Top + S(6), sz.Width, sz.Height);
                    HaloText(g, far, f, r.X, r.Y, c, dark); GridLabels.Add((far, r));
                }
                foreach (var cell in grid.Cells)
                {
                    var nw = View.ToScreen(cell.North, cell.West); var se = View.ToScreen(cell.South, cell.East);
                    var box = RectangleF.FromLTRB(nw.X, nw.Y, se.X, se.Y);
                    var seen = RectangleF.Intersect(box, area);
                    var sz = g.MeasureString(cell.Text, f);
                    if (seen.Width < sz.Width + S(6) || seen.Height < sz.Height + S(6)) continue;
                    bool whole = box.Width <= area.Width / 2 && box.Height <= area.Height / 2;
                    var r = new RectangleF(seen.X + (seen.Width - sz.Width) / 2, whole ? seen.Y + (seen.Height - sz.Height) / 2 : seen.Y + S(4), sz.Width, sz.Height);
                    HaloText(g, cell.Text, f, r.X, r.Y, c, dark);
                    GridLabels.Add((cell.Text, r));
                }
            }
            g.SmoothingMode = sm;
        }

        static PointF? CrossY(PointF[] pts, float y)
        {
            for (int i = 1; i < pts.Length; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                if ((a.Y - y) * (b.Y - y) > 0 || a.Y == b.Y) continue;
                float t = (y - a.Y) / (b.Y - a.Y);
                return new PointF(a.X + (b.X - a.X) * t, y);
            }
            return null;
        }

        static PointF? CrossX(PointF[] pts, float x)
        {
            for (int i = 1; i < pts.Length; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                if ((a.X - x) * (b.X - x) > 0 || a.X == b.X) continue;
                float t = (x - a.X) / (b.X - a.X);
                return new PointF(x, a.Y + (b.Y - a.Y) * t);
            }
            return null;
        }

        void HaloText(Graphics g, string text, Font f, float x, float y, Color c, bool dark)
        {
            using (var halo = new SolidBrush(dark ? Color.FromArgb(200, 255, 255, 255) : Color.FromArgb(200, 0, 0, 0)))
            {
                float o = S(1.2f);
                g.DrawString(text, f, halo, x - o, y); g.DrawString(text, f, halo, x + o, y);
                g.DrawString(text, f, halo, x, y - o); g.DrawString(text, f, halo, x, y + o);
            }
            using (var b = new SolidBrush(c)) g.DrawString(text, f, b, x, y);
        }

        static readonly Color GotoColor = Color.FromArgb(255, 70, 220);

        /// <summary>The place Go to found: the grid square it names (outlined) and a ringed cross at its middle, with the grid.</summary>
        void DrawGotoMark(Graphics g)
        {
            var m = GotoMark;
            var p = View.ToScreen(m.Lat, m.Lon);
            using (var halo = new Pen(Color.FromArgb(160, 0, 0, 0), S(4.5f)))
            using (var pen = new Pen(GotoColor, S(2.2f)))
            {
                if (m.Precision >= 10)
                {
                    var corners = new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0) }.Select(k =>
                    {
                        Mgrs.FromUtm(m.Zone, m.E0 + k.Item1 * m.Precision, m.N0 + k.Item2 * m.Precision, out double la, out double lo);
                        return View.ToScreen(la, lo);
                    }).ToArray();
                    float span = Math.Abs(corners[1].X - corners[0].X);
                    if (span > S(6) && span < 20000)
                        using (var dash = new Pen(GotoColor, S(2f)) { DashStyle = DashStyle.Dash })
                        { g.DrawPolygon(halo, corners); g.DrawPolygon(dash, corners); }
                }
                float r = S(13);
                g.DrawEllipse(halo, p.X - r, p.Y - r, 2 * r, 2 * r); g.DrawEllipse(pen, p.X - r, p.Y - r, 2 * r, 2 * r);
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    g.DrawLine(halo, p.X + dx * r * 0.45f, p.Y + dy * r * 0.45f, p.X + dx * r * 1.6f, p.Y + dy * r * 1.6f);
                    g.DrawLine(pen, p.X + dx * r * 0.45f, p.Y + dy * r * 0.45f, p.X + dx * r * 1.6f, p.Y + dy * r * 1.6f);
                }
            }
            DrawLabel(g, "Go to: " + m.Text, p.X + S(24), p.Y - S(8), 255, 0);
        }

        /// <summary>The pill behind the "waiting for ArmaTAK" text, as last drawn.</summary>
        public RectangleF HintRect { get; private set; }

        void DrawHint(Graphics g)
        {
            string msg = Settings.AppTitle + " · waiting for ArmaTAK…\nArmaTAK sends here by itself once the mission starts.\nIf not: ArmaTAK > Connect to tablet map (GNSS port " +
                         (Tag as string ?? "4349 / CoT port 4242") + ")";
            using (var f = new Font("Segoe UI", S(14), GraphicsUnit.Pixel))
            {
                var sz = g.MeasureString(msg, f, (int)Math.Max(S(120), VW - S(24)));
                var r = new RectangleF((VW - sz.Width) / 2 - S(8), Height * 0.35f - S(5), sz.Width + S(16), sz.Height + S(10));
                HintRect = r;
                using (var path = RoundRect(r, S(6))) using (var b = new SolidBrush(Color.FromArgb(217, 12, 24, 30))) g.FillPath(b, path);
                g.DrawString(msg, f, Brushes.White, new RectangleF(r.X + S(8), r.Y + S(5), sz.Width + S(2), sz.Height));
            }
        }

        static Color AffColor(char aff)
        {
            switch (aff)
            {
                case 'f': case 'a': case 'd': case 'm': return FriendlyFill;
                case 'h': case 's': case 'j': case 'k': return HostileFill;
                case 'n': return NeutralFill;
                default: return UnknownFill;
            }
        }

        void DrawTrack(Graphics g, Track t, DateTime now)
        {
            var e = t.Event;
            var p = View.ToScreen(e.Lat, e.Lon);
            if (p.X < -50 || p.Y < -50 || p.X > VW + 50 || p.Y > Height + 50) return;
            // Units/users not updated for 60 s are drawn faded; marks never look stale (v0.9.23).
            bool old = t.Event.IsLive && (now - t.ReceivedUtc).TotalSeconds > 60;
            int alpha = old ? 130 : 255;
            float s = S(11);
            _lastIcon = RectangleF.Empty;

            bool dot = false;
            float labelShift = 0;   // a name beside the icon starts past an arrow pointing its way
            if (e.Type.StartsWith("a-", StringComparison.Ordinal))
            {
                dot = ShowTeamDots && DrawTeamDot(g, e, p, alpha);
                if (!dot) DrawUnitSymbol(g, e, p, s, alpha);
                if (IsMoving(e))
                {
                    var icon = _lastIcon.IsEmpty ? new RectangleF(p.X - s * 1.4f, p.Y - s, s * 2.8f, s * 2) : _lastIcon;
                    var colour = dot && TeamDots.TryRgb(e.TeamOrDot, out int rgb) ? Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255) : AffColor(e.Affiliation);
                    var arrow = DrawMoveArrow(g, p, icon, e.Course, Color.FromArgb(alpha, colour));
                    _lastIcon = RectangleF.Union(icon, arrow);   // on a screen in the game no name may cover it
                    if (e.Course % 360 > 45 && e.Course % 360 < 135) labelShift = Math.Max(0, arrow.Right - p.X - (dot ? S(14) : S(20)));
                }
                else if (e.ShowsHeading)
                    DrawHeading(g, p, e.Course, s * 2.2f, Color.FromArgb(alpha, Color.White));
            }
            else if (e.IsSpi) DrawSpi(g, p, alpha);
            else if (e.Medevac != null) DrawMedevac(g, p, alpha);
            else if (ArmaIcons.For(e) is ArmaIcons.Entry icon && ArmaIcons.Image(icon, MarkerColor(e)) is Bitmap img)
            {
                // An Arma marker icon (ArmaTAK Markers iconset), tinted with the marker colour.
                float d = S(ArmaIconSize);
                DrawIcon(g, img, new RectangleF(p.X - d / 2, p.Y - d / 2, d, d), alpha);
            }
            else if (Iconsets.ByPath(e.IconsetPath) is Bitmap packImg)
            {
                // v0.9.25: an icon from an installed icon pack (ATAK iconset), drawn as it is.
                float d = S(ArmaIconSize);
                float w = d * packImg.Width / Math.Max(packImg.Height, packImg.Width), h = d * packImg.Height / Math.Max(packImg.Height, packImg.Width);
                DrawIcon(g, packImg, Rectangle.Round(new RectangleF(p.X - w / 2, p.Y - h / 2, w, h)), alpha);
            }
            else
            {
                // Spot markers and everything else with a point.
                using (var fill = new SolidBrush(Color.FromArgb(alpha, MarkerColor(e))))
                using (var pen = new Pen(Color.FromArgb(alpha, 20, 20, 20), S(1.2f)))
                {
                    var r = S(5);
                    g.FillEllipse(fill, p.X - r, p.Y - r, r * 2, r * 2);
                    g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);
                }
            }
            if (e.Uid == SelectedUid)
                using (var pen = new Pen(Color.Yellow, S(2)))
                    g.DrawEllipse(pen, p.X - s * 1.8f, p.Y - s * 1.8f, s * 3.6f, s * 3.6f);
            if (ScreenMode) { ScreenTrack(e, p, alpha); return; }
            if (ShowLabels && !e.HideLabel) DrawLabel(g, e.DisplayName, p.X + labelShift + (dot ? S(15) : e.Type.StartsWith("a-", StringComparison.Ordinal) ? S(22) : s * 1.6f), p.Y - S(7), alpha, e.Type.StartsWith("a-", StringComparison.Ordinal) ? 1 : 2);
        }

        /// <summary>A line for each radio link, with its signal in dB: green, or orange near the end of its range.</summary>
        void DrawSignalLinks(Graphics g)
        {
            var links = SignalLinks;
            if (links == null) return;
            foreach (var l in links)
            {
                if ((l.A.Lat == 0 && l.A.Lon == 0) || (l.B.Lat == 0 && l.B.Lon == 0)) continue;
                var a = View.ToScreen(l.A.Lat, l.A.Lon);
                var b = View.ToScreen(l.B.Lat, l.B.Lon);
                var color = l.Weak ? Color.Orange : Color.FromArgb(80, 220, 120);
                using (var halo = new Pen(Color.FromArgb(150, 0, 0, 0), S(3.8f)))
                using (var pen = new Pen(color, S(2f)))
                using (var dot = new SolidBrush(color))
                {
                    g.DrawLine(halo, a, b);
                    g.DrawLine(pen, a, b);
                    // A dot at each end: a relay has no symbol of its own on the map.
                    foreach (var p in new[] { a, b }) g.FillEllipse(dot, p.X - S(3), p.Y - S(3), S(6), S(6));
                }
                var mid = new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                if (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) > S(50) && ClientRectangle.Contains(Point.Round(mid)))
                    DrawLabel(g, l.Db + " dB", mid.X + S(4), mid.Y - S(7), 255);
            }
        }

        /// <summary>
        /// An SPI's line back to the platform that is lasing it (its &lt;link relation="p-p"&gt;), as ATAK
        /// draws it: white, under the symbols. Only when the platform is on the map.
        /// </summary>
        void DrawSpiLines(Graphics g, List<Track> tracks)
        {
            var byUid = new Dictionary<string, CotEvent>();
            foreach (var t in tracks) byUid[t.Event.Uid] = t.Event;
            foreach (var t in tracks)
            {
                var e = t.Event;
                if (!e.IsSpi || e.ParentUid == null || !Drawable(e) || !byUid.TryGetValue(e.ParentUid, out var parent) || !Drawable(parent)) continue;
                var a = View.ToScreen(parent.Lat, parent.Lon);
                var b = View.ToScreen(e.Lat, e.Lon);
                using (var halo = new Pen(Color.FromArgb(150, 0, 0, 0), S(3.4f)))
                using (var pen = new Pen(Color.White, S(1.6f)))
                {
                    g.DrawLine(halo, a, b);
                    g.DrawLine(pen, a, b);
                }
            }
        }

        /// <summary>
        /// A CAS 9-line's run: IP -> target (amber, solid) and target -> egress (amber, dashed), when the 9-line's IP and
        /// egress points are on the map (v0.9.15).
        /// </summary>
        void DrawNineLineLines(Graphics g, List<Track> tracks)
        {
            Dictionary<string, CotEvent> byUid = null;
            foreach (var t in tracks)
            {
                var n = t.Event.NineLine;
                if (n == null || !Drawable(t.Event)) continue;
                if (byUid == null) { byUid = new Dictionary<string, CotEvent>(); foreach (var x in tracks) byUid[x.Event.Uid] = x.Event; }
                var tp = View.ToScreen(t.Event.Lat, t.Event.Lon);
                foreach (var (uid, dashed) in new[] { (n.IpUid, false), (n.EgressUid, true) })
                {
                    if (string.IsNullOrEmpty(uid) || !byUid.TryGetValue(uid, out var pt) || !Drawable(pt)) continue;
                    var pp = View.ToScreen(pt.Lat, pt.Lon);
                    using (var halo = new Pen(Color.FromArgb(150, 0, 0, 0), S(3.6f)))
                    using (var pen = new Pen(Color.FromArgb(230, 180, 20), S(1.8f)))
                    {
                        if (dashed) { halo.DashPattern = new[] { 4f, 3f }; pen.DashPattern = new[] { 4f, 3f }; }
                        if (dashed) { ViewClip.DrawDashed(g, halo, new[] { tp, pp }); ViewClip.DrawDashed(g, pen, new[] { tp, pp }); }
                        else { g.DrawLine(halo, pp, tp); g.DrawLine(pen, pp, tp); }
                    }
                }
            }
        }

        /// <summary>The SPI symbol (TABTAK's own): a ring with four ticks and a centre dot, like a sensor reticle.</summary>
        void DrawSpi(Graphics g, PointF p, int alpha)
        {
            float r = S(6.5f), tick = S(4.5f), dot = S(1.8f);
            using (var halo = new Pen(Color.FromArgb(alpha * 200 / 255, 0, 0, 0), S(3.6f)))
            using (var pen = new Pen(Color.FromArgb(alpha, Color.White), S(1.8f)))
            using (var fill = new SolidBrush(Color.FromArgb(alpha, Color.White)))
            using (var dark = new SolidBrush(Color.FromArgb(alpha * 200 / 255, 0, 0, 0)))
            {
                foreach (var pn in new[] { halo, pen })
                {
                    g.DrawEllipse(pn, p.X - r, p.Y - r, r * 2, r * 2);
                    g.DrawLine(pn, p.X, p.Y - r - tick, p.X, p.Y - r + S(1));
                    g.DrawLine(pn, p.X, p.Y + r - S(1), p.X, p.Y + r + tick);
                    g.DrawLine(pn, p.X - r - tick, p.Y, p.X - r + S(1), p.Y);
                    g.DrawLine(pn, p.X + r - S(1), p.Y, p.X + r + tick, p.Y);
                }
                g.FillEllipse(dark, p.X - dot - S(1), p.Y - dot - S(1), (dot + S(1)) * 2, (dot + S(1)) * 2);
                g.FillEllipse(fill, p.X - dot, p.Y - dot, dot * 2, dot * 2);
            }
        }

        Color MarkerColor(CotEvent e)
        {
            if (e.StrokeArgb.HasValue) return Color.FromArgb(255, Color.FromArgb(e.StrokeArgb.Value));
            if (e.Type.StartsWith("b-m-p-s-p-loc", StringComparison.Ordinal)) return Color.DeepSkyBlue;
            if (e.Type.StartsWith("b-i-v", StringComparison.Ordinal)) return Color.Orange;
            if (e.Type.StartsWith("b-m-p", StringComparison.Ordinal)) return Color.White;
            return Color.LightGray;
        }

        /// <summary>Size of Arma marker icons on the map, in unscaled pixels (Arma draws most at 24-32).</summary>
        public float ArmaIconSize = 26f;

        /// <summary>
        /// 2525C amplifiers the pre-rendered symbols leave out, from the SIDC: echelon above the frame (position 12:
        /// A team ... L army group), headquarters staff (position 11 = A), reinforced/reduced (F) beside the echelon.
        /// Returns the echelon text drawn, for the release checks.
        /// </summary>
        public static string EchelonText(char code)
        {
            switch (code)
            {
                case 'A': return "Ø"; case 'B': return "●"; case 'C': return "●●"; case 'D': return "●●●";
                case 'E': return "I"; case 'F': return "II"; case 'G': return "III";
                case 'H': return "X"; case 'I': return "XX"; case 'J': return "XXX"; case 'K': return "XXXX"; case 'L': return "XXXXX";
                default: return "";
            }
        }

        void DrawAmplifiers(Graphics g, CotEvent e, RectangleF dest, int alpha)
        {
            string sidc = e.DrawnSidc;
            if (sidc == null || sidc.Length < 12 || sidc[0] != 'S') return;
            string echelon = EchelonText(sidc[11]);
            string f = e.Mod("F");
            string top = (echelon + (f.Length > 0 ? " " + f : "")).Trim();
            // The frame fills the middle of the milsymbol image; leave its stroke margin.
            var frame = RectangleF.Inflate(dest, -dest.Width * 0.06f, -dest.Height * 0.06f);
            if (sidc[10] == 'A') DrawStaff(g, frame, alpha);
            if (top.Length == 0) return;
            using (var font = new Font("Segoe UI", S(10), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var halo = new SolidBrush(Color.FromArgb(alpha * 235 / 255, 255, 255, 255)))
            using (var ink = new SolidBrush(Color.FromArgb(alpha, 10, 10, 10)))
            {
                var sz = g.MeasureString(top, font);
                float x = frame.Left + (frame.Width - sz.Width) / 2, y = frame.Top - sz.Height + S(2);
                foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) }) g.DrawString(top, font, halo, x + dx, y + dy);
                g.DrawString(top, font, ink, x, y);
            }
        }

        /// <summary>Size of 2525 symbols on the map relative to how they were rendered (milsymbol size 35).</summary>
        public float SymbolScale = 0.68f;

        void DrawUnitSymbol(Graphics g, CotEvent e, PointF p, float s, int alpha)
        {
            // A 2525C SIDC (<__milsym id>) is more exact than the CoT type, and covers single-point
            // tactical graphics such as decision points (sent as a-u-G markers).
            var sym = (e.DrawnSidc != null && UnitSymbol.Word(e) == "" ? Symbols.ForSidc(e.DrawnSidc) : null) ?? Symbols.ForVehicle(UnitSymbol.DrawType(e), e.VehicleLabel)
                ?? Symbols.For(UnitSymbol.DrawType(e));
            if (sym != null)
            {
                float k = S(SymbolScale);
                var dest = DrawIcon(g, sym.Image, new RectangleF(p.X - sym.Anchor.X * k, p.Y - sym.Anchor.Y * k, sym.Image.Width * k, sym.Image.Height * k), alpha);
                DrawAmplifiers(g, e, dest, alpha);
                DrawSymbolWords(g, e, dest, alpha);
                DrawVehicleLabel(g, e, dest, alpha);
                return;
            }
            char aff = e.Affiliation;
            var parts = e.Type.Split('-');
            string dim = parts.Length > 2 ? parts[2] : "G";
            string fn = parts.Length > 3 ? string.Join("-", parts.Skip(3)) : "";
            var fill = Color.FromArgb(alpha, AffColor(aff));
            using (var path = new GraphicsPath())
            {
                bool friend = aff == 'f' || aff == 'a' || aff == 'd' || aff == 'm';
                bool hostile = aff == 'h' || aff == 's' || aff == 'j' || aff == 'k';
                if (friend)
                {
                    if (dim == "A") { path.AddArc(p.X - s, p.Y - s * 1.1f, s * 2, s * 2.2f, 180, 180); path.CloseFigure(); }
                    else if (dim == "S" || dim == "U") path.AddEllipse(p.X - s, p.Y - s, s * 2, s * 2);
                    else path.AddRectangle(new RectangleF(p.X - s * 1.4f, p.Y - s, s * 2.8f, s * 2));
                }
                else if (hostile)
                    path.AddPolygon(new[] { new PointF(p.X, p.Y - s * 1.4f), new PointF(p.X + s * 1.4f, p.Y), new PointF(p.X, p.Y + s * 1.4f), new PointF(p.X - s * 1.4f, p.Y) });
                else if (aff == 'n')
                    path.AddRectangle(new RectangleF(p.X - s * 1.1f, p.Y - s * 1.1f, s * 2.2f, s * 2.2f));
                else
                    path.AddEllipse(p.X - s * 1.2f, p.Y - s * 1.2f, s * 2.4f, s * 2.4f);

                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var pen = new Pen(Color.FromArgb(alpha, 10, 10, 10), S(1.3f)))
                {
                    g.DrawPath(pen, path);
                    var box = path.GetBounds();
                    var inner = RectangleF.Inflate(box, -box.Width * 0.18f, -box.Height * 0.22f);
                    if (fn.StartsWith("U-C-I", StringComparison.Ordinal))
                    {   // infantry: the cross
                        g.DrawLine(pen, box.Left, box.Top, box.Right, box.Bottom);
                        g.DrawLine(pen, box.Left, box.Bottom, box.Right, box.Top);
                    }
                    else if (fn.StartsWith("E-V-A-A", StringComparison.Ordinal))
                    {   // armoured personnel carrier: track oval plus cross
                        g.DrawEllipse(pen, inner);
                        g.DrawLine(pen, inner.Left, inner.Top, inner.Right, inner.Bottom);
                        g.DrawLine(pen, inner.Left, inner.Bottom, inner.Right, inner.Top);
                    }
                    else if (fn.StartsWith("E-V-A", StringComparison.Ordinal) || fn.StartsWith("U-C-A", StringComparison.Ordinal))
                        g.DrawEllipse(pen, inner);
                    else
                    {
                        string glyph = Glyph(dim, fn);
                        if (glyph.Length > 0)
                            using (var f = ScreenMode ? new Font("Segoe UI", S(glyph.Length > 2 ? 7.3f : 9.3f), FontStyle.Bold, GraphicsUnit.Pixel)
                                                      : new Font("Segoe UI", glyph.Length > 2 ? 5.5f : 7f, FontStyle.Bold))
                            using (var tb = new SolidBrush(Color.FromArgb(alpha, 10, 10, 10)))
                            {
                                var sz = g.MeasureString(glyph, f);
                                g.DrawString(glyph, f, tb, p.X - sz.Width / 2, p.Y - sz.Height / 2 + (dim == "A" ? -s * 0.3f : 0));
                            }
                    }
                }
            }
        }

        static string Glyph(string dim, string fn)
        {
            if (fn.EndsWith("-Q", StringComparison.Ordinal) || fn == "Q") return "UAV";
            if (dim == "A") return fn.StartsWith("M-H", StringComparison.Ordinal) || fn.StartsWith("C-H", StringComparison.Ordinal) ? "H" : fn.StartsWith("M-F", StringComparison.Ordinal) || fn.StartsWith("C-F", StringComparison.Ordinal) ? "F" : "";
            if (dim == "S") return "S";
            if (fn.StartsWith("E-W-H", StringComparison.Ordinal)) return "ART";
            if (fn.StartsWith("E-W", StringComparison.Ordinal)) return "W";
            if (fn.StartsWith("E-V-U", StringComparison.Ordinal)) return "U";
            if (fn.StartsWith("E-V", StringComparison.Ordinal)) return "V";
            return "";
        }

        void DrawHeading(Graphics g, PointF p, double course, float len, Color c)
        {
            double r = course * Math.PI / 180;
            using (var pen = new Pen(c, S(2)))
                g.DrawLine(pen, p.X, p.Y, p.X + (float)(Math.Sin(r) * len), p.Y - (float)(Math.Cos(r) * len));
        }

        /// <summary>Players as ATAK draws them: a dot of their team colour with the role in it (Settings > Name and symbols).</summary>
        public bool ShowTeamDots;
        /// <summary>Our own position as its 2525C symbol.</summary>
        public bool ShowOwnSymbol;

        const float DotRadius = 10;

        /// <summary>A team dot for a contact that has a team colour; false (nothing drawn) for one that has none.</summary>
        bool DrawTeamDot(Graphics g, CotEvent e, PointF p, int alpha)
        {
            if (!TeamDots.TryRgb(e.TeamOrDot, out int rgb)) return false;
            var colour = Color.FromArgb(alpha, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            float r = S(DotRadius);
            _lastIcon = new RectangleF(p.X - r, p.Y - r, r * 2, r * 2);
            using (var fill = new SolidBrush(colour))
            using (var pen = new Pen(Color.FromArgb(alpha, 15, 15, 15), S(1.5f)))
            {
                g.FillEllipse(fill, p.X - r, p.Y - r, r * 2, r * 2);
                g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);
            }
            // The role for a hand-set position is HQ, as it is in the report we send (TakFraming.SelfReport).
            string letters = TeamDots.Letters(e.ManualFix ? "HQ" : e.GroupRole);
            if (letters.Length == 0) return true;
            bool light = colour.R * 299 + colour.G * 587 + colour.B * 114 > 128000;
            using (var f = new Font("Segoe UI", S(letters == "+" ? 17 : 10), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(Color.FromArgb(alpha, light ? Color.Black : Color.White)))
            using (var centred = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
                g.DrawString(letters, f, ink, p.X, p.Y + S(0.5f), centred);
            return true;
        }

        // Labels are queued while symbols are drawn, then placed in priority order so they don't overlap.
        /// <summary>The labels queued in the last paint (for the release check).</summary>
        public string[] LastLabels = new string[0];
        readonly List<(string text, float x, float y, int alpha, int priority)> _labelQueue = new List<(string, float, float, int, int)>();

        void DrawLabel(Graphics g, string text, float x, float y, int alpha, int priority = 2)
        {
            if (!string.IsNullOrEmpty(text)) _labelQueue.Add((text, x, y, alpha, priority));
        }

        /// <summary>Where the labels went on the last paint (the release checks look for overlaps).</summary>
        public readonly List<RectangleF> LabelBoxes = new List<RectangleF>();

        void FlushLabels(Graphics g)
        {
            var placed = LabelBoxes;
            placed.Clear();
            foreach (var l in _labelQueue.OrderBy(q => q.priority))
            {
                var label = LabelPicture(l.text, l.alpha);
                var b = label.Box;
                // Try the natural spot, then below, then above; skip the label if all collide.
                float lh = b.Height + S(3);
                float? dy = null;
                foreach (var off in new[] { 0f, lh, -lh, 2 * lh })
                {
                    var r = new RectangleF(l.x + b.X, l.y + off + b.Y, b.Width, b.Height);
                    r.Inflate(S(2), S(1));
                    if (!placed.Any(pr => pr.IntersectsWith(r))) { placed.Add(r); dy = off; break; }
                }
                if (dy != null && placed[placed.Count - 1].IntersectsWith(new RectangleF(0, 0, VW, Height))) ShowLabel(g, label, l.text, l.x, l.y + dy.Value, l.alpha);
            }
            LastLabels = _labelQueue.Select(q => q.text).ToArray();
            _labelQueue.Clear();
            LetOldPicturesGo();
        }

        void DrawShape(Graphics g, CotEvent e)
        {
            if (DrawMeasure(g, e)) return;   // v0.9.46: range and bearing line, rings, bullseye
            if (DrawRoute(g, e)) return;
            var stroke = e.StrokeArgb.HasValue ? Color.FromArgb(e.StrokeArgb.Value) : Color.White;
            if (stroke.A < 60) stroke = Color.FromArgb(255, stroke);
            Color? fill = e.FillArgb.HasValue && Color.FromArgb(e.FillArgb.Value).A > 0 ? Color.FromArgb(e.FillArgb.Value) : (Color?)null;
            PointF[] pts;
            bool closed = e.Closed;
            if (e.HasEllipse)
            {
                pts = EllipsePoints(e.Lat, e.Lon, e.EllipseMajor, e.EllipseMinor, e.EllipseAngle);
                closed = true;
            }
            else if (e.Strokes != null)
            {
                // v0.9.46: a telestration is several freehand lines in one item.
                using (var pen = new Pen(stroke, S(LineWidth(e.StrokeWeight))) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    DrawStrokes(g, e, pen);
                if (ShowLabels && !string.IsNullOrEmpty(e.Callsign)) { var at = View.ToScreen(e.Lat, e.Lon); DrawLabel(g, e.Callsign, at.X + S(6), at.Y - S(7), 220, 3); }
                return;
            }
            else
            {
                if (e.Points.Count < 2) return;
                pts = e.Points.Select(p => View.ToScreen(p.Lat, p.Lon)).ToArray();
            }
            bool graphic = TacticalGraphics.IsGraphic(e) && !e.HasEllipse;
            PointF? labelAt = null;
            using (var pen = new Pen(stroke, S(LineWidth(e.StrokeWeight))))
            {
                if (e.Type == "b-m-r" || e.Dashed) pen.DashStyle = DashStyle.Dash;
                PointF? widthPoint = e.MilsymPoint.HasValue ? View.ToScreen(e.MilsymPoint.Value.Lat, e.MilsymPoint.Value.Lon) : (PointF?)null;
                if (graphic) labelAt = TacticalGraphics.Draw(g, e, pts, widthPoint, pen, _dpi);
                if (!labelAt.HasValue)
                {
                    if (closed)
                    {
                        if (fill.HasValue) using (var b = new SolidBrush(fill.Value)) g.FillPolygon(b, pts);
                        ViewClip.DrawDashed(g, pen, pts, true);
                        if (e.HasEllipse && e.Rings != null)   // a drawn circle sent with inner rings
                            foreach (double radius in e.Rings.Take(e.Rings.Count - 1)) ViewClip.DrawDashed(g, pen, EllipsePoints(e.Lat, e.Lon, radius, radius, 0), true);
                    }
                    else ViewClip.DrawDashed(g, pen, pts);
                }
            }
            string label = graphic ? TacticalGraphics.Label(e) : e.Callsign;
            if (ShowLabels && !string.IsNullOrEmpty(label))
            {
                var c = labelAt ?? (e.HasEllipse ? View.ToScreen(e.Lat, e.Lon) : new PointF(pts.Average(p => p.X), pts.Average(p => p.Y)));
                DrawLabel(g, label, c.X, c.Y, 220, 3);
                // Phase lines are labelled at both ends, as on a paper overlay.
                if (graphic && TacticalGraphics.KindOf(e.Sidc) == TacticalGraphics.Kind.PhaseLine && pts.Length >= 2)
                {
                    DrawLabel(g, label, pts[0].X, pts[0].Y, 220, 3);
                    DrawLabel(g, label, pts[pts.Length - 1].X, pts[pts.Length - 1].Y, 220, 3);
                }
            }
        }

        /// <summary>The shape being drawn, following the pointer, with its points as dots.</summary>
        void DrawDraft(Graphics g)
        {
            var ev = Drawing.Build(UnderCursor);
            if (ev != null) DrawShape(g, ev);
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float r = S(4);
            using (var b = new SolidBrush(Color.FromArgb(Drawing.Argb)))
                foreach (var q in Drawing.Kind == "free" ? Drawing.Pts.Take(1) : Drawing.Pts)
                {
                    var sp = View.ToScreen(q.Lat, q.Lon);
                    g.FillEllipse(Brushes.White, sp.X - r - 1.5f, sp.Y - r - 1.5f, (r + 1.5f) * 2, (r + 1.5f) * 2);
                    g.FillEllipse(b, sp.X - r, sp.Y - r, r * 2, r * 2);
                }
            g.Restore(st);
        }

        PointF[] EllipsePoints(double lat, double lon, double major, double minor, double angleDeg)
        {
            const int n = 72;
            var pts = new PointF[n];
            double a = angleDeg * Math.PI / 180, cosLat = Math.Cos(lat * Math.PI / 180);
            for (int i = 0; i < n; i++)
            {
                double t = 2 * Math.PI * i / n;
                double u = major * Math.Cos(t), v = minor * Math.Sin(t);
                // major axis along the bearing 'angle' (clockwise from north)
                double east = u * Math.Sin(a) + v * Math.Cos(a);
                double north = u * Math.Cos(a) - v * Math.Sin(a);
                pts[i] = View.ToScreen(lat + north / 111320.0, lon + east / (111320.0 * Math.Max(0.01, cosLat)));
            }
            return pts;
        }

        // ---------- ATAK-style chrome ----------

        static readonly Color Chrome = Color.FromArgb(40, 200, 70);
        static readonly Color PillBg = Color.FromArgb(175, 20, 20, 20);

        /// <summary>How many pinned tools a map this wide has room for, beside the menu button.</summary>
        int BarRoom(int width)
        {
            float size = B(46), gap = B(10), x = width - size - B(8) - size - gap;
            int n = 0;
            while (n < TopTools.Count && x > B(Low ? 126 : 80)) { n++; x -= size + gap; }
            return n;
        }

        void DrawTopBar(Graphics g)
        {
            float size = B(46), gap = B(10), y = B(8);
            float x = UW - size - B(8);
            // Menu button, far right.
            var menu = new RectangleF(x, y, size, size);
            Icons.Draw(g, "menu", RectangleF.Inflate(menu, -B(8), -B(8)), Chrome, B(3.2f));
            var shown = BarTools(UW);
            DrawMenuBadge(g, menu, shown);
            _buttons.Add((TapArea(menu, 46, 10), "menu"));
            x -= size + gap;
            // Pinned tools right to left, in reverse so the first pinned is leftmost.
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                var t = shown[i];
                var r = new RectangleF(x, y, size, size);
                bool on = t.IsActive?.Invoke() ?? false;
                bool sos = t.Glyph == "emergency";   // v0.9.32: the emergency tool is red, and fills red while an alert is out
                if (on)
                    using (var b = new SolidBrush(sos ? Color.FromArgb(AlertPhase ? 230 : 140, 200, 30, 30) : Color.FromArgb(90, 40, 200, 70)))
                    using (var path = RoundRect(r, B(8))) g.FillPath(b, path);
                Icons.Draw(g, t.Glyph, RectangleF.Inflate(r, -B(7), -B(7)), sos && !on ? Color.FromArgb(255, 80, 80) : Chrome, B(2.6f));
                DrawBadge(g, r, t.Badge?.Invoke() ?? 0);
                _buttons.Add((TapArea(r, 46, 10), "tool:" + t.Id));
                x -= size + gap;
            }
        }

        void DrawLeftControls(Graphics g)
        {
            float d = B(48), x = B(10), y = B(10);
            using (var ring = new Pen(Chrome, B(2.5f)))
            using (var halo = new Pen(Color.FromArgb(150, 0, 0, 0), B(5)))
            using (var bg = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            {
                void Circle(RectangleF r) { g.FillEllipse(bg, r); g.DrawEllipse(halo, r); g.DrawEllipse(ring, r); }
                var north = new RectangleF(x, y, d, d);
                if (!CleanDocked)   // the clear view has no north button: it does nothing
                {
                    Circle(north);
                    Icons.Draw(g, "north", RectangleF.Inflate(north, -B(9), -B(9)), Color.FromArgb(230, 40, 40), B(2));
                    _buttons.Add((TapArea(north, 48), "north"));
                }

                // In the clear view locate is there only while the map is not on you, under the zoom pill.
                var loc = new RectangleF(x, CleanDocked ? y + d * 2 + B(12) : y + d + B(12), d, d);
                if (!CleanDocked || !FollowSelf)
                {
                    if (FollowSelf) using (var on = new SolidBrush(Color.FromArgb(120, 40, 200, 70))) g.FillEllipse(on, loc);
                    Circle(loc);
                    Icons.Draw(g, "locate", RectangleF.Inflate(loc, -B(10), -B(10)), Chrome, B(2.4f));
                    _buttons.Add((TapArea(loc, 48), "self"));
                }

                // Zoom pill
                var pill = CleanDocked ? new RectangleF(x, y, d, d * 2)
                    : Low ? new RectangleF(north.Right + B(12), y, d, d * 2) : new RectangleF(x, loc.Bottom + B(12), d, d * 2);
                using (var path = RoundRect(pill, d / 2))
                {
                    g.FillPath(bg, path); g.DrawPath(halo, path); g.DrawPath(ring, path);
                }
                var zin = new RectangleF(pill.X, pill.Y, d, d);
                var zout = new RectangleF(pill.X, pill.Y + d, d, d);
                Icons.Draw(g, "plus", RectangleF.Inflate(zin, -B(12), -B(12)), Chrome, B(3.2f));
                Icons.Draw(g, "minus", RectangleF.Inflate(zout, -B(12), -B(12)), Chrome, B(3.2f));
                var tap = TapArea(pill, 48);   // split where + and - meet
                int mid = (int)Math.Round(zout.Y);
                _buttons.Add((Rectangle.FromLTRB(tap.Left, tap.Top, tap.Right, mid), "in"));
                _buttons.Add((Rectangle.FromLTRB(tap.Left, mid, tap.Right, tap.Bottom), "out"));
            }
        }

        void DrawPanPad(Graphics g)
        {
            // Below the zoom pill. For when the tablet doesn't pass mouse drags through to a hosted Windows app.
            float b = B(36), gap = B(4), x0 = B(4);
            if (!PanPadFits) return;
            float y0 = PanPadTop;
            using (var bg = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            using (var ring = new Pen(Color.FromArgb(160, 40, 200, 70), B(1.5f)))
            using (var f = new Font("Segoe UI", B(12), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(Chrome))
                foreach (var (id, t, col, row) in new[] { ("up", "▲", 1, 0), ("left", "◀", 0, 1), ("right", "▶", 2, 1), ("down", "▼", 1, 2) })
                {
                    var r = new RectangleF(x0 + col * (b + gap), y0 + row * (b + gap), b, b);
                    g.FillEllipse(bg, r); g.DrawEllipse(ring, r);
                    var sz = g.MeasureString(t, f);
                    g.DrawString(t, f, tb, r.X + (r.Width - sz.Width) / 2, r.Y + (r.Height - sz.Height) / 2);
                    _buttons.Add((TapArea(r, 36, 4), id));
                }
        }

        /// <summary>The imagery layer the view is about: the first visible one that isn't elevation.</summary>
        public IMapLayer Imagery => Layers.FirstOrDefault(l => l.Visible && !(l is ReliefLayer));

        void DrawImageryOutline(Graphics g, Viewport vp)
        {
            // An online source states no extent (its bounds are only what has loaded so far): no outline.
            if (Imagery is OnlineTileLayer) return;
            var b = Imagery?.Bounds;
            if (b == null) return;
            var a = vp.ToScreen(b[0], b[3]); var c = vp.ToScreen(b[1], b[2]);
            var r = RectangleF.FromLTRB(a.X, a.Y, c.X, c.Y);
            if (r.Width > vp.Width * 3 && r.Height > vp.Height * 3) return; // inside it: nothing to show
            // Zoomed far out the coverage can be a few pixels: keep it at least big enough to spot.
            float min = S(14);
            if (r.Width < min) r = new RectangleF(r.X + r.Width / 2 - min / 2, r.Y, min, r.Height);
            if (r.Height < min) r = new RectangleF(r.X, r.Y + r.Height / 2 - min / 2, r.Width, min);
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var halo = new Pen(Color.FromArgb(140, 0, 0, 0), S(4)))
            using (var pen = new Pen(ImageryOutlineColor, S(2)) { DashStyle = DashStyle.Dash })
            { g.DrawRectangle(halo, r.X, r.Y, r.Width, r.Height); g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); }
            if (r.Width > S(60) && r.Height > S(24))
                using (var f = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
                using (var tb = new SolidBrush(ImageryOutlineColor))
                    g.DrawString(Imagery.Name, f, tb, r.X + S(4), r.Y + S(3));
            g.Restore(st);
        }

        public static readonly Color ImageryOutlineColor = Color.FromArgb(120, 220, 255);

        /// <summary>Why the imagery isn't on screen, or null when it is (or unknown).</summary>
        public string ImageryMissing()
        {
            var img = Imagery;
            if (img == null) return null;
            if (img is TileLayerBase tl && View.Zoom < tl.MinZoom - 0.5)
                return $"Zoomed out past {img.Name} (it starts at zoom {tl.MinZoom}). Tap to zoom to the imagery.";
            var b = img is OnlineTileLayer ? null : img.Bounds;
            if (b != null)
            {
                View.FromScreen(0, 0, out double n, out double w); View.FromScreen(VW, Height, out double s, out double e);
                if (s > b[0] || n < b[1] || w > b[2] || e < b[3]) return $"{img.Name} is off screen. Tap to go to the imagery.";
            }
            return null;
        }

        /// <summary>The extent (north, south, east, west) of the terrain the online map up was made for, or null.</summary>
        public Func<double[]> OnlineExtent;

        /// <summary>Shows the imagery: its whole coverage when known, at a zoom where its tiles draw.</summary>
        public bool ZoomToImagery()
        {
            var img = Imagery;
            if (img == null) return false;
            var b = img.Bounds;
            if (img is OnlineTileLayer)
            {
                // An XML source states no extent, and b is only what has loaded so far. The terrain's extent comes
                // first; without one, you, unless you are away from everything that has loaded.
                var terrain = OnlineExtent?.Invoke();
                var me = Store?.Self?.Event;
                if (terrain != null) b = terrain;
                else if (me != null && (b == null || (me.Lat <= b[0] && me.Lat >= b[1] && me.Lon <= b[2] && me.Lon >= b[3])))
                {
                    FollowSelf = true; View.CenterLat = me.Lat; View.CenterLon = me.Lon; b = null;
                }
            }
            if (b != null) { FollowSelf = false; FitBounds(b[0], b[1], b[2], b[3]); }
            if (img is TileLayerBase tl && View.Zoom < tl.MinZoom) View.Zoom = tl.MinZoom;
            Invalidate(); ViewChanged?.Invoke();
            return true;
        }

        /// <summary>A MEDEVAC / CASEVAC request (v0.9.34): a red cross on a white rounded square, as ATAK marks one.</summary>
        void DrawMedevac(Graphics g, PointF p, int alpha)
        {
            float h = S(11);
            var r = new RectangleF(p.X - h, p.Y - h, h * 2, h * 2);
            using (var path = RoundRect(r, S(4)))
            using (var fill = new SolidBrush(Color.FromArgb(alpha, 250, 250, 250)))
            using (var pen = new Pen(Color.FromArgb(alpha, 20, 20, 20), S(1.4f)))
            { g.FillPath(fill, path); g.DrawPath(pen, path); }
            float a = h * 0.72f, b = h * 0.26f;
            using (var red = new SolidBrush(Color.FromArgb(alpha, 210, 25, 25)))
            {
                g.FillRectangle(red, p.X - b, p.Y - a, b * 2, a * 2);
                g.FillRectangle(red, p.X - a, p.Y - b, a * 2, b * 2);
            }
        }

        // ---------- emergencies (v0.9.32) ----------

        public static readonly Color AlertRed = Color.FromArgb(220, 30, 30);

        /// <summary>Flashes twice a second: the banner border and the map ring.</summary>
        static bool AlertPhase => DateTime.UtcNow.Millisecond < 500;

        /// <summary>Red banners under the top bar, newest first. Returns the height they take (0 when none).</summary>
        float DrawAlertBanners(Graphics g)
        {
            _alertRects.Clear();
            if (AlertBanners == null || AlertBanners.Count == 0) return 0;
            float y = S(62), x0 = S(8), maxW = Math.Max(S(220), VW - S(16));
            using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fx = new Font("Segoe UI", S(16), FontStyle.Bold, GraphicsUnit.Pixel))
                foreach (var b in AlertBanners)
                {
                    float dismissW = b.Dismiss != null ? S(34) : 0;
                    var sz = g.MeasureString(b.Text, f, (int)(maxW - S(52) - dismissW));
                    float w = Math.Min(maxW, sz.Width + S(52) + dismissW);
                    var r = new RectangleF((VW - w) / 2, y, w, Math.Max(S(34), sz.Height + S(12)));
                    if (r.X < x0) r.X = x0;
                    using (var path = RoundRect(r, S(6)))
                    using (var fill = new SolidBrush(b.Own ? Color.FromArgb(235, 150, 20, 20) : Color.FromArgb(235, AlertRed)))
                    using (var pen = new Pen(AlertPhase ? Color.Yellow : Color.White, S(2.5f)))
                    { g.FillPath(fill, path); g.DrawPath(pen, path); }
                    // a warning triangle with "!"
                    var tri = new[] { new PointF(r.X + S(22), r.Y + r.Height / 2 - S(10)), new PointF(r.X + S(33), r.Y + r.Height / 2 + S(9)), new PointF(r.X + S(11), r.Y + r.Height / 2 + S(9)) };
                    g.FillPolygon(Brushes.Yellow, tri);
                    using (var fb = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var fmtc = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("!", fb, Brushes.Black, new RectangleF(r.X + S(11), r.Y + r.Height / 2 - S(5), S(22), S(14)), fmtc);
                    g.DrawString(b.Text, f, Brushes.White, new RectangleF(r.X + S(42), r.Y + (r.Height - sz.Height) / 2, sz.Width + S(2), sz.Height));
                    var dr = RectangleF.Empty;
                    if (b.Dismiss != null)
                    {
                        dr = new RectangleF(r.Right - dismissW, r.Y, dismissW, r.Height);
                        using (var pen = new Pen(Color.FromArgb(160, 255, 255, 255), S(1))) g.DrawLine(pen, dr.X, r.Y + S(6), dr.X, r.Bottom - S(6));
                        using (var fmtc = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString("×", fx, Brushes.White, dr, fmtc);
                    }
                    _alertRects.Add((r, dr, b));
                    y = r.Bottom + S(4);
                }
            return y - S(62);
        }

        /// <summary>A pulsing red ring with a label where each emergency is.</summary>
        void DrawAlertMarks(Graphics g)
        {
            if (AlertMarks == null) return;
            foreach (var (lat, lon, name) in AlertMarks)
            {
                string label = NoNames ? "Emergency" : name;
                var p = View.ToScreen(lat, lon);
                float rad = AlertPhase ? S(30) : S(24);
                using (var halo = new Pen(Color.FromArgb(150, 0, 0, 0), S(6))) g.DrawEllipse(halo, p.X - rad, p.Y - rad, rad * 2, rad * 2);
                using (var pen = new Pen(AlertRed, S(3.5f))) g.DrawEllipse(pen, p.X - rad, p.Y - rad, rad * 2, rad * 2);
                using (var pen = new Pen(Color.FromArgb(160, AlertRed), S(2))) g.DrawEllipse(pen, p.X - rad - S(8), p.Y - rad - S(8), (rad + S(8)) * 2, (rad + S(8)) * 2);
                using (var f = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var sz = g.MeasureString(label, f);
                    var r = new RectangleF(p.X - sz.Width / 2 - S(5), p.Y + rad + S(10), sz.Width + S(10), sz.Height + S(2));
                    if (ScreenMode) _blocked.Add(r);
                    using (var path = RoundRect(r, S(4))) using (var b = new SolidBrush(Color.FromArgb(230, AlertRed))) g.FillPath(b, path);
                    g.DrawString(label, f, Brushes.White, r.X + S(5), r.Y + S(1));
                }
            }
        }

        void DrawImageryHint(Graphics g)
        {
            _imageryHintRect = RectangleF.Empty;
            ImageryHint = ImageryMissing();
            if (ImageryHint == null) return;
            using (var f = new Font("Segoe UI", S(13), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var sz = g.MeasureString(ImageryHint, f, (int)Math.Max(S(200), VW - S(300)));
                var r = new RectangleF((VW - sz.Width) / 2 - S(10), Height - S(110) - sz.Height, sz.Width + S(20), sz.Height + S(10));
                _imageryHintRect = r;
                using (var path = RoundRect(r, S(6))) using (var b = new SolidBrush(Color.FromArgb(225, 20, 50, 70))) using (var pen = new Pen(ImageryOutlineColor, S(1.5f)))
                { g.FillPath(b, path); g.DrawPath(pen, path); }
                g.DrawString(ImageryHint, f, Brushes.White, new RectangleF(r.X + S(10), r.Y + S(5), sz.Width + S(2), sz.Height));
            }
        }

        void DrawRangeBearing(Graphics g, Track me)
        {
            RbRange = RbBearing = double.NaN; RbLabelRect = RectangleF.Empty;
            if (!ShowRangeBearing || me == null || !(UnderCursor is GeoPoint at)) return;
            double lat0 = me.Event.Lat, lon0 = me.Event.Lon;
            RbRange = GeoMath.Distance(lat0, lon0, at.Lat, at.Lon);
            RbBearing = GeoMath.Bearing(lat0, lon0, at.Lat, at.Lon);
            RbLat = lat0; RbLon = lon0;
            var a = View.ToScreen(lat0, lon0); var b = View.ToScreen(at.Lat, at.Lon);
            var st = g.Save();
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var halo = new Pen(Color.FromArgb(170, 0, 0, 0), S(3.2f)))
            using (var line = new Pen(RbColor, S(1.4f)))
            { g.DrawLine(halo, a, b); g.DrawLine(line, a, b); }
            float rr = S(5);
            using (var br = new SolidBrush(RbColor)) g.FillEllipse(br, b.X - rr, b.Y - rr, rr * 2, rr * 2);
            if (RbLabelPlace == "cursor")
            {
                string text = RbNow;
                using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var sz = g.MeasureString(text, f);
                    // Beside the cursor, on the side away from ownship, kept on the map
                    // (right of and below the cursor the label clears the pointer arrow).
                    float x = b.X + (b.X >= a.X ? S(18) : -S(14) - sz.Width - S(12)), y = b.Y + (b.Y >= a.Y ? S(26) : -S(10) - sz.Height - S(6));
                    x = Math.Max(S(4), Math.Min(VW - sz.Width - S(16), x)); y = Math.Max(S(56), Math.Min(Height - sz.Height - S(70), y));
                    DrawRbPill(g, f, text, x, y, sz);
                }
            }
            g.Restore(st);
        }

        public static readonly Color RbColor = Color.FromArgb(230, 180, 20);

        void DrawRbPill(Graphics g, Font f, string text, float x, float y, SizeF sz)
        {
            var r = new RectangleF(x, y, sz.Width + S(12), sz.Height + S(6));
            RbLabelRect = r;
            using (var path = RoundRect(r, S(5))) using (var bg = new SolidBrush(Color.FromArgb(215, 20, 24, 30))) using (var pen = new Pen(RbColor, S(1.2f)))
            { g.FillPath(bg, path); g.DrawPath(pen, path); }
            using (var tb = new SolidBrush(RbColor)) g.DrawString(text, f, tb, r.X + S(6), r.Y + S(3));
        }

        /// <summary>ATAK-style R&amp;B text: bearing in whole degrees, true or (v0.9.22, setting Bearings=magnetic) magnetic
        /// at the start point (lat, lon), then range (metres under 1 km, else km).</summary>
        public static string RbText(double range, double bearing, double lat, double lon)
            => Bearings.Format(bearing, lat, lon) + "  " + GeoMath.FormatDistance(range);

        /// <summary>The R&amp;B readout as shown now (from own position).</summary>
        public string RbNow => RbText(RbRange, RbBearing, RbLat, RbLon);
        public double RbLat = double.NaN, RbLon = double.NaN;

        /// <summary>
        /// v0.9.31: while the layer filter hides anything, a pill under the zoom buttons says how much ("12 hidden"),
        /// so a forgotten filter can't leave a player wondering where everyone went. Tapping it opens the filter.
        /// </summary>
        void DrawFilterPill(Graphics g)
        {
            FilterPillRect = RectangleF.Empty;
            if (FilterHiddenCount <= 0) return;
            string text = FilterHiddenCount + " hidden";
            using (var f = new Font("Segoe UI", B(13), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var sz = g.MeasureString(text, f);
                // Under the zoom pill, or under the pan pad when it is drawn.
                float top = ShowPanPad && PanPadFits ? PanPadBottom + B(12) : ZoomPillBottom + B(14);
                if (Low) top = OneLine && LineWaiting ? B(58) + S(30) : B(62);   // beside the zoom pill, under the top bar
                var r = new RectangleF(B(Low ? 130 : 10), top, B(24) + sz.Width + B(12), Math.Max(B(30), sz.Height + B(10)));
                using (var path = RoundRect(r, r.Height / 2))
                using (var b = new SolidBrush(Color.FromArgb(215, 90, 60, 0)))
                using (var pen = new Pen(Color.Orange, B(1.5f))) { g.FillPath(b, path); g.DrawPath(pen, path); }
                Icons.Draw(g, "filter", new RectangleF(r.X + B(7), r.Y + (r.Height - B(16)) / 2, B(16), B(16)), Color.Orange, B(1.6f), halo: false);
                using (var tb = new SolidBrush(Color.White)) using (var fmt = new StringFormat { LineAlignment = StringAlignment.Center })
                    g.DrawString(text, f, tb, new RectangleF(r.X + B(27), r.Y, r.Width - B(27), r.Height), fmt);
                FilterPillRect = r;
                _buttons.Add((TapArea(r, 30), "filter"));
            }
        }

        /// <summary>
        /// The ground's height for something that is being drawn, NaN if not known. Never waits for the disk: a height
        /// that has to be read first is NaN now, and the map is drawn again once it is there.
        /// </summary>
        double HeightNow(double lat, double lon) => Elevation is ISlowElevation slow ? slow.SampleSoon(lat, lon, () => OnUi(Invalidate))
            : Elevation?.Sample(lat, lon) ?? double.NaN;

        /// <summary>What the box at the bottom left says: grid, and height where it is known.</summary>
        public string Readout { get; private set; } = "";

        void DrawPositionReadout(Graphics g)
        {
            // Cursor position when the mouse is over the map, else the map centre.
            var at = UnderCursor ?? new GeoPoint(View.CenterLat, View.CenterLon);
            double lat = at.Lat, lon = at.Lon;
            string text = Mgrs.FromLatLon(lat, lon);
            if (ShowGarsGrid) text += "  GARS " + GarsGrid.FromLatLon(lat, lon);
            double z = HeightNow(lat, lon);
            if (!double.IsNaN(z)) text += "  " + Units.FtMsl(z);
            Readout = text;
            using (var f = new Font("Segoe UI", S(14), FontStyle.Regular, GraphicsUnit.Pixel))
            {
                var sz = g.MeasureString(text, f);
                var r = new RectangleF(S(10), Height - S(62), sz.Width + S(14), sz.Height + S(6));
                // No room beside your own position's box (a panel is open on the phone): only that box is drawn.
                _gridPill = true;
                if (Store?.Self != null && r.Right > VW - SelfBoxWidth(g, SelfBoxLines(Store.Self)) - S(10)) { _gridPill = false; return; }
                using (var path = RoundRect(r, S(6))) using (var b = new SolidBrush(PillBg)) g.FillPath(b, path);
                g.DrawString(text, f, Brushes.White, r.X + S(7), r.Y + S(3));
                if (GotoClicked != null) _buttons.Add((Rectangle.Round(r), "goto"));   // v0.9.33: tap the grid to type one
            }
            // Range and bearing in the corner, just above the grid readout.
            if (RbLabelPlace != "cursor" && !double.IsNaN(RbRange))
                using (var f = new Font("Segoe UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    string rb = "R&B " + RbNow;
                    var sz = g.MeasureString(rb, f);
                    DrawRbPill(g, f, rb, S(10), Height - S(62) - sz.Height - S(12), sz);
                }
            DrawScaleBar(g, S(10), Height - S(14));
        }

        /// <summary>The round distance the scale bar shows, at most 140 units long.</summary>
        double ScaleLength(double mpp)
        {
            double target = S(140) * mpp;
            double pow = Math.Pow(10, Math.Floor(Math.Log10(target)));
            return new[] { 1, 2, 5, 10 }.Select(k => k * pow).Last(v => v <= target);
        }

        /// <summary>What the scale bar says (for the release check).</summary>
        public string ScaleText { get; private set; }

        void DrawScaleBar(Graphics g, float x, float y)
        {
            double mpp = View.MetersPerPixel;
            double nice = ScaleLength(mpp);
            float len = (float)(nice / mpp);
            using (var halo = new Pen(Color.FromArgb(160, 0, 0, 0), S(4)))
            using (var pen = new Pen(Color.White, S(1.6f)))
            {
                foreach (var pn in new[] { halo, pen })
                {
                    g.DrawLine(pn, x, y, x + len, y);
                    g.DrawLine(pn, x, y - S(8), x, y); g.DrawLine(pn, x + len, y - S(8), x + len, y);
                }
            }
            string label = ScaleText = nice < 1000 ? $"{nice:0} m" : $"{nice / 1000:0} km";   // a round number: no decimals
            using (var f = new Font("Segoe UI", S(12), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var sz = g.MeasureString(label, f);
                var r = new RectangleF(x + len / 2 - sz.Width / 2 - S(5), y - sz.Height / 2 - S(1), sz.Width + S(10), sz.Height + S(2));
                using (var path = RoundRect(r, r.Height / 2)) using (var b = new SolidBrush(Color.FromArgb(220, 15, 15, 15))) g.FillPath(b, path);
                g.DrawString(label, f, Brushes.White, r.X + S(5), r.Y + S(1));
            }
        }

        /// <summary>The bottom-right own-position box's lines (for the release check).</summary>
        public List<string> SelfBoxText(Track me) => SelfBoxLines(me).Select(l => l.text).ToList();

        void DrawSelfBox(Graphics g, Track me)
        {
            ManualRect = RectangleF.Empty;
            var lines = me != null ? SelfBoxLines(me) : new List<(string text, Color color)> { NoGps };
            var box = DrawSelfBoxLines(g, lines);
            if (ManualClicked != null && !Store.GpsLive) DrawManualButton(g, box);
        }

        static readonly (string text, Color color) NoGps = ("NO GPS", Color.FromArgb(255, 70, 70));

        /// <summary>Without GPS: a button on top of the own-position box to enter the position by hand.</summary>
        void DrawManualButton(Graphics g, RectangleF box)
        {
            bool on = Store.ManualActive;
            using (var f = new Font("Segoe UI", B(13), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                string text = on ? "Move or cancel" : "Set my position";
                var sz = g.MeasureString(text, f);
                float w = sz.Width + B(22), h = Math.Max(B(32), sz.Height + B(10));
                var r = new RectangleF(box.Right - w, box.Y - h - S(5), w, h);
                using (var path = RoundRect(r, B(6)))
                using (var b = new SolidBrush(Color.FromArgb(225, 12, 24, 30)))
                using (var pen = new Pen(on ? Color.Orange : Chrome, B(1.5f))) { g.FillPath(b, path); g.DrawPath(pen, path); }
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(text, f, Brushes.White, r, fmt);
                ManualRect = r;
                _buttons.Add((TapArea(r, 32), "manualpos"));
            }
        }

        /// <summary>The grid pill at the bottom left is drawn.</summary>
        bool _gridPill;

        List<(string text, Color color)> SelfBoxLines(Track me)
        {
            var e = me.Event;
            var lines = new List<(string text, Color color)>
            {
                ("Callsign: " + (NoNames ? "(left out)" : e.DisplayName), Color.FromArgb(80, 220, 255)),
                (Mgrs.FromLatLon(e.Lat, e.Lon), Color.FromArgb(80, 220, 255)),
            };
            string alt = double.IsNaN(e.Hae) ? "---- ft MSL" : Units.FtMsl(Geoid.MslFromHae(e.Hae, e.Lat, e.Lon));
            // v0.9.18: no ground elevation here; it stays on the details page.
            lines.Add((alt, Color.FromArgb(80, 220, 255)));
            string spd = double.IsNaN(e.Speed) ? "--- km/h" : $"{e.Speed * 3.6:0} km/h";
            string crs = Bearings.Format(e.Course, e.Lat, e.Lon);
            lines.Add(($"{crs}   {spd}", Color.FromArgb(80, 220, 255)));
            bool stale = (DateTime.UtcNow - me.ReceivedUtc).TotalSeconds > 10;
            if (Store != null && Store.ManualActive && e.Uid == Store.SelfUid) { lines.RemoveAt(3); lines.Insert(0, ("MANUAL POSITION", Color.Orange)); }   // it has no course or speed
            else if (stale) lines.Insert(0, NoGps);
            // Docked there is little room: no callsign, and no grid while the pill at the left shows yours.
            if (_smallButtons && !ScreenMode)
                lines.RemoveAll(l => l.text.StartsWith("Callsign: ", StringComparison.Ordinal) || FollowSelf && _gridPill && l.text == Mgrs.FromLatLon(e.Lat, e.Lon));
            return lines;
        }

        float SelfBoxWidth(Graphics g, List<(string text, Color color)> lines)
        {
            using (var f = new Font("Segoe UI", S(12), FontStyle.Regular, GraphicsUnit.Pixel)) return lines.Max(l => g.MeasureString(l.text, f).Width) + S(14);
        }

        RectangleF _selfBoxRect;

        RectangleF DrawSelfBoxLines(Graphics g, List<(string text, Color color)> lines)
        {
            using (var f = new Font("Segoe UI", S(12), FontStyle.Regular, GraphicsUnit.Pixel))
            {
                float lh = f.GetHeight(g);
                float w = SelfBoxWidth(g, lines);
                float h = lh * lines.Count + S(8);
                var r = new RectangleF(VW - w - S(10), Height - h - S(10), w, h);
                _selfBoxRect = r;
                using (var b = new SolidBrush(Color.FromArgb(185, 10, 10, 10))) g.FillRectangle(b, r);
                float y = r.Y + S(4);
                foreach (var (text, color) in lines)
                {
                    using (var tb = new SolidBrush(color)) g.DrawString(text, f, tb, r.X + S(7), y);
                    y += lh;
                }
                return r;
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var path = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>Text lines describing a track, for the details panel.</summary>
        public List<string> DetailLines(Track t, CotEvent self)
        {
            var e = t.Event;
            var lines = new List<string> { Describe(e.Type), Mgrs.FromLatLon(e.Lat, e.Lon), $"{e.Lat:0.00000}, {e.Lon:0.00000}" };
            if (!double.IsNaN(e.Hae)) lines.Add("Altitude " + Units.FtMsl(Geoid.MslFromHae(e.Hae, e.Lat, e.Lon)));
            double ground = HeightNow(e.Lat, e.Lon);
            if (!double.IsNaN(ground)) lines.Add("Ground " + Units.FtMsl(ground));
            if (!double.IsNaN(e.Course)) lines.Add("Course " + Bearings.Format(e.Course, e.Lat, e.Lon) + (double.IsNaN(e.Speed) ? "" : $"   {e.Speed * 3.6:0} km/h"));
            if (self != null && self.Uid != e.Uid)
                lines.Add($"From me: {GeoMath.FormatDistance(GeoMath.Distance(self.Lat, self.Lon, e.Lat, e.Lon))} @ {Bearings.Format(GeoMath.Bearing(self.Lat, self.Lon, e.Lat, e.Lon), self.Lat, self.Lon)}");
            if (e.IsDcsAircraft) lines.Insert(1, "DCS World aircraft" + (e.DcsAirframe == null ? "" : ": " + e.DcsAirframe));
            if (e.IsMeasure) lines.InsertRange(1, MeasureDetail(e));
            if (e.IsSpi)
            {
                lines[0] = ((e.Callsign ?? "").EndsWith(CotWriter.PointerNameSuffix, StringComparison.Ordinal) ? "Digital pointer" : "SPI (laser spot)") + "  [" + e.Type + "]";
                var p = e.ParentUid == null ? null : Store?.Snapshot().FirstOrDefault(x => x.Event.Uid == e.ParentUid)?.Event;
                if (p != null)
                    lines.Add($"Lased by {p.DisplayName}: {GeoMath.FormatDistance(GeoMath.Distance(p.Lat, p.Lon, e.Lat, e.Lon))} @ {Bearings.Format(GeoMath.Bearing(p.Lat, p.Lon, e.Lat, e.Lon), p.Lat, p.Lon)}");
            }
            if (!string.IsNullOrEmpty(e.GroupName)) lines.Add($"Team: {e.GroupName} {e.GroupRole}".Trim());
            if (e.Sidc != null) lines.Add("2525C: " + e.Sidc);
            foreach (var code in new[] { "T", "T1", "M", "H", "W", "AM" })
                if (!string.IsNullOrEmpty(e.Mod(code))) lines.Add($"{ModName(code)}: {e.Mod(code)}" + (code == "AM" ? " m" : ""));
            if (!string.IsNullOrEmpty(e.Remarks)) lines.Add("Remarks: " + e.Remarks);
            lines.Add($"UID: {e.Uid}");
            lines.Add($"Updated {(DateTime.UtcNow - t.ReceivedUtc).TotalSeconds:0} s ago");
            return lines;
        }

        static string ModName(string code)
        {
            switch (code)
            {
                case "T": return "Designation";
                case "T1": return "Designation 2";
                case "M": return "Higher formation";
                case "H": return "Additional info";
                case "W": return "DTG";
                case "AM": return "Radius";
                default: return code;
            }
        }

        public static string Describe(string type)
        {
            if (type.StartsWith("a-", StringComparison.Ordinal))
            {
                var p = type.Split('-');
                string aff = p.Length > 1 ? (p[1] == "f" ? "Friendly" : p[1] == "h" ? "Hostile" : p[1] == "n" ? "Neutral" : p[1] == "u" ? "Unknown" : p[1] == "s" ? "Suspect" : p[1]) : "";
                string fn = p.Length > 3 ? string.Join("-", p.Skip(3)) : "";
                string what = fn.StartsWith("U-C-I", StringComparison.Ordinal) ? "infantry" : fn.StartsWith("E-V-A-T", StringComparison.Ordinal) ? "tank" : fn.StartsWith("E-V-A-A", StringComparison.Ordinal) ? "APC / IFV"
                    : fn.StartsWith("E-V-A", StringComparison.Ordinal) ? "armoured vehicle" : fn.StartsWith("E-V-U", StringComparison.Ordinal) ? "utility vehicle" : fn.StartsWith("E-V", StringComparison.Ordinal) ? "vehicle"
                    : fn.StartsWith("E-W-H", StringComparison.Ordinal) ? "artillery" : fn.StartsWith("E-W", StringComparison.Ordinal) ? "weapon" : fn.StartsWith("M-H", StringComparison.Ordinal) ? "helicopter"
                    : fn.StartsWith("M-F", StringComparison.Ordinal) ? "fixed wing" : p.Length > 2 && p[2] == "S" ? "surface vessel" : p.Length > 2 && p[2] == "A" ? "air" : "ground";
                if (fn.EndsWith("-Q", StringComparison.Ordinal)) what = "UAV (" + what + ")";
                return $"{aff} {what}  [{type}]";
            }
            if (type == CotEvent.RouteType) return $"Route  [{type}]";
            if (type.StartsWith("b-m-p", StringComparison.Ordinal)) return $"Marker  [{type}]";
            if (type.StartsWith("b-r-f-h-c", StringComparison.Ordinal)) return $"MEDEVAC request  [{type}]";
            if (type == CotEvent.TelestrationType) return $"Telestration  [{type}]";
            if (type.StartsWith("u-d", StringComparison.Ordinal)) return $"Drawing  [{type}]";
            if (type == CotEvent.RbLineType) return $"Range and bearing line  [{type}]";
            if (type == CotEvent.RangeCircleType) return $"Range rings  [{type}]";
            if (type == CotEvent.BullseyeType) return $"Bullseye  [{type}]";
            return type;
        }
    }

    /// <summary>One emergency banner (MapView.AlertBanners).</summary>
    public class AlertBanner
    {
        public string Text;
        /// <summary>For a screen inside the game, which has two lines for it: what and who, and where the alert is.
        /// Null and NaN: the screen shows Text.</summary>
        public string Title;
        public double Lat = double.NaN, Lon = double.NaN;
        /// <summary>Our own alert (darker red, no ×).</summary>
        public bool Own;
        /// <summary>Alerts beyond the banners that this one stands for too.</summary>
        public int More;
        public Action Click;
        /// <summary>The × at the right end: takes the banner down here. Null: no ✕.</summary>
        public Action Dismiss;
    }
}
