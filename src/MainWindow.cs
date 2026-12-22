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
        readonly Addon addon;
        readonly Action installAddon;
        readonly Action configChanged;
        readonly Font body = Theme.Font(13, false), strong = Theme.Font(14, true), small = Theme.Font(12, false),
            title = Theme.Font(20, true), large = Theme.Font(26, true);

        Label status, battery, normalBadge, gameBadge, stageLabel, stageCount, gamesEmpty, version, macroHint;
        BatteryIcon batteryIcon;
        readonly List<Panel> pages = new List<Panel>();
        Panel macroPage;
        const int MacroIndex = 4; // before App
        Toggle automation, motion, ripple, snap, startup, updates;
        Segmented tabs, stages, debounce, sleep, liftOff;
        DpiEditor dpi;
        FlatBtn fewer, more, remove, versions, macroButton;
        DarkList games;
        Card gameCard, stagesCard, dpiCard, switchCard, sensorCard;
        MouseState state = new MouseState();
        bool loading, updateFound;
        int dpiStage;         // the stage shown in the DPI editor
        static int lastPage;  // reopening the window returns to the same page

        public MainWindow(Config config, Engine engine, Addon addon, Action installAddon, Action configChanged)
        {
            this.addon = addon; this.installAddon = installAddon;
            this.config = config; this.engine = engine; this.configChanged = configChanged;
            Text = "A9 Tray " + Program.Version; BackColor = Theme.Back; ForeColor = Theme.Text; Font = body;
            AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(520), Theme.S(536));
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

        protected override void OnFormClosing(FormClosingEventArgs e) { dpi.Flush(); base.OnFormClosing(e); }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) foreach (var f in new[] { body, strong, small, title, large }) f.Dispose();
        }

        static T Put<T>(Control parent, T c, int x, int y, int w, int h) where T : Control { return Ui.Put(parent, c, x, y, w, h); }
        static Label Lbl(Control parent, string text, Font f, Color c, int x, int y, int w, int h, ContentAlignment a) { return Ui.Lbl(parent, text, f, c, x, y, w, h, a); }

        void Build()
        {
            const ContentAlignment L = ContentAlignment.MiddleLeft, R = ContentAlignment.MiddleRight;
            Lbl(this, "ATK A9 Air+", title, Theme.Text, 20, 16, 300, 28, L);
            status = Lbl(this, "Looking for the mouse…", body, Theme.Muted, 20, 44, 380, 22, L);
            battery = Lbl(this, "–", large, Theme.Text, 370, 18, 82, 36, R);
            batteryIcon = Put(this, new BatteryIcon(), 460, 26, 40, 20);

            tabs = Put(this, new Segmented("Pages") { Tabs = true, Font = strong }, 20, 78, 480, 38);
            for (int i = 0; i < 5; i++) pages.Add(NewPage());
            tabs.Picked += ShowPage;

            BuildPerformance(pages[0]);
            BuildGames(pages[1]);
            BuildDpi(pages[2]);
            BuildMouse(pages[3]);
            BuildApp(pages[4]);
            ShowAddon(null);
            tabs.Selected = Math.Min(lastPage, pages.Count - 1);
            ShowPage(tabs.Selected);
        }

        Panel NewPage() { return Put(this, new Panel { Visible = false }, 0, 130, 520, 386); }

        /// <summary>Adds or removes the Macros tab to match the add-on, and updates its row in the App tab.</summary>
        public void ShowAddon(string error)
        {
            bool onApp = tabs.Selected == pages.Count - 1;
            if (addon.Loaded && macroPage == null)
            {
                macroPage = NewPage();
                macroPage.Controls.Add(addon.CreatePage());
                pages.Insert(MacroIndex, macroPage);
            }
            else if (!addon.Loaded && macroPage != null)
            {
                pages.Remove(macroPage);
                macroPage.Dispose();
                macroPage = null;
            }
            tabs.SetItems(macroPage != null ? new[] { "Performance", "Games", "DPI", "Mouse", "Macros", "App" } : new[] { "Performance", "Games", "DPI", "Mouse", "App" });
            if (onApp) { tabs.Selected = pages.Count - 1; ShowPage(tabs.Selected); }
            macroHint.Text = error ?? (addon.Loaded ? "Installed. Use the Macros tab."
                : addon.Outdated ? "Needs an update to work with this version." : "Record and replay keys, clicks and mouse movement.");
            macroHint.ForeColor = error != null ? Theme.Bad : Theme.Muted;
            macroButton.Text = addon.Loaded ? "Remove" : addon.Outdated ? "Update" : "Download";
            macroButton.Enabled = true;
        }

        void MacroButton()
        {
            if (!addon.Loaded)
            {
                macroButton.Enabled = false;
                macroHint.Text = "Downloading…"; macroHint.ForeColor = Theme.Muted;
                installAddon();
                return;
            }
            if (MessageBox.Show(this, "Remove the macro feature? Your recorded macros are kept in case you download it again.", "A9 Tray",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) RemoveAddon();
        }

        void RemoveAddon()
        {
            // The page goes first: it still uses the add-on while it closes.
            bool onApp = tabs.Selected == pages.Count - 1;
            pages.Remove(macroPage); macroPage.Dispose(); macroPage = null;
            string error = addon.Remove();
            if (onApp) tabs.Selected = pages.Count - 1;
            ShowAddon(error);
        }

        void ShowPage(int i)
        {
            lastPage = i;
            pages[i].Visible = true;
            for (int n = 0; n < pages.Count; n++) if (n != i) pages[n].Visible = false;
        }

        /// <summary>Ctrl+Tab and Ctrl+Shift+Tab move between pages.</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k != (Keys.Control | Keys.Tab) && k != (Keys.Control | Keys.Shift | Keys.Tab)) return base.ProcessCmdKey(ref msg, k);
            tabs.Focus();
            tabs.Selected = (tabs.Selected + ((k & Keys.Shift) != 0 ? pages.Count - 1 : 1)) % pages.Count;
            ShowPage(tabs.Selected);
            return true;
        }

        void BuildPerformance(Panel p)
        {
            var c = Put(p, new Card(), 20, 0, 480, 62);
            automation = Put(c, new Toggle("Switch automatically for games", "") { Font = strong }, 16, 8, 448, 46);
            automation.CheckedChanged += delegate { Edit(delegate { config.Automation = automation.Checked; }); ShowAutomation(); };
            ModeCard(p, "Everyday", 72, out normalBadge, config.NormalHz, config.NormalSensor,
                delegate(int hz) { config.NormalHz = hz; }, delegate(int m) { config.NormalSensor = m; });
            gameCard = ModeCard(p, "In game", 234, out gameBadge, config.GameHz, config.GameSensor,
                delegate(int hz) { config.GameHz = hz; }, delegate(int m) { config.GameSensor = m; });
        }

        void ShowAutomation()
        {
            gameCard.Enabled = config.Automation;
            automation.Hint = !config.Automation ? "Off. The Everyday settings are always used."
                : config.Games.Count == 0 ? "No games added yet. Add one in the Games tab."
                : "Uses the In game settings while a game on your list is running.";
        }

        void BuildGames(Panel p)
        {
            var g = Put(p, new Card(), 20, 0, 480, 386);
            Lbl(g, "Your games", strong, Theme.Text, 16, 14, 180, 28, ContentAlignment.MiddleLeft);
            var add = Put(g, new FlatBtn("Add running…"), 232, 14, 124, 30);
            var browse = Put(g, new FlatBtn("Browse…"), 364, 14, 100, 30);
            gamesEmpty = Lbl(g, "No games yet. Start a game, then choose Add running.", body, Theme.Muted, 16, 58, 448, 30, ContentAlignment.MiddleLeft);
            games = Put(g, new DarkList { AccessibleName = "Games that trigger game mode" }, 16, 58, 448, 270);
            remove = Put(g, new FlatBtn("Remove"), 364, 342, 100, 30);
            games.SelectedIndexChanged += delegate { remove.Enabled = games.SelectedIndex >= 0; };
            games.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) RemoveGame(); };
            add.Click += delegate { ShowRunning(add); };
            browse.Click += delegate
            {
                using (var d = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose a game" })
                    if (d.ShowDialog(this) == DialogResult.OK) AddGame(Path.GetFileName(d.FileName));
            };
            remove.Click += delegate { RemoveGame(); };
        }

        void RemoveGame()
        {
            if (games.SelectedIndex < 0) return;
            config.Games.RemoveAt(games.SelectedIndex);
            Edit(delegate { });
            FillGames();
        }

        void BuildDpi(Panel p)
        {
            const ContentAlignment L = ContentAlignment.MiddleLeft, R = ContentAlignment.MiddleRight;
            stagesCard = Put(p, new Card(), 20, 0, 480, 142);
            Lbl(stagesCard, "Stages", strong, Theme.Text, 16, 14, 150, 28, L);
            stageCount = Lbl(stagesCard, "", body, Theme.Muted, 250, 14, 130, 28, R);
            fewer = Put(stagesCard, new FlatBtn("−") { AccessibleName = "Fewer DPI stages" }, 392, 14, 32, 28);
            more = Put(stagesCard, new FlatBtn("+") { AccessibleName = "More DPI stages" }, 432, 14, 32, 28);
            stages = Put(stagesCard, new Segmented("Active DPI stage"), 16, 56, 448, 38);
            Lbl(stagesCard, "Click a stage to use it and edit it below.", small, Theme.Muted, 16, 106, 448, 20, L);
            stages.Picked += delegate(int i)
            {
                dpi.Flush(); // belongs to the stage being left; dpiStage still points at it
                dpiStage = i;
                dpi.Load(state.Dpi[i]);
                stageLabel.Text = "Stage " + (i + 1);
                engine.Do(delegate(Mouse m) { return m.SetStage(i); });
            };
            fewer.Click += delegate { ChangeStages(-1); };
            more.Click += delegate { ChangeStages(1); };

            dpiCard = Put(p, new Card(), 20, 152, 480, 184);
            stageLabel = Lbl(dpiCard, "Stage", strong, Theme.Text, 16, 14, 110, 28, L);
            dpi = Put(dpiCard, new DpiEditor(), 16, 48, 448, 120);
            dpi.Committed += delegate(int v)
            {
                int stage = dpiStage;
                engine.Do(delegate(Mouse m) { return m.SetDpi(stage, v); });
            };
        }

        void BuildMouse(Panel p)
        {
            switchCard = Put(p, new Card(), 20, 0, 480, 164);
            motion = Switch("Motion Sync", "Lines up sensor readings with each report to the PC.", 10, delegate(Mouse m, bool on) { return m.SetMotionSync(on); });
            ripple = Switch("Ripple control", "Smooths out jitter at high DPI.", 59, delegate(Mouse m, bool on) { return m.SetRipple(on); });
            snap = Switch("Angle snapping", "Straightens lines that are nearly straight.", 108, delegate(Mouse m, bool on) { return m.SetAngleSnap(on); });
            sensorCard = Put(p, new Card(), 20, 174, 480, 212);
            debounce = Row("Debounce (ms)", 12, new[] { "0", "1", "2", "4", "8", "15", "20" },
                delegate(Mouse m, int i) { return m.SetDebounce(Debounces[i]); });
            liftOff = Row("Lift-off distance", 77, new[] { "Default", "1 mm", "2 mm" },
                delegate(Mouse m, int i) { return m.SetLiftOff(LiftOffs[i]); });
            sleep = Row("Sleep after", 142, new[] { "30 s", "1 min", "2 min", "3 min", "5 min", "20 min" },
                delegate(Mouse m, int i) { return m.SetSleep(Sleeps[i]); });
        }

        void BuildApp(Panel p)
        {
            var c = Put(p, new Card(), 20, 0, 480, 66);
            startup = Put(c, new Toggle("Start with Windows", "Opens in the tray, without this window."), 16, 10, 448, 46);
            startup.CheckedChanged += delegate { if (!loading) Startup.Set(startup.Checked); };
            var u = Put(p, new Card(), 20, 76, 480, 66);
            updates = Put(u, new Toggle("Check for updates", "Asks GitHub once a day and tells you if there is a new version."), 16, 10, 448, 46);
            updates.CheckedChanged += delegate { Edit(delegate { config.Updates = updates.Checked; }); };
            var m = Put(p, new Card(), 20, 152, 480, 66);
            Lbl(m, "Macros (optional)", body, Theme.Text, 16, 13, 320, 20, ContentAlignment.MiddleLeft);
            macroHint = Lbl(m, "", small, Theme.Muted, 16, 33, 330, 20, ContentAlignment.MiddleLeft);
            macroButton = Put(m, new FlatBtn("Download"), 354, 18, 110, 30);
            macroButton.Click += delegate { MacroButton(); };
            var v = Put(p, new Card(), 20, 228, 480, 66);
            version = Lbl(v, "Version " + Program.Version, body, Theme.Text, 16, 13, 280, 20, ContentAlignment.MiddleLeft);
            Lbl(v, "Closing this window keeps the app in the tray.", small, Theme.Muted, 16, 33, 320, 20, ContentAlignment.MiddleLeft);
            versions = Put(v, new FlatBtn("All versions"), 354, 18, 110, 30);
            versions.Click += delegate { Program.OpenReleases(updateFound); };
        }

        public void ShowUpdate(Version v)
        {
            updateFound = true;
            version.Text = "Version " + v + " is available. You have " + Program.Version + ".";
            version.ForeColor = Theme.Good;
            versions.Text = "Download";
        }

        Card ModeCard(Panel p, string name, int y, out Label badge, int hz, int sensor, Action<int> setHz, Action<int> setSensor)
        {
            var c = Put(p, new Card(), 20, y, 480, 152);
            Lbl(c, name, strong, Theme.Text, 16, 10, 120, 24, ContentAlignment.MiddleLeft);
            badge = Lbl(c, "", small, Theme.Good, 140, 10, 324, 24, ContentAlignment.MiddleRight);
            Lbl(c, "Polling rate (Hz)", small, Theme.Muted, 16, 36, 250, 18, ContentAlignment.MiddleLeft);
            var r = Put(c, new Segmented(name + " polling rate", RateNames), 16, 56, 448, 30);
            Lbl(c, "Sensor sampling rate", small, Theme.Muted, 16, 90, 250, 18, ContentAlignment.MiddleLeft);
            var s = Put(c, new Segmented(name + " sensor sampling rate", SensorNames), 16, 110, 448, 30);
            r.Selected = Array.IndexOf(Config.Rates, hz);
            s.Selected = sensor;
            r.Picked += delegate(int i) { Edit(delegate { setHz(Config.Rates[i]); }); };
            s.Picked += delegate(int i) { Edit(delegate { setSensor(i); }); };
            return c;
        }

        Toggle Switch(string text, string hint, int y, Func<Mouse, bool, bool> write)
        {
            var t = Put(switchCard, new Toggle(text, hint), 16, y, 448, 46);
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
            Lbl(sensorCard, text, small, Theme.Muted, 16, y, 250, 18, ContentAlignment.MiddleLeft);
            var s = Put(sensorCard, new Segmented(text, items), 16, y + 21, 448, 32);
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
            updates.Checked = config.Updates;
            FillGames();
            ShowAutomation();
            Lock();
        }

        void FillGames()
        {
            games.Items.Clear();
            foreach (var g in config.Games) games.Items.Add(g);
            remove.Enabled = false;
            games.Visible = config.Games.Count > 0;
            gamesEmpty.Visible = !games.Visible;
            ShowAutomation();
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
            var menu = DarkMenu.Create();
            foreach (var kv in names)
            {
                string exe = kv.Key, t = kv.Value.Length > 40 ? kv.Value.Substring(0, 40) + "…" : kv.Value;
                menu.Items.Add(exe + "   " + t.Replace("&", "&&"), null, delegate { AddGame(exe); });
            }
            menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
            menu.Show(anchor, 0, anchor.Height);
        }

        void ChangeStages(int by)
        {
            dpi.Flush();
            int n = state.StageCount + by;
            if (n < 1 || n > 8) return;
            bool move = state.Stage >= n;
            engine.Do(delegate(Mouse m) { return (!move || m.SetStage(n - 1)) && m.SetStageCount(n); });
        }

        void Lock()
        {
            bool on = state.Present && state.SettingsLoaded;
            stagesCard.Enabled = dpiCard.Enabled = switchCard.Enabled = sensorCard.Enabled = on;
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
            batteryIcon.Set(s.Battery, s.Charging, LevelColor(s));
            normalBadge.Text = s.Online && game == null ? "Active" : "";
            gameBadge.Text = s.Online && game != null ? "Active · " + game : "";

            if (s.SettingsLoaded)
            {
                var items = new string[s.StageCount];
                for (int i = 0; i < items.Length; i++) items[i] = s.Dpi[i] > 0 ? s.Dpi[i].ToString() : "?";
                stages.SetItems(items);
                stages.Selected = s.Stage;
                stageCount.Text = s.StageCount == 1 ? "1 stage" : s.StageCount + " stages";
                if (dpiStage != s.Stage) { dpi.Flush(); dpiStage = s.Stage; dpi.Load(s.Dpi[s.Stage]); }
                else dpi.ShowSaved(s.Dpi[s.Stage]);
                stageLabel.Text = "Stage " + (s.Stage + 1);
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
