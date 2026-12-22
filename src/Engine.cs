using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace A9Tray
{
    /// <summary>Plain text settings stored next to the exe.</summary>
    public sealed class Config
    {
        public bool Automation = true, Updates = true;
        public string Notified = ""; // newest version the user has already been told about
        public int NormalHz = 1000, GameHz = 8000;
        public int NormalSensor = (int)SensorMode.Basic, GameSensor = (int)SensorMode.Max;
        public List<string> Games = new List<string>();

        public static readonly int[] Rates = { 1000, 2000, 4000, 8000 };
        readonly string path;
        public Config(string path) { this.path = path; }

        public static Config Load(string path)
        {
            var c = new Config(path);
            if (!File.Exists(path)) return c;
            c.Games.Clear();
            foreach (var line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq < 1) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                int n;
                bool isNum = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                bool rate = isNum && Array.IndexOf(Rates, n) >= 0, mode = isNum && n >= 0 && n <= 2;
                if (k == "automation") c.Automation = v != "0";
                else if (k == "updates") c.Updates = v != "0";
                else if (k == "notified") c.Notified = v;
                else if (k == "normalHz" && rate) c.NormalHz = n;
                else if (k == "gameHz" && rate) c.GameHz = n;
                else if (k == "normalSensor" && mode) c.NormalSensor = n;
                else if (k == "gameSensor" && mode) c.GameSensor = n;
                else if (k == "game" && v.Length > 0) c.Games.Add(v);
            }
            return c;
        }

        public void Save()
        {
            var l = new List<string>
            {
                "automation=" + (Automation ? 1 : 0),
                "normalHz=" + NormalHz, "gameHz=" + GameHz,
                "normalSensor=" + NormalSensor, "gameSensor=" + GameSensor,
                "updates=" + (Updates ? 1 : 0), "notified=" + Notified
            };
            foreach (var g in Games) l.Add("game=" + g);
            var tmp = path + ".tmp";
            File.WriteAllLines(tmp, l.ToArray());
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
    }

    /// <summary>Owns the mouse on one background thread: watches for games, applies modes, reads battery.</summary>
    public sealed class Engine
    {
        const int TickMs = 2000, BatteryMs = 5 * 60 * 1000;

        readonly object gate = new object();
        readonly Queue<Func<Mouse, bool>> jobs = new Queue<Func<Mouse, bool>>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread thread;
        readonly MouseState state = new MouseState();

        Mouse mouse;
        volatile bool stopping;
        bool automation; int normalHz, gameHz, normalSensor, gameSensor; string[] games;
        bool dirty = true;        // the wanted mode still has to reach the mouse
        bool refresh = true;      // full settings read requested
        string activeGame;
        string error;
        int lastBattery;
        bool batteryDue = true;
        int jobTries;

        public event Action<MouseState, string, string> Changed; // state, active game, error; worker thread

        public Engine(Config c)
        {
            Configure(c);
            thread = new Thread(Run) { IsBackground = true, Name = "mouse" };
        }

        public void Start() { thread.Start(); }

        /// <summary>Whether a listed game is running right now, even with automatic switching off. Any thread.</summary>
        public bool GameRunning()
        {
            string[] watch;
            lock (gate) watch = games;
            if (watch.Length == 0) return false;
            var running = Native.RunningExes();
            if (running == null) return true; // cannot tell, so assume there is one
            foreach (var g in watch) if (running.Contains(g)) return true;
            return false;
        }

        public void Configure(Config c)
        {
            lock (gate)
            {
                automation = c.Automation;
                normalHz = c.NormalHz; gameHz = c.GameHz;
                normalSensor = c.NormalSensor; gameSensor = c.GameSensor;
                games = c.Games.ToArray();
                dirty = true;
            }
            wake.Set();
        }

        public void Do(Func<Mouse, bool> job)
        {
            lock (gate) { jobs.Enqueue(job); refresh = true; }
            wake.Set();
        }

        public void Refresh()
        {
            lock (gate) { refresh = true; batteryDue = true; }
            wake.Set();
        }

        /// <summary>Leaves the mouse in everyday mode, waiting briefly for the worker to finish.</summary>
        public void Stop()
        {
            stopping = true;
            wake.Set();
            thread.Join(3000);
        }

        void Run()
        {
            while (!stopping)
            {
                bool changed = false;
                try { changed = Tick(); }
                catch (Exception e)
                {
                    // Unplugged, or a model we refuse to write to. Drop the handle and look again next tick.
                    Drop();
                    changed = error != e.Message || state.Present;
                    error = e is NotSupportedException ? e.Message : null;
                    state.Present = state.Online = false;
                }
                if (changed && Changed != null) Changed(state.Clone(), activeGame, error);
                wake.WaitOne(TickMs);
            }
            try
            {
                if (activeGame != null && mouse != null && mouse.IsOnline())
                {
                    mouse.SetPolling(normalHz);
                    mouse.SetSensor(normalSensor);
                }
            }
            catch (Exception) { } // closing anyway; corrected at next start
            Drop();
        }

        void Drop()
        {
            if (mouse != null) mouse.Dispose();
            mouse = null;
            lock (gate) { dirty = true; refresh = true; batteryDue = true; }
        }

        bool Tick()
        {
            bool changed = false;
            string[] watch;
            lock (gate) watch = games;

            var running = Native.RunningExes();
            if (running != null)
            {
                string found = null;
                foreach (var g in watch) if (running.Contains(g)) { found = g; break; }
                if (!automation) found = null; // automation off means everyday settings all the time
                if (found != activeGame)
                {
                    activeGame = found;
                    lock (gate) dirty = true;
                    changed = true;
                }
            }

            // Plugging in the cable adds a second device; switch to it (and back when it goes).
            if (mouse != null && !mouse.Wired && Native.HidPaths("vid_373b&pid_1293").Count > 0) Drop();
            if (mouse == null)
            {
                mouse = Mouse.Open();
                if (mouse == null)
                {
                    changed |= state.Present;
                    state.Present = state.Online = false;
                    return changed;
                }
                state.Wired = mouse.Wired;
                changed = true;
            }

            bool online = mouse.IsOnline();
            changed |= online != state.Online || !state.Present;
            state.Present = true;
            if (online && !state.Online && state.Battery < 0) batteryDue = true;
            state.Online = online;
            if (!online || !mouse.Verify()) return changed; // asleep: everything stays queued
            error = null;

            while (true)
            {
                Func<Mouse, bool> job;
                lock (gate) { if (jobs.Count == 0) break; job = jobs.Peek(); }
                jobTries++;
                bool ok = job(mouse);
                if (!ok && jobTries < 5) break; // did not take; try again next tick
                jobTries = 0;                   // done, or given up so later changes are not blocked
                lock (gate) jobs.Dequeue();
                changed = true;
            }

            bool apply; int hz, sensor;
            lock (gate)
            {
                apply = dirty;
                dirty = false;
                hz = activeGame != null ? gameHz : normalHz;
                sensor = activeGame != null ? gameSensor : normalSensor;
            }
            if (apply)
            {
                bool ok = mouse.SetPolling(hz) & mouse.SetSensor(sensor);
                if (!ok) lock (gate) dirty = true;
                if (mouse.ReadModes(state)) changed = true;
            }

            bool full;
            lock (gate) { full = refresh; refresh = false; }
            if (full)
            {
                if (mouse.ReadSettings(state)) changed = true;
                else lock (gate) refresh = true;
            }

            if (batteryDue || unchecked(Environment.TickCount - lastBattery) > BatteryMs)
            {
                if (mouse.ReadBattery(state))
                {
                    batteryDue = false;
                    lastBattery = Environment.TickCount;
                    changed = true;
                }
            }
            return changed;
        }
    }
}
