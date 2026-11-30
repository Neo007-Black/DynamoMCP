using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;

namespace DynamoMCP
{
    /// <summary>
    /// The Dynamo Package Manager (dynamopackages.com): find packages that work with this Dynamo and
    /// install them, dependencies included, into the same packages folder Dynamo MCP lives in.
    /// The package list is cached for 12 hours in %LOCALAPPDATA%\DynamoMCP.
    /// </summary>
    internal sealed class Packages
    {
        /// <summary>Package Manager addresses to try, in order. Dynamo itself uses the www address; the bare one now redirects.</summary>
        public static readonly string[] Servers = { "https://www.dynamopackages.com", "https://dynamopackages.com" };
        public static string Server = Servers[0];
        private readonly Dyn _d;
        private List<Dictionary<string, object>> _all;
        private DateTime _loaded;

        public Packages(Dyn d)
        {
            _d = d;
        }

        /// <summary>The packages folder this extension was installed into (…\packages\DynamoMCP\bin\DynamoMCP.dll).</summary>
        public static string PackagesFolder()
        {
            string dll = typeof(Packages).Assembly.Location;
            var bin = Path.GetDirectoryName(dll);
            var pkg = bin == null ? null : Path.GetDirectoryName(bin);
            var root = pkg == null ? null : Path.GetDirectoryName(pkg);
            if (root == null || !Directory.Exists(root)) throw new ToolError("Couldn't find Dynamo's packages folder from " + dll + ".");
            return root;
        }

        private static string CacheFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamoMCP", "packages-cache.json");

        /// <summary>
        /// Downloads a URL, following redirects ourselves (up to 8). WebClient alone stops at some of them, for example a
        /// move to another host or between https and http, which showed up as "301 Moved Permanently".
        /// </summary>
        private static byte[] Fetch(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string current = url;
            for (int hop = 0; hop < 8; hop++)
            {
#pragma warning disable SYSLIB0014
                var req = (HttpWebRequest)WebRequest.Create(current);
#pragma warning restore SYSLIB0014
                req.AllowAutoRedirect = false;
                req.UserAgent = "DynamoMCP/" + McpServer.Version;
                req.Timeout = 60000;
                req.ReadWriteTimeout = 120000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                HttpWebResponse res;
                try { res = (HttpWebResponse)req.GetResponse(); }
                catch (WebException we) when (we.Response is HttpWebResponse)
                {
                    res = (HttpWebResponse)we.Response;
                }
                using (res)
                {
                    int code = (int)res.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string loc = res.Headers[HttpResponseHeader.Location];
                        if (string.IsNullOrEmpty(loc)) throw new WebException("The server sent a redirect (" + code + ") without a new address.");
                        current = new Uri(new Uri(current), loc).ToString();
                        continue;
                    }
                    if (code >= 400) throw new WebException("The server answered " + code + " " + res.StatusDescription + " for " + current + ".");
                    using (var stream = res.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        stream.CopyTo(ms);
                        return ms.ToArray();
                    }
                }
            }
            throw new WebException("Too many redirects starting from " + url + ".");
        }

        private List<Dictionary<string, object>> All(bool refresh)
        {
            if (_all != null && !refresh && DateTime.UtcNow - _loaded < TimeSpan.FromHours(12)) return _all;
            string text = null;
            try
            {
                if (!refresh && File.Exists(CacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile) < TimeSpan.FromHours(12))
                    text = File.ReadAllText(CacheFile);
            }
            catch { text = null; }
            if (text == null)
            {
                var problems = new List<string>();
                foreach (var server in Servers)
                {
                    try
                    {
                        text = Encoding.UTF8.GetString(Fetch(server + "/packages"));
                        Server = server;
                        break;
                    }
                    catch (Exception e) { problems.Add(server + ": " + e.Message); }
                }
                if (text == null)
                    throw new ToolError("Couldn't reach the Dynamo Package Manager. " + string.Join(" | ", problems) +
                                        " Check the internet connection (or proxy) and that dynamopackages.com opens in a browser.");
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
                    File.WriteAllText(CacheFile, text);
                }
                catch { }
            }
            var root = Json.Parse(text) as Dictionary<string, object>;
            object content = null;
            root?.TryGetValue("content", out content);
            _all = (content as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            _loaded = DateTime.UtcNow;
            return _all;
        }

        private static string S(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }

        private static long N(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            if (v is long l) return l;
            if (v is double x) return (long)x;
            return 0;
        }

        private static Version Ver(string s)
        {
            Version v;
            if (string.IsNullOrEmpty(s)) return new Version(0, 0);
            var core = new string(s.TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray()).Trim('.');
            if (core.Count(ch => ch == '.') == 0) core += ".0";
            return Version.TryParse(core, out v) ? v : new Version(0, 0);
        }

        /// <summary>The running Dynamo's version, e.g. 3.3.0.</summary>
        public Version DynamoVersion()
        {
            return Ver(_d.Ui(() => _d.DynamoVersion()));
        }

        /// <summary>Newest version whose engine is no newer than this Dynamo and from the same major line (2.x packages for 2.x, 3.x for 3.x).</summary>
        private static Dictionary<string, object> BestVersion(Dictionary<string, object> pkg, Version dynamo, string wanted)
        {
            object vs;
            pkg.TryGetValue("versions", out vs);
            var versions = (vs as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            if (!string.IsNullOrEmpty(wanted)) return versions.FirstOrDefault(v => S(v, "version") == wanted);
            return versions
                .Where(v =>
                {
                    var engine = Ver(S(v, "engine_version"));
                    return engine <= dynamo && (engine.Major == dynamo.Major || (dynamo.Major >= 3 && engine.Major == 2 && !BinaryOnly(v)));
                })
                .OrderByDescending(v => Ver(S(v, "version")))
                .FirstOrDefault();
        }

        /// <summary>2.x packages with .NET Framework binaries rarely load in Dynamo 3.x (.NET 8); graph-only ones usually do.</summary>
        private static bool BinaryOnly(Dictionary<string, object> v)
        {
            object b;
            return v.TryGetValue("contains_binaries", out b) && b is bool yes && yes;
        }

        private static bool Installed(string root, string name)
        {
            return Directory.Exists(Path.Combine(root, name));
        }

        public object Search(string query, int limit)
        {
            var dyn = DynamoVersion();
            string root = PackagesFolder();
            var words = (query ?? "").ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            var hits = new List<KeyValuePair<double, Dictionary<string, object>>>();
            foreach (var p in All(false))
            {
                if (p.TryGetValue("deprecated", out var dep) && dep is bool isDep && isDep) continue;
                string name = (S(p, "name") ?? "").ToLowerInvariant();
                string text = name + " " + (S(p, "description") ?? "").ToLowerInvariant() + " " +
                              string.Join(" ", (p.TryGetValue("keywords", out var kw) ? kw as List<object> : null) ?? new List<object>()).ToLowerInvariant();
                if (words.Length > 0 && !words.All(w => text.Contains(w))) continue;
                var best = BestVersion(p, dyn, null);
                if (best == null) continue;
                double score = Math.Log10(1 + N(p, "downloads")) * 10 + N(p, "votes") + words.Count(w => name.Contains(w)) * 15;
                hits.Add(new KeyValuePair<double, Dictionary<string, object>>(score, new Dictionary<string, object>
                {
                    ["name"] = S(p, "name"),
                    ["version"] = S(best, "version"),
                    ["for_dynamo"] = S(best, "engine_version"),
                    ["downloads"] = N(p, "downloads"),
                    ["votes"] = N(p, "votes"),
                    ["binaries"] = BinaryOnly(best),
                    ["installed"] = Installed(root, S(p, "name") ?? ""),
                    ["description"] = Trim(S(p, "description"), 240),
                }));
            }
            return new Dictionary<string, object>
            {
                ["dynamo"] = dyn.ToString(),
                ["results"] = hits.OrderByDescending(h => h.Key).Take(Math.Max(1, limit)).Select(h => h.Value).ToList(),
                ["note"] = "Only versions that suit this Dynamo are listed. Prefer packages with many downloads that are still maintained.",
            };
        }

        private static string Trim(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > n ? s.Substring(0, n) + "…" : s;
        }

        public object Install(string name, string version)
        {
            var dyn = DynamoVersion();
            string root = PackagesFolder();
            var installed = new List<string>();
            var skipped = new List<string>();
            InstallOne(name, version, dyn, root, installed, skipped, new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
            var loaded = TryLoad(root, installed);
            return new Dictionary<string, object>
            {
                ["installed"] = installed,
                ["already_installed"] = skipped,
                ["folder"] = root,
                ["loaded_now"] = loaded,
                ["next"] = loaded ? "The package's nodes are in the library now; search_nodes will find them." : "Restart Dynamo (close and reopen it in Revit) to load the new package, then search_nodes will find its nodes.",
            };
        }

        private void InstallOne(string name, string version, Version dyn, string root, List<string> installed, List<string> skipped, HashSet<string> seen, int depth)
        {
            if (depth > 8 || !seen.Add(name)) return;
            var pkg = All(false).FirstOrDefault(p => string.Equals(S(p, "name"), name, StringComparison.OrdinalIgnoreCase));
            if (pkg == null) throw new ToolError("No package named '" + name + "' on the Dynamo Package Manager. Use search_packages.");
            string exactName = S(pkg, "name");
            if (Installed(root, exactName)) { skipped.Add(exactName); return; }
            var ver = BestVersion(pkg, dyn, version);
            if (ver == null)
                throw new ToolError(version != null
                    ? "'" + exactName + "' has no version " + version + "."
                    : "'" + exactName + "' has no version made for Dynamo " + dyn.Major + ".x up to " + dyn + ".");

            // Dependencies first.
            object ids, vers;
            ver.TryGetValue("full_dependency_ids", out ids);
            ver.TryGetValue("full_dependency_versions", out vers);
            var depIds = (ids as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            var depVers = (vers as List<object> ?? new List<object>()).Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList();
            for (int i = 0; i < depIds.Count; i++)
            {
                string depName = S(depIds[i], "name");
                if (string.IsNullOrEmpty(depName) || string.Equals(depName, exactName, StringComparison.OrdinalIgnoreCase)) continue;
                InstallOne(depName, i < depVers.Count ? depVers[i] : null, dyn, root, installed, skipped, seen, depth + 1);
            }

            string url = S(ver, "url");
            if (string.IsNullOrEmpty(url)) throw new ToolError("'" + exactName + "' " + S(ver, "version") + " has no download link.");
            string temp = Path.Combine(Path.GetTempPath(), "DynamoMCP-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string zip = Path.Combine(temp, "package.zip");
                try
                {
                    if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = Server.TrimEnd('/') + "/" + url.TrimStart('/');
                    File.WriteAllBytes(zip, Fetch(url));
                }
                catch (Exception e) { throw new ToolError("Downloading '" + exactName + "' failed: " + e.Message); }

                string unpacked = Path.Combine(temp, "x");
                ExtractSafely(zip, unpacked);
                // The package folder is the one holding pkg.json (the zip's root or one level down).
                string pkgDir = File.Exists(Path.Combine(unpacked, "pkg.json"))
                    ? unpacked
                    : Directory.GetDirectories(unpacked).FirstOrDefault(dir => File.Exists(Path.Combine(dir, "pkg.json")));
                if (pkgDir == null) throw new ToolError("The download for '" + exactName + "' has no pkg.json; not installing it.");
                string target = Path.Combine(root, exactName);
                Directory.Move(pkgDir, target);
                installed.Add(exactName + " " + S(ver, "version"));
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
        }

        /// <summary>Unzip, refusing entries that would land outside the folder.</summary>
        private static void ExtractSafely(string zip, string folder)
        {
            string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(root);
            using (var archive = ZipFile.OpenRead(zip))
            {
                foreach (var entry in archive.Entries)
                {
                    string dest = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new ToolError("The package archive has an unsafe path (" + entry.FullName + "); not installing it.");
                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    entry.ExtractToFile(dest, true);
                }
            }
        }

        /// <summary>Best effort: ask Dynamo's package loader to load the new folders now. False means restart Dynamo.</summary>
        private bool TryLoad(string root, List<string> installed)
        {
            if (installed.Count == 0) return false;
            try
            {
                return _d.Ui(() =>
                {
                    object loader = null;
                    foreach (var ext in R.Seq(R.Get(R.Get(_d.Model, "ExtensionManager"), "Extensions")))
                    {
                        loader = R.Get(ext, "PackageLoader");
                        if (loader != null) break;
                    }
                    if (loader == null) return false;
                    var packages = new List<object>();
                    foreach (var item in installed)
                    {
                        string folder = Path.Combine(root, item.Substring(0, item.LastIndexOf(' ')));
                        object pkg;
                        if (R.TryCall(loader, "ScanPackageDirectory", out pkg, folder) && pkg != null) packages.Add(pkg);
                    }
                    if (packages.Count == 0) return false;
                    var listType = typeof(List<>).MakeGenericType(packages[0].GetType());
                    var list = (System.Collections.IList)Activator.CreateInstance(listType);
                    foreach (var p in packages) list.Add(p);
                    object ignored;
                    bool ok = R.TryCall(loader, "LoadPackages", out ignored, list);
                    if (ok) _d.Library(true);
                    return ok;
                }, 120);
            }
            catch
            {
                return false;
            }
        }
    }
}
