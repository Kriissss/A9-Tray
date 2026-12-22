using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace A9Tray
{
    public enum SensorMode { Basic = 0, Competitive = 1, Max = 2 }

    public sealed class MouseState
    {
        public bool Present;      // receiver or cable found
        public bool Online;       // mouse awake and answering
        public bool Wired;
        public int Battery = -1;
        public bool Charging;
        public int PollingHz;
        public int Sensor;        // raw value; see SensorMode
        public int StageCount;
        public int Stage;         // zero based
        public int[] Dpi = new int[8];
        public int DebounceMs;
        public bool MotionSync;
        public bool AngleSnap;
        public bool Ripple;
        public int SleepSeconds;
        public int LiftOff;       // 1 = 1 mm, 2 = 2 mm, 4 = as shipped
        public bool SettingsLoaded;

        public MouseState Clone()
        {
            var c = (MouseState)MemberwiseClone();
            c.Dpi = (int[])Dpi.Clone();
            return c;
        }
    }

    /// <summary>Packet building and value encoding. No I/O, so it can be tested offline.</summary>
    public static class Protocol
    {
        public const int Size = 17;
        public const byte ReportId = 8;
        public const byte CmdOnline = 3, CmdBattery = 4, CmdWrite = 7, CmdRead = 8, CmdModel = 16;

        public const int AddrPolling = 0x00, AddrStageCount = 0x02, AddrStage = 0x04, AddrLiftOff = 0x0A;
        public const int AddrDebounce = 0xA9, AddrMotionSync = 0xAB, AddrSleep = 0xAD;
        public const int AddrAngleSnap = 0xAF, AddrRipple = 0xB1, AddrSensorBlock = 0xB5, AddrSensorMode = 0xB9;
        public const int AddrDpi = 6912; // PAW3955 table: 8 stages, 6 bytes each

        public static byte[] Packet(byte cmd, int addr, int len, byte[] data)
        {
            var p = new byte[Size];
            p[0] = ReportId; p[1] = cmd;
            p[3] = (byte)(addr >> 8); p[4] = (byte)addr; p[5] = (byte)len;
            if (data != null) Array.Copy(data, 0, p, 6, data.Length);
            int sum = 0;
            for (int i = 0; i < Size - 1; i++) sum += p[i];
            p[Size - 1] = (byte)(0x55 - sum);
            return p;
        }

        /// <summary>Settings are stored as value + (0x55 - value).</summary>
        public static byte[] Pair(int value) { return new[] { (byte)value, (byte)(0x55 - value) }; }

        public static bool PairOk(byte[] d, int i) { return d[i + 1] == (byte)(0x55 - d[i]); }

        public static int RateToByte(int hz)
        {
            switch (hz)
            {
                case 125: return 0x08; case 250: return 0x04; case 500: return 0x02; case 1000: return 0x01;
                case 2000: return 0x10; case 4000: return 0x20; case 8000: return 0x40;
            }
            throw new ArgumentOutOfRangeException("hz");
        }

        public static int ByteToRate(int b)
        {
            switch (b)
            {
                case 0x08: return 125; case 0x04: return 250; case 0x02: return 500; case 0x01: return 1000;
                case 0x10: return 2000; case 0x20: return 4000; case 0x40: return 8000;
            }
            return 0;
        }

        public static int ClampDpi(int dpi)
        {
            dpi = Math.Max(50, Math.Min(50000, dpi));
            return dpi >= 40000 ? dpi & ~1 : dpi;
        }

        public static byte[] EncodeDpi(int dpi)
        {
            dpi = ClampDpi(dpi);
            bool dbl = dpi >= 40000;
            int v = dbl ? dpi / 2 - 1 : dpi - 1;
            byte lo = (byte)v, hi = (byte)(v >> 8), flags = (byte)(dbl ? 0x11 : 0);
            return new[] { lo, hi, lo, hi, flags, (byte)(0x55 - (lo + hi + lo + hi + flags)) };
        }

        /// <summary>Returns the X DPI, or 0 if the stored checksum is wrong.</summary>
        public static int DecodeDpi(byte[] d)
        {
            if (d[5] != (byte)(0x55 - (d[0] + d[1] + d[2] + d[3] + d[4]))) return 0;
            return ((d[0] | d[1] << 8) + 1) * ((d[4] & 1) != 0 ? 2 : 1);
        }
    }

    /// <summary>One open connection to the mouse's settings channel. Not thread safe; owned by the worker.</summary>
    public sealed class Mouse : IDisposable
    {
        const string DonglePid = "vid_373b&pid_1278", WiredPid = "vid_373b&pid_1293";
        // The model the official driver calls "ATK A9 Air +".
        const int Cid = 1, Mid = 54;

        FileStream io;
        readonly byte[] readBuf = new byte[Protocol.Size];
        IAsyncResult pendingRead;
        bool verified;
        public bool Wired { get; private set; }

        Mouse() { }

        public static Mouse Open()
        {
            // The cable wins when both are plugged in: a charging mouse talks over USB.
            foreach (var id in new[] { WiredPid, DonglePid })
                foreach (var path in Native.HidPaths(id))
                {
                    var h = Native.OpenHid(path, 0xFF02, 2, Protocol.Size);
                    if (h == null) continue;
                    var m = new Mouse { Wired = id == WiredPid };
                    m.io = new FileStream(h, FileAccess.ReadWrite, Protocol.Size, true);
                    return m;
                }
            return null;
        }

        /// <summary>Throws IOException if the device is gone. Returns null if it does not answer.</summary>
        byte[] Transfer(byte cmd, int addr, int len, byte[] data, int tries)
        {
            var p = Protocol.Packet(cmd, addr, len, data);
            for (int t = 0; t < tries; t++)
            {
                var w = io.BeginWrite(p, 0, p.Length, null, null);
                if (!w.AsyncWaitHandle.WaitOne(500)) throw new IOException("Write timed out");
                io.EndWrite(w);
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 150)
                {
                    if (pendingRead == null) pendingRead = io.BeginRead(readBuf, 0, readBuf.Length, null, null);
                    if (!pendingRead.AsyncWaitHandle.WaitOne((int)Math.Max(1, 150 - sw.ElapsedMilliseconds))) break;
                    int n = io.EndRead(pendingRead);
                    pendingRead = null;
                    if (n < Protocol.Size || readBuf[1] != cmd || readBuf[3] != p[3] || readBuf[4] != p[4]) continue;
                    if (readBuf[2] != 0) return null; // device reported failure
                    var r = new byte[10];
                    Array.Copy(readBuf, 6, r, 0, 10);
                    return r;
                }
            }
            return null;
        }

        /// <summary>Answered by the receiver itself, so it does not wake a sleeping mouse.</summary>
        public bool IsOnline()
        {
            var r = Transfer(Protocol.CmdOnline, 0, 0, null, 2);
            return r != null && r[0] == 1;
        }

        public bool Verify()
        {
            if (verified) return true;
            var r = Transfer(Protocol.CmdModel, 0, 0, null, 3);
            if (r == null) return false;
            if (r[0] != Cid || r[1] != Mid)
                throw new NotSupportedException("Unexpected mouse model " + r[0] + "," + r[1]);
            return verified = true;
        }

        public bool ReadBattery(MouseState s)
        {
            var r = Transfer(Protocol.CmdBattery, 0, 0, null, 3);
            if (r == null || r[0] > 100) return false;
            s.Battery = r[0]; s.Charging = r[1] == 1;
            return true;
        }

        byte[] Read(int addr, int len) { return Transfer(Protocol.CmdRead, addr, len, null, 3); }

        public bool ReadModes(MouseState s)
        {
            var a = Read(Protocol.AddrPolling, 6);
            var b = Read(Protocol.AddrSensorBlock, 6);
            if (a == null || b == null || !Protocol.PairOk(a, 0) || !Protocol.PairOk(b, 4)) return false;
            s.PollingHz = Protocol.ByteToRate(a[0]);
            s.StageCount = Math.Max(1, Math.Min(8, (int)a[2]));
            s.Stage = Math.Min(s.StageCount - 1, (int)a[4]);
            s.Sensor = b[4];
            return true;
        }

        public bool ReadSettings(MouseState s)
        {
            if (!ReadModes(s)) return false;
            var f = Read(Protocol.AddrDebounce, 10);
            var l = Read(Protocol.AddrLiftOff, 2);
            if (f == null || l == null || !Protocol.PairOk(l, 0)) return false;
            s.LiftOff = l[0];
            for (int i = 0; i < 10; i += 2) if (!Protocol.PairOk(f, i)) return false;
            s.DebounceMs = f[0]; s.MotionSync = f[2] == 1; s.SleepSeconds = f[4] * 10;
            s.AngleSnap = f[6] == 1; s.Ripple = f[8] == 1;
            for (int i = 0; i < 8; i++)
            {
                var d = Read(Protocol.AddrDpi + i * 6, 6);
                if (d == null) return false;
                s.Dpi[i] = Protocol.DecodeDpi(d);
            }
            return s.SettingsLoaded = true;
        }

        /// <summary>Writes only when the stored bytes differ, then reads back to confirm.</summary>
        bool Write(int addr, byte[] data)
        {
            if (!Verify()) return false;
            var cur = Read(addr, data.Length);
            if (cur == null) return false;
            if (Same(cur, data)) return true;
            Transfer(Protocol.CmdWrite, addr, data.Length, data, 1);
            var now = Read(addr, data.Length);
            return now != null && Same(now, data);
        }

        static bool Same(byte[] a, byte[] b)
        {
            for (int i = 0; i < b.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        public bool SetPolling(int hz) { return Write(Protocol.AddrPolling, Protocol.Pair(Protocol.RateToByte(hz))); }
        public bool SetSensor(int mode)
        {
            if (mode < 0 || mode > 2) throw new ArgumentOutOfRangeException("mode");
            return Write(Protocol.AddrSensorMode, Protocol.Pair(mode));
        }
        public bool SetStage(int i) { return Write(Protocol.AddrStage, Protocol.Pair(i)); }
        public bool SetStageCount(int n) { return Write(Protocol.AddrStageCount, Protocol.Pair(n)); }
        public bool SetDpi(int stage, int dpi) { return Write(Protocol.AddrDpi + stage * 6, Protocol.EncodeDpi(dpi)); }
        public bool SetDebounce(int ms) { return Write(Protocol.AddrDebounce, Protocol.Pair(ms)); }
        public bool SetLiftOff(int v) { return Write(Protocol.AddrLiftOff, Protocol.Pair(v)); }
        public bool SetMotionSync(bool on) { return Write(Protocol.AddrMotionSync, Protocol.Pair(on ? 1 : 0)); }
        public bool SetAngleSnap(bool on) { return Write(Protocol.AddrAngleSnap, Protocol.Pair(on ? 1 : 0)); }
        public bool SetRipple(bool on) { return Write(Protocol.AddrRipple, Protocol.Pair(on ? 1 : 0)); }

        /// <summary>The official driver keeps the light/deep sleep timers in step, so both are written.</summary>
        public bool SetSleep(int seconds)
        {
            var t = Protocol.Pair(seconds / 10);
            return Write(Protocol.AddrSleep, t) && Write(Protocol.AddrSensorBlock, new byte[] { 1, 0x54, t[0], t[1] });
        }

        public void Dispose() { try { io.Dispose(); } catch (IOException) { } }
    }

    static class Native
    {
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, [Out] ushort[] caps);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_List_SizeW(out int len, ref Guid g, string id, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid g, string id, [Out] char[] buf, int len, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string n, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry
        {
            public int Size, Usage, Pid; public IntPtr Heap; public int Module, Threads, Parent, Pri, Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
        }
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr s, ref ProcessEntry e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr s, ref ProcessEntry e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr process);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string app, string ids);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        public static List<string> HidPaths(string match)
        {
            var found = new List<string>();
            Guid g; int len;
            HidD_GetHidGuid(out g);
            if (CM_Get_Device_Interface_List_SizeW(out len, ref g, null, 0) != 0) return found;
            var buf = new char[len];
            if (CM_Get_Device_Interface_ListW(ref g, null, buf, len, 0) != 0) return found;
            foreach (var p in new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                if (p.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0) found.Add(p);
            return found;
        }

        public static SafeFileHandle OpenHid(string path, int page, int usage, int size)
        {
            using (var q = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr pp;
                if (q.IsInvalid || !HidD_GetPreparsedData(q, out pp)) return null;
                var c = new ushort[32];
                HidP_GetCaps(pp, c);
                HidD_FreePreparsedData(pp);
                if (c[1] != page || c[0] != usage || c[2] != size || c[3] != size) return null;
            }
            var h = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (!h.IsInvalid) return h;
            h.Dispose();
            return null;
        }

        /// <summary>Names only, from a system snapshot. Never opens a handle to another process.</summary>
        public static HashSet<string> RunningExes()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var s = CreateToolhelp32Snapshot(2, 0);
            if (s == new IntPtr(-1)) return null;
            try
            {
                var e = new ProcessEntry { Size = Marshal.SizeOf(typeof(ProcessEntry)) };
                for (bool ok = Process32FirstW(s, ref e); ok; ok = Process32NextW(s, ref e)) set.Add(e.Exe);
            }
            finally { CloseHandle(s); }
            return set;
        }
    }
}
