using System;
using System.IO;
using System.Threading;

namespace A9Tray
{
    /// <summary>"Tests.exe" checks encoding offline. "live" also changes each setting on the real mouse and puts it back.
    /// "engine" runs the game automation against a stand-in game.</summary>
    static class Tests
    {
        static int failed;
        static void Check(string name, bool ok) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) failed++; }
        static string Hex(byte[] b) { return BitConverter.ToString(b); }

        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "wait") { Thread.Sleep(int.Parse(args[1])); return 0; } // stand-in game
            Offline();
            if (args.Length > 0 && args[0] == "live") Live();
            if (args.Length > 0 && args[0] == "engine") EngineTest();
            Console.WriteLine(failed == 0 ? "All passed" : failed + " failed");
            return failed;
        }

        static void Offline()
        {
            // Checksums below were produced by the real mouse or the open-source madr tool.
            Check("read packet", Hex(Protocol.Packet(8, 0, 6, null)) == "08-08-00-00-00-06-00-00-00-00-00-00-00-00-00-00-3F");
            Check("sensor read packet", Protocol.Packet(8, 0xB5, 6, null)[16] == 0x8A);
            Check("battery packet", Protocol.Packet(4, 0, 0, null)[16] == 0x49);
            Check("value pair", Hex(Protocol.Pair(0x40)) == "40-15");
            foreach (int hz in new[] { 125, 250, 500, 1000, 2000, 4000, 8000 })
                Check("rate " + hz, Protocol.ByteToRate(Protocol.RateToByte(hz)) == hz);
            bool all = true;
            for (int d = 50; d <= 50000; d++) if (Protocol.DecodeDpi(Protocol.EncodeDpi(d)) != Protocol.ClampDpi(d)) all = false;
            Check("every DPI from 50 to 50000 round-trips", all);
            Check("DPI 1600 bytes", Hex(Protocol.EncodeDpi(1600)) == "3F-06-3F-06-00-CB");
            Check("DPI 50000 uses doubling", Hex(Protocol.EncodeDpi(50000)) == "A7-61-A7-61-11-34");
            Check("bad DPI checksum rejected", Protocol.DecodeDpi(new byte[] { 1, 2, 3, 4, 5, 6 }) == 0);

            var path = Path.GetTempFileName();
            File.Delete(path);
            var c = Config.Load(path);
            Check("defaults", c.NormalHz == 1000 && c.GameHz == 8000 && c.GameSensor == 2 && c.Games.Count == 1);
            c.NormalHz = 2000; c.Automation = false; c.Games.Add("a=b.exe"); c.Save(); c.Save();
            c = Config.Load(path);
            Check("config round-trips", c.NormalHz == 2000 && !c.Automation && c.Games.Count == 2 && c.Games[1] == "a=b.exe");
            File.WriteAllText(path, "normalHz=77\r\ngameSensor=9\r\ngarbage\r\n");
            c = Config.Load(path);
            Check("bad config values ignored", c.NormalHz == 1000 && c.GameSensor == 2);
            File.Delete(path);
        }

        static void Live()
        {
            using (var m = Mouse.Open())
            {
                if (m == null) { Check("mouse found", false); return; }
                for (int i = 0; i < 30 && !m.IsOnline(); i++) { if (i == 0) Console.WriteLine("Move the mouse to wake it..."); Thread.Sleep(500); }
                var s = new MouseState();
                Check("model is A9 Air+", m.Verify());
                Check("battery", m.ReadBattery(s));
                bool read = m.ReadSettings(s);
                Check("settings", read);
                Console.WriteLine(Describe(s));
                if (!read) return;
                try
                {
                    foreach (int hz in Config.Rates) Try(m, "polling " + hz, m.SetPolling(hz), delegate(MouseState n) { return n.PollingHz == hz; });
                    for (int i = 0; i < 3; i++) { int v = i; Try(m, "sensor mode " + v, m.SetSensor(v), delegate(MouseState n) { return n.Sensor == v; }); }
                    int other = s.Stage == 0 ? Math.Min(1, s.StageCount - 1) : 0;
                    Try(m, "DPI stage", m.SetStage(other), delegate(MouseState n) { return n.Stage == other; });
                    // Edited while another stage is active, so the pointer speed does not jump.
                    Try(m, "DPI value", m.SetDpi(s.Stage, 1234), delegate(MouseState n) { return n.Dpi[s.Stage] == 1234; });
                    Try(m, "DPI value above 40000", m.SetDpi(s.Stage, 45000), delegate(MouseState n) { return n.Dpi[s.Stage] == 45000; });
                    int count = s.StageCount < 8 ? s.StageCount + 1 : 7;
                    Try(m, "stage count", m.SetStageCount(count), delegate(MouseState n) { return n.StageCount == count; });
                    Try(m, "motion sync", m.SetMotionSync(!s.MotionSync), delegate(MouseState n) { return n.MotionSync != s.MotionSync; });
                    Try(m, "angle snapping", m.SetAngleSnap(!s.AngleSnap), delegate(MouseState n) { return n.AngleSnap != s.AngleSnap; });
                    Try(m, "ripple control", m.SetRipple(!s.Ripple), delegate(MouseState n) { return n.Ripple != s.Ripple; });
                    Try(m, "debounce", m.SetDebounce(s.DebounceMs == 8 ? 4 : 8), delegate(MouseState n) { return n.DebounceMs != s.DebounceMs; });
                    Try(m, "lift-off", m.SetLiftOff(s.LiftOff == 1 ? 2 : 1), delegate(MouseState n) { return n.LiftOff != s.LiftOff; });
                    Try(m, "sleep", m.SetSleep(s.SleepSeconds == 120 ? 60 : 120), delegate(MouseState n) { return n.SleepSeconds != s.SleepSeconds; });
                }
                finally
                {
                    bool ok = m.SetDpi(s.Stage, s.Dpi[s.Stage]) & m.SetStageCount(s.StageCount) & m.SetStage(s.Stage) & m.SetPolling(s.PollingHz)
                        & m.SetSensor(s.Sensor) & m.SetMotionSync(s.MotionSync) & m.SetAngleSnap(s.AngleSnap) & m.SetRipple(s.Ripple)
                        & m.SetDebounce(s.DebounceMs) & m.SetLiftOff(s.LiftOff) & m.SetSleep(s.SleepSeconds);
                    var n = new MouseState();
                    m.ReadBattery(n); m.ReadSettings(n);
                    n.Battery = s.Battery; n.Charging = s.Charging;
                    Check("everything restored", ok && Describe(n) == Describe(s));
                    Console.WriteLine(Describe(n));
                }
            }
        }

        static void EngineTest()
        {
            string game = Path.Combine(Path.GetTempPath(), "A9FakeGame.exe");
            File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location, game, true);
            var c = new Config(null) { NormalHz = 2000 };
            c.Games.Clear(); c.Games.Add("a9fakegame.EXE");
            var e = new Engine(c);
            MouseState last = null; string active = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            e.Changed += delegate(MouseState s, string g, string err)
            {
                last = s; active = g;
                Console.WriteLine("      [" + clock.ElapsedMilliseconds + " ms] online=" + s.Online + " " + s.PollingHz + "Hz sensor=" + s.Sensor + " game=" + (g ?? "-") + " " + err);
            };
            e.Start();
            if (!Until(480000, () => last != null && last.Online)) { Check("mouse awake (move it and rerun)", false); e.Stop(); return; }
            Check("everyday mode at start", Until(5000, () => last != null && last.PollingHz == 2000 && last.Sensor == 0));
            c.NormalHz = 1000; e.Configure(c);
            Check("everyday rate change applies", Until(5000, () => last.PollingHz == 1000));
            using (var p = Launch(game))
            {
                Check("game start switches to 8000 + MAX", Until(6000, () => active != null && last.PollingHz == 8000 && last.Sensor == 2));
                p.WaitForExit();
            }
            Check("game exit switches back", Until(6000, () => active == null && last.PollingHz == 1000 && last.Sensor == 0));
            using (var p = Launch(game))
            {
                Check("second game start", Until(6000, () => last.PollingHz == 8000));
                c.Automation = false; e.Configure(c);
                Check("automation off returns to everyday", Until(5000, () => last.PollingHz == 1000 && last.Sensor == 0));
                c.Automation = true; e.Configure(c);
                Check("automation on returns to game mode", Until(5000, () => last.PollingHz == 8000));
                e.Stop();
                using (var m = Mouse.Open())
                {
                    var s = new MouseState();
                    Check("closing the app mid-game restores everyday", m.ReadModes(s) && s.PollingHz == 1000 && s.Sensor == 0);
                }
                p.WaitForExit();
            }
            File.Delete(game);
        }

        static System.Diagnostics.Process Launch(string exe)
        {
            return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "wait 7000") { UseShellExecute = false, CreateNoWindow = true });
        }

        static bool Until(int ms, Func<bool> test)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (test()) { Console.WriteLine("      after " + sw.ElapsedMilliseconds + " ms"); return true; } Thread.Sleep(20); }
            return false;
        }

        static void Try(Mouse m, string name, bool wrote, Func<MouseState, bool> test)
        {
            var n = new MouseState();
            Check(name, wrote && m.ReadSettings(n) && test(n));
        }

        static string Describe(MouseState s)
        {
            return string.Format("      {0}% charging={1} {2}Hz sensor={3} stage={4}/{5} dpi={6} debounce={7} sync={8} snap={9} ripple={10} sleep={11}s lod={12}",
                s.Battery, s.Charging, s.PollingHz, s.Sensor, s.Stage + 1, s.StageCount, string.Join(",", s.Dpi), s.DebounceMs, s.MotionSync,
                s.AngleSnap, s.Ripple, s.SleepSeconds, s.LiftOff);
        }
    }
}
