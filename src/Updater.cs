using System;
using System.Net;

namespace A9Tray
{
    /// <summary>Finds out whether GitHub has a newer release. Only reads where the "latest" link points; downloads nothing.</summary>
    public static class Updater
    {
        public const string AllVersions = "https://github.com/Kriissss/A9-Tray/releases", Latest = AllVersions + "/latest";

        /// <summary>Address of the newest release. Throws WebException when there is no connection.</summary>
        public static string FindLatest()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(Latest);
            r.Method = "HEAD"; r.AllowAutoRedirect = false; r.UserAgent = "A9-Tray"; r.Timeout = 15000; r.KeepAlive = false;
            using (var a = r.GetResponse()) return a.Headers["Location"];
        }

        /// <summary>The version in a release address such as ".../releases/tag/v1.2.0" if it is newer, otherwise null.</summary>
        public static Version Newer(string address, Version current)
        {
            const string mark = "/releases/tag/v";
            int i = address == null ? -1 : address.IndexOf(mark, StringComparison.Ordinal);
            Version v;
            return i >= 0 && Version.TryParse(address.Substring(i + mark.Length), out v) && v.Build >= 0 && v > current ? v : null;
        }
    }
}
