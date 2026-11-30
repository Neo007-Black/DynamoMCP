using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DynamoMCP
{
    /// <summary>
    /// What the person's own .dyn scripts know: which nodes they use, how those are wired, their Python and
    /// Code Block code, input names and group titles. Folders come from rules.json "knowledge_folders".
    /// Files are re-read only when they change. Dynamo 2.x+ graphs are JSON; 1.x (XML) graphs are skipped.
    /// </summary>
    internal sealed class Knowledge
    {
        internal sealed class Node
        {
            public string Id, Name, Type, Kind, Code;
            /// <summary>"Clockwork for Dynamo 2.x 2.3.0" for package nodes, null for built-in ones.</summary>
            public string Package;
            public bool IsInput;
            public List<string> InPortIds = new List<string>(), OutPortIds = new List<string>();
            public List<string> InPortNames = new List<string>(), OutPortNames = new List<string>();
        }

        internal sealed class Script
        {
            public string Path, Name, Description, Problem;
            public DateTime Stamp;
            public List<Node> Nodes = new List<Node>();
            public List<KeyValuePair<string, string>> Wires = new List<KeyValuePair<string, string>>(); // port id -> port id
            public List<KeyValuePair<string, List<string>>> Groups = new List<KeyValuePair<string, List<string>>>();
            public string Text; // lower-case search text
            /// <summary>Full text of a Markdown guide (.md); null for .dyn graphs.</summary>
            public string Guide;
            public List<string> Packages = new List<string>();
        }

        private readonly Dictionary<string, Script> _scripts = new Dictionary<string, Script>(StringComparer.OrdinalIgnoreCase);
        private readonly object _gate = new object();
        private const int MaxFiles = 3000;
        private const long MaxBytes = 20 * 1024 * 1024;

        public List<Script> Scripts(out List<string> folders, out int skipped)
        {
            folders = Rules.Current().KnowledgeFolders;
            skipped = 0;
            lock (_gate)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var folder in folders)
                {
                    if (!Directory.Exists(folder)) continue;
                    IEnumerable<string> files;
                    try
                    {
                        files = Directory.EnumerateFiles(folder, "*.dyn", SearchOption.AllDirectories)
                            .Concat(Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories)).Take(MaxFiles);
                    }
                    catch { continue; }
                    foreach (var f in files)
                    {
                        seen.Add(f);
                        DateTime stamp;
                        try { stamp = File.GetLastWriteTimeUtc(f); } catch { continue; }
                        Script s;
                        if (_scripts.TryGetValue(f, out s) && s.Stamp == stamp) continue;
                        _scripts[f] = Load(f, stamp);
                    }
                }
                foreach (var gone in _scripts.Keys.Where(k => !seen.Contains(k)).ToList()) _scripts.Remove(gone);
                skipped = _scripts.Values.Count(s => s.Problem != null);
                return _scripts.Values.Where(s => s.Problem == null).OrderBy(s => s.Name).ToList();
            }
        }

        private static string S(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }

        private static List<Dictionary<string, object>> L(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
        }

        /// <summary>A Markdown guide: general how-to guidance (no nodes). Title = first "# " heading.</summary>
        private static Script LoadGuide(string path, DateTime stamp)
        {
            var s = new Script { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), Stamp = stamp };
            try
            {
                if (new FileInfo(path).Length > MaxBytes) { s.Problem = "too large"; return s; }
                string text = File.ReadAllText(path);
                s.Guide = text;
                var lines = text.Replace("\r", "").Split('\n');
                var title = lines.FirstOrDefault(l => l.StartsWith("# "));
                if (title != null) s.Name = title.Substring(2).Trim();
                s.Description = lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("#"));
                s.Text = (s.Name + "\n" + text).ToLowerInvariant();
            }
            catch (Exception e) { s.Problem = e.Message; }
            return s;
        }

        private static Script Load(string path, DateTime stamp)
        {
            if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return LoadGuide(path, stamp);
            var s = new Script { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), Stamp = stamp };
            try
            {
                if (new FileInfo(path).Length > MaxBytes) { s.Problem = "too large"; return s; }
                string text = File.ReadAllText(path);
                if (!text.TrimStart().StartsWith("{")) { s.Problem = "Dynamo 1.x (XML) graph"; return s; }
                var root = Json.Parse(text) as Dictionary<string, object>;
                if (root == null) { s.Problem = "not a graph"; return s; }
                s.Description = S(root, "Description");

                var views = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
                object view;
                root.TryGetValue("View", out view);
                var viewD = view as Dictionary<string, object>;
                foreach (var nv in L(viewD, "NodeViews"))
                {
                    string id = S(nv, "Id");
                    if (id != null) views[id] = nv;
                }

                // Which package each node comes from (Dynamo 2.x+ files list this per package).
                var packageOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var dep in L(root, "NodeLibraryDependencies"))
                {
                    if (!string.Equals(S(dep, "ReferenceType"), "Package", StringComparison.OrdinalIgnoreCase)) continue;
                    string label = (S(dep, "Name") ?? "?") + " " + (S(dep, "Version") ?? "");
                    s.Packages.Add(label.Trim());
                    object ids;
                    dep.TryGetValue("Nodes", out ids);
                    foreach (var id in (ids as List<object> ?? new List<object>())) packageOf[Convert.ToString(id, CultureInfo.InvariantCulture)] = label.Trim();
                }

                foreach (var n in L(root, "Nodes"))
                {
                    string id = S(n, "Id") ?? "";
                    Dictionary<string, object> nv;
                    views.TryGetValue(id, out nv);
                    string concrete = S(n, "ConcreteType") ?? "";
                    bool isInput = false;
                    object inp;
                    if (nv != null && nv.TryGetValue("IsSetAsInput", out inp) && inp is bool flag) isInput = flag;
                    var node = new Node
                    {
                        Id = id,
                        Kind = S(n, "NodeType") ?? "",
                        Type = S(n, "FunctionSignature") ?? concrete.Split(',')[0],
                        Name = S(nv, "Name") ?? S(n, "Name") ?? "",
                        Code = S(n, "Code"),
                        IsInput = isInput,
                    };
                    foreach (var p in L(n, "Inputs")) { node.InPortIds.Add(S(p, "Id") ?? ""); node.InPortNames.Add(S(p, "Name") ?? ""); }
                    foreach (var p in L(n, "Outputs")) { node.OutPortIds.Add(S(p, "Id") ?? ""); node.OutPortNames.Add(S(p, "Name") ?? ""); }
                    string pkg;
                    if (packageOf.TryGetValue(id, out pkg)) node.Package = pkg;
                    // Custom nodes are stored by GUID; their display name is the useful type.
                    Guid ignoredGuid;
                    if (Guid.TryParse(node.Type ?? "", out ignoredGuid) && node.Name != "") node.Type = node.Name + (pkg != null ? " [" + pkg + "]" : " [custom node]");
                    s.Nodes.Add(node);
                }
                foreach (var c in L(root, "Connectors"))
                {
                    string a = S(c, "Start"), b2 = S(c, "End");
                    if (a != null && b2 != null) s.Wires.Add(new KeyValuePair<string, string>(a, b2));
                }
                foreach (var g in L(viewD, "Annotations"))
                {
                    object ids;
                    g.TryGetValue("Nodes", out ids);
                    var list = (ids as List<object> ?? new List<object>()).Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList();
                    string title = S(g, "Title") ?? "";
                    if (title.StartsWith("<Click here", StringComparison.OrdinalIgnoreCase)) title = ""; // Dynamo's placeholder
                    s.Groups.Add(new KeyValuePair<string, List<string>>(title, list));
                }

                var parts = new List<string> { s.Name, s.Description ?? "", string.Join(" ", s.Packages) };
                parts.AddRange(s.Groups.Select(g => g.Key));
                parts.AddRange(s.Nodes.Select(n => n.Name + " " + n.Type));
                parts.AddRange(s.Nodes.Where(n => n.Code != null).Select(n => n.Code.Length > 4000 ? n.Code.Substring(0, 4000) : n.Code));
                s.Text = string.Join("\n", parts).ToLowerInvariant();
            }
            catch (Exception e)
            {
                s.Problem = e.Message;
            }
            return s;
        }

        // ------------------------------------------------------------ queries

        private static string Short(string type)
        {
            if (string.IsNullOrEmpty(type)) return type;
            if (type.Contains(" [")) return type; // custom/package node: already "Name [package]"
            int at = type.IndexOf('@');
            string t = at > 0 ? type.Substring(0, at) : type;
            var bits = t.Split('.');
            return bits.Length >= 2 ? bits[bits.Length - 2] + "." + bits[bits.Length - 1] : t;
        }

        private static bool IsPython(Node n) => n.Kind.IndexOf("Python", StringComparison.OrdinalIgnoreCase) >= 0 || n.Type.IndexOf("PythonNode", StringComparison.Ordinal) >= 0;
        private static bool IsCodeBlock(Node n) => n.Kind.IndexOf("CodeBlock", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Nodes that say what a script does (not inputs, Watch, Code Block or Python).</summary>
        private static bool Meaningful(Node n)
        {
            if (IsPython(n) || IsCodeBlock(n) || n.Kind.EndsWith("InputNode", StringComparison.Ordinal)) return false;
            return !(n.Type ?? "").StartsWith("CoreNodeModels.Watch", StringComparison.Ordinal);
        }

        private static Dictionary<string, object> Overview(Script s)
        {
            if (s.Guide != null)
            {
                var g = new Dictionary<string, object> { ["guide"] = s.Name, ["file"] = s.Path };
                if (!string.IsNullOrWhiteSpace(s.Description)) g["summary"] = s.Description;
                g["next"] = "knowledge_get_script with this name returns the full guide.";
                return g;
            }
            var d = new Dictionary<string, object>
            {
                ["script"] = s.Name,
                ["file"] = s.Path,
                ["nodes"] = s.Nodes.Count,
            };
            if (!string.IsNullOrWhiteSpace(s.Description)) d["description"] = s.Description;
            var inputs = s.Nodes.Where(n => n.IsInput).Select(n => n.Name).Where(x => x != "").Take(20).ToList();
            if (inputs.Count > 0) d["inputs"] = inputs;
            var groups = s.Groups.Select(g => g.Key).Where(x => x != "").Take(20).ToList();
            if (groups.Count > 0) d["groups"] = groups;
            d["main_nodes"] = s.Nodes.Where(Meaningful)
                .GroupBy(n => Short(n.Type)).OrderByDescending(g => g.Count()).Take(15).Select(g => g.Key).ToList();
            int py = s.Nodes.Count(IsPython);
            if (py > 0) d["python_nodes"] = py;
            if (s.Packages.Count > 0) d["packages"] = s.Packages;
            return d;
        }

        public object Search(string query, int limit)
        {
            List<string> folders; int skipped;
            var all = Scripts(out folders, out skipped);
            if (folders.Count == 0)
                return new Dictionary<string, object> { ["note"] = "No knowledge folders are set. Add folders of .dyn scripts or .md guides to \"knowledge_folders\" in " + Rules.FilePath + "." };
            var words = (query ?? "").ToLowerInvariant().Split(new[] { ' ', ',', '.' }, StringSplitOptions.RemoveEmptyEntries);
            var hits = all
                .Select(s => new { s, score = words.Sum(w => Count(s.Text, w)) + words.Count(w => s.Name.ToLowerInvariant().Contains(w)) * 20 })
                .Where(x => words.Length == 0 || x.score > 0)
                .OrderByDescending(x => x.score)
                .Take(Math.Max(1, limit))
                .Select(x => Overview(x.s))
                .ToList();
            return new Dictionary<string, object>
            {
                ["folders"] = folders,
                ["scripts_indexed"] = all.Count,
                ["unreadable"] = skipped,
                ["results"] = hits,
                ["next"] = "knowledge_get_script shows one script's steps, wiring and code; knowledge_node_usage shows how a node is used across scripts.",
            };
        }

        private static int Count(string hay, string word)
        {
            int n = 0, i = 0;
            while (n < 50 && (i = hay.IndexOf(word, i, StringComparison.Ordinal)) >= 0) { n++; i += word.Length; }
            return n;
        }

        private Script Find(string name)
        {
            List<string> folders; int skipped;
            var all = Scripts(out folders, out skipped);
            var s = all.FirstOrDefault(x => string.Equals(x.Path, name, StringComparison.OrdinalIgnoreCase))
                    ?? all.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? all.FirstOrDefault(x => x.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
            if (s == null) throw new ToolError("No indexed script matches '" + name + "'. Use knowledge_search.");
            return s;
        }

        /// <summary>One script as steps: groups, nodes (with short ids), wires and code.</summary>
        public object GetScript(string name, bool includeCode)
        {
            var s = Find(name);
            if (s.Guide != null)
                return new Dictionary<string, object>
                {
                    ["guide"] = s.Name,
                    ["file"] = s.Path,
                    ["text"] = s.Guide.Length > 20000 ? s.Guide.Substring(0, 20000) + "\n…" : s.Guide,
                    ["note"] = "General guidance, not an exact graph: follow its approach with the person's node rules.",
                };
            var portOwner = new Dictionary<string, Tuple<Node, int, bool>>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in s.Nodes)
            {
                for (int i = 0; i < n.InPortIds.Count; i++) portOwner[n.InPortIds[i]] = Tuple.Create(n, i, true);
                for (int i = 0; i < n.OutPortIds.Count; i++) portOwner[n.OutPortIds[i]] = Tuple.Create(n, i, false);
            }
            string Sid(Node n) => n.Id.Length >= 6 ? n.Id.Substring(0, 6) : n.Id;
            var nodes = s.Nodes.Select(n =>
            {
                var d = new Dictionary<string, object> { ["id"] = Sid(n), ["name"] = n.Name, ["type"] = n.Type };
                if (n.Package != null) d["package"] = n.Package;
                if (n.IsInput) d["input"] = true;
                if (n.Code != null && (includeCode || IsCodeBlock(n)))
                    d["code"] = n.Code.Length > 6000 ? n.Code.Substring(0, 6000) + "\n# …" : n.Code;
                else if (n.Code != null) d["code_lines"] = n.Code.Split('\n').Length;
                return d;
            }).ToList();
            var wires = s.Wires.Select(w =>
            {
                Tuple<Node, int, bool> a, b;
                if (!portOwner.TryGetValue(w.Key, out a) || !portOwner.TryGetValue(w.Value, out b)) return null;
                string an = a.Item2 < a.Item1.OutPortNames.Count ? a.Item1.OutPortNames[a.Item2] : a.Item2.ToString(CultureInfo.InvariantCulture);
                string bn = b.Item2 < b.Item1.InPortNames.Count ? b.Item1.InPortNames[b.Item2] : b.Item2.ToString(CultureInfo.InvariantCulture);
                return Sid(a.Item1) + "." + an + " -> " + Sid(b.Item1) + "." + bn;
            }).Where(x => x != null).ToList();
            var byId = s.Nodes.ToDictionary(n => n.Id, n => n, StringComparer.OrdinalIgnoreCase);
            var groups = s.Groups.Select(g => new Dictionary<string, object>
            {
                ["title"] = g.Key,
                ["nodes"] = g.Value.Where(byId.ContainsKey).Select(id => Sid(byId[id])).ToList(),
            }).ToList();
            var result = Overview(s);
            result["groups"] = groups;
            result["node_list"] = nodes;
            result["wires"] = wires;
            return result;
        }

        /// <summary>How the person uses a node: in which scripts, and what usually feeds it and what it feeds.</summary>
        public object NodeUsage(string node, int limit)
        {
            List<string> folders; int skipped;
            var all = Scripts(out folders, out skipped);
            string q = node.Trim().ToLowerInvariant();
            var scripts = new List<string>();
            var feeds = new Dictionary<string, int>();
            var fedBy = new Dictionary<string, int>();
            int uses = 0;
            foreach (var s in all)
            {
                var owner = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
                foreach (var n in s.Nodes) { foreach (var p in n.InPortIds) owner[p] = n; foreach (var p in n.OutPortIds) owner[p] = n; }
                var matches = s.Nodes.Where(n => n.Type.ToLowerInvariant().Contains(q) || n.Name.ToLowerInvariant() == q).ToList();
                if (matches.Count == 0) continue;
                uses += matches.Count;
                scripts.Add(s.Name);
                var ids = new HashSet<Node>(matches);
                foreach (var w in s.Wires)
                {
                    Node a, b;
                    if (!owner.TryGetValue(w.Key, out a) || !owner.TryGetValue(w.Value, out b)) continue;
                    if (ids.Contains(a)) Bump(feeds, Short(b.Type) ?? b.Name);
                    if (ids.Contains(b)) Bump(fedBy, Short(a.Type) ?? a.Name);
                }
            }
            return new Dictionary<string, object>
            {
                ["node"] = node,
                ["uses"] = uses,
                ["scripts"] = scripts.Take(Math.Max(1, limit)).ToList(),
                ["usually_fed_by"] = fedBy.OrderByDescending(x => x.Value).Take(10).Select(x => x.Key + " (" + x.Value + ")").ToList(),
                ["usually_feeds"] = feeds.OrderByDescending(x => x.Value).Take(10).Select(x => x.Key + " (" + x.Value + ")").ToList(),
            };
        }

        private static void Bump(Dictionary<string, int> d, string k)
        {
            if (string.IsNullOrEmpty(k)) return;
            int v;
            d.TryGetValue(k, out v);
            d[k] = v + 1;
        }

        /// <summary>The person's habits across all scripts: most used nodes, Python share, common group titles.</summary>
        public object Summary()
        {
            List<string> folders; int skipped;
            var all = Scripts(out folders, out skipped);
            var nodes = all.SelectMany(s => s.Nodes).ToList();
            return new Dictionary<string, object>
            {
                ["folders"] = folders,
                ["scripts"] = all.Count(x => x.Guide == null),
                ["guides"] = all.Where(x => x.Guide != null).Select(x => x.Name).ToList(),
                ["unreadable"] = skipped,
                ["nodes_total"] = nodes.Count,
                ["packages_used"] = all.SelectMany(s => s.Packages.Select(p => p.Split(' ').Length > 1 ? p.Substring(0, p.LastIndexOf(' ')) : p).Distinct()).GroupBy(p => p).OrderByDescending(g => g.Count()).Take(25).Select(g => g.Key + " (" + g.Count() + " scripts)").ToList(),
                ["most_used_nodes"] = nodes.Where(Meaningful).GroupBy(n => Short(n.Type)).OrderByDescending(g => g.Count()).Take(30).Select(g => g.Key + " (" + g.Count() + ")").ToList(),
                ["python_nodes"] = nodes.Count(IsPython),
                ["code_blocks"] = nodes.Count(IsCodeBlock),
                ["common_group_titles"] = all.Where(s => s.Guide == null).SelectMany(s => s.Groups.Select(g => g.Key)).Where(t => t != "").GroupBy(t => t, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(20).Select(g => g.Key + " (" + g.Count() + ")").ToList(),
            };
        }
    }
}
