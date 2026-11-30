using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DynamoMCP
{
    /// <summary>
    /// The person's rules, from %APPDATA%\DynamoMCP\rules.json (created with defaults on first run).
    /// Re-read whenever the file changes, so edits apply without restarting Revit.
    ///
    ///   read_only        true = only tools that change nothing are offered
    ///   disabled_tools   tools that are never offered
    ///   ask_first_tools  tools that refuse until the AI asked the person and passes confirm: true
    ///   guidelines       how to build graphs; given to every AI client (get_status, get_rules)
    /// </summary>
    internal sealed class Rules
    {
        public bool ReadOnly;
        public bool Animate;
        public bool CheckUpdates = true;
        public string AnimationSpeed = "normal";
        public HashSet<string> Disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> AskFirst = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Guidelines = new List<string>();
        public List<string> KnowledgeFolders = new List<string>();
        public string Problem;

        public static string FilePath
        {
            get
            {
                string over = Environment.GetEnvironmentVariable("DYNAMO_MCP_RULES");
                if (!string.IsNullOrWhiteSpace(over)) return over;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamoMCP", "rules.json");
            }
        }

        private static readonly object Gate = new object();
        private static Rules _cached;
        private static DateTime _stamp;

        public const string DefaultFile = @"{
  ""_help"": ""Rules for Dynamo MCP. Saved changes apply to the next AI request; no restart needed. Tool names: ask the AI to call get_rules, or see README.md."",

  ""read_only"": false,

  ""animate"": true,
  ""animation_speed"": ""normal"",

  ""knowledge_folders"": [],

  ""disabled_tools"": [],

  ""ask_first_tools"": [
    ""run_graph"",
    ""install_package"",
    ""delete_nodes"",
    ""new_workspace"",
    ""open_workspace"",
    ""save_workspace""
  ],

  ""guidelines"": [
    ""Rule 1: use Dynamo's original (built-in) nodes first. search_nodes marks each result's source and lists built-in nodes first."",
    ""Rule 2: only if no built-in node can do the job, find a suitable package with search_packages (well downloaded, made for this Dynamo; prefer packages the person already uses), tell the person which one and why, and install it with install_package."",
    ""Rule 3: only if neither built-in nodes nor a package can do it, write a Python Script node (add_python_node), and say why."",
    ""Exception to the rules above: if the person explicitly asks for Python code or a Python script, write it as a Python Script node straight away (add_python_node), without trying built-in nodes or packages first. Rule 3 only applies when they did not ask for Python."",
    ""If the request is unclear in a way that changes what you would build, or a wrong guess could remove or overwrite existing work, ask the person one short question with two to four options before editing. Do not ask about small details: choose sensible defaults and say what you assumed."",
    ""Before building, call knowledge_search for similar scripts in the person's own library and reuse their approach, node choices and naming."",
    ""Code Block is fine for short maths, ranges and lists."",
    ""Use the fewest nodes that give a correct, robust result: prefer one node that does the job over a chain of several, combine short maths into one Code Block, and don't add nodes that aren't needed (extra Watch nodes, duplicate inputs, unused outputs)."",
    ""Before editing, call get_graph and work with what is already on the canvas; don't rebuild parts that exist."",
    ""Lay graphs out left to right in the order data flows: inputs on the left, results on the right."",
    ""Give every input node (Number, String, Boolean, sliders, file paths) a clear title with rename_node."",
    ""Put each logical step in a group (create_group) with a short title, e.g. 'Inputs', 'Get walls', 'Set parameters'."",
    ""Use units the person uses (millimetres unless they say otherwise) and say which units you assumed."",
    ""In Python nodes: comment the purpose at the top, wrap Revit changes in a transaction, and assign results to OUT."",
    ""After running, report errors and warnings from run_graph in plain words before doing anything else."",
    ""Never save the graph unless the person asks.""
  ]
}
";

        public static Rules Current()
        {
            lock (Gate)
            {
                string path = FilePath;
                try
                {
                    if (!File.Exists(path))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllText(path, DefaultFile);
                    }
                    var stamp = File.GetLastWriteTimeUtc(path);
                    if (_cached != null && stamp == _stamp) return _cached;
                    _cached = Parse(File.ReadAllText(path));
                    _stamp = stamp;
                }
                catch (Exception e)
                {
                    // A broken file must not lock the person out: keep the last good rules, or safe defaults.
                    var fallback = _cached ?? Parse(DefaultFile);
                    fallback.Problem = "rules.json couldn't be read (" + e.Message + "); using " + (_cached != null ? "the last good rules." : "the default rules.");
                    _cached = fallback;
                }
                return _cached;
            }
        }

        private static Rules Parse(string text)
        {
            var d = Json.Parse(text) as Dictionary<string, object>;
            if (d == null) throw new FormatException("the file must contain a JSON object");
            // A key the file leaves out takes its default, so a partial file (e.g. one the setup wrote with
            // only knowledge_folders) still gets the standard guidelines and ask-first tools.
            var defaults = ReferenceEquals(text, DefaultFile) ? null : Json.Parse(DefaultFile) as Dictionary<string, object>;
            Func<string, Dictionary<string, object>> from = key => d.ContainsKey(key) || defaults == null ? d : defaults;
            var r = new Rules();
            object v;
            if (from("read_only").TryGetValue("read_only", out v) && v is bool b) r.ReadOnly = b;
            if (from("animate").TryGetValue("animate", out v) && v is bool anim) r.Animate = anim;
            if (d.TryGetValue("check_updates", out v) && v is bool cu) r.CheckUpdates = cu;
            if (from("animation_speed").TryGetValue("animation_speed", out v) && v is string speed && speed.Trim() != "") r.AnimationSpeed = speed.Trim();
            foreach (var s in Strings(from("disabled_tools"), "disabled_tools")) r.Disabled.Add(s);
            foreach (var s in Strings(from("ask_first_tools"), "ask_first_tools")) r.AskFirst.Add(s);
            r.Guidelines = Strings(from("guidelines"), "guidelines").ToList();
            r.KnowledgeFolders = Strings(from("knowledge_folders"), "knowledge_folders").Select(Environment.ExpandEnvironmentVariables).ToList();
            return r;
        }

        private static IEnumerable<string> Strings(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) yield break;
            if (v is string one) { if (!string.IsNullOrWhiteSpace(one)) yield return one.Trim(); yield break; }
            if (v is List<object> list)
                foreach (var x in list)
                    if (x != null && !string.IsNullOrWhiteSpace(Convert.ToString(x, CultureInfo.InvariantCulture)))
                        yield return Convert.ToString(x, CultureInfo.InvariantCulture).Trim();
        }

        /// <summary>Change one top-level setting in rules.json (keeps the others), e.g. from the Dynamo menu.</summary>
        public static void SetValue(string key, object value)
        {
            lock (Gate)
            {
                string path = FilePath;
                Current(); // make sure the file exists
                var d = Json.Parse(File.ReadAllText(path)) as Dictionary<string, object> ?? new Dictionary<string, object>();
                d[key] = value;
                // One key per line so the file stays easy to edit by hand.
                var lines = d.Select(kv => "  " + Json.Write(kv.Key) + ": " + Json.Write(kv.Value));
                File.WriteAllText(path, "{\n" + string.Join(",\n", lines) + "\n}\n");
                _cached = null;
            }
        }

        /// <summary>Whether a tool is offered at all under these rules.</summary>
        public bool Offers(ToolDef t)
        {
            if (Disabled.Contains(t.Name)) return false;
            if (ReadOnly && !t.ReadOnly) return false;
            return true;
        }

        /// <summary>Null when the call may go ahead; otherwise why not, in words for the AI.</summary>
        public string Refusal(ToolDef t, Args a)
        {
            if (Disabled.Contains(t.Name))
                return "The person has turned off '" + t.Name + "' in Dynamo MCP's rules (" + FilePath + ").";
            if (ReadOnly && !t.ReadOnly)
                return "Dynamo MCP is in read-only mode (read_only in " + FilePath + "), so '" + t.Name + "' can't change the graph. Tell the person what you would change instead.";
            if (AskFirst.Contains(t.Name) && !a.Bool("confirm", false))
                return "The person's rules say to ask before using '" + t.Name + "'. Tell them exactly what it will do, wait for their OK, then call it again with confirm: true.";
            return null;
        }

        public Dictionary<string, object> Describe()
        {
            var d = new Dictionary<string, object>
            {
                ["file"] = FilePath,
                ["read_only"] = ReadOnly,
                ["animate"] = Animate,
                ["animation_speed"] = AnimationSpeed,
                ["disabled_tools"] = Disabled.OrderBy(x => x).ToList(),
                ["ask_first_tools"] = AskFirst.OrderBy(x => x).ToList(),
                ["guidelines"] = Guidelines,
                ["knowledge_folders"] = KnowledgeFolders,
            };
            if (Problem != null) d["problem"] = Problem;
            return d;
        }
    }
}
