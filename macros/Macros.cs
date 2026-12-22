using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// The optional macro add-on, built as A9Macros.dll and downloaded from the App tab.
// The app only uses MacroHost: its constructor, CreatePage and Dispose.
namespace A9Tray
{
    public enum StepKind { Key, Button, Wheel, Move }

    public struct Step
    {
        public const int NoPos = int.MinValue; // click wherever the pointer is
        public int Delay;      // ms since the previous step
        public StepKind Kind;
        public int Code;       // virtual key, mouse button 1-5, or wheel amount
        public int Scan;       // keys: scan code, plus 256 for extended keys. wheel: 1 = sideways
        public bool Down;
        public int X, Y;

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3} {4} {5} {6}", Delay, (int)Kind, Code, Scan, Down ? 1 : 0, X, Y);
        }

        public static bool TryParse(string line, out Step s)
        {
            s = new Step();
            var p = line.Split(' ');
            var n = new int[7];
            if (p.Length != 7) return false;
            for (int i = 0; i < 7; i++) if (!int.TryParse(p[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])) return false;
            if (n[0] < 0 || n[1] < 0 || n[1] > 3) return false;
            if (n[1] == (int)StepKind.Button && (n[2] < 1 || n[2] > 5) || n[1] == (int)StepKind.Key && (n[2] < 1 || n[2] > 254)) return false;
            s = new Step { Delay = n[0], Kind = (StepKind)n[1], Code = n[2], Scan = n[3], Down = n[4] == 1, X = n[5], Y = n[6] };
            return true;
        }
    }

    public sealed class Macro
    {
        public string Name = "";
        public Keys Hotkey;
        public int Repeat = 1; // 0 = until stopped
        public List<Step> Steps = new List<Step>();

        public string Summary()
        {
            long ms = 0;
            foreach (var s in Steps) ms += s.Delay;
            string t = ms < 60000 ? (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s" : ms / 60000 + " min " + ms / 1000 % 60 + " s";
            return (Hotkey == Keys.None ? "" : HotkeyText(Hotkey) + "  ·  ") + t;
        }

        /// <summary>Plain letters and digits would stop working everywhere else, so those need Ctrl or Alt.</summary>
        public static bool HotkeyAllowed(Keys k)
        {
            var c = k & Keys.KeyCode;
            if (c == Keys.None || c == Keys.ControlKey || c == Keys.ShiftKey || c == Keys.Menu || c == Keys.LWin || c == Keys.RWin) return false;
            return c >= Keys.F1 && c <= Keys.F24 || (k & (Keys.Control | Keys.Alt)) != 0;
        }

        public static string HotkeyText(Keys k)
        {
            var c = k & Keys.KeyCode;
            string n = c >= Keys.D0 && c <= Keys.D9 ? ((int)(c - Keys.D0)).ToString() : c.ToString();
            return ((k & Keys.Control) != 0 ? "Ctrl+" : "") + ((k & Keys.Alt) != 0 ? "Alt+" : "") + ((k & Keys.Shift) != 0 ? "Shift+" : "") + n;
        }

        public static List<Macro> Load(string path)
        {
            var all = new List<Macro>();
            if (!File.Exists(path)) return all;
            Macro m = null;
            foreach (var line in File.ReadAllLines(path))
            {
                Step s; int n;
                if (line.StartsWith("macro=")) all.Add(m = new Macro { Name = line.Substring(6) });
                else if (m == null) continue;
                else if (line.StartsWith("hotkey=")) { if (int.TryParse(line.Substring(7), out n) && HotkeyAllowed((Keys)n)) m.Hotkey = (Keys)n; }
                else if (line.StartsWith("repeat=")) { if (int.TryParse(line.Substring(7), out n) && n >= 0) m.Repeat = n; }
                else if (Step.TryParse(line, out s)) m.Steps.Add(s);
            }
            return all;
        }

        public static void Save(string path, List<Macro> all)
        {
            var b = new StringBuilder();
            foreach (var m in all)
            {
                b.AppendLine("macro=" + m.Name).AppendLine("hotkey=" + (int)m.Hotkey).AppendLine("repeat=" + m.Repeat);
                foreach (var s in m.Steps) b.AppendLine(s.ToString());
            }
            File.WriteAllText(path + ".tmp", b.ToString());
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null); else File.Move(path + ".tmp", path);
        }
    }

    /// <summary>Turns raw input events into steps. Keeps at most 125 pointer positions a second, however fast the mouse reports.</summary>
    public sealed class Take
    {
        public const int MoveMs = 8, MaxSteps = 200000;
        readonly bool moves;
        readonly HashSet<int> down = new HashSet<int>();
        long last, lastMove = -MoveMs, pendingAt;
        Step pending; bool hasPending;
        public readonly List<Step> Steps = new List<Step>();
        public bool Full { get { return Steps.Count >= MaxSteps; } }
        public Take(bool moves) { this.moves = moves; }

        public void Move(int x, int y, long t)
        {
            if (!moves) return;
            var s = new Step { Kind = StepKind.Move, X = x, Y = y };
            if (t - lastMove < MoveMs) { pending = s; pendingAt = t; hasPending = true; return; }
            hasPending = false;
            lastMove = t;
            Emit(s, t);
        }

        public void Add(Step s, long t)
        {
            // A release whose press came before recording started would mean nothing on playback.
            if (s.Kind == StepKind.Key || s.Kind == StepKind.Button)
            {
                int id = (int)s.Kind << 16 | s.Code;
                if (s.Down) down.Add(id); else if (!down.Remove(id)) return;
            }
            Flush();
            if (!moves) s.X = s.Y = Step.NoPos;
            Emit(s, t);
        }

        /// <summary>Records the resting position the 125-a-second limit held back.</summary>
        public void Flush()
        {
            if (!hasPending) return;
            hasPending = false;
            Emit(pending, pendingAt);
        }

        void Emit(Step s, long t)
        {
            s.Delay = Steps.Count == 0 ? 0 : (int)Math.Max(0, t - last);
            last = t;
            Steps.Add(s);
        }
    }

    /// <summary>Watches keyboard and mouse, only between Start and Stop, on its own thread so the pointer stays smooth.</summary>
    public sealed class Recorder
    {
        public const int StopKey = 0x79; // F10
        readonly Take take;
        readonly bool injected;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        readonly Thread thread;
        readonly Action stopRequested;
        Win.Hook keyProc, mouseProc; // fields keep the callbacks alive
        int threadId; bool started, asked;

        public Recorder(bool moves, bool acceptInjected, Action stopRequested)
        {
            take = new Take(moves); injected = acceptInjected; this.stopRequested = stopRequested;
            thread = new Thread(Run) { IsBackground = true, Name = "macro recorder", Priority = ThreadPriority.Highest };
        }

        public bool Start() { thread.Start(); ready.WaitOne(); return started; }

        public List<Step> Stop()
        {
            Win.PostThreadMessageW(threadId, 0x12, IntPtr.Zero, IntPtr.Zero); // WM_QUIT
            thread.Join();
            take.Flush();
            return take.Steps;
        }

        void Run()
        {
            Win.PhysicalPixels();
            threadId = Win.GetCurrentThreadId();
            keyProc = OnKey; mouseProc = OnMouse;
            var module = Win.GetModuleHandleW(null);
            IntPtr k = Win.SetWindowsHookExW(13, keyProc, module, 0), m = Win.SetWindowsHookExW(14, mouseProc, module, 0);
            started = k != IntPtr.Zero && m != IntPtr.Zero;
            Win.Msg msg;
            Win.PeekMessageW(out msg, IntPtr.Zero, 0, 0, 0); // creates the message queue before anyone posts to it
            ready.Set();
            if (started) while (Win.GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0) { }
            if (k != IntPtr.Zero) Win.UnhookWindowsHookEx(k);
            if (m != IntPtr.Zero) Win.UnhookWindowsHookEx(m);
        }

        void AskStop() { if (!asked) { asked = true; stopRequested(); } }

        IntPtr OnKey(int code, IntPtr msg, IntPtr data)
        {
            if (code == 0)
            {
                var e = (Win.KeyInfo)Marshal.PtrToStructure(data, typeof(Win.KeyInfo));
                bool fake = (e.Flags & 0x10) != 0;
                if (e.Vk == StopKey && !fake) { AskStop(); return new IntPtr(1); }
                if (!asked && (injected || !fake) && e.Vk > 0 && e.Vk < 255)
                {
                    take.Add(new Step { Kind = StepKind.Key, Code = e.Vk, Scan = (e.Scan & 0xFF) | ((e.Flags & 1) << 8), Down = (e.Flags & 0x80) == 0 }, clock.ElapsedMilliseconds);
                    if (take.Full) AskStop();
                }
            }
            return Win.CallNextHookEx(IntPtr.Zero, code, msg, data);
        }

        IntPtr OnMouse(int code, IntPtr msg, IntPtr data)
        {
            if (code == 0 && !asked)
            {
                var e = (Win.MouseInfo)Marshal.PtrToStructure(data, typeof(Win.MouseInfo));
                if (injected || (e.Flags & 1) == 0)
                {
                    long t = clock.ElapsedMilliseconds;
                    int w = (int)msg, high = e.Data >> 16;
                    var s = new Step { X = e.X, Y = e.Y };
                    if (w == 0x200) take.Move(e.X, e.Y, t);
                    else if (w == 0x20A || w == 0x20E) { s.Kind = StepKind.Wheel; s.Code = high; s.Scan = w == 0x20E ? 1 : 0; take.Add(s, t); }
                    else
                    {
                        s.Kind = StepKind.Button;
                        s.Code = w == 0x201 || w == 0x202 ? 1 : w == 0x204 || w == 0x205 ? 2 : w == 0x207 || w == 0x208 ? 3 : w == 0x20B || w == 0x20C ? 3 + high : 0;
                        s.Down = w == 0x201 || w == 0x204 || w == 0x207 || w == 0x20B;
                        // Clicks on this app, such as its Stop button, are not part of the macro.
                        if (s.Code > 0 && !(s.Down && Win.IsOwnWindow(e.X, e.Y))) take.Add(s, t);
                    }
                    if (take.Full) AskStop();
                }
            }
            return Win.CallNextHookEx(IntPtr.Zero, code, msg, data);
        }
    }

    public static class Player
    {
        /// <summary>Plays the steps on the calling thread. Whatever ends it, no key or button is left held down.</summary>
        /// <returns>False if it stopped because "blocked" said so.</returns>
        public static bool Run(Macro m, Action<Step> send, WaitHandle stop, Func<bool> blocked)
        {
            var held = new Dictionary<int, Step>();
            var clock = Stopwatch.StartNew();
            long due = 0, nextCheck = 1000;
            if (blocked()) return false;
            try
            {
                for (int pass = 0; m.Repeat == 0 || pass < m.Repeat; pass++)
                {
                    if (pass > 0) due = Math.Max(due, clock.ElapsedMilliseconds) + 20; // also keeps an endless macro from flooding the PC
                    foreach (var s in m.Steps)
                    {
                        due += s.Delay;
                        while (true)
                        {
                            long now = clock.ElapsedMilliseconds;
                            if (now >= nextCheck) { nextCheck = now + 1000; if (blocked()) return false; }
                            if (stop.WaitOne((int)Math.Max(0, Math.Min(due - now, 500)))) return true;
                            if (clock.ElapsedMilliseconds >= due) break;
                        }
                        send(s);
                        if (s.Kind != StepKind.Key && s.Kind != StepKind.Button) continue;
                        int id = (int)s.Kind << 16 | s.Code;
                        if (s.Down) held[id] = s; else held.Remove(id);
                    }
                    Release(held, send);
                    if (stop.WaitOne(0)) return true;
                }
                return true;
            }
            finally { Release(held, send); }
        }

        static void Release(Dictionary<int, Step> held, Action<Step> send)
        {
            foreach (var h in held.Values) { var s = h; s.Down = false; s.X = s.Y = Step.NoPos; send(s); }
            held.Clear();
        }

        public static void Send(Step s)
        {
            if (s.Kind == StepKind.Key)
            {
                Win.Key(s.Code, s.Scan & 0xFF, ((s.Scan & 256) != 0 ? 1 : 0) | (s.Down ? 0 : 2));
                return;
            }
            int flags = 0, data = 0;
            if (s.Kind == StepKind.Wheel) { flags = s.Scan == 1 ? 0x1000 : 0x800; data = s.Code; }
            else if (s.Kind == StepKind.Button)
            {
                if (s.Code <= 3) flags = (s.Code == 1 ? 2 : s.Code == 2 ? 8 : 0x20) << (s.Down ? 0 : 1);
                else { flags = s.Down ? 0x80 : 0x100; data = s.Code - 3; }
            }
            Win.Pointer(s.X, s.Y, s.X != Step.NoPos, data, flags);
        }
    }

    static class Win
    {
        public delegate IntPtr Hook(int code, IntPtr msg, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] public struct KeyInfo { public int Vk, Scan, Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] public struct MouseInfo { public int X, Y, Data, Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] public struct Msg { public IntPtr Hwnd; public int Id; public IntPtr W, L; public int Time, X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct Input // 64-bit layout; the app is always built for x64
        {
            [FieldOffset(0)] public int Type;
            [FieldOffset(8)] public int X; [FieldOffset(12)] public int Y; [FieldOffset(16)] public int Data; [FieldOffset(20)] public int MouseFlags;
            [FieldOffset(8)] public short Vk; [FieldOffset(10)] public short Scan; [FieldOffset(12)] public int KeyFlags;
        }

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookExW(int id, Hook proc, IntPtr module, int thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern int GetMessageW(out Msg m, IntPtr h, int min, int max);
        [DllImport("user32.dll")] public static extern bool PeekMessageW(out Msg m, IntPtr h, int min, int max, int remove);
        [DllImport("user32.dll")] public static extern bool PostThreadMessageW(int thread, int msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] public static extern int GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandleW(string name);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern int SendInput(int n, Input[] i, int size);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("kernel32.dll")] static extern int GetCurrentProcessId();
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
        [DllImport("winmm.dll")] public static extern int timeBeginPeriod(int ms);
        [DllImport("winmm.dll")] public static extern int timeEndPeriod(int ms);

        /// <summary>Real pixels on every monitor, so positions match when monitors use different scaling.</summary>
        public static void PhysicalPixels()
        {
            try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { } // before Windows 10 1607
        }

        public static bool IsOwnWindow(int x, int y)
        {
            int pid;
            GetWindowThreadProcessId(WindowFromPoint(new Point { X = x, Y = y }), out pid);
            return pid == GetCurrentProcessId();
        }

        public static void Key(int vk, int scan, int flags)
        {
            SendInput(1, new[] { new Input { Type = 1, Vk = (short)vk, Scan = (short)scan, KeyFlags = flags } }, 40);
        }

        public static void Pointer(int x, int y, bool move, int data, int flags)
        {
            var i = new Input { Data = data, MouseFlags = flags };
            if (move)
            {
                i.X = Normal(x, GetSystemMetrics(76), GetSystemMetrics(78)); i.Y = Normal(y, GetSystemMetrics(77), GetSystemMetrics(79));
                i.MouseFlags |= 0x8000 | 0x4000 | 1; // absolute, across all monitors, move
            }
            SendInput(1, new[] { i }, 40);
        }

        /// <summary>Pixel to the 0-65535 range Windows expects, aimed at the middle of the pixel.</summary>
        public static int Normal(int v, int start, int size)
        {
            v = Math.Max(0, Math.Min(size - 1, v - start));
            return (int)((v * 65536L + 32768) / size);
        }
    }

    /// <summary>Keeps the macros, their shortcuts and the one recording or playback that can be going on.</summary>
    public sealed class MacroHost : IDisposable
    {
        sealed class Sink : Control
        {
            public Action<int> Pressed;
            protected override void WndProc(ref System.Windows.Forms.Message m) { if (m.Msg == 0x312) Pressed((int)m.WParam); else base.WndProc(ref m); }
        }

        readonly string path;
        readonly Func<bool> gameRunning;
        readonly Sink sink = new Sink();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Recorder recorder;
        Thread playing;
        int registered; bool paused, disposed;

        internal readonly List<Macro> Macros;
        internal string Status = "";
        internal Macro Current; // the macro being played
        internal event Action Changed;
        internal event Action<Macro> Recorded;
        internal bool Recording { get { return recorder != null; } }

        public MacroHost(string folder, float scale, Func<bool> gameRunning)
        {
            Theme.Scale = scale;
            path = Path.Combine(folder, "macros.txt");
            this.gameRunning = gameRunning;
            Macros = Macro.Load(path);
            var h = sink.Handle;
            sink.Pressed = delegate(int id) { if (id < Macros.Count) Toggle(Macros[id], 0); };
            Register();
        }

        public Control CreatePage() { return new MacroPage(this); }

        void Say(string s) { Status = s; if (Changed != null) Changed(); }

        internal void Save()
        {
            try { Macro.Save(path, Macros); }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                Say("Could not save: " + e.Message);
            }
        }

        void Unregister() { for (; registered > 0; registered--) Win.UnregisterHotKey(sink.Handle, registered - 1); }

        /// <summary>Applies all shortcuts again. Returns those Windows refused because something else uses them.</summary>
        internal List<Macro> Register()
        {
            var refused = new List<Macro>();
            if (disposed) return refused; // the window can outlive the add-on for a moment on exit
            Unregister();
            if (paused || recorder != null) return refused;
            for (; registered < Macros.Count; registered++)
            {
                var k = Macros[registered].Hotkey;
                if (k == Keys.None) continue;
                int mods = 0x4000 | ((k & Keys.Alt) != 0 ? 1 : 0) | ((k & Keys.Control) != 0 ? 2 : 0) | ((k & Keys.Shift) != 0 ? 4 : 0); // no auto-repeat
                if (!Win.RegisterHotKey(sink.Handle, registered, mods, (int)(k & Keys.KeyCode))) refused.Add(Macros[registered]);
            }
            return refused;
        }

        /// <summary>Lets the shortcut box receive key combinations that are already in use as shortcuts.</summary>
        internal void PauseHotkeys(bool on) { paused = on; Register(); }

        internal void StartRecording(bool moves)
        {
            if (recorder != null || playing != null) return;
            recorder = new Recorder(moves, false, delegate { Post(StopRecording); });
            Unregister(); // so a shortcut can be part of a recording without starting its macro
            if (recorder.Start()) { Say("Recording. Press F10 to stop."); return; }
            recorder = null;
            Register();
            Say("Windows did not allow recording.");
        }

        internal void StopRecording()
        {
            if (recorder == null) return;
            var steps = recorder.Stop();
            recorder = null;
            Macro m = null;
            if (steps.Count > 0)
            {
                int n = Macros.Count + 1;
                while (Macros.Exists(delegate(Macro x) { return x.Name == "Macro " + n; })) n++;
                Macros.Add(m = new Macro { Name = "Macro " + n, Steps = steps });
                Say("");
                Save();
            }
            else Say("Nothing was recorded.");
            Register();
            if (m != null && Recorded != null) Recorded(m);
        }

        internal void Delete(Macro m)
        {
            if (Current == m) StopPlaying();
            Macros.Remove(m);
            Save();
            Register();
            Say("");
        }

        internal void Toggle(Macro m, int waitMs)
        {
            if (playing != null) { if (m == Current) StopPlaying(); return; }
            if (recorder != null) return;
            stop.Reset();
            Current = m;
            var copy = new Macro { Repeat = m.Repeat, Steps = m.Steps }; // steps never change after recording
            playing = new Thread(delegate() { Play(copy, waitMs); }) { IsBackground = true, Name = "macro player" };
            Say(waitMs > 0 ? "Starting in 2 seconds…" : "Playing…");
            playing.Start();
        }

        void Play(Macro m, int waitMs)
        {
            Win.PhysicalPixels();
            bool ok = true;
            if (!stop.WaitOne(waitMs))
            {
                if (waitMs > 0) Post(delegate { if (playing != null) Say("Playing…"); });
                // The shortcut's own Ctrl, Alt or Shift would otherwise combine with the first keys played.
                for (int i = 0; i < 200 && (Held(0x10) || Held(0x11) || Held(0x12)); i++) if (stop.WaitOne(10)) break;
                Win.timeBeginPeriod(1);
                try { ok = Player.Run(m, Player.Send, stop, gameRunning); }
                finally { Win.timeEndPeriod(1); }
            }
            Post(delegate { playing = null; Current = null; Say(ok ? "" : "Off while a listed game is running."); });
        }

        static bool Held(int vk) { return Win.GetAsyncKeyState(vk) < 0; }

        internal void StopPlaying() { stop.Set(); }

        void Post(Action a)
        {
            try { sink.BeginInvoke((Action)delegate { if (!disposed) a(); }); } catch (InvalidOperationException) { } // closing
        }

        public void Dispose()
        {
            if (disposed) return;
            StopRecording();
            disposed = true;
            stop.Set();
            if (playing != null) playing.Join(1000);
            Unregister();
            sink.Dispose();
        }
    }
}
