using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dynamo.Graph.Connectors;
using Dynamo.Graph.Nodes;
using Dynamo.Graph.Workspaces;
using Dynamo.Models;
using Dynamo.ViewModels;
using Dynamo.Wpf.Extensions;

namespace DynamoMCP
{
    /// <summary>
    /// Everything that touches Dynamo. All reads and edits run on Dynamo's UI thread through <see cref="Ui{T}"/>.
    /// Edits go through Dynamo's recordable commands (the same path as the mouse), so they land on the
    /// undo stack. Commands are built by name with late binding, because their constructors differ
    /// between Dynamo 2.0 and 3.x.
    /// </summary>
    internal sealed class Dyn
    {
        public readonly ViewLoadedParams P;
        public readonly DynamoViewModel VM;
        private readonly Dispatcher _ui;
        private ManualResetEventSlim _evaluated;

        public const int MaxListItems = 50;
        public const int MaxDepth = 4;

        public Dyn(ViewLoadedParams p)
        {
            P = p;
            VM = p.DynamoWindow.DataContext as DynamoViewModel;
            if (VM == null) throw new InvalidOperationException("Dynamo's main window has no DynamoViewModel.");
            _ui = p.DynamoWindow.Dispatcher;
        }

        public DynamoModel Model => VM.Model;
        public WorkspaceModel Ws => Model.CurrentWorkspace;
        public HomeWorkspaceModel Home => Model.Workspaces.OfType<HomeWorkspaceModel>().FirstOrDefault();

        /// <summary>Dynamo's version: DynamoModel.Version / AppVersion where present, else DynamoCore.dll's file version.</summary>
        public string DynamoVersion()
        {
            string v = R.Str(Model, "Version") ?? R.Str(Model, "AppVersion");
            if (!string.IsNullOrEmpty(v)) return v;
            try
            {
                string path = typeof(DynamoModel).Assembly.Location;
                string file = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion;
                if (!string.IsNullOrEmpty(file)) return file;
            }
            catch { }
            return typeof(DynamoModel).Assembly.GetName().Version.ToString();
        }

        public void Log(string message)
        {
            try { R.Call(R.Get(Model, "Logger"), "Log", message); } catch { }
        }

        // ---------------------------------------------------------------- threading

        /// <summary>Run on Dynamo's UI thread, with a deadline so a modal dialog can't hang the client.</summary>
        public T Ui<T>(Func<T> f, int seconds = 60)
        {
            if (_ui.CheckAccess()) return f();
            T result = default(T);
            Exception error = null;
            var op = _ui.BeginInvoke(new Action(() =>
            {
                try { result = f(); }
                catch (Exception e) { error = e; }
            }));
            var status = op.Wait(TimeSpan.FromSeconds(seconds));
            if (status != DispatcherOperationStatus.Completed)
            {
                op.Abort();
                throw new ToolError("Dynamo didn't respond within " + seconds + " s. If a dialog is open in Dynamo or Revit, close it and try again.");
            }
            if (error != null)
            {
                if (error is System.Reflection.TargetInvocationException && error.InnerException != null) error = error.InnerException;
                if (error is ToolError) throw error;
                throw new ToolError(error.Message);
            }
            return result;
        }

        public void Ui(Action a, int seconds = 60)
        {
            Ui(() => { a(); return 0; }, seconds);
        }

        // ---------------------------------------------------------------- commands

        /// <summary>Build a DynamoModel.&lt;name&gt; recordable command from the first constructor that fits.</summary>
        public object Cmd(string name, params object[] args)
        {
            var t = typeof(DynamoModel).GetNestedType(name, System.Reflection.BindingFlags.Public);
            if (t == null) throw new ToolError("This Dynamo version has no " + name + ".");
            var cmd = R.New(t, args);
            if (cmd == null) throw new ToolError("This Dynamo version's " + name + " takes different arguments.");
            return cmd;
        }

        /// <summary>Try several argument lists for a command, for constructors that changed between versions.</summary>
        public object CmdAny(string name, params object[][] argLists)
        {
            ToolError last = null;
            foreach (var a in argLists)
            {
                try { return Cmd(name, a); }
                catch (ToolError e) { last = e; }
            }
            throw last ?? new ToolError("No usable " + name + ".");
        }

        public void Exec(object command)
        {
            object ignored;
            if (!R.TryCall(Model, "ExecuteCommand", out ignored, command))
                throw new ToolError("Dynamo refused the command " + command.GetType().Name + ".");
        }

        // ---------------------------------------------------------------- lookup

        public List<NodeModel> Nodes => Ws.Nodes.ToList();

        public NodeModel Node(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ToolError("A node id is required.");
            id = id.Trim();
            var nodes = Nodes;
            Guid g;
            if (Guid.TryParse(id, out g))
            {
                var exact = nodes.FirstOrDefault(n => n.GUID == g);
                if (exact != null) return exact;
            }
            string compact = id.Replace("-", "").ToLowerInvariant();
            if (compact.Length >= 4 && compact.All(Uri.IsHexDigit))
            {
                var byPrefix = nodes.Where(n => n.GUID.ToString("N").StartsWith(compact, StringComparison.Ordinal)).ToList();
                if (byPrefix.Count == 1) return byPrefix[0];
            }
            var byName = nodes.Where(n => string.Equals(n.Name, id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byName.Count == 1) return byName[0];
            if (byName.Count > 1) throw new ToolError(byName.Count + " nodes are named '" + id + "'. Use the node id from get_graph.");
            throw new ToolError("No node '" + id + "' in the open graph. Call get_graph to see node ids.");
        }

        public static string PortName(PortModel p)
        {
            return R.Str(p, "Name") ?? R.Str(p, "PortName") ?? "";
        }

        /// <summary>Resolve a port given as an index (number or numeric string) or a name.</summary>
        public int Port(NodeModel n, object spec, bool input)
        {
            var ports = (input ? n.InPorts : n.OutPorts).ToList();
            string side = input ? "input" : "output";
            if (ports.Count == 0) throw new ToolError("Node '" + n.Name + "' has no " + side + " ports.");
            if (spec == null) return 0;
            string s = Convert.ToString(spec, CultureInfo.InvariantCulture).Trim();
            int idx;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx))
            {
                if (idx < 0 || idx >= ports.Count)
                    throw new ToolError("Node '" + n.Name + "' has " + ports.Count + " " + side + " port(s) (0-" + (ports.Count - 1) + "): " + PortList(ports) + ".");
                return idx;
            }
            for (int i = 0; i < ports.Count; i++)
                if (string.Equals(PortName(ports[i]), s, StringComparison.OrdinalIgnoreCase)) return i;
            for (int i = 0; i < ports.Count; i++)
                if (PortName(ports[i]).StartsWith(s, StringComparison.OrdinalIgnoreCase)) return i;
            throw new ToolError("Node '" + n.Name + "' has no " + side + " port '" + s + "'. Its " + side + "s: " + PortList(ports) + ".");
        }

        private static string PortList(List<PortModel> ports)
        {
            return string.Join(", ", ports.Select((p, i) => i + "=" + PortName(p)));
        }

        // ---------------------------------------------------------------- describing nodes

        public static string NodeType(NodeModel n)
        {
            string mangled = R.Str(R.Get(R.Get(n, "Controller"), "Definition"), "MangledName");
            if (!string.IsNullOrEmpty(mangled)) return mangled;
            string creation = R.Str(n, "CreationName");
            if (!string.IsNullOrEmpty(creation)) return creation;
            return n.GetType().FullName;
        }

        public static List<string> Messages(NodeModel n)
        {
            var list = new List<string>();
            foreach (var info in R.Seq(R.Get(n, "Infos")))
            {
                string m = R.Str(info, "Message");
                if (!string.IsNullOrWhiteSpace(m)) list.Add((R.Str(info, "State") ?? "Info") + ": " + m.Trim());
            }
            if (list.Count == 0)
            {
                string tip = R.Str(n, "ToolTipText");
                if (!string.IsNullOrWhiteSpace(tip)) list.Add(tip.Trim());
            }
            return list;
        }

        public static string State(NodeModel n)
        {
            return R.Str(n, "State") ?? "Unknown";
        }

        public static bool IsProblem(NodeModel n, out bool isError)
        {
            string s = State(n);
            isError = s.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0;
            return isError || s.IndexOf("Warning", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsCodeBlock(NodeModel n) => n.GetType().Name.Contains("CodeBlock");
        public static bool IsPython(NodeModel n) => n.GetType().Name.Contains("PythonNode") || n.GetType().Name.Contains("PythonStringNode");
        public static bool IsWatch(NodeModel n) => n.GetType().Name.StartsWith("Watch", StringComparison.Ordinal);

        public static string Code(NodeModel n)
        {
            if (IsCodeBlock(n)) return R.Str(n, "Code");
            if (IsPython(n)) return R.Str(n, "Script") ?? R.Str(n, "ScriptContent");
            return null;
        }

        /// <summary>The value an input node holds (Number, String, Boolean, sliders, file paths...).</summary>
        public static Dictionary<string, object> InputSettings(NodeModel n)
        {
            if (n.InPorts.Count > 0 && !n.GetType().Name.Contains("Slider")) return null;
            if (!R.HasProp(n, "Value")) return null;
            var d = new Dictionary<string, object> { ["value"] = Scalar(R.Get(n, "Value")) };
            foreach (var k in new[] { "Min", "Max", "Step" })
                if (R.HasProp(n, k)) d[k.ToLowerInvariant()] = Scalar(R.Get(n, k));
            return d;
        }

        public Dictionary<string, object> Summary(NodeModel n, bool ports = true)
        {
            var d = new Dictionary<string, object>
            {
                ["id"] = n.GUID.ToString(),
                ["name"] = n.Name,
                ["type"] = NodeType(n),
                ["x"] = Math.Round(n.X),
                ["y"] = Math.Round(n.Y),
                ["state"] = State(n),
            };
            var msgs = Messages(n);
            if (msgs.Count > 0) d["messages"] = msgs;
            var input = InputSettings(n);
            if (input != null) d["input"] = input;
            string code = Code(n);
            if (code != null) d["code"] = code;
            if (R.Get(n, "IsFrozen") is bool frozen && frozen) d["frozen"] = true;
            string lacing = R.Str(n, "ArgumentLacing");
            if (!string.IsNullOrEmpty(lacing) && lacing != "Disabled" && lacing != "Auto") d["lacing"] = lacing;
            if (ports)
            {
                d["inputs"] = n.InPorts.Select((p, i) => PortInfo(p, i, true)).ToList();
                d["outputs"] = n.OutPorts.Select((p, i) => PortInfo(p, i, false)).ToList();
            }
            return d;
        }

        private static Dictionary<string, object> PortInfo(PortModel p, int index, bool input)
        {
            var d = new Dictionary<string, object> { ["index"] = index, ["name"] = PortName(p) };
            var links = p.Connectors.Select(c => input
                    ? c.Start.Owner.GUID.ToString().Substring(0, 8) + ":" + c.Start.Index
                    : c.End.Owner.GUID.ToString().Substring(0, 8) + ":" + c.End.Index)
                .ToList();
            if (links.Count > 0) d[input ? "from" : "to"] = links;
            if (input && links.Count == 0 && R.Get(p, "UsingDefaultValue") is bool def && def) d["default"] = true;
            return d;
        }

        // ---------------------------------------------------------------- values

        public object Value(NodeModel n)
        {
            int budget = 2000;
            return Mirror(R.Get(n, "CachedValue"), 0, ref budget);
        }

        private static object Mirror(object md, int depth, ref int budget)
        {
            if (md == null) return null;
            if (--budget < 0) return "…";
            if (R.Get(md, "IsCollection") is bool isList && isList)
            {
                var items = R.Call(md, "GetElements") as IEnumerable;
                var list = new List<object>();
                int total = 0;
                if (items != null)
                {
                    foreach (var e in items)
                    {
                        total++;
                        if (list.Count >= MaxListItems || budget <= 0) continue;
                        if (depth + 1 >= MaxDepth)
                        {
                            list.Add(R.Get(e, "IsCollection") is bool inner && inner ? "[list]" : Mirror(e, depth + 1, ref budget));
                            continue;
                        }
                        list.Add(Mirror(e, depth + 1, ref budget));
                    }
                }
                if (total > list.Count) list.Add("… " + (total - list.Count) + " more (" + total + " items)");
                return list;
            }
            if (R.Get(md, "IsNull") is bool isNull && isNull) return null;
            object data = R.Get(md, "Data");
            if (data != null && data.GetType().Name.Contains("Dictionary") && data is IEnumerable)
            {
                // DesignScript dictionaries: show keys and values.
                var keys = R.Seq(R.Get(data, "Keys")).Cast<object>().Take(MaxListItems).ToList();
                if (keys.Count > 0)
                {
                    var d = new Dictionary<string, object>();
                    foreach (var k in keys)
                    {
                        object v;
                        R.TryCall(data, "ValueAtKey", out v, k);
                        d[Convert.ToString(k, CultureInfo.InvariantCulture)] = Scalar(v);
                    }
                    return d;
                }
            }
            return data != null ? Scalar(data) : R.Str(md, "StringData");
        }

        public static object Scalar(object v)
        {
            switch (v)
            {
                case null: return null;
                case bool _: return v;
                case string s: return s.Length > 1000 ? s.Substring(0, 1000) + "…" : s;
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? (object)d.ToString(CultureInfo.InvariantCulture) : d;
                case float _:
                case int _:
                case long _:
                case short _:
                case byte _:
                case decimal _:
                    return v;
                default:
                    string t;
                    try { t = Convert.ToString(v, CultureInfo.InvariantCulture); }
                    catch { t = v.GetType().Name; }
                    return t != null && t.Length > 300 ? t.Substring(0, 300) + "…" : t;
            }
        }

        // ---------------------------------------------------------------- library

        public sealed class LibEntry
        {
            public object Raw;
            public string Name, FullName, Category, Creation, Description;
            /// <summary>"built-in", "package" or "custom node".</summary>
            public string Source = "built-in";
            public bool BuiltIn => Source == "built-in";

            public Dictionary<string, object> Describe(bool details)
            {
                var d = new Dictionary<string, object> { ["name"] = FullName ?? Name, ["create_with"] = Creation, ["source"] = Source };
                if (!string.IsNullOrEmpty(Description)) d["description"] = Description.Length > 200 && !details ? Description.Substring(0, 200) + "…" : Description;
                var inputs = new List<object>();
                foreach (var t in Params(Raw, "InputParameters"))
                {
                    string n = R.Str(t, "Item1"), ty = R.Str(t, "Item2");
                    if (n != null) inputs.Add(string.IsNullOrEmpty(ty) ? n : n + ": " + ty);
                }
                if (inputs.Count > 0) d["inputs"] = inputs;
                var outputs = Params(Raw, "OutputParameters").Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)).ToList();
                if (outputs.Count > 0) d["outputs"] = outputs;
                return d;
            }

            /// <summary>An entry's parameter list; computing it can throw for broken library entries.</summary>
            public static List<object> Params(object raw, string name)
            {
                try { return R.Seq(R.Get(raw, name)).Cast<object>().ToList(); }
                catch { return new List<object>(); }
            }
        }

        private List<LibEntry> _library;

        public List<LibEntry> Library(bool refresh = false)
        {
            if (_library != null && !refresh) return _library;
            object search = R.Get(Model, "SearchModel") ?? R.Get(R.Get(VM, "SearchViewModel"), "Model");
            var raw = R.Get(search, "SearchEntries") ?? R.Get(search, "Entries");
            var list = new List<LibEntry>();
            foreach (var e in R.Seq(raw))
            {
                if (R.Get(e, "IsVisibleInSearch") is bool visible && !visible) continue;
                var entry = new LibEntry
                {
                    Raw = e,
                    Name = R.Str(e, "Name"),
                    FullName = R.Str(e, "FullName"),
                    Category = R.Str(e, "FullCategoryName"),
                    Creation = R.Str(e, "CreationName")
                               ?? R.Str(R.Get(e, "Descriptor"), "MangledName")
                               ?? R.Str(R.Get(e, "FunctionDescriptor"), "MangledName"),
                    Description = R.Str(e, "Description"),
                };
                if (string.IsNullOrEmpty(entry.Creation)) continue;
                entry.Source = SourceOf(e);
                list.Add(entry);
            }
            _library = list;
            return list;
        }

        /// <summary>Whether a library entry ships with Dynamo/the host, comes from a package, or is a custom node.</summary>
        private static string SourceOf(object e)
        {
            string types = R.Str(e, "ElementType") ?? "";
            if (types.IndexOf("Packaged", StringComparison.OrdinalIgnoreCase) >= 0) return "package";
            if (types.IndexOf("CustomNode", StringComparison.OrdinalIgnoreCase) >= 0) return "custom node";
            if (e.GetType().Name.IndexOf("CustomNode", StringComparison.OrdinalIgnoreCase) >= 0) return "custom node";
            string assembly = R.Str(e, "Assembly") ?? "";
            if (assembly.IndexOf("\\packages\\", StringComparison.OrdinalIgnoreCase) >= 0) return "package";
            return "built-in";
        }

        public List<LibEntry> Search(string query, int limit)
        {
            string q = (query ?? "").Trim().ToLowerInvariant();
            var tokens = q.Split(new[] { ' ', '.', ',' }, StringSplitOptions.RemoveEmptyEntries);
            var scored = new List<KeyValuePair<int, LibEntry>>();
            foreach (var e in Library())
            {
                string name = (e.Name ?? "").ToLowerInvariant();
                string full = (e.FullName ?? "").ToLowerInvariant();
                string hay = full + " " + (e.Category ?? "").ToLowerInvariant() + " " + (e.Description ?? "").ToLowerInvariant();
                int score = 0;
                if (name == q) score += 100;
                if (full == q) score += 120;
                if (full.EndsWith("." + q)) score += 90;
                if (full.Contains(q)) score += 40;
                if (tokens.Length > 0 && tokens.All(t => hay.Contains(t)))
                {
                    score += 20;
                    score += tokens.Count(t => name.Contains(t) || full.Contains(t)) * 5;
                }
                // Rule: original nodes first. Built-in entries outrank package and custom nodes.
                if (score > 0) scored.Add(new KeyValuePair<int, LibEntry>(score - Math.Min(full.Length, 60) / 10 + (e.BuiltIn ? 50 : 0), e));
            }
            return scored.OrderByDescending(x => x.Key).Select(x => x.Value).Take(Math.Max(1, limit)).ToList();
        }

        /// <summary>
        /// Turn what the AI typed ("Point.ByCoordinates", "Number", a creation name with @signature)
        /// into a creation name. Overloads: the one with <paramref name="inputCount"/> inputs, else the first.
        /// </summary>
        public string Resolve(string name, int? inputCount, out List<string> alternatives)
        {
            alternatives = new List<string>();
            string q = name.Trim();
            var lib = Library();
            var exact = lib.FirstOrDefault(e => string.Equals(e.Creation, q, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact.Creation;

            string ql = q.ToLowerInvariant();
            string sigHint = null;
            int at = ql.IndexOf('@');
            if (at > 0) { sigHint = ql.Substring(at + 1); ql = ql.Substring(0, at); }

            var matches = lib.Where(e =>
            {
                string full = (e.FullName ?? "").ToLowerInvariant();
                string nm = (e.Name ?? "").ToLowerInvariant();
                string cr = (e.Creation ?? "").ToLowerInvariant();
                string crBase = cr.Contains("@") ? cr.Substring(0, cr.IndexOf('@')) : cr;
                return full == ql || full.EndsWith("." + ql) || nm == ql || crBase == ql || crBase.EndsWith("." + ql);
            }).ToList();

            if (matches.Count == 0) return null;
            if (sigHint != null)
            {
                var bySig = matches.FirstOrDefault(e => (e.Creation ?? "").ToLowerInvariant().EndsWith("@" + sigHint));
                if (bySig != null) return bySig.Creation;
            }
            // Rule: original nodes first. Only fall back to package/custom nodes when no built-in node matches.
            var distinct = matches.GroupBy(e => e.Creation).Select(g => g.First()).OrderBy(e => e.BuiltIn ? 0 : 1).ToList();
            if (distinct.Any(e => e.BuiltIn)) distinct = distinct.Where(e => e.BuiltIn).Concat(distinct.Where(e => !e.BuiltIn)).ToList();
            if (inputCount.HasValue)
            {
                var byCount = distinct.FirstOrDefault(e => LibEntry.Params(e.Raw, "InputParameters").Count == inputCount.Value);
                if (byCount != null)
                {
                    alternatives = distinct.Where(e => e != byCount).Select(e => e.Creation).Take(8).ToList();
                    return byCount.Creation;
                }
            }
            // Prefer the shortest (most core) full name, e.g. Point.ByCoordinates over a package's.
            var best = distinct.OrderBy(e => e.BuiltIn ? 0 : 1).ThenBy(e => (e.FullName ?? "").Length).First();
            alternatives = distinct.Where(e => e != best).Select(e => e.Creation).Take(8).ToList();
            return best.Creation;
        }

        // ---------------------------------------------------------------- editing

        public double[] NextPosition()
        {
            var nodes = Nodes;
            if (nodes.Count == 0) return new[] { 0.0, 0.0 };
            var right = nodes.OrderByDescending(n => n.X).First();
            return new[] { right.X + 300, right.Y };
        }

        public NodeModel CreateByName(string creationName, double x, double y)
        {
            var id = Guid.NewGuid();
            Exec(CmdAny("CreateNodeCommand",
                new object[] { id.ToString(), creationName, x, y, false, false },
                new object[] { id, creationName, x, y, false, false }));
            return Ws.Nodes.FirstOrDefault(n => n.GUID == id);
        }

        /// <summary>Create the first of several candidate names that this Dynamo understands.</summary>
        public NodeModel CreateFirst(IEnumerable<string> names, double x, double y)
        {
            foreach (var n in names.Where(s => !string.IsNullOrEmpty(s)).Distinct())
            {
                NodeModel node = null;
                // An unknown name may log, return nothing or throw depending on the version.
                try { node = CreateByName(n, x, y); } catch (Exception) { }
                if (node != null) return node;
            }
            return null;
        }

        public NodeModel CreateCodeBlock(string code, double x, double y)
        {
            var node = CreateFirst(new[] { "Code Block", "Dynamo.Graph.Nodes.CodeBlockNodeModel", "CodeBlockNodeModel" }, x, y);
            if (node == null)
            {
                // Fallback: build the node object ourselves and hand it to CreateNodeCommand.
                var type = typeof(NodeModel).Assembly.GetType("Dynamo.Graph.Nodes.CodeBlockNodeModel");
                object libraries = R.Get(Model, "LibraryServices"), resolver = R.Get(Ws, "ElementResolver");
                var made = type == null ? null : (R.New(type, code ?? "", x, y, libraries, resolver) ?? R.New(type, libraries)) as NodeModel;
                if (made == null) throw new ToolError("Couldn't create a Code Block in this Dynamo version.");
                Exec(Cmd("CreateNodeCommand", made, x, y, false, false));
                node = Ws.Nodes.FirstOrDefault(n => n.GUID == made.GUID);
                if (node == null) throw new ToolError("Couldn't create a Code Block in this Dynamo version.");
                if (Code(node) == (code ?? "")) return node;
            }
            if (!string.IsNullOrEmpty(code)) SetValue(node, "Code", code);
            return node;
        }

        public NodeModel CreatePython(string script, int inputs, string engine, double x, double y)
        {
            var node = CreateFirst(new[] { "Python Script", "PythonNodeModels.PythonNode" }, x, y);
            if (node == null) throw new ToolError("Couldn't create a Python Script node in this Dynamo version.");
            if (!string.IsNullOrEmpty(engine)) SetPythonEngine(node, engine);
            if (inputs >= 0) SetInputCount(node, inputs);
            if (script != null) SetCode(node, script);
            return node;
        }

        /// <summary>Set a Code Block's or Python node's code, checking that it took.</summary>
        public void SetCode(NodeModel node, string code)
        {
            if (IsCodeBlock(node))
            {
                SetValue(node, "Code", code);
                return;
            }
            if (!IsPython(node)) throw new ToolError("Node '" + node.Name + "' is not a Code Block or Python node.");
            SetValue(node, "ScriptContent", code);
            if (Code(node) != code && !R.Set(node, "Script", code))
                throw new ToolError("Dynamo didn't accept the new Python script.");
        }

        // ---------------------------------------------------------------- Python engines

        /// <summary>
        /// The Python engines this Dynamo can use (e.g. IronPython2, CPython3, PythonNet3) and the one new Python nodes get.
        /// Engines come from Dynamo's PythonEngineManager (2.13+ and packages), the default from Preferences, and where
        /// neither is readable the version decides: Dynamo 2.0-2.12 = IronPython2, 2.13 and later = CPython3.
        /// </summary>
        public Dictionary<string, object> PythonInfo()
        {
            var engines = new List<string>();
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type mgr = null;
                    try { mgr = asm.GetType("Dynamo.PythonServices.PythonEngineManager", false); } catch { }
                    if (mgr == null) continue;
                    var inst = mgr.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(null, null);
                    foreach (var e in R.Seq(R.Get(inst, "AvailableEngines")))
                    {
                        string name = R.Str(e, "Name");
                        if (!string.IsNullOrEmpty(name) && !engines.Contains(name)) engines.Add(name);
                    }
                    break;
                }
            }
            catch { }

            Version v = null;
            try
            {
                var core = new string((DynamoVersion() ?? "").TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray()).Trim('.');
                Version.TryParse(core.Contains(".") ? core : core + ".0", out v);
            }
            catch { }
            bool modern = v != null && (v.Major > 2 || (v.Major == 2 && v.Minor >= 13));
            if (engines.Count == 0)
            {
                if (!modern) engines.Add("IronPython2");
                if (v != null && (v.Major > 2 || v.Minor >= 7)) engines.Add("CPython3");
            }

            string def = null;
            try { def = R.Str(R.Get(Model, "PreferenceSettings"), "DefaultPythonEngine"); } catch { }
            if (string.IsNullOrEmpty(def) || !engines.Contains(def)) def = modern ? (engines.Contains("CPython3") ? "CPython3" : engines.FirstOrDefault()) : "IronPython2";
            if (string.IsNullOrEmpty(def)) def = modern ? "CPython3" : "IronPython2";

            return new Dictionary<string, object>
            {
                ["default_engine"] = def,
                ["available_engines"] = engines,
                ["language"] = PythonLanguage(def),
            };
        }

        /// <summary>What code to write for an engine, in one line.</summary>
        public static string PythonLanguage(string engine)
        {
            switch (engine)
            {
                case "IronPython2":
                    return "Python 2.7 (IronPython): no f-strings, no type hints, use 'x {0}'.format(...); .NET is native (clr.AddReference, List[ElementId] from System.Collections.Generic).";
                case "IronPython3":
                    return "Python 3.4 (IronPython 3): no f-strings; .NET is native (clr.AddReference).";
                case "PythonNet3":
                    return "Python 3.11 (PythonNet3): f-strings fine; use clr.AddReference; build .NET lists explicitly (List[ElementId]()); call overloaded .NET methods normally.";
                case "CPython3":
                    return "Python 3 (CPython3 on Python.NET 2.5): f-strings fine; use clr.AddReference; convert Python lists to List[ElementId] explicitly; some overloaded .NET methods and interfaces need explicit casts.";
                default:
                    return "Python (engine " + engine + ").";
            }
        }

        public void SetPythonEngine(NodeModel node, string engine)
        {
            var available = PythonInfo()["available_engines"] as List<string>;
            if (available != null && available.Count > 0 && !available.Contains(engine))
                throw new ToolError("This Dynamo has no '" + engine + "' Python engine. Available: " + string.Join(", ", available) + ".");
            // Dynamo 3.x: EngineName (string). Dynamo 2.7-2.19: Engine (enum IronPython2 / CPython3).
            if (R.Set(node, "EngineName", engine)) return;
            if (R.Set(node, "Engine", engine)) return;
            if (!R.Set(node, "EngineName", engine == "CPython3" ? "PythonNet3" : engine))
                throw new ToolError("This Dynamo version can't switch the Python engine to '" + engine + "'.");
        }

        public void SetValue(NodeModel node, string property, string value)
        {
            Exec(Cmd("UpdateModelValueCommand", Ws.Guid, node.GUID, property, value));
        }

        public void SetInputCount(NodeModel node, int count)
        {
            if (count < 0) return;
            for (int guard = 0; guard < 64 && node.InPorts.Count < count; guard++)
            {
                int before = node.InPorts.Count;
                Exec(Cmd("ModelEventCommand", node.GUID, "AddInPort"));
                if (node.InPorts.Count == before) throw new ToolError("Node '" + node.Name + "' can't take more inputs.");
            }
            for (int guard = 0; guard < 64 && node.InPorts.Count > count; guard++)
            {
                int before = node.InPorts.Count;
                Exec(Cmd("ModelEventCommand", node.GUID, "RemoveInPort"));
                if (node.InPorts.Count == before) throw new ToolError("Node '" + node.Name + "' can't have fewer inputs.");
            }
        }

        public void Connect(NodeModel from, int outPort, NodeModel to, int inPort)
        {
            if (from.GUID == to.GUID) throw new ToolError("A node can't be connected to itself.");
            Exec(Cmd("MakeConnectionCommand", from.GUID, outPort, "Output", "Begin"));
            Exec(Cmd("MakeConnectionCommand", to.GUID, inPort, "Input", "End"));
            bool ok = to.InPorts[inPort].Connectors.Any(c => c.Start.Owner.GUID == from.GUID && c.Start.Index == outPort);
            if (!ok)
                throw new ToolError("Dynamo didn't make the connection " + from.Name + "[" + outPort + "] -> " + to.Name + "[" + inPort + "]. The types may not be connectable, or it would create a cycle.");
        }

        public int Disconnect(NodeModel to, int inPort)
        {
            var connectors = to.InPorts[inPort].Connectors.ToList();
            foreach (var c in connectors)
            {
                object ignored;
                if (!R.TryCall(c, "Delete", out ignored))
                    Exec(Cmd("DeleteModelCommand", c.GUID));
            }
            return connectors.Count;
        }

        public void Delete(NodeModel node)
        {
            Exec(Cmd("DeleteModelCommand", node.GUID));
        }

        public void Move(NodeModel node, double x, double y)
        {
            if (!(R.Set(node, "X", x) & R.Set(node, "Y", y)))
                throw new ToolError("This Dynamo version doesn't let nodes be moved this way.");
            R.Call(node, "ReportPosition");
        }

        // Dynamo's selection (Dynamo.Selection.DynamoSelection) is internal, so it is reached by reflection.
        private static object SelectionManager()
        {
            var type = typeof(DynamoModel).Assembly.GetType("Dynamo.Selection.DynamoSelection")
                       ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Dynamo.Selection.DynamoSelection", false)).FirstOrDefault(t => t != null);
            var instance = type?.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            var manager = instance?.GetValue(null, null);
            if (manager == null) throw new ToolError("This Dynamo version's selection can't be reached.");
            return manager;
        }

        private static void ClearSelection()
        {
            object ignored;
            var manager = SelectionManager();
            if (!R.TryCall(manager, "ClearSelection", out ignored))
                R.Call(R.Get(manager, "Selection"), "Clear");
        }

        public void Select(IEnumerable<NodeModel> nodes)
        {
            ClearSelection();
            var selection = R.Get(SelectionManager(), "Selection") as System.Collections.IList;
            if (selection == null) throw new ToolError("This Dynamo version's selection can't be changed.");
            foreach (var n in nodes)
                if (!selection.Contains(n)) selection.Add(n);
        }

        public List<NodeModel> Selected()
        {
            return R.Seq(R.Get(SelectionManager(), "Selection")).OfType<NodeModel>().ToList();
        }

        public object Group(List<NodeModel> nodes, string title, string color)
        {
            Select(nodes);
            var id = Guid.NewGuid();
            try
            {
                Exec(CmdAny("CreateAnnotationCommand",
                    new object[] { id, title, 0.0, 0.0, true },
                    new object[] { id, title, "", 0.0, 0.0, true }));
            }
            finally
            {
                ClearSelection();
            }
            var group = R.Seq(R.Get(Ws, "Annotations")).Cast<object>().FirstOrDefault(a => R.Get(a, "GUID") is Guid g && g == id);
            if (group == null) throw new ToolError("Dynamo didn't create the group.");
            if (!string.IsNullOrEmpty(color))
            {
                string c = color.StartsWith("#") && color.Length == 7 ? "#FF" + color.Substring(1) : color;
                try { Exec(Cmd("UpdateModelValueCommand", Ws.Guid, id, "Background", c)); }
                catch (ToolError) { R.Set(group, "Background", c); }
            }
            return group;
        }

        public Guid Note(string text, double x, double y)
        {
            var id = Guid.NewGuid();
            Exec(CmdAny("CreateNoteCommand", new object[] { id, text, x, y, false }, new object[] { id.ToString(), text, x, y, false }));
            return id;
        }

        // ---------------------------------------------------------------- running

        public string RunMode()
        {
            return R.Str(R.Get(Home, "RunSettings"), "RunType") ?? "Unknown";
        }

        public void SetRunMode(string mode)
        {
            var settings = R.Get(Home, "RunSettings");
            if (!R.Set(settings, "RunType", mode)) throw new ToolError("Couldn't set the run mode to '" + mode + "'.");
        }

        private void OnEvaluated(object sender, EventArgs e)
        {
            _evaluated?.Set();
        }

        /// <summary>Run the graph and wait for Dynamo to finish evaluating (or the timeout).</summary>
        public bool Run(int timeoutSeconds, bool force)
        {
            var done = new ManualResetEventSlim(false);
            _evaluated = done;
            System.Reflection.EventInfo ev = null;
            Delegate handler = null;
            object home = null;
            Ui(() =>
            {
                home = Home;
                if (home == null) throw new ToolError("No home workspace is open.");
                ev = home.GetType().GetEvent("EvaluationCompleted");
                if (ev != null)
                {
                    var method = typeof(Dyn).GetMethod(nameof(OnEvaluated), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    handler = Delegate.CreateDelegate(ev.EventHandlerType, this, method, false);
                    if (handler != null) ev.AddEventHandler(home, handler);
                }
                if (force)
                {
                    object ignored;
                    R.TryCall(home, "MarkNodesAsModifiedAndRequestRun", out ignored, ((WorkspaceModel)home).Nodes, true);
                }
                Exec(CmdAny("RunCancelCommand", new object[] { false, false }, new object[] { false, false, false }));
            });
            bool finished;
            if (handler == null)
            {
                // No completion event in this version: give the run a moment, then report what is there.
                done.Wait(TimeSpan.FromSeconds(Math.Min(timeoutSeconds, 3)));
                finished = true;
            }
            else finished = done.Wait(TimeSpan.FromSeconds(timeoutSeconds));
            Ui(() =>
            {
                if (ev != null && handler != null) ev.RemoveEventHandler(home, handler);
            });
            _evaluated = null;
            return finished;
        }

        // ---------------------------------------------------------------- workspace

        public void Open(string path)
        {
            Exec(CmdAny("OpenFileCommand",
                new object[] { path, false },
                new object[] { path, false, false },
                new object[] { path }));
        }

        public void Clear()
        {
            object ignored;
            if (!R.TryCall(Model, "ClearCurrentWorkspace", out ignored))
                throw new ToolError("This Dynamo version can't clear the workspace from here.");
        }

        public void SaveAs(string path)
        {
            object ignored;
            // Dynamo 2.x: SaveAs(string path, bool isBackup = false). Dynamo 3.x: SaveAs(string path, SaveContext context, bool isBackup = false).
            if (R.TryCall(VM, "SaveAs", out ignored, path)) return;
            if (R.TryCall(VM, "SaveAs", out ignored, path, "SaveAs")) return;
            if (R.TryCall(VM, "SaveAs", out ignored, path, "Save")) return;
            throw new ToolError("This Dynamo version can't save from here; use File > Save.");
        }

        public string Screenshot(bool fit)
        {
            if (fit)
            {
                Ui(() =>
                {
                    var cmd = R.Get(VM, "FitViewCommand") as System.Windows.Input.ICommand;
                    if (cmd != null && cmd.CanExecute(null)) cmd.Execute(null);
                });
                Thread.Sleep(400);
            }
            return Ui(() =>
            {
                var window = P.DynamoWindow;
                var target = window.Content as FrameworkElement ?? window;
                target.UpdateLayout();
                double w = Math.Max(1, target.ActualWidth), h = Math.Max(1, target.ActualHeight);
                double scale = Math.Min(1.0, 1600.0 / Math.Max(w, h));
                var bmp = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bmp.Render(target);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var ms = new MemoryStream())
                {
                    enc.Save(ms);
                    return Convert.ToBase64String(ms.ToArray());
                }
            });
        }

        public string LogTail(int lines)
        {
            var logger = R.Get(Model, "Logger");
            string text = R.Str(logger, "LogText");
            if (string.IsNullOrEmpty(text))
            {
                string path = R.Str(logger, "LogPath");
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var r = new StreamReader(fs)) text = r.ReadToEnd();
                }
            }
            if (string.IsNullOrEmpty(text)) return "(The Dynamo log is empty or unavailable.)";
            var all = text.Replace("\r\n", "\n").Split('\n');
            return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines)));
        }
    }
}
