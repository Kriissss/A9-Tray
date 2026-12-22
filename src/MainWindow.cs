using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace A9Tray
{
    sealed class MainWindow : Form
    {
        static readonly string[] RateNames = { "1000", "2000", "4000", "8000" };
        static readonly string[] SensorNames = { "Basic", "Competitive", "MAX" };
        static readonly int[] Debounces = { 0, 1, 2, 4, 8, 15, 20 };
        static readonly int[] Sleeps = { 30, 60, 120, 180, 300, 1200 };
        static readonly int[] LiftOffs = { 4, 1, 2 };

        readonly Config config;
        readonly Engine engine;
        readonly Action configChanged;
        readonly Font body = Theme.Font(13, false), strong = Theme.Font(14, true), small = Theme.Font(12, false),
            title = Theme.Font(20, true), huge = Theme.Font(34, true);

        Label status, battery, normalBadge, gameBadge, stageLabel;
        BatteryBar bar;
        Toggle automation, motion, ripple, snap, startup;
        Segmented stages, debounce, sleep, liftOff;
        NumericUpDown dpi;
        FlatBtn fewer, more, remove;
        ListBox games;
        Card dpiCard, sensorCard;
        MouseState state = new MouseState();
        bool loading;
        int editingStage = -1;

        public MainWindow(Config config, Engine engine, Action configChanged)
        {
            this.config = config; this.engine = engine; this.configChanged = configChanged;
            Text = "A9 Tray " + Program.Version; BackColor = Theme.Back; ForeColor = Theme.Text; Font = body;
            AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(860), Theme.S(596));
            loading = true;
            Build();
            LoadConfig();
            loading = false;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            try { Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch (DllNotFoundException) { }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) foreach (var f in new[] { body, strong, small, title, huge }) f.Dispose();
        }

        T Put<T>(Control parent, T c, int x, int y, int w, int h) where T : Control
        {
            c.SetBounds(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h));
            parent.Controls.Add(c);
            return c;
        }

        Label Lbl(Control parent, string text, Font f, Color c, int x, int y, int w, int h, ContentAlignment a)
        {
            return Put(parent, new PlainLabel { Text = text, Font = f, ForeColor = c, TextAlign = a, BackColor = parent == this ? Theme.Back : Theme.Card,
                UseMnemonic = false, AutoEllipsis = true }, x, y, w, h);
        }

        void Build()
        {
            const ContentAlignment L = ContentAlignment.MiddleLeft, R = ContentAlignment.MiddleRight;
            Lbl(this, "ATK A9 Air+", title, Theme.Text, 20, 14, 400, 30, L);
            status = Lbl(this, "Looking for the mouse…", body, Theme.Muted, 20, 44, 560, 22, L);
            battery = Lbl(this, "–", huge, Theme.Text, 600, 14, 240, 48, R);
            bar = Put(this, new BatteryBar(), 20, 74, 820, 6);

            // Left column: automation
            automation = Put(this, new Toggle("Switch automatically for games") { Surface = Theme.Back, Font = strong }, 20, 94, 400, 28);
            automation.CheckedChanged += delegate { Edit(delegate { config.Automation = automation.Checked; }); };

            ModeCard("Everyday", 130, out normalBadge, config.NormalHz, config.NormalSensor,
                delegate(int hz) { config.NormalHz = hz; }, delegate(int m) { config.NormalSensor = m; });
            ModeCard("In game", 278, out gameBadge, config.GameHz, config.GameSensor,
                delegate(int hz) { config.GameHz = hz; }, delegate(int m) { config.GameSensor = m; });

            var g = Put(this, new Card(), 20, 426, 400, 150);
            Lbl(g, "Games", strong, Theme.Text, 14, 10, 100, 24, L);
            var add = Put(g, new FlatBtn("Add running…"), 176, 10, 110, 26);
            var browse = Put(g, new FlatBtn("Browse…"), 294, 10, 92, 26);
            games = Put(g, new ListBox { BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, IntegralHeight = false,
                AccessibleName = "Games that trigger game mode" }, 14, 46, 282, 92);
            remove = Put(g, new FlatBtn("Remove"), 306, 112, 80, 26);
            remove.Enabled = false;
            games.SelectedIndexChanged += delegate { remove.Enabled = games.SelectedIndex >= 0; };
            add.Click += delegate { ShowRunning(add); };
            browse.Click += delegate
            {
                using (var d = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose a game" })
                    if (d.ShowDialog(this) == DialogResult.OK) AddGame(Path.GetFileName(d.FileName));
            };
            remove.Click += delegate
            {
                if (games.SelectedIndex < 0) return;
                config.Games.RemoveAt(games.SelectedIndex);
                Edit(delegate { });
                FillGames();
            };

            // Right column: settings stored on the mouse
            dpiCard = Put(this, new Card(), 440, 94, 400, 136);
            Lbl(dpiCard, "DPI", strong, Theme.Text, 14, 10, 100, 24, L);
            Lbl(dpiCard, "Stages", small, Theme.Muted, 230, 10, 88, 24, R);
            fewer = Put(dpiCard, new FlatBtn("−") { AccessibleName = "Fewer DPI stages" }, 326, 10, 28, 26);
            more = Put(dpiCard, new FlatBtn("+") { AccessibleName = "More DPI stages" }, 358, 10, 28, 26);
            stages = Put(dpiCard, new Segmented("Active DPI stage") { Font = small }, 14, 46, 372, 34);
            stageLabel = Lbl(dpiCard, "Stage value", body, Theme.Muted, 14, 92, 170, 28, L);
            dpi = Put(dpiCard, new NumericUpDown { Minimum = 50, Maximum = 50000, Increment = 50, BackColor = Theme.Control, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right, AccessibleName = "DPI of the active stage" }, 196, 94, 100, 26);
            var set = Put(dpiCard, new FlatBtn("Set"), 306, 93, 80, 26);
            set.Click += delegate { SaveDpi(); };
            dpi.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveDpi(); } };
            stages.Picked += delegate(int i) { engine.Do(delegate(Mouse m) { return m.SetStage(i); }); };
            fewer.Click += delegate { ChangeStages(-1); };
            more.Click += delegate { ChangeStages(1); };

            sensorCard = Put(this, new Card(), 440, 240, 400, 296);
            Lbl(sensorCard, "Mouse settings", strong, Theme.Text, 14, 10, 200, 24, L);
            motion = Switch("Motion Sync", 40, delegate(Mouse m, bool on) { return m.SetMotionSync(on); });
            ripple = Switch("Ripple control", 68, delegate(Mouse m, bool on) { return m.SetRipple(on); });
            snap = Switch("Angle snapping", 96, delegate(Mouse m, bool on) { return m.SetAngleSnap(on); });
            debounce = Row("Debounce (ms)", 128, new[] { "0", "1", "2", "4", "8", "15", "20" },
                delegate(Mouse m, int i) { return m.SetDebounce(Debounces[i]); });
            liftOff = Row("Lift-off distance", 182, new[] { "Default", "1 mm", "2 mm" },
                delegate(Mouse m, int i) { return m.SetLiftOff(LiftOffs[i]); });
            sleep = Row("Sleep after", 236, new[] { "30 s", "1 min", "2 min", "3 min", "5 min", "20 min" },
                delegate(Mouse m, int i) { return m.SetSleep(Sleeps[i]); });

            startup = Put(this, new Toggle("Start with Windows") { Surface = Theme.Back }, 440, 546, 400, 28);
            startup.CheckedChanged += delegate { if (!loading) Startup.Set(startup.Checked); };
        }

        void ModeCard(string name, int y, out Label badge, int hz, int sensor, Action<int> setHz, Action<int> setSensor)
        {
            var c = Put(this, new Card(), 20, y, 400, 138);
            Lbl(c, name, strong, Theme.Text, 14, 8, 120, 24, ContentAlignment.MiddleLeft);
            badge = Lbl(c, "", small, Theme.Good, 140, 8, 246, 24, ContentAlignment.MiddleRight);
            Lbl(c, "Polling rate (Hz)", small, Theme.Muted, 14, 32, 250, 18, ContentAlignment.MiddleLeft);
            var r = Put(c, new Segmented(name + " polling rate", RateNames), 14, 51, 372, 28);
            Lbl(c, "Sensor sampling rate", small, Theme.Muted, 14, 82, 250, 18, ContentAlignment.MiddleLeft);
            var s = Put(c, new Segmented(name + " sensor sampling rate", SensorNames), 14, 101, 372, 28);
            r.Selected = Array.IndexOf(Config.Rates, hz);
            s.Selected = sensor;
            r.Picked += delegate(int i) { Edit(delegate { setHz(Config.Rates[i]); }); };
            s.Picked += delegate(int i) { Edit(delegate { setSensor(i); }); };
        }

        Toggle Switch(string text, int y, Func<Mouse, bool, bool> write)
        {
            var t = Put(sensorCard, new Toggle(text), 14, y, 372, 26);
            t.CheckedChanged += delegate
            {
                if (loading) return;
                bool on = t.Checked;
                engine.Do(delegate(Mouse m) { return write(m, on); });
            };
            return t;
        }

        Segmented Row(string text, int y, string[] items, Func<Mouse, int, bool> write)
        {
            Lbl(sensorCard, text, small, Theme.Muted, 14, y, 250, 18, ContentAlignment.MiddleLeft);
            var s = Put(sensorCard, new Segmented(text, items) { Font = small }, 14, y + 20, 372, 28);
            s.Picked += delegate(int i) { engine.Do(delegate(Mouse m) { return write(m, i); }); };
            return s;
        }

        void Edit(Action change)
        {
            if (loading) return;
            change();
            configChanged();
        }

        void LoadConfig()
        {
            automation.Checked = config.Automation;
            startup.Checked = Startup.Enabled;
            FillGames();
            Lock();
        }

        void FillGames()
        {
            games.Items.Clear();
            foreach (var g in config.Games) games.Items.Add(g);
            remove.Enabled = false;
        }

        void AddGame(string exe)
        {
            foreach (var g in config.Games) if (string.Equals(g, exe, StringComparison.OrdinalIgnoreCase)) return;
            config.Games.Add(exe);
            Edit(delegate { });
            FillGames();
        }

        void ShowRunning(Control anchor)
        {
            // Programs with a visible window; that is what a game looks like and keeps the list short.
            var names = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0) names[p.ProcessName + ".exe"] = p.MainWindowTitle;
                    }
                    catch (InvalidOperationException) { } // exited meanwhile
                }
            var menu = new ContextMenuStrip();
            foreach (var kv in names)
            {
                string exe = kv.Key, t = kv.Value.Length > 40 ? kv.Value.Substring(0, 40) + "…" : kv.Value;
                menu.Items.Add(exe + "   " + t.Replace("&", "&&"), null, delegate { AddGame(exe); });
            }
            menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
            menu.Show(anchor, 0, anchor.Height);
        }

        void SaveDpi()
        {
            if (!state.SettingsLoaded) return;
            int stage = state.Stage, value = Protocol.ClampDpi((int)dpi.Value);
            dpi.Value = value;
            editingStage = -1; // show whatever the mouse reports back
            engine.Do(delegate(Mouse m) { return m.SetDpi(stage, value); });
        }

        void ChangeStages(int by)
        {
            int n = state.StageCount + by;
            if (n < 1 || n > 8) return;
            bool move = state.Stage >= n;
            engine.Do(delegate(Mouse m) { return (!move || m.SetStage(n - 1)) && m.SetStageCount(n); });
        }

        void Lock()
        {
            bool on = state.Present && state.SettingsLoaded;
            dpiCard.Enabled = sensorCard.Enabled = on;
            fewer.Enabled = on && state.StageCount > 1;
            more.Enabled = on && state.StageCount < 8;
        }

        public void ShowState(MouseState s, string game, string error)
        {
            state = s;
            loading = true;
            string link = s.Wired ? "Wired" : "Wireless";
            string now = s.PollingHz > 0 ? s.PollingHz + " Hz · " + SensorName(s.Sensor) : "";
            status.Text = error ?? (!s.Present ? "Mouse not found. Plug in the receiver or the cable."
                : !s.Online ? "Asleep. Move the mouse; changes apply when it wakes."
                : link + (now == "" ? "" : " · " + now));
            status.ForeColor = error != null ? Theme.Bad : Theme.Muted;
            battery.Text = s.Battery < 0 ? "–" : s.Battery + "%";
            battery.ForeColor = LevelColor(s);
            bar.Set(s.Battery, LevelColor(s));
            normalBadge.Text = s.Online && game == null ? "Active" : "";
            gameBadge.Text = s.Online && game != null ? "Active · " + game : "";

            if (s.SettingsLoaded)
            {
                var items = new string[s.StageCount];
                for (int i = 0; i < items.Length; i++) items[i] = s.Dpi[i] > 0 ? s.Dpi[i].ToString() : "?";
                stages.SetItems(items);
                stages.Selected = s.Stage;
                stageLabel.Text = "Stage " + (s.Stage + 1) + " value";
                // Do not overwrite a number the user is halfway through typing.
                if (editingStage != s.Stage)
                {
                    dpi.Value = Math.Max(50, Math.Min(50000, s.Dpi[s.Stage]));
                    editingStage = s.Stage;
                }
                motion.Checked = s.MotionSync; ripple.Checked = s.Ripple; snap.Checked = s.AngleSnap;
                debounce.Selected = Array.IndexOf(Debounces, s.DebounceMs);
                liftOff.Selected = Array.IndexOf(LiftOffs, s.LiftOff);
                sleep.Selected = Array.IndexOf(Sleeps, s.SleepSeconds);
            }
            Lock();
            loading = false;
        }

        public static Color LevelColor(MouseState s) { return s.Charging ? Theme.Good : s.Battery >= 0 && s.Battery <= 15 ? Theme.Bad : Color.White; }
        public static string SensorName(int m) { return m >= 0 && m < SensorNames.Length ? SensorNames[m] : m == 3 ? "MAX 13K" : "Mode " + m; }
    }
}
