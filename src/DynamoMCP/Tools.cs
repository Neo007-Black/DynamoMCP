using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Dynamo.Graph.Nodes;

namespace DynamoMCP
{
    /// <summary>The MCP tools. Each one is a thin shell over <see cref="Dyn"/>.</summary>
    internal static class Tools
    {
        public static List<ToolDef> Build(Dyn d, Func<string> serverUrl)
        {
            var t = new List<ToolDef>();
            var anim = new Animator(d);

            // ============================================================ reading

            t.Add(new ToolDef
            {
                Name = "get_status",
                Title = "Dynamo status",
                ReadOnly = true,
                Description = "Which Dynamo and host app this is, the open graph (name, file, node count, unsaved changes) and the run mode. Call this first.",
                Schema = S.Obj(),
                Run = a => ToolResult.Data(d.Ui(() =>
                {
                    var ws = d.Ws;
                    return new Dictionary<string, object>
                    {
                        ["dynamo_version"] = d.DynamoVersion(),
                        ["host"] = R.Str(R.Get(d.Model, "HostAnalyticsInfo"), "HostName") ?? R.Str(d.Model, "HostName") ?? Process.GetCurrentProcess().ProcessName,
                        ["process"] = Process.GetCurrentProcess().ProcessName,
                        ["workspace"] = ws.Name,
                        ["file"] = string.IsNullOrEmpty(ws.FileName) ? null : ws.FileName,
                        ["is_custom_node"] = !(ws is Dynamo.Graph.Workspaces.HomeWorkspaceModel),
                        ["nodes"] = ws.Nodes.Count(),
                        ["unsaved_changes"] = ws.HasUnsavedChanges,
                        ["run_mode"] = d.RunMode(),
                        ["python"] = d.PythonInfo(),
                        ["server"] = serverUrl(),
                        ["server_version"] = McpServer.Version,
                        ["rules"] = Rules.Current().Describe(),
                    };
                })),
            });

            t.Add(new ToolDef
            {
                Name = "get_rules",
                Title = "The person's rules",
                ReadOnly = true,
                Description = "The person's rules for working in Dynamo: guidelines to follow, tools that need their OK first, disabled tools and read-only mode. Read them before building and follow them.",
                Schema = S.Obj(),
                Run = a => ToolResult.Data(Rules.Current().Describe()),
            });

            var knowledge = new Knowledge();

            t.Add(new ToolDef
            {
                Name = "knowledge_search",
                Title = "Search the person's scripts",
                ReadOnly = true,
                Description = "Search the person's own .dyn scripts and .md guides (folders in rules.json \"knowledge_folders\") by task words, node names, group titles or Python code. Use it before building, to reuse how they already solve things. Guides give general approaches, not exact graphs.",
                Schema = S.Obj(
                    ("query", S.Str("What the script should do, or node/parameter names, e.g. 'sheet rename', 'Element.SetParameterByName', 'room area'."), true),
                    ("limit", S.Int("Maximum results (default 8)."), false)),
                Run = a => ToolResult.Data(knowledge.Search(a.ReqStr("query"), Math.Min(30, Math.Max(1, a.Int("limit", 8))))),
            });

            t.Add(new ToolDef
            {
                Name = "knowledge_get_script",
                Title = "Read one of the person's scripts",
                ReadOnly = true,
                Description = "One of the person's scripts in detail: groups, nodes with types, wires (node.port -> node.port) and Code Block code; Python code with include_code. Use it as a pattern for a new graph.",
                Schema = S.Obj(
                    ("script", S.Str("Script name or path from knowledge_search."), true),
                    ("include_code", S.Bool("Include Python code (default true)."), false)),
                Run = a => ToolResult.Data(knowledge.GetScript(a.ReqStr("script"), a.Bool("include_code", true))),
            });

            t.Add(new ToolDef
            {
                Name = "knowledge_node_usage",
                Title = "How the person uses a node",
                ReadOnly = true,
                Description = "How a node is used across the person's scripts: which scripts use it, what usually feeds it and what it usually feeds.",
                Schema = S.Obj(
                    ("node", S.Str("Node name or part of its type, e.g. 'SetParameterByName', 'FilteredElementCollector'."), true),
                    ("limit", S.Int("Maximum script names (default 15)."), false)),
                Run = a => ToolResult.Data(knowledge.NodeUsage(a.ReqStr("node"), Math.Max(1, a.Int("limit", 15)))),
            });

            t.Add(new ToolDef
            {
                Name = "knowledge_summary",
                Title = "The person's Dynamo habits",
                ReadOnly = true,
                Description = "Overview of the person's script library: how many scripts, their most used nodes, how much Python, common group titles.",
                Schema = S.Obj(),
                Run = a => ToolResult.Data(knowledge.Summary()),
            });

            var packages = new Packages(d);

            t.Add(new ToolDef
            {
                Name = "search_packages",
                Title = "Search Dynamo packages",
                ReadOnly = true,
                Description = "Search the Dynamo Package Manager for packages that suit this Dynamo version, with downloads, votes and whether each is installed. Use only when no built-in node can do the job; prefer packages the person already uses (knowledge_summary).",
                Schema = S.Obj(
                    ("query", S.Str("Words to look for, e.g. 'excel', 'room boundary', 'sheet duplicate'."), true),
                    ("limit", S.Int("Maximum results (default 10)."), false)),
                Run = a => ToolResult.Data(packages.Search(a.ReqStr("query"), Math.Min(30, Math.Max(1, a.Int("limit", 10))))),
            });

            t.Add(new ToolDef
            {
                Name = "install_package",
                Title = "Install a Dynamo package",
                Description = "Download a package (and its dependencies) from the Dynamo Package Manager into this Dynamo's packages folder. Package code runs inside Revit, so only install well-known packages the person agreed to. Dynamo may need a restart before the nodes appear.",
                Schema = S.Obj(
                    ("name", S.Str("Exact package name from search_packages."), true),
                    ("version", S.Str("A specific version (default: newest that suits this Dynamo)."), false)),
                Run = a => ToolResult.Data(packages.Install(a.ReqStr("name"), a.Str("version"))),
            });

            t.Add(new ToolDef
            {
                Name = "get_graph",
                Title = "Read the graph",
                ReadOnly = true,
                Description = "Every node in the open graph with its id, name, type, position, state, warnings, code, input values and ports, plus connections, groups and notes. " +
                              "Port links read 'first 8 chars of node id:port'. Set include_values to add each node's current output (truncated).",
                Schema = S.Obj(
                    ("include_values", S.Bool("Add each node's computed value. Default false."), false),
                    ("include_ports", S.Bool("List each node's ports. Default true."), false)),
                Run = a =>
                {
                    bool values = a.Bool("include_values", false), ports = a.Bool("include_ports", true);
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var ws = d.Ws;
                        var nodes = ws.Nodes.Select(n =>
                        {
                            var s = d.Summary(n, ports);
                            if (values) s["value"] = d.Value(n);
                            return s;
                        }).ToList();
                        var connections = ws.Connectors.Select(c => new Dictionary<string, object>
                        {
                            ["from"] = c.Start.Owner.GUID.ToString(),
                            ["from_port"] = c.Start.Index,
                            ["to"] = c.End.Owner.GUID.ToString(),
                            ["to_port"] = c.End.Index,
                        }).ToList();
                        var groups = R.Seq(R.Get(ws, "Annotations")).Cast<object>().Select(g => new Dictionary<string, object>
                        {
                            ["id"] = R.Str(g, "GUID"),
                            ["title"] = R.Str(g, "AnnotationText"),
                            ["nodes"] = R.Seq(R.Get(g, "Nodes")).Cast<object>().Select(m => R.Str(m, "GUID")).ToList(),
                        }).ToList();
                        var notes = R.Seq(R.Get(ws, "Notes")).Cast<object>().Select(n => new Dictionary<string, object>
                        {
                            ["id"] = R.Str(n, "GUID"),
                            ["text"] = R.Str(n, "Text"),
                        }).ToList();
                        return new Dictionary<string, object>
                        {
                            ["workspace"] = ws.Name,
                            ["nodes"] = nodes,
                            ["connections"] = connections,
                            ["groups"] = groups,
                            ["notes"] = notes,
                        };
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "get_node",
                Title = "Read a node",
                ReadOnly = true,
                Description = "One node in detail, with its ports, code, warnings and current value. node_id may be the full id, its first 8+ characters, or a unique node name.",
                Schema = S.Obj(("node_id", S.Str("Node id (or prefix, or unique name)."), true)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        var s = d.Summary(n);
                        s["value"] = d.Value(n);
                        return s;
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "get_selection",
                Title = "Selected nodes",
                ReadOnly = true,
                Description = "The nodes the person has selected on the canvas. Use it when they say 'these nodes' or 'the selected nodes'.",
                Schema = S.Obj(),
                Run = a => ToolResult.Data(d.Ui(() => d.Selected().Select(n => d.Summary(n)).ToList())),
            });

            t.Add(new ToolDef
            {
                Name = "search_nodes",
                Title = "Search the node library",
                ReadOnly = true,
                Description = "Search Dynamo's node library, including installed packages and host nodes (e.g. Revit). Returns names, the exact create_with name for add_node/build_graph, inputs and outputs.",
                Schema = S.Obj(
                    ("query", S.Str("Words to look for, e.g. 'point by coordinates', 'Element.SetParameterByName', 'list flatten'."), true),
                    ("limit", S.Int("Maximum results (default 15)."), false)),
                Run = a =>
                {
                    string q = a.ReqStr("query");
                    int limit = Math.Min(50, Math.Max(1, a.Int("limit", 15)));
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var hits = d.Search(q, limit).Select(e => e.Describe(false)).ToList();
                        return new Dictionary<string, object>
                        {
                            ["results"] = hits,
                            ["note"] = hits.Count == 0 ? "Nothing matched. Try fewer or different words." : null,
                        };
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "get_node_info",
                Title = "Look up a library node",
                ReadOnly = true,
                Description = "Details of a library node before adding it: its exact create_with name, description, inputs (with types) and outputs, and other overloads.",
                Schema = S.Obj(("name", S.Str("Node name, e.g. 'Point.ByCoordinates' or a create_with name."), true)),
                Run = a =>
                {
                    string name = a.ReqStr("name");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        List<string> alts;
                        string creation = d.Resolve(name, null, out alts);
                        if (creation == null) throw new ToolError("No library node matches '" + name + "'. Try search_nodes.");
                        var entry = d.Library().First(e => e.Creation == creation);
                        var info = entry.Describe(true);
                        info["category"] = entry.Category;
                        if (alts.Count > 0) info["other_overloads"] = alts;
                        return info;
                    }));
                },
            });

            // ============================================================ adding nodes

            t.Add(new ToolDef
            {
                Name = "add_node",
                Title = "Add a node",
                Description = "Add one node by name: a library node ('Point.ByCoordinates', 'List.Flatten'), an input node ('Number', 'String', 'Boolean', 'Number Slider', 'Integer Slider', 'File Path'), 'Watch', 'Code Block' or 'Python Script'. " +
                              "Optionally set its value. Without x/y it is placed to the right of the graph. Returns the new node with its ports.",
                Schema = S.Obj(
                    ("name", S.Str("Node name or a create_with name from search_nodes."), true),
                    ("value", S.Any("Initial value for input nodes (Number, String, Boolean, sliders...)."), false),
                    ("input_count", S.Int("Pick the overload with this many inputs, or set the input count for List.Create-style and Python nodes."), false),
                    ("x", S.Num("Canvas x."), false),
                    ("y", S.Num("Canvas y."), false),
                    ("title", S.Str("Rename the node after adding it."), false)),
                Run = a =>
                {
                    string name = a.ReqStr("name");
                    int? count = a.Has("input_count") ? a.Int("input_count", 0) : (int?)null;
                    var added = d.Ui(() =>
                    {
                        var pos = Position(d, a);
                        var result = new Dictionary<string, object>();
                        var node = AddNamed(d, name, count, pos[0], pos[1], result);
                        ApplyExtras(d, node, a.Raw("value"), count, a.Str("title"));
                        foreach (var kv in d.Summary(node)) result[kv.Key] = kv.Value;
                        return result;
                    });
                    anim.ShowNode(added["id"] as string);
                    return ToolResult.Data(added);
                },
            });

            t.Add(new ToolDef
            {
                Name = "add_code_block",
                Title = "Add a Code Block",
                Description = "Add a Code Block with DesignScript code, e.g. 'a = 0..10..2;\\nb = a * 2;'. End statements with ';'. Each assigned variable becomes an output port; undefined names become inputs.",
                Schema = S.Obj(
                    ("code", S.Str("DesignScript code."), true),
                    ("x", S.Num("Canvas x."), false),
                    ("y", S.Num("Canvas y."), false)),
                Run = a =>
                {
                    string code = a.ReqStr("code");
                    var added = d.Ui(() =>
                    {
                        var pos = Position(d, a);
                        var node = d.CreateCodeBlock(code, pos[0], pos[1]);
                        return d.Summary(node);
                    });
                    anim.ShowNode(added["id"] as string);
                    return ToolResult.Data(added);
                },
            });

            t.Add(new ToolDef
            {
                Name = "add_python_node",
                Title = "Add a Python node",
                Description = "Add a Python Script node. Write the code for this Dynamo's Python engine: get_status shows python.default_engine and its language (IronPython2 = Python 2.7 syntax, no f-strings). Leave 'engine' out to use the default. " +
                              "Inputs arrive as IN[0], IN[1]...; assign the result to OUT. In Dynamo for Revit use: import clr; clr.AddReference('RevitServices'); from RevitServices.Persistence import DocumentManager; doc = DocumentManager.Instance.CurrentDBDocument. " +
                              "Wrap model changes in TransactionManager.Instance.EnsureInTransaction(doc) / TransactionTaskDone().",
                Schema = S.Obj(
                    ("script", S.Str("Python code."), true),
                    ("inputs", S.Int("Number of inputs (default 1)."), false),
                    ("engine", S.Str("Python engine where the version supports a choice: 'IronPython2', 'CPython3' (Dynamo 2.7+) or 'PythonNet3' (Dynamo 3.x with the package)."), false),
                    ("x", S.Num("Canvas x."), false),
                    ("y", S.Num("Canvas y."), false)),
                Run = a =>
                {
                    string script = a.ReqStr("script");
                    int inputs = Math.Max(0, a.Int("inputs", 1));
                    string engine = a.Str("engine");
                    var added = d.Ui(() =>
                    {
                        var pos = Position(d, a);
                        var node = d.CreatePython(script, inputs, engine, pos[0], pos[1]);
                        return d.Summary(node);
                    });
                    anim.ShowNode(added["id"] as string);
                    return ToolResult.Data(added);
                },
            });

            t.Add(new ToolDef
            {
                Name = "build_graph",
                Title = "Build part of a graph",
                Description = "Create several nodes and wire them in one call. Each node gets a 'ref' you choose; connections use refs or ids of nodes already in the graph. " +
                              "A node is one of: {ref, name} (library or input node), {ref, code} (Code Block) or {ref, python, inputs} (Python). Optional per node: value, input_count, title, x, y. " +
                              "Nodes without x/y are laid out left to right by dependency, to the right of the existing graph. Ports are indexes or names. " +
                              "Example: nodes=[{ref:'n',name:'Number',value:5},{ref:'p',name:'Point.ByCoordinates'}], connections=[{from:'n',to:'p',to_port:'x'}].",
                Schema = S.Obj(
                    ("nodes", S.Arr("Nodes to create.", S.Obj(
                        ("ref", S.Str("Your name for this node within this call."), true),
                        ("name", S.Str("Library or input node name."), false),
                        ("code", S.Str("Code Block DesignScript."), false),
                        ("python", S.Str("Python script."), false),
                        ("inputs", S.Int("Python input count."), false),
                        ("engine", S.Str("Python engine (optional)."), false),
                        ("value", S.Any("Initial value for input nodes."), false),
                        ("input_count", S.Int("Overload by input count, or input count for List.Create-style nodes."), false),
                        ("title", S.Str("Custom node title."), false),
                        ("x", S.Num("Canvas x."), false),
                        ("y", S.Num("Canvas y."), false))), true),
                    ("connections", S.Arr("Wires to make.", S.Obj(
                        ("from", S.Str("Ref or node id of the source."), true),
                        ("from_port", S.Port("Output index or name (default 0)."), false),
                        ("to", S.Str("Ref or node id of the target."), true),
                        ("to_port", S.Port("Input index or name (default 0)."), false))), false),
                    ("group", S.Str("Put the new nodes in a group with this title."), false)),
                Run = a => ToolResult.Data(BuildGraph(d, a, anim)),
            });

            // ============================================================ editing

            t.Add(new ToolDef
            {
                Name = "set_node_value",
                Title = "Set a node's value",
                Description = "Set an input node's value (Number, String, Boolean, slider, file path...). property defaults to 'Value'; sliders also take 'Min', 'Max' and 'Step'.",
                Schema = S.Obj(
                    ("node_id", S.Str("Node id (or prefix, or unique name)."), true),
                    ("value", S.Any("The new value."), true),
                    ("property", S.Str("Property to set (default 'Value')."), false)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id"), prop = a.Str("property", "Value");
                    string value = ValueText(a.Raw("value"));
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        d.SetValue(n, prop, value);
                        return d.Summary(n, false);
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "set_code",
                Title = "Change code",
                Description = "Replace the code of a Code Block or the script of a Python node.",
                Schema = S.Obj(
                    ("node_id", S.Str("Node id (or prefix, or unique name)."), true),
                    ("code", S.Str("New code."), true)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id"), code = a.Str("code") ?? "";
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        d.SetCode(n, code);
                        return d.Summary(n);
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "set_input_count",
                Title = "Set input count",
                Description = "Add or remove input ports on nodes that allow it (Python Script, List.Create, String.Concat and similar '+/-' nodes).",
                Schema = S.Obj(
                    ("node_id", S.Str("Node id (or prefix, or unique name)."), true),
                    ("count", S.Int("Number of inputs."), true)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id");
                    int count = a.Int("count", -1);
                    if (count < 0) throw new ToolError("count must be 0 or more.");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        d.SetInputCount(n, count);
                        return d.Summary(n);
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "set_lacing",
                Title = "Set lacing",
                Description = "Set how a node matches list inputs: Shortest, Longest, CrossProduct, or Auto (Dynamo 2.x+).",
                Schema = S.Obj(
                    ("node_id", S.Str("Node id (or prefix, or unique name)."), true),
                    ("lacing", S.Enum("Lacing.", "Auto", "Shortest", "Longest", "CrossProduct"), true)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id"), lacing = a.ReqStr("lacing");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        d.SetValue(n, "ArgumentLacing", lacing);
                        string now = R.Str(n, "ArgumentLacing");
                        if (!string.Equals(now, lacing, StringComparison.OrdinalIgnoreCase))
                            throw new ToolError("Node '" + n.Name + "' kept lacing '" + now + "' (it may not support lacing).");
                        return d.Summary(n, false);
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "rename_node",
                Title = "Rename a node",
                Description = "Change a node's title on the canvas.",
                Schema = S.Obj(
                    ("node_id", S.Str("Node id (or prefix, or unique name)."), true),
                    ("title", S.Str("New title."), true)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id"), title = a.ReqStr("title");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        d.SetValue(n, "Name", title);
                        return d.Summary(n, false);
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "move_node",
                Title = "Move a node",
                Description = "Move a node to canvas coordinates x, y.",
                Schema = S.Obj(
                    ("node_id", S.Str("Node id (or prefix, or unique name)."), true),
                    ("x", S.Num("Canvas x."), true),
                    ("y", S.Num("Canvas y."), true)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id");
                    double x = a.Num("x") ?? 0, y = a.Num("y") ?? 0;
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        d.Move(n, x, y);
                        return d.Summary(n, false);
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "connect",
                Title = "Connect two nodes",
                Description = "Wire an output port to an input port. An input that is already connected is replaced. Ports are 0-based indexes or names.",
                Schema = S.Obj(
                    ("from_node", S.Str("Source node id (or prefix, or unique name)."), true),
                    ("from_port", S.Port("Output port index or name (default 0)."), false),
                    ("to_node", S.Str("Target node id (or prefix, or unique name)."), true),
                    ("to_port", S.Port("Input port index or name (default 0)."), false)),
                Run = a =>
                {
                    string from = a.ReqStr("from_node"), to = a.ReqStr("to_node");
                    object fp = a.Raw("from_port"), tp = a.Raw("to_port");
                    NodeModel src = null, dst = null;
                    int o = 0, i = 0;
                    d.Ui(() =>
                    {
                        src = d.Node(from);
                        dst = d.Node(to);
                        o = d.Port(src, fp, false);
                        i = d.Port(dst, tp, true);
                    });
                    anim.BeforeWire(src, dst);
                    var done = d.Ui(() =>
                    {
                        d.Connect(src, o, dst, i);
                        return new Dictionary<string, object>
                        {
                            ["connected"] = src.Name + "[" + Dyn.PortName(src.OutPorts[o]) + "] -> " + dst.Name + "[" + Dyn.PortName(dst.InPorts[i]) + "]",
                        };
                    });
                    anim.AfterWire(src, dst, i);
                    anim.ClearHighlight();
                    return ToolResult.Data(done);
                },
            });

            t.Add(new ToolDef
            {
                Name = "disconnect",
                Title = "Disconnect an input",
                Description = "Remove the wire(s) going into one input port.",
                Destructive = true,
                Schema = S.Obj(
                    ("node_id", S.Str("Target node id (or prefix, or unique name)."), true),
                    ("port", S.Port("Input port index or name (default 0)."), false)),
                Run = a =>
                {
                    string id = a.ReqStr("node_id");
                    object port = a.Raw("port");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var n = d.Node(id);
                        int i = d.Port(n, port, true);
                        int removed = d.Disconnect(n, i);
                        return new Dictionary<string, object> { ["removed"] = removed };
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "delete_nodes",
                Title = "Delete nodes",
                Description = "Delete nodes (and their wires). Undo can bring them back.",
                Destructive = true,
                Schema = S.Obj(("node_ids", S.Arr("Node ids (or prefixes, or unique names).", S.Str("Node id.")), true)),
                Run = a =>
                {
                    var ids = a.Strings("node_ids");
                    if (ids.Count == 0) throw new ToolError("node_ids is empty.");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var nodes = ids.Select(d.Node).Distinct().ToList();
                        foreach (var n in nodes) d.Delete(n);
                        var left = nodes.Where(n => d.Ws.Nodes.Contains(n)).Select(n => n.Name).ToList();
                        if (left.Count > 0) throw new ToolError("Dynamo didn't delete: " + string.Join(", ", left));
                        return new Dictionary<string, object> { ["deleted"] = nodes.Count };
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "create_group",
                Title = "Group nodes",
                Description = "Put nodes in a titled group, optionally coloured (hex like '#C1D676').",
                Schema = S.Obj(
                    ("node_ids", S.Arr("Node ids (or prefixes, or unique names).", S.Str("Node id.")), true),
                    ("title", S.Str("Group title."), true),
                    ("color", S.Str("Background colour as #RRGGBB."), false)),
                Run = a =>
                {
                    var ids = a.Strings("node_ids");
                    string title = a.ReqStr("title"), color = a.Str("color");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var nodes = ids.Select(d.Node).Distinct().ToList();
                        if (nodes.Count == 0) throw new ToolError("node_ids is empty.");
                        var g = d.Group(nodes, title, color);
                        return new Dictionary<string, object> { ["group_id"] = R.Str(g, "GUID"), ["nodes"] = nodes.Count };
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "add_note",
                Title = "Add a note",
                Description = "Add a text note to the canvas.",
                Schema = S.Obj(
                    ("text", S.Str("Note text."), true),
                    ("x", S.Num("Canvas x."), false),
                    ("y", S.Num("Canvas y."), false)),
                Run = a =>
                {
                    string text = a.ReqStr("text");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var pos = Position(d, a);
                        return new Dictionary<string, object> { ["note_id"] = d.Note(text, pos[0], pos[1]).ToString() };
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "select_nodes",
                Title = "Select nodes",
                Description = "Select nodes on the canvas (to show the person something). An empty list clears the selection.",
                Schema = S.Obj(("node_ids", S.Arr("Node ids (or prefixes, or unique names).", S.Str("Node id.")), true)),
                Run = a =>
                {
                    var ids = a.Strings("node_ids");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var nodes = ids.Select(d.Node).Distinct().ToList();
                        d.Select(nodes);
                        return new Dictionary<string, object> { ["selected"] = nodes.Count };
                    }));
                },
            });

            // ============================================================ running

            t.Add(new ToolDef
            {
                Name = "run_graph",
                Title = "Run the graph",
                Description = "Run the graph (like pressing Run) and wait for it to finish. Returns nodes with errors or warnings and the values of Watch nodes and of nodes whose outputs aren't connected. " +
                              "In Dynamo for Revit this can change the Revit model.",
                Schema = S.Obj(
                    ("timeout_seconds", S.Int("How long to wait (default 120)."), false),
                    ("force", S.Bool("Re-run every node, not only changed ones (default false)."), false)),
                Run = a =>
                {
                    int timeout = Math.Max(1, Math.Min(1800, a.Int("timeout_seconds", 120)));
                    bool force = a.Bool("force", false);
                    var sw = Stopwatch.StartNew();
                    bool finished = d.Run(timeout, force);
                    var report = d.Ui(() => RunReport(d));
                    report["finished"] = finished;
                    report["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
                    if (!finished) report["note"] = "Still running after " + timeout + " s; call get_node_values later.";
                    return ToolResult.Data(report);
                },
            });

            t.Add(new ToolDef
            {
                Name = "get_node_values",
                Title = "Read node values",
                ReadOnly = true,
                Description = "Current computed values of the given nodes (or, with no ids, of Watch nodes and nodes whose outputs aren't connected). Lists are truncated to 50 items and 4 levels.",
                Schema = S.Obj(("node_ids", S.Arr("Node ids (optional).", S.Str("Node id.")), false)),
                Run = a =>
                {
                    var ids = a.Strings("node_ids");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        var nodes = ids.Count > 0 ? ids.Select(d.Node).Distinct().ToList() : OutputNodes(d);
                        return nodes.Select(n => NodeValue(d, n)).ToList();
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "set_run_mode",
                Title = "Set run mode",
                Description = "Switch between Manual (run only when asked) and Automatic (run after every change).",
                Schema = S.Obj(("mode", S.Enum("Run mode.", "Manual", "Automatic"), true)),
                Run = a =>
                {
                    string mode = a.ReqStr("mode");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        d.SetRunMode(mode);
                        return new Dictionary<string, object> { ["run_mode"] = d.RunMode() };
                    }));
                },
            });

            // ============================================================ undo, files, view

            t.Add(new ToolDef
            {
                Name = "undo",
                Title = "Undo",
                Description = "Undo the last change in Dynamo (steps times).",
                Schema = S.Obj(("steps", S.Int("How many steps (default 1)."), false)),
                Run = a => UndoRedo(d, "Undo", a.Int("steps", 1)),
            });

            t.Add(new ToolDef
            {
                Name = "redo",
                Title = "Redo",
                Description = "Redo the last undone change (steps times).",
                Schema = S.Obj(("steps", S.Int("How many steps (default 1)."), false)),
                Run = a => UndoRedo(d, "Redo", a.Int("steps", 1)),
            });

            t.Add(new ToolDef
            {
                Name = "new_workspace",
                Title = "New graph",
                Description = "Clear the canvas and start an empty graph. Refuses when there are unsaved changes unless discard_changes is true.",
                Destructive = true,
                Schema = S.Obj(("discard_changes", S.Bool("Throw away unsaved changes."), false)),
                Run = a =>
                {
                    bool discard = a.Bool("discard_changes", false);
                    return ToolResult.Data(d.Ui(() =>
                    {
                        if (d.Ws.HasUnsavedChanges && !discard)
                            throw new ToolError("The graph has unsaved changes. Save it first, or pass discard_changes: true if the person agreed to lose them.");
                        d.Clear();
                        return new Dictionary<string, object> { ["cleared"] = true };
                    }));
                },
            });

            t.Add(new ToolDef
            {
                Name = "open_workspace",
                Title = "Open a .dyn file",
                Description = "Open a .dyn file in Dynamo. Refuses when the current graph has unsaved changes unless discard_changes is true.",
                Destructive = true,
                Schema = S.Obj(
                    ("path", S.Str("Full path to the .dyn file."), true),
                    ("discard_changes", S.Bool("Throw away unsaved changes in the current graph."), false)),
                Run = a =>
                {
                    string path = a.ReqStr("path");
                    bool discard = a.Bool("discard_changes", false);
                    if (!File.Exists(path)) throw new ToolError("No file at " + path);
                    return ToolResult.Data(d.Ui(() =>
                    {
                        if (d.Ws.HasUnsavedChanges && !discard)
                            throw new ToolError("The current graph has unsaved changes. Save it first, or pass discard_changes: true if the person agreed to lose them.");
                        d.Open(path);
                        return new Dictionary<string, object> { ["opened"] = d.Ws.FileName, ["nodes"] = d.Ws.Nodes.Count() };
                    }, 180));
                },
            });

            t.Add(new ToolDef
            {
                Name = "save_workspace",
                Title = "Save the graph",
                Description = "Save the graph to its file, or to path (Save As). Only save when the person asks.",
                Schema = S.Obj(("path", S.Str("Full path ending in .dyn (optional when the graph already has a file)."), false)),
                Run = a =>
                {
                    string path = a.Str("path");
                    return ToolResult.Data(d.Ui(() =>
                    {
                        string target = string.IsNullOrWhiteSpace(path) ? d.Ws.FileName : path;
                        if (string.IsNullOrWhiteSpace(target)) throw new ToolError("This graph has never been saved; give a path ending in .dyn.");
                        if (!target.EndsWith(".dyn", StringComparison.OrdinalIgnoreCase) && !target.EndsWith(".dyf", StringComparison.OrdinalIgnoreCase))
                            target += ".dyn";
                        string dir = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) throw new ToolError("The folder " + dir + " doesn't exist.");
                        d.SaveAs(target);
                        return new Dictionary<string, object> { ["saved"] = target };
                    }, 120));
                },
            });

            t.Add(new ToolDef
            {
                Name = "screenshot",
                Title = "Screenshot Dynamo",
                ReadOnly = true,
                Description = "A picture of the Dynamo window, to check layout or show the person. fit_view zooms the canvas to show the whole graph first.",
                Schema = S.Obj(("fit_view", S.Bool("Zoom to fit the graph first (default true)."), false)),
                Run = a => ToolResult.Image(d.Screenshot(a.Bool("fit_view", true)), null),
            });

            t.Add(new ToolDef
            {
                Name = "get_log",
                Title = "Dynamo log",
                ReadOnly = true,
                Description = "The last lines of Dynamo's console log (Python errors, package loading, warnings).",
                Schema = S.Obj(("lines", S.Int("How many lines (default 60)."), false)),
                Run = a =>
                {
                    int lines = Math.Max(1, Math.Min(1000, a.Int("lines", 60)));
                    return ToolResult.Text(d.Ui(() => d.LogTail(lines)));
                },
            });

            return t;
        }

        // ---------------------------------------------------------------- helpers

        private static double[] Position(Dyn d, Args a)
        {
            var next = d.NextPosition();
            return new[] { a.Num("x") ?? next[0], a.Num("y") ?? next[1] };
        }

        private static string ValueText(object v)
        {
            if (v == null) throw new ToolError("value is required.");
            if (v is bool b) return b ? "true" : "false";
            if (v is double dbl) return dbl.ToString("R", CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static readonly string[] CodeBlockNames = { "code block", "codeblock", "code" };
        private static readonly string[] PythonNames = { "python", "python script", "python node" };

        /// <summary>Create a node from what the AI typed. Records the overload choice in <paramref name="info"/>.</summary>
        private static NodeModel AddNamed(Dyn d, string name, int? inputCount, double x, double y, Dictionary<string, object> info)
        {
            string lower = name.Trim().ToLowerInvariant();
            if (CodeBlockNames.Contains(lower)) return d.CreateCodeBlock(null, x, y);
            if (PythonNames.Contains(lower)) return d.CreatePython(null, inputCount ?? 1, null, x, y);

            List<string> alts;
            string creation = d.Resolve(name, inputCount, out alts);
            NodeModel node = null;
            if (creation != null) node = d.CreateByName(creation, x, y);
            // Not in the library list (some built-in nodes): try the name as Dynamo knows it.
            if (node == null) node = d.CreateFirst(new[] { name.Trim() }, x, y);
            if (node == null)
            {
                var close = d.Search(name, 5).Select(e => e.FullName ?? e.Name).ToList();
                throw new ToolError("Couldn't create a node named '" + name + "'." + (close.Count > 0 ? " Closest library names: " + string.Join(", ", close) + "." : " Try search_nodes."));
            }
            if (alts.Count > 0) info["other_overloads"] = alts;
            return node;
        }

        private static void ApplyExtras(Dyn d, NodeModel node, object value, int? inputCount, string title)
        {
            if (value != null) d.SetValue(node, "Value", ValueText(value));
            // input_count both picks an overload and sizes variable-input nodes; only resize when it differs and the node allows it.
            if (inputCount.HasValue && node.InPorts.Count != inputCount.Value && (Dyn.IsPython(node) || node.GetType().Name.Contains("Variable") || node.GetType().BaseType?.Name.Contains("Variable") == true))
                d.SetInputCount(node, inputCount.Value);
            if (!string.IsNullOrWhiteSpace(title)) d.SetValue(node, "Name", title);
        }

        private static Dictionary<string, object> BuildGraph(Dyn d, Args a, Animator anim)
        {
            var specs = a.List("nodes").OfType<Dictionary<string, object>>().Select(x => new Args(x)).ToList();
            var wires = a.List("connections").OfType<Dictionary<string, object>>().Select(x => new Args(x)).ToList();
            if (specs.Count == 0 && wires.Count == 0) throw new ToolError("Give at least one node or connection.");
            if (specs.Count > 200) throw new ToolError("At most 200 nodes per call.");
            string groupTitle = a.Str("group");

            var refs = new Dictionary<string, NodeModel>(StringComparer.OrdinalIgnoreCase);
            var created = new Dictionary<string, object>();
            var errors = new List<string>();
            var notes = new List<string>();

            // Layout: column = longest chain of new nodes feeding this one.
            var depth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in specs)
            {
                string r = s.Str("ref");
                if (!string.IsNullOrWhiteSpace(r)) depth[r] = 0;
            }
            for (int pass = 0; pass < specs.Count; pass++)
            {
                bool changed = false;
                foreach (var w in wires)
                {
                    string f = w.Str("from") ?? "", to = w.Str("to") ?? "";
                    if (depth.ContainsKey(f) && depth.ContainsKey(to) && depth[to] < depth[f] + 1)
                    {
                        depth[to] = depth[f] + 1;
                        changed = true;
                    }
                }
                if (!changed) break;
            }
            double baseX = 0, baseY = 0;
            d.Ui(() =>
            {
                var existing = d.Nodes;
                baseX = existing.Count == 0 ? 0 : existing.Max(n => n.X) + 400;
                baseY = existing.Count == 0 ? 0 : existing.Min(n => n.Y);
            });
            var rowInColumn = new Dictionary<int, int>();

            // One Dynamo call per node and per wire, so Dynamo redraws in between (and the animation can play).
            foreach (var s in specs)
            {
                string r = s.Str("ref");
                if (string.IsNullOrWhiteSpace(r)) { errors.Add("A node has no 'ref'."); continue; }
                if (refs.ContainsKey(r)) { errors.Add("Duplicate ref '" + r + "'."); continue; }
                int col = depth.TryGetValue(r, out var dc) ? dc : 0;
                int row = rowInColumn.TryGetValue(col, out var rc) ? rc : 0;
                rowInColumn[col] = row + 1;
                double x = s.Num("x") ?? baseX + col * 320;
                double y = s.Num("y") ?? baseY + row * 180;
                int? count = s.Has("input_count") ? s.Int("input_count", 0) : (int?)null;
                NodeModel node = null;
                try
                {
                    var info = new Dictionary<string, object>();
                    node = d.Ui(() =>
                    {
                        NodeModel fresh;
                        if (s.Has("code")) fresh = d.CreateCodeBlock(s.Str("code"), x, y);
                        else if (s.Has("python")) fresh = d.CreatePython(s.Str("python"), Math.Max(0, s.Int("inputs", 1)), s.Str("engine"), x, y);
                        else if (s.Has("name")) fresh = AddNamed(d, s.Str("name"), count, x, y, info);
                        else throw new ToolError("needs 'name', 'code' or 'python'.");
                        ApplyExtras(d, fresh, s.Raw("value"), s.Has("code") || s.Has("python") ? null : count, s.Str("title"));
                        return fresh;
                    });
                    refs[r] = node;
                    created[r] = node.GUID.ToString();
                    if (info.ContainsKey("other_overloads")) notes.Add(r + ": picked " + Dyn.NodeType(node) + " (other overloads exist; pass input_count to choose).");
                }
                catch (ToolError e) { errors.Add("Node '" + r + "': " + e.Message); }
                if (node != null) anim.ShowNode(node);
            }

            int made = 0;
            foreach (var w in wires)
            {
                string f = w.Str("from"), to = w.Str("to");
                try
                {
                    NodeModel src = null, dst = null;
                    int o = 0, i = 0;
                    d.Ui(() =>
                    {
                        src = Lookup(d, refs, f);
                        dst = Lookup(d, refs, to);
                        o = d.Port(src, w.Raw("from_port"), false);
                        i = d.Port(dst, w.Raw("to_port"), true);
                    });
                    anim.BeforeWire(src, dst);
                    d.Ui(() => d.Connect(src, o, dst, i));
                    anim.AfterWire(src, dst, i);
                    made++;
                }
                catch (ToolError e) { errors.Add("Connection " + f + " -> " + to + ": " + e.Message); }
            }

            string groupId = null;
            if (!string.IsNullOrWhiteSpace(groupTitle) && refs.Count > 0)
            {
                try { groupId = d.Ui(() => R.Str(d.Group(refs.Values.ToList(), groupTitle, null), "GUID")); }
                catch (ToolError e) { errors.Add("Group: " + e.Message); }
            }

            anim.Finish(refs.Values);

            var result = d.Ui(() => new Dictionary<string, object>
            {
                ["created"] = created,
                ["connections_made"] = made,
                ["nodes"] = refs.Values.Select(n => d.Summary(n)).ToList(),
            });
            if (groupId != null) result["group_id"] = groupId;
            if (notes.Count > 0) result["notes"] = notes;
            if (errors.Count > 0) result["errors"] = errors;
            return result;
        }

        private static NodeModel Lookup(Dyn d, Dictionary<string, NodeModel> refs, string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ToolError("missing node ref.");
            NodeModel n;
            if (refs.TryGetValue(key, out n)) return n;
            return d.Node(key);
        }

        private static List<NodeModel> OutputNodes(Dyn d)
        {
            // Results: Watch nodes, and nodes whose outputs go nowhere (except plain input nodes such as sliders).
            return d.Nodes.Where(n => Dyn.IsWatch(n) || (n.OutPorts.Count > 0 && n.OutPorts.All(p => p.Connectors.Count == 0) && Dyn.InputSettings(n) == null))
                .Take(30).ToList();
        }

        private static Dictionary<string, object> NodeValue(Dyn d, NodeModel n)
        {
            var v = new Dictionary<string, object> { ["id"] = n.GUID.ToString(), ["name"] = n.Name, ["state"] = Dyn.State(n), ["value"] = d.Value(n) };
            var msgs = Dyn.Messages(n);
            if (msgs.Count > 0) v["messages"] = msgs;
            return v;
        }

        private static Dictionary<string, object> RunReport(Dyn d)
        {
            var errors = new List<object>();
            var warnings = new List<object>();
            foreach (var n in d.Nodes)
            {
                bool isError;
                if (!Dyn.IsProblem(n, out isError)) continue;
                var item = new Dictionary<string, object> { ["id"] = n.GUID.ToString(), ["name"] = n.Name, ["messages"] = Dyn.Messages(n) };
                (isError ? errors : warnings).Add(item);
            }
            return new Dictionary<string, object>
            {
                ["errors"] = errors,
                ["warnings"] = warnings,
                ["outputs"] = OutputNodes(d).Select(n => NodeValue(d, n)).ToList(),
                ["run_mode"] = d.RunMode(),
            };
        }

        private static ToolResult UndoRedo(Dyn d, string op, int steps)
        {
            steps = Math.Max(1, Math.Min(50, steps));
            return ToolResult.Data(d.Ui(() =>
            {
                for (int i = 0; i < steps; i++) d.Exec(d.Cmd("UndoRedoCommand", op));
                return new Dictionary<string, object> { ["done"] = op + " x" + steps, ["nodes"] = d.Ws.Nodes.Count() };
            }));
        }
    }
}
