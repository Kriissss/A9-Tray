using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace A9Tray
{
    /// <summary>The optional macro feature: a separate file, downloaded only when asked for. The app contains the file's
    /// SHA-256 and runs nothing else, so a damaged, swapped or older file is never loaded.</summary>
    sealed class Addon : IDisposable
    {
        public const string FileName = "A9Macros.dll";
        static readonly string folder = Path.GetDirectoryName(Application.ExecutablePath), path = Path.Combine(folder, FileName);
        readonly Func<bool> gameRunning;
        IDisposable host;

        public Addon(Func<bool> gameRunning) { this.gameRunning = gameRunning; }
        public bool Loaded { get { return host != null; } }
        /// <summary>A file is there but belongs to another version of the app.</summary>
        public bool Outdated { get { return host == null && File.Exists(path); } }
        static string Address { get { return Updater.AllVersions + "/download/v" + Program.Version + "/" + FileName; } }

        static bool Matches(byte[] file)
        {
            using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("macros.sha256")))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").Equals(r.ReadToEnd().Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Starts the feature if its file is present and is the right one.</summary>
        public void Load()
        {
            if (host != null || !File.Exists(path)) return;
            byte[] file;
            try { file = File.ReadAllBytes(path); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            if (!Matches(file)) return;
            var type = Assembly.Load(file).GetType("A9Tray.MacroHost", true); // from memory, so the file can be removed while running
            host = (IDisposable)Activator.CreateInstance(type, folder, Theme.Scale, gameRunning);
        }

        /// <summary>Fetches the file for this version. Runs on a worker thread. Returns what went wrong, or null.</summary>
        public static string Download()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                byte[] file;
                using (var w = new WebClient()) { w.Headers["User-Agent"] = "A9-Tray"; file = w.DownloadData(Address); }
                if (!Matches(file)) return "The downloaded file is not the right one. Try again later.";
                File.WriteAllBytes(path + ".tmp", file);
                File.Delete(path);
                File.Move(path + ".tmp", path);
                return null;
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                return r != null && r.StatusCode == HttpStatusCode.NotFound ? "Not available for this version yet." : "Could not download. Check your connection.";
            }
            catch (IOException) { return "Could not save it next to the app."; }
            catch (UnauthorizedAccessException) { return "Could not save it next to the app."; }
        }

        public Control CreatePage() { return (Control)host.GetType().GetMethod("CreatePage").Invoke(host, null); }

        /// <summary>Stops and deletes the feature. Recorded macros stay in macros.txt.</summary>
        public string Remove()
        {
            Dispose();
            try { File.Delete(path); return null; }
            catch (IOException) { return "Could not delete " + FileName + "."; }
            catch (UnauthorizedAccessException) { return "Could not delete " + FileName + "."; }
        }

        public void Dispose() { if (host != null) host.Dispose(); host = null; }
    }
}
