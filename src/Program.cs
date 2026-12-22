using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Claude-A9")]
[assembly: AssemblyProduct("Claude-A9")]
[assembly: AssemblyVersion("1.2.0.0")] // the only place the version is set; see "Releasing" in README.md

namespace A9Tray
{
    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Claude-A9", OldName = "A9Tray";
        static string Command { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

        public static bool Enabled
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && Command.Equals(k.GetValue(Name)); }
        }

        /// <summary>Up to 1.1.0 the program was A9Tray.exe. If that one, in this folder, was set to start with Windows, start this one instead.</summary>
        public static void TakeOver()
        {
            string old = "\"" + Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "A9Tray.exe") + "\" --tray";
            using (var k = Registry.CurrentUser.OpenSubKey(Key, true))
            {
                if (k == null || !old.Equals(k.GetValue(OldName) as string, StringComparison.OrdinalIgnoreCase)) return;
                k.SetValue(Name, Command);
                k.DeleteValue(OldName, false);
            }
        }

        public static void Set(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
                if (on) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
        }
    }

    sealed class TrayApp : ApplicationContext
    {
        readonly Config config;
        readonly Engine engine;
        readonly Addon addon;
        readonly NotifyIcon icon = new NotifyIcon();
        readonly Control ui = new Control();
        readonly ToolStripMenuItem auto;
        readonly Icon windowIcon = Logo(SystemInformation.IconSize.Width);
        MainWindow window;
        MouseState state = new MouseState();
        string game, error;
        bool warned;
        readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer { Interval = 60 * 1000 }; // lets the network come up after sign-in
        readonly ToolStripItem versionItem;
        Version update;            // newer release, if there is one
        bool balloonIsUpdate;

        public TrayApp(bool show, EventWaitHandle showSignal)
        {
            var handle = ui.Handle; // created here so worker threads can post to the UI thread
            config = Config.Load(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "settings.ini"));
            engine = new Engine(config);
            addon = new Addon(engine.GameRunning);
            addon.Load();
            if (addon.Outdated && config.Updates) InstallAddon(); // the app was updated: fetch the matching file
            engine.Changed += delegate(MouseState s, string g, string e) { Post(delegate { Update(s, g, e); }); };

            var menu = DarkMenu.Create();
            menu.Items.Add("Open", null, delegate { ShowWindow(); });
            auto = new ToolStripMenuItem("Switch automatically for games", null, delegate
            {
                config.Automation = !config.Automation;
                ConfigChanged();
                if (window != null) { window.Close(); ShowWindow(); }
            });
            menu.Items.Add(auto);
            menu.Items.Add(new ToolStripSeparator());
            versionItem = menu.Items.Add("Version " + Program.Version + " (all versions)", null, delegate { Program.OpenReleases(update != null); });
            menu.Items.Add("Exit", null, delegate { ExitThread(); });
            menu.Opening += delegate { auto.Checked = config.Automation; };
            icon.ContextMenuStrip = menu;
            icon.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(); };
            icon.Icon = Logo(SystemInformation.SmallIconSize.Width);
            Update(state, null, null);
            icon.Visible = true;
            icon.BalloonTipClicked += delegate { if (balloonIsUpdate) Program.OpenReleases(true); };
            updateTimer.Tick += delegate { CheckForUpdate(); };
            updateTimer.Enabled = config.Updates;

            ThreadPool.RegisterWaitForSingleObject(showSignal, delegate { Post(ShowWindow); }, null, -1, false);
            engine.Start();
            if (show) ShowWindow(); else Trim();
        }

        void Post(Action a)
        {
            try { ui.BeginInvoke(a); } catch (InvalidOperationException) { } // shutting down
        }

        void InstallAddon()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = Addon.Download();
                Post(delegate
                {
                    if (error == null) addon.Load();
                    if (window != null) window.ShowAddon(error); else Trim();
                });
            });
        }

        void CheckForUpdate()
        {
            updateTimer.Interval = 24 * 60 * 60 * 1000;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Version found = null; bool ok = false;
                try { found = Updater.Newer(Updater.FindLatest(), Assembly.GetExecutingAssembly().GetName().Version); ok = true; }
                catch (System.Net.WebException) { } // offline or GitHub is down
                Post(delegate
                {
                    if (!ok) updateTimer.Interval = 60 * 60 * 1000;
                    else if (found != null && config.Updates) ShowUpdate(found);
                    Trim();
                });
            });
        }

        void ShowUpdate(Version v)
        {
            update = v;
            versionItem.Text = "Version " + v + " is available";
            if (window != null) window.ShowUpdate(v);
            if (config.Notified == v.ToString()) return; // one notification per version
            config.Notified = v.ToString();
            Save();
            balloonIsUpdate = true;
            icon.ShowBalloonTip(5000, "Claude-A9 " + v + " is available", "Click to open the download page.", ToolTipIcon.Info);
        }

        void ConfigChanged()
        {
            engine.Configure(config);
            if (config.Updates && !updateTimer.Enabled) updateTimer.Interval = 1000; // just switched on: check now
            updateTimer.Enabled = config.Updates;
            Save();
        }

        void Save()
        {
            try { config.Save(); }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                MessageBox.Show("Settings could not be saved next to the program.\n\n" + e.Message, "Claude-A9", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ShowWindow()
        {
            if (window == null)
            {
                window = new MainWindow(config, engine, addon, InstallAddon, ConfigChanged);
                window.Icon = windowIcon;
                window.FormClosed += delegate { window = null; Trim(); };
                window.ShowState(state, game, error);
                if (update != null) window.ShowUpdate(update);
                window.Show();
                engine.Refresh();
            }
            window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        /// <summary>Hands memory used by the window back to Windows while only the tray icon is left.</summary>
        void Trim()
        {
            Post(delegate
            {
                if (window != null) return;
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                using (var p = Process.GetCurrentProcess()) Native.EmptyWorkingSet(p.Handle);
            });
        }

        void Update(MouseState s, string g, string e)
        {
            state = s; game = g; error = e;
            string tip = "A9 Air+";
            if (e != null) tip += ": unsupported model";
            else if (!s.Present) tip += ": not found";
            else
            {
                if (s.Battery >= 0) tip += "  " + s.Battery + "%" + (s.Charging ? " charging" : "");
                if (s.PollingHz > 0) tip += "\n" + s.PollingHz + " Hz, " + MainWindow.SensorName(s.Sensor);
                if (!s.Online) tip += " (asleep)";
            }
            icon.Text = tip;
            if (window != null) window.ShowState(s, g, e);

            if (s.Battery > 20 || s.Charging) warned = false;
            else if (s.Battery >= 0 && s.Battery <= 15 && !warned)
            {
                warned = true;
                balloonIsUpdate = false;
                icon.ShowBalloonTip(5000, "Mouse battery low", "A9 Air+ is at " + s.Battery + "%.", ToolTipIcon.Warning);
            }
        }

        /// <summary>White ATK symbol on a transparent background. Called twice, so the handles live as long as the app.</summary>
        static Icon Logo(int size)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"))
            using (var logo = Image.FromStream(stream))
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(logo, 0, 0, size, size);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
        protected override void ExitThreadCore()
        {
            icon.Visible = false;
            updateTimer.Dispose();
            addon.Dispose();
            engine.Stop();
            base.ExitThreadCore();
        }
    }

    static class Program
    {
        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        public static void OpenReleases(bool latest)
        {
            try { using (Process.Start(latest ? Updater.Latest : Updater.AllVersions)) { } }
            catch (System.ComponentModel.Win32Exception e) { MessageBox.Show("The download page could not be opened.\n\n" + e.Message, "Claude-A9"); }
        }

        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\A9Tray.Show", out first)) // old name kept, so an old copy and this one never run together
            {
                if (!first) { signal.Set(); return; } // already running: bring its window up
                Startup.TakeOver();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
                Application.Run(new TrayApp(Array.IndexOf(args, "--tray") < 0, signal));
            }
        }
    }
}
