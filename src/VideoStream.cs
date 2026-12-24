using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ArmaTakMap
{
    /// <summary>
    /// v0.9.40: one video stream being watched. ffmpeg runs hidden as a separate program, receives and decodes the
    /// stream, and writes each picture to a pipe as a BMP; this keeps the newest one for the map to draw. The stream
    /// is opened again by itself when it stops or was not there yet, until the window is closed.
    /// </summary>
    public sealed class VideoStream : IDisposable
    {
        /// <summary>No first picture, or no next one, for this long: start ffmpeg again.</summary>
        public static double FirstFrameSeconds = 20, StallSeconds = 10;

        readonly VideoFeed _feed;
        readonly string _decoder;
        readonly object _frameLock = new object(), _procLock = new object();
        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        Bitmap _front, _back;     // _front is what the map draws; _back is only touched by the reading thread
        Process _proc;
        System.Threading.Timer _watch;
        long _waitingSince;       // UTC ticks of the last picture, or of the start of this try
        bool _gotFrame;
        volatile bool _live;
        volatile string _status = "Connecting…";
        int _frames;

        /// <summary>A new picture is ready (raised on the reading thread).</summary>
        public event Action FrameReady;
        /// <summary>Status or Live changed (raised on a background thread).</summary>
        public event Action StatusChanged;

        /// <summary>Pictures are arriving.</summary>
        public bool Live => _live;
        /// <summary>What to tell the user while there is no live picture.</summary>
        public string Status => _status;
        public int Frames => Volatile.Read(ref _frames);
        /// <summary>The ffmpeg running now, or 0 (release checks).</summary>
        public int ProcessId { get { lock (_procLock) return _proc?.Id ?? 0; } }

        public VideoStream(VideoFeed feed, string decoder) { _feed = feed; _decoder = decoder; }

        public void Start()
        {
            _watch = new System.Threading.Timer(_ => Watch(), null, 1000, 1000);
            new Thread(Run) { IsBackground = true, Name = "Video" }.Start();
        }

        /// <summary>Size of the newest picture; empty before the first.</summary>
        public Size FrameSize { get { lock (_frameLock) return _front?.Size ?? Size.Empty; } }

        /// <summary>Draws the newest picture. False when there is none yet.</summary>
        public bool Draw(Graphics g, RectangleF to)
        {
            lock (_frameLock)
            {
                if (_front == null) return false;
                var im = g.InterpolationMode; var po = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half;   // not SourceCopy: under Mono that wipes what is outside the picture
                g.DrawImage(_front, to);
                g.InterpolationMode = im; g.PixelOffsetMode = po;
                return true;
            }
        }

        void Set(bool live, string status)
        {
            if (_live == live && _status == status) return;
            _live = live; _status = status;
            StatusChanged?.Invoke();
        }

        void Run()
        {
            int failures = 0;
            string logged = null;
            while (!_stop.WaitOne(0))
            {
                string error;
                try { error = Once(); }
                catch (Exception ex) { error = "The video could not start: " + ex.Message; }
                if (_stop.WaitOne(0)) break;
                failures = _gotFrame || error == VideoFeed.NobodySending ? 0 : failures + 1; // nobody sending: keep looking every 2 s, it can start any moment
                int wait = Math.Min(15, 2 << Math.Min(failures, 3));
                Set(false, error + " Trying again…");
                if (error != logged) { logged = error; AppLog.Info("Video " + AppLog.Name(_feed.Url) + ": " + error); }
                if (_stop.WaitOne(wait * 1000)) break;
            }
        }

        /// <summary>Runs ffmpeg until it ends or is stopped. Returns why, for the user.</summary>
        string Once()
        {
            var tail = new System.Collections.Generic.Queue<string>();
            var p = new Process
            {
                StartInfo = new ProcessStartInfo(_decoder, VideoFeed.DecoderArgs(_feed))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                },
            };
            p.ErrorDataReceived += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                lock (tail) { tail.Enqueue(e.Data); while (tail.Count > 20) tail.Dequeue(); }
            };
            _gotFrame = false;
            Interlocked.Exchange(ref _waitingSince, DateTime.UtcNow.Ticks);
            lock (_procLock)
            {
                if (_stop.WaitOne(0)) { p.Dispose(); return ""; }
                p.Start();
                _proc = p;
            }
            ChildProcesses.Add(p);
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }   // the game comes first
            p.BeginErrorReadLine();
            string bad = null;
            try
            {
                using (var pipe = p.StandardOutput.BaseStream)
                    while (ReadFrame(pipe))
                    {
                        _gotFrame = true;
                        Interlocked.Exchange(ref _waitingSince, DateTime.UtcNow.Ticks);
                        Interlocked.Increment(ref _frames);
                        Set(true, "");
                        FrameReady?.Invoke();
                    }
            }
            catch (InvalidDataException ex) { bad = ex.Message; }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                lock (_procLock) _proc = null;
                try { if (!p.HasExited) p.Kill(); } catch { }
                try { p.WaitForExit(2000); } catch { }
                p.Dispose();
            }
            string text;
            lock (tail) text = string.Join("\n", tail);
            return bad ?? VideoFeed.Explain(text, _feed, _gotFrame);
        }

        /// <summary>A stream that went quiet doesn't always end: stop ffmpeg so it is opened again.</summary>
        void Watch()
        {
            double quiet = (DateTime.UtcNow.Ticks - Interlocked.Read(ref _waitingSince)) / (double)TimeSpan.TicksPerSecond;
            if (quiet > (_gotFrame ? StallSeconds : FirstFrameSeconds)) KillProcess();
            else if (_live && quiet > 3) Set(false, "No picture for a few seconds…");
        }

        void KillProcess() { lock (_procLock) try { if (_proc != null && !_proc.HasExited) _proc.Kill(); } catch { } }

        // ---------- reading BMPs ----------

        readonly byte[] _head = new byte[54];
        byte[] _pixels = new byte[0];

        static bool Fill(Stream s, byte[] to, int count)
        {
            for (int at = 0; at < count;)
            {
                int n = s.Read(to, at, count - at);
                if (n <= 0) return false;
                at += n;
            }
            return true;
        }

        /// <summary>One 32-bit BMP from the pipe into the back picture, then swaps it to the front. False at the end.</summary>
        bool ReadFrame(Stream s)
        {
            if (!Fill(s, _head, 54)) return false;
            int offset = BitConverter.ToInt32(_head, 10), w = BitConverter.ToInt32(_head, 18), h = BitConverter.ToInt32(_head, 22);
            bool bottomUp = h > 0; if (h < 0 && h > int.MinValue) h = -h;
            if (_head[0] != 'B' || _head[1] != 'M' || BitConverter.ToInt16(_head, 28) != 32 || offset < 54 || offset > 1024
                || w < 2 || h < 2 || w > VideoFeed.MaxWidth || h > VideoFeed.MaxHeight)
                throw new InvalidDataException("The video decoder sent something that isn't a picture.");
            int stride = w * 4, size = stride * h, extra = offset - 54;
            if (_pixels.Length < Math.Max(size, 1024)) _pixels = new byte[Math.Max(size, 1024)];
            if (extra > 0 && !Fill(s, _pixels, extra)) return false;
            if (!Fill(s, _pixels, size)) return false;
            if (_back == null || _back.Width != w || _back.Height != h) { _back?.Dispose(); _back = new Bitmap(w, h, PixelFormat.Format32bppRgb); }
            var d = _back.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            for (int y = 0; y < h; y++)
                Marshal.Copy(_pixels, (bottomUp ? h - 1 - y : y) * stride, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), stride);
            _back.UnlockBits(d);
            lock (_frameLock)
            {
                if (_stop.WaitOne(0)) return false;
                var t = _front; _front = _back; _back = t;
            }
            return true;
        }

        public void Dispose()
        {
            _stop.Set();
            _watch?.Dispose();
            KillProcess();
            lock (_frameLock) { _front?.Dispose(); _front = null; }
        }
    }

    /// <summary>Programs that must not outlive TABTAK, however it ends (a Windows job object; does nothing elsewhere).</summary>
    static class ChildProcesses
    {
        static IntPtr _job;

        public static void Add(Process p)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try
            {
                lock (typeof(ChildProcesses))
                {
                    if (_job == IntPtr.Zero)
                    {
                        _job = CreateJobObject(IntPtr.Zero, null);
                        var info = new ExtendedLimits();
                        info.Basic.LimitFlags = 0x2000;   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                        SetInformationJobObject(_job, 9, ref info, (uint)Marshal.SizeOf(typeof(ExtendedLimits)));
                    }
                    AssignProcessToJobObject(_job, p.Handle);
                }
            }
            catch (Exception ex) { AppLog.Add("Video: job object: " + ex.Message); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public BasicLimits Basic;
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, uint length);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
