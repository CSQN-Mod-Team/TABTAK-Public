using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ArmaTakMap
{
    /// <summary>The memory TABTAK shares with the game's DLL (GameScreen).</summary>
    public interface IScreenMemory : IDisposable
    {
        uint Read(int offset);
        void Write(int offset, uint value);
        /// <summary>GetTickCount: the clock both sides stamp.</summary>
        uint Ticks { get; }
        /// <summary>Copies part of a picture in.</summary>
        void Copy(IntPtr from, int offset, int bytes);
    }

    /// <summary>The Windows named mapping the game opens too.</summary>
    public unsafe class MappedScreenMemory : IScreenMemory
    {
        readonly MemoryMappedFile _file;
        readonly MemoryMappedViewAccessor _view;
        byte* _base;

        public MappedScreenMemory()
        {
            _file = MemoryMappedFile.CreateOrOpen(GameScreen.MappingName, GameScreen.Size);
            _view = _file.CreateViewAccessor(0, GameScreen.Size);
            _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _base);
            _base += _view.PointerOffset;
        }

        public uint Read(int offset) => Volatile.Read(ref *(uint*)(_base + offset));
        public void Write(int offset, uint value) => Volatile.Write(ref *(uint*)(_base + offset), value);
        public uint Ticks => unchecked((uint)Environment.TickCount);
        public void Copy(IntPtr from, int offset, int bytes) => Buffer.MemoryCopy((void*)from, _base + offset, bytes, bytes);

        public void Dispose()
        {
            if (_base != null) { _view.SafeMemoryMappedViewHandle.ReleasePointer(); _base = null; }
            _view.Dispose(); _file.Dispose();
        }
    }

    /// <summary>The same in an array, for the release check (no named mappings under Mono on Linux).</summary>
    public class ArrayScreenMemory : IScreenMemory
    {
        public readonly byte[] Data = new byte[GameScreen.Size];
        public uint Now = 100000;
        public bool Disposed;
        public uint Read(int offset) => BitConverter.ToUInt32(Data, offset);
        public void Write(int offset, uint value) => Array.Copy(BitConverter.GetBytes(value), 0, Data, offset, 4);
        public uint Ticks => Now;
        public void Copy(IntPtr from, int offset, int bytes) => System.Runtime.InteropServices.Marshal.Copy(from, Data, offset, bytes);
        public void Dispose() => Disposed = true;
    }

    /// <summary>
    /// The map on tablet screens inside Arma: a second map, never on the desktop, drawn off screen while the game asks
    /// for it and handed to the game's DLL through shared memory; presses and zooms come back the same way. It shares
    /// the contacts, maps, elevation and layer filter with the window's map, and has its own place, zoom and selection.
    /// Everything in the other side's part of the memory is clamped. Runs on the window's thread.
    /// </summary>
    public class GameScreen : IDisposable
    {
        public const string MappingName = "Local\\TABTAK.Screen.v1";
        public const int HeaderSize = 4096, SlotSize = 4194304, Size = HeaderSize + 2 * SlotSize;
        public const uint Magic = 0x43535454;   // the bytes TTSC
        // Written by TABTAK.
        public const int MagicAt = 0, VersionAt = 4, HeaderAt = 8, SlotAt = 12, FrontAt = 24, FrameAt = 28, PidAt = 32, TickAt = 36, SizesAt = 40, ReadAt = 164;
        // Written by the game.
        public const int LookTickAt = 128, WidthAt = 132, HeightAt = 136, LightAt = 140, LookAt = 144, LookXAt = 148, LookYAt = 152, ViewAt = 156, WriteAt = 160, RingAt = 192;
        public const int RingEntries = 32, MinPixels = 256, MaxPixels = 1024, DefaultWidth = 1024, DefaultHeight = 827;

        readonly MapView _main;
        readonly IScreenMemory _memory;
        readonly System.Windows.Forms.Timer _timer;
        Bitmap _picture;
        uint _read, _front, _frame, _drawnAt, _seenLight;
        bool _drawn, _changed, _failed, _closed;
        Point? _gaze;
        string _world;
        int _view;           // which view is shown: 0 the map, else the jumpmaster's (JumpState)
        string _jumpSignature;
        // The map as it was before the jumpmaster view, to go back to.
        double _mapLat, _mapLon, _mapZoom;
        bool _mapFollows;

        /// <summary>The screen's own map; null until the game first asks for a picture.</summary>
        public MapView View { get; private set; }
        /// <summary>How long the last picture took to draw and hand over, ms.</summary>
        public double LastDrawMs { get; private set; }
        /// <summary>What the jumpmaster view says in a state (JumpState); without it the game always gets the map.</summary>
        public Func<int, JumpView> JumpOf { get; set; }

        /// <param name="timed">False in the release check, which calls Step itself.</param>
        public GameScreen(MapView main, IScreenMemory memory, bool timed = true)
        {
            _main = main; _memory = memory;
            _memory.Write(MagicAt, 0);
            _memory.Write(VersionAt, 1);
            _memory.Write(HeaderAt, HeaderSize);
            _memory.Write(SlotAt, SlotSize);
            _memory.Write(FrontAt, 0);
            _memory.Write(FrameAt, 0);
            using (var me = Process.GetCurrentProcess()) _memory.Write(PidAt, (uint)me.Id);
            _memory.Write(TickAt, _memory.Ticks);
            _read = _memory.Read(WriteAt);   // presses from before are not repeated
            _memory.Write(ReadAt, _read);
            Thread.MemoryBarrier();
            _memory.Write(MagicAt, Magic);   // last: the game takes the rest as ready
            if (!timed) return;
            _timer = new System.Windows.Forms.Timer { Interval = 200 };
            _timer.Tick += (s, e) => Step();
            _timer.Start();
        }

        /// <summary>One look at the memory, and a new picture when one is due. Never throws.</summary>
        public void Step()
        {
            if (_closed) return;
            try { Look(); }
            catch (Exception ex)
            {
                if (!_failed) AppLog.Warn("Screens inside Arma: " + ex);
                _failed = true;
            }
        }

        void Look()
        {
            uint looked = _memory.Read(LookTickAt);   // read first: the clock read after it is never behind
            uint now = _memory.Ticks;
            _memory.Write(TickAt, now);
            bool wanted = looked != 0 && unchecked(now - looked) <= 2000;
            if (_timer != null && _timer.Interval != (wanted ? 50 : 200)) _timer.Interval = wanted ? 50 : 200;
            if (!wanted)
            {
                _read = _memory.Read(WriteAt); _memory.Write(ReadAt, _read);
                _drawn = false;
                return;
            }

            if (View == null) View = NewView();
            Follow();
            Jumpmaster();
            int w = Pixels(_memory.Read(WidthAt), DefaultWidth), h = Pixels(_memory.Read(HeightAt), DefaultHeight);
            uint light = Math.Min(2u, _memory.Read(LightAt));
            Point? gaze = null;
            if (View.Jump == null && _memory.Read(LookAt) == 1) gaze = At(_memory.Read(LookXAt), _memory.Read(LookYAt), w, h);
            if (gaze != _gaze || light != _seenLight || _picture == null || _picture.Width != w || _picture.Height != h) _changed = true;
            _gaze = gaze; _seenLight = light;
            View.GameLight = (int)light; View.Gaze = gaze;
            Input();

            // At most 10 pictures a second when something happened, else 4.
            if (_drawn && unchecked(now - _drawnAt) < (_changed ? 100u : 250u)) return;
            Draw(w, h);
            _drawnAt = now; _drawn = true; _changed = false;
        }

        static int Pixels(uint wanted, int usual) => wanted == 0 ? usual : (int)Math.Max(MinPixels, Math.Min(MaxPixels, wanted));

        /// <summary>A place given as 0..65535 from the left and top, in picture pixels.</summary>
        static Point At(long x, long y, int w, int h)
            => new Point((int)(Math.Max(0, Math.Min(65535, x)) * (w - 1) / 65535), (int)(Math.Max(0, Math.Min(65535, y)) * (h - 1) / 65535));

        void Input()
        {
            uint write = _memory.Read(WriteAt);
            if (write == _read) return;
            if (unchecked(write - _read) > RingEntries) _read = unchecked(write - RingEntries);
            // Presses are aimed at the picture on the screen; before the first one there is nothing to aim at.
            while (_read != write)
            {
                int at = RingAt + (int)(_read % RingEntries) * 16;
                int kind = (int)_memory.Read(at), a = (int)_memory.Read(at + 4), b = (int)_memory.Read(at + 8);
                if (_picture != null && View.Jump == null)   // the jumpmaster view has nothing to press
                {
                    if (kind == 1) View.ScreenPress(At(a, b, _picture.Width, _picture.Height));
                    else if (kind == 2) View.ZoomBy(Math.Max(-8, Math.Min(8, a)) * 0.5);
                }
                _read = unchecked(_read + 1);
                _changed = true;
            }
            _memory.Write(ReadAt, _read);
        }

        /// <summary>Puts the jumpmaster view up or takes it down, as the game says, and fills it.</summary>
        void Jumpmaster()
        {
            uint asked = _memory.Read(ViewAt);
            int view = JumpOf == null || asked > JumpState.Canopy ? JumpState.Map : (int)asked;
            var v = View;
            if (view != JumpState.Map)
            {
                if (_view == JumpState.Map)
                {
                    _mapLat = v.View.CenterLat; _mapLon = v.View.CenterLon; _mapZoom = v.View.Zoom; _mapFollows = v.FollowSelf;
                }
                var jump = JumpOf(view);
                string signature = jump.Signature;
                if (view != _view || signature != _jumpSignature) _changed = true;
                _jumpSignature = signature;
                v.Jump = jump; v.Halo = jump.Halo;
            }
            else
            {
                if (_view != JumpState.Map)
                {
                    v.Jump = null; _jumpSignature = null;
                    v.View.CenterLat = _mapLat; v.View.CenterLon = _mapLon; v.View.Zoom = _mapZoom; v.FollowSelf = _mapFollows;
                    _changed = true;
                }
                // The window's jump is on the screen too.
                if (v.Halo?.Signature != _main.Halo?.Signature) _changed = true;
                v.Halo = _main.Halo;
            }
            _view = view;
        }

        MapView NewView()
        {
            var v = new MapView { ScreenMode = true, Store = _main.Store, ShowPanPad = false, SmoothZoom = false, PointerMode = "off" };
            v.View.CenterLat = _main.View.CenterLat; v.View.CenterLon = _main.View.CenterLon; v.View.Zoom = _main.View.Zoom;
            v.FollowSelf = true;
            _world = _main.Store?.World;
            return v;
        }

        /// <summary>What is on the window's map is on the screen too: maps, elevation, grids, overlays.</summary>
        void Follow()
        {
            var v = View;
            if (!v.Layers.SequenceEqual(_main.Layers)) { v.Layers.Clear(); v.Layers.AddRange(_main.Layers); _changed = true; }
            v.Elevation = _main.Elevation;
            v.ShowLabels = _main.ShowLabels; v.ShowTrails = _main.ShowTrails;
            v.ShowWorld = _main.ShowWorld; v.ShowImageryOutline = _main.ShowImageryOutline;
            v.ShowMgrsGrid = _main.ShowMgrsGrid; v.ShowGarsGrid = _main.ShowGarsGrid; v.GridColor = _main.GridColor;
            v.GotoMark = _main.GotoMark;
            v.PluginOverlay = _main.PluginOverlay; v.SignalLinks = _main.SignalLinks;
            v.AlertBanners = _main.AlertBanners; v.AlertMarks = _main.AlertMarks;
            v.SymbolScale = _main.SymbolScale; v.ArmaIconSize = _main.ArmaIconSize;
            if (!v.Nav.SequenceEqual(_main.Nav)) { v.Nav.Clear(); v.Nav.AddRange(_main.Nav); }
            // Another terrain: the screen's place was on the old one.
            if (_main.Store?.World != _world) { _world = _main.Store?.World; v.FollowSelf = _mapFollows = true; }
        }

        void Draw(int w, int h)
        {
            var took = Stopwatch.StartNew();
            if (_picture == null || _picture.Width != w || _picture.Height != h)
            {
                _picture?.Dispose(); _picture = null;
                _picture = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            }
            View.DrawScreen(_picture);
            int back = 1 - (int)_front, slot = HeaderSize + back * SlotSize;
            var data = _picture.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { for (int y = 0; y < h; y++) _memory.Copy(data.Scan0 + y * data.Stride, slot + y * w * 4, w * 4); }
            finally { _picture.UnlockBits(data); }
            _memory.Write(SizesAt + back * 8, (uint)w);
            _memory.Write(SizesAt + back * 8 + 4, (uint)h);
            Thread.MemoryBarrier();
            _front = (uint)back;
            _memory.Write(FrontAt, _front);
            Thread.MemoryBarrier();
            _memory.Write(FrameAt, unchecked(++_frame));
            LastDrawMs = took.Elapsed.TotalMilliseconds;
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            _timer?.Dispose();
            try { _memory.Write(MagicAt, 0); _memory.Dispose(); } catch (Exception ex) { AppLog.Warn("Screens inside Arma: " + ex.Message); }
            View?.Dispose();
            _picture?.Dispose();
        }
    }

    public partial class MainForm
    {
        /// <summary>The release check swaps this for an array.</summary>
        public static Func<IScreenMemory> ScreenMemory = () => new MappedScreenMemory();
        GameScreen _gameScreen;

        /// <summary>Starts or stops the screens inside Arma, as the setting says.</summary>
        void ApplyGameScreen()
        {
            if (!_settings.GameScreen) { _gameScreen?.Dispose(); _gameScreen = null; return; }
            if (_gameScreen != null) return;
            IScreenMemory memory = null;
            try { memory = ScreenMemory(); _gameScreen = new GameScreen(_map, memory) { JumpOf = JumpNow }; }
            catch (Exception ex) { memory?.Dispose(); AppLog.Warn("Screens inside Arma could not start: " + ex.Message); }
        }
    }
}
