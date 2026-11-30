using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace DynamoMCP
{
    /// <summary>A newer release found on GitHub.</summary>
    internal sealed class UpdateInfo
    {
        public string Version;     // e.g. "1.1.0"
        public string Tag;         // e.g. "v1.1.0"
        public string PageUrl;     // release page ("What's new")
        public string DownloadUrl; // the Setup.exe asset, or the release page if there is none
        public string Notes;       // release notes (first part)
    }

    /// <summary>
    /// Checks GitHub for a newer Dynamo MCP release at most once a day (rules.json "check_updates", default on).
    /// Never installs anything: it only tells the person, who downloads and runs the new Setup themselves.
    /// Any network problem is silent. Created By TayZar.
    /// </summary>
    internal static class UpdateCheck
    {
        public const string Repo = "Neo007-Black/DynamoMCP";
        public static string ReleasesPage => "https://github.com/" + Repo + "/releases";

        /// <summary>The newest release found this session (null if none or not newer).</summary>
        public static UpdateInfo Latest { get; private set; }

        /// <summary>Raised on a worker thread when a newer, not-skipped release is found.</summary>
        public static event Action<UpdateInfo> Found;

        private static string StateFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamoMCP", "update.json");

        public static bool Enabled
        {
            get { try { return Rules.Current().CheckUpdates; } catch { return true; } }
        }

        /// <summary>Start a background check. force = ignore the once-a-day limit and the setting.</summary>
        public static Task<UpdateInfo> CheckAsync(bool force)
        {
            return Task.Run(() =>
            {
                try
                {
                    if (!force && !Enabled) return null;
                    var state = ReadState();
                    DateTime last;
                    bool recent = DateTime.TryParse(Str(state, "last_check"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out last)
                                  && DateTime.UtcNow - last < TimeSpan.FromHours(20);
                    UpdateInfo info;
                    if (recent && !force && Str(state, "tag") != null)
                        info = FromState(state);
                    else
                    {
                        info = FetchLatest();
                        if (info != null)
                        {
                            state["last_check"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                            state["tag"] = info.Tag;
                            state["version"] = info.Version;
                            state["page"] = info.PageUrl;
                            state["download"] = info.DownloadUrl;
                            state["notes"] = info.Notes;
                            WriteState(state);
                        }
                    }
                    if (info == null || !IsNewer(info.Version, McpServer.Version)) return null;
                    if (!force && string.Equals(Str(state, "skipped"), info.Tag, StringComparison.OrdinalIgnoreCase)) return null;
                    Latest = info;
                    try { Found?.Invoke(info); } catch { }
                    return info;
                }
                catch { return null; }
            });
        }

        /// <summary>Don't remind about this release again (a later one will still be announced).</summary>
        public static void Skip(UpdateInfo info)
        {
            if (info == null) return;
            try
            {
                var state = ReadState();
                state["skipped"] = info.Tag;
                WriteState(state);
            }
            catch { }
            if (Latest == info) Latest = null;
        }

        public static void Open(string url)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        // ------------------------------------------------------------ GitHub

        private static UpdateInfo FetchLatest()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#pragma warning disable SYSLIB0014
            using (var c = new WebClient { Encoding = Encoding.UTF8 })
#pragma warning restore SYSLIB0014
            {
                c.Headers[HttpRequestHeader.UserAgent] = "DynamoMCP/" + McpServer.Version;
                c.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                string text = c.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
                var d = Json.Parse(text) as Dictionary<string, object>;
                if (d == null) return null;
                string tag = Str(d, "tag_name");
                if (string.IsNullOrEmpty(tag)) return null;
                var info = new UpdateInfo
                {
                    Tag = tag,
                    Version = tag.TrimStart('v', 'V'),
                    PageUrl = Str(d, "html_url") ?? ReleasesPage,
                    Notes = Str(d, "body") ?? ""
                };
                if (info.Notes.Length > 1500) info.Notes = info.Notes.Substring(0, 1500) + "...";
                info.DownloadUrl = info.PageUrl;
                object assets;
                if (d.TryGetValue("assets", out assets) && assets is List<object>)
                {
                    foreach (var a in (List<object>)assets)
                    {
                        var ad = a as Dictionary<string, object>;
                        string name = Str(ad, "name") ?? "";
                        if (name.EndsWith("-Setup.exe", StringComparison.OrdinalIgnoreCase)) { info.DownloadUrl = Str(ad, "browser_download_url") ?? info.DownloadUrl; break; }
                    }
                }
                return info;
            }
        }

        public static bool IsNewer(string candidate, string current)
        {
            Version a, b;
            return TryVer(candidate, out a) && TryVer(current, out b) && a > b;
        }

        private static bool TryVer(string s, out Version v)
        {
            v = null;
            if (string.IsNullOrEmpty(s)) return false;
            var core = new StringBuilder();
            foreach (char ch in s.TrimStart('v', 'V')) { if (char.IsDigit(ch) || ch == '.') core.Append(ch); else break; }
            string t = core.ToString().Trim('.');
            if (t.IndexOf('.') < 0) t += ".0";
            return Version.TryParse(t, out v);
        }

        // ------------------------------------------------------------ state file

        private static Dictionary<string, object> ReadState()
        {
            try
            {
                if (File.Exists(StateFile))
                    return Json.Parse(File.ReadAllText(StateFile)) as Dictionary<string, object> ?? new Dictionary<string, object>();
            }
            catch { }
            return new Dictionary<string, object>();
        }

        private static void WriteState(Dictionary<string, object> state)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StateFile));
                File.WriteAllText(StateFile, Json.Write(state), new UTF8Encoding(false));
            }
            catch { }
        }

        private static UpdateInfo FromState(Dictionary<string, object> s)
        {
            return new UpdateInfo
            {
                Tag = Str(s, "tag"),
                Version = Str(s, "version") ?? (Str(s, "tag") ?? "").TrimStart('v', 'V'),
                PageUrl = Str(s, "page") ?? ReleasesPage,
                DownloadUrl = Str(s, "download") ?? Str(s, "page") ?? ReleasesPage,
                Notes = Str(s, "notes") ?? ""
            };
        }

        private static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }
    }
}
