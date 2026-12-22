using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("A9 Tray")]
[assembly: AssemblyProduct("A9 Tray")]
[assembly: AssemblyVersion("1.0.0.0")] // the only place the version is set; see "Releasing" in README.md

namespace A9Tray
{
    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "A9Tray";
        static string Command { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

        public static bool Enabled
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && Command.Equals(k.GetValue(Name)); }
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
        readonly NotifyIcon icon = new NotifyIcon();
        readonly Control ui = new Control();
        readonly ToolStripMenuItem auto;
        readonly Icon windowIcon = Logo(SystemInformation.IconSize.Width);
        MainWindow window;
        MouseState state = new MouseState();
        string game, error;
        bool warned;

        public TrayApp(bool show, EventWaitHandle showSignal)
        {
            var handle = ui.Handle; // created here so worker threads can post to the UI thread
            config = Config.Load(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "settings.ini"));
            engine = new Engine(config);
            engine.Changed += delegate(MouseState s, string g, string e) { Post(delegate { Update(s, g, e); }); };

            var menu = new ContextMenuStrip();
            menu.Items.Add("Open", null, delegate { ShowWindow(); });
            auto = new ToolStripMenuItem("Switch automatically for games", null, delegate
            {
                config.Automation = !config.Automation;
                ConfigChanged();
                if (window != null) { window.Close(); ShowWindow(); }
            });
            menu.Items.Add(auto);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Version " + Program.Version + " (all versions)", null, delegate { OpenReleases(); });
            menu.Items.Add("Exit", null, delegate { ExitThread(); });
            menu.Opening += delegate { auto.Checked = config.Automation; };
            icon.ContextMenuStrip = menu;
            icon.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(); };
            icon.Icon = Logo(SystemInformation.SmallIconSize.Width);
            Update(state, null, null);
            icon.Visible = true;

            ThreadPool.RegisterWaitForSingleObject(showSignal, delegate { Post(ShowWindow); }, null, -1, false);
            engine.Start();
            if (show) ShowWindow(); else Trim();
        }

        static void OpenReleases()
        {
            try { using (Process.Start("https://github.com/Kriissss/A9-Tray/releases")) { } }
            catch (System.ComponentModel.Win32Exception e) { MessageBox.Show("The download page could not be opened.\n\n" + e.Message, "A9 Tray"); }
        }

        void Post(Action a)
        {
            try { ui.BeginInvoke(a); } catch (InvalidOperationException) { } // shutting down
        }

        void ConfigChanged()
        {
            engine.Configure(config);
            try { config.Save(); }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                MessageBox.Show("Settings could not be saved next to the program.\n\n" + e.Message, "A9 Tray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ShowWindow()
        {
            if (window == null)
            {
                window = new MainWindow(config, engine, ConfigChanged);
                window.Icon = windowIcon;
                window.FormClosed += delegate { window = null; Trim(); };
                window.ShowState(state, game, error);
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
            engine.Stop();
            base.ExitThreadCore();
        }
    }

    static class Program
    {
        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\A9Tray.Show", out first))
            {
                if (!first) { signal.Set(); return; } // already running: bring its window up
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
                Application.Run(new TrayApp(Array.IndexOf(args, "--tray") < 0, signal));
            }
        }
    }
}
