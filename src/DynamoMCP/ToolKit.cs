using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DynamoMCP
{
    /// <summary>An error the AI client should see as a failed tool call, in plain words.</summary>
    internal sealed class ToolError : Exception
    {
        public ToolError(string message) : base(message) { }
    }

    internal sealed class ToolDef
    {
        public string Name;
        public string Title;
        public string Description;
        public Dictionary<string, object> Schema;
        public bool ReadOnly;
        public bool Destructive;
        public Func<Args, ToolResult> Run;

        /// <param name="askFirst">The person's rules say to ask before this tool: add a 'confirm' argument and say so.</param>
        public Dictionary<string, object> Describe(bool askFirst = false)
        {
            var schema = Schema;
            string description = Description;
            if (askFirst)
            {
                schema = new Dictionary<string, object>(Schema);
                var props = new Dictionary<string, object>(Schema.TryGetValue("properties", out var p) ? (Dictionary<string, object>)p : new Dictionary<string, object>());
                props["confirm"] = S.Bool("Set to true only after the person agreed to this action.");
                schema["properties"] = props;
                description += " ASK THE PERSON FIRST: explain what this will do, and pass confirm: true only after they agree.";
            }
            return new Dictionary<string, object>
            {
                ["name"] = Name,
                ["title"] = Title ?? Name,
                ["description"] = description,
                ["inputSchema"] = schema,
                ["annotations"] = new Dictionary<string, object>
                {
                    ["title"] = Title ?? Name,
                    ["readOnlyHint"] = ReadOnly,
                    ["destructiveHint"] = Destructive,
                    ["openWorldHint"] = false,
                },
            };
        }
    }

    internal sealed class ToolResult
    {
        public readonly List<object> Content = new List<object>();
        public bool IsError;

        public static ToolResult Text(string text)
        {
            var r = new ToolResult();
            r.Content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = text ?? "" });
            return r;
        }

        public static ToolResult Data(object data)
        {
            return Text(Json.Write(data));
        }

        public static ToolResult Image(string base64Png, string caption)
        {
            var r = new ToolResult();
            r.Content.Add(new Dictionary<string, object> { ["type"] = "image", ["data"] = base64Png, ["mimeType"] = "image/png" });
            if (!string.IsNullOrEmpty(caption)) r.Content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = caption });
            return r;
        }

        public static ToolResult Error(string message)
        {
            var r = Text(message);
            r.IsError = true;
            return r;
        }

        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object> { ["content"] = Content };
            if (IsError) d["isError"] = true;
            return d;
        }
    }

    /// <summary>Typed access to a tool call's arguments, with plain-English errors.</summary>
    internal sealed class Args
    {
        private readonly Dictionary<string, object> _d;

        public Args(Dictionary<string, object> d)
        {
            _d = d ?? new Dictionary<string, object>();
        }

        public bool Has(string name)
        {
            return _d.ContainsKey(name) && _d[name] != null;
        }

        public object Raw(string name)
        {
            object v;
            return _d.TryGetValue(name, out v) ? v : null;
        }

        public string Str(string name, string fallback = null)
        {
            object v = Raw(name);
            return v == null ? fallback : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public string ReqStr(string name)
        {
            string s = Str(name);
            if (string.IsNullOrWhiteSpace(s)) throw new ToolError("Missing required argument '" + name + "'.");
            return s;
        }

        public double? Num(string name)
        {
            object v = Raw(name);
            if (v == null) return null;
            if (v is long l) return l;
            if (v is double d) return d;
            double p;
            if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out p)) return p;
            throw new ToolError("Argument '" + name + "' must be a number.");
        }

        public int Int(string name, int fallback)
        {
            double? v = Num(name);
            return v.HasValue ? (int)Math.Round(v.Value) : fallback;
        }

        public bool Bool(string name, bool fallback)
        {
            object v = Raw(name);
            if (v == null) return fallback;
            if (v is bool b) return b;
            bool p;
            if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out p)) return p;
            throw new ToolError("Argument '" + name + "' must be true or false.");
        }

        public List<object> List(string name)
        {
            object v = Raw(name);
            if (v == null) return new List<object>();
            if (v is List<object> l) return l;
            if (v is string s) return new List<object> { s };
            if (v is IEnumerable e) return e.Cast<object>().ToList();
            return new List<object> { v };
        }

        public List<string> Strings(string name)
        {
            return List(name).Where(x => x != null).Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList();
        }
    }

    /// <summary>JSON Schema builders for tool inputs.</summary>
    internal static class S
    {
        public static Dictionary<string, object> Str(string description)
        {
            return new Dictionary<string, object> { ["type"] = "string", ["description"] = description };
        }

        public static Dictionary<string, object> Num(string description)
        {
            return new Dictionary<string, object> { ["type"] = "number", ["description"] = description };
        }

        public static Dictionary<string, object> Int(string description)
        {
            return new Dictionary<string, object> { ["type"] = "integer", ["description"] = description };
        }

        public static Dictionary<string, object> Bool(string description)
        {
            return new Dictionary<string, object> { ["type"] = "boolean", ["description"] = description };
        }

        public static Dictionary<string, object> Enum(string description, params string[] values)
        {
            return new Dictionary<string, object> { ["type"] = "string", ["description"] = description, ["enum"] = values };
        }

        /// <summary>A port: its index (0-based) or its name.</summary>
        public static Dictionary<string, object> Port(string description)
        {
            return new Dictionary<string, object>
            {
                ["description"] = description,
                ["anyOf"] = new List<object>
                {
                    new Dictionary<string, object> { ["type"] = "integer" },
                    new Dictionary<string, object> { ["type"] = "string" },
                },
            };
        }

        /// <summary>A value of any JSON type.</summary>
        public static Dictionary<string, object> Any(string description)
        {
            return new Dictionary<string, object>
            {
                ["description"] = description,
                ["anyOf"] = new List<object>
                {
                    new Dictionary<string, object> { ["type"] = "string" },
                    new Dictionary<string, object> { ["type"] = "number" },
                    new Dictionary<string, object> { ["type"] = "boolean" },
                },
            };
        }

        public static Dictionary<string, object> Arr(string description, Dictionary<string, object> items)
        {
            return new Dictionary<string, object> { ["type"] = "array", ["description"] = description, ["items"] = items };
        }

        public static Dictionary<string, object> Obj(params (string name, Dictionary<string, object> schema, bool required)[] props)
        {
            var p = new Dictionary<string, object>();
            var req = new List<object>();
            foreach (var x in props)
            {
                p[x.name] = x.schema;
                if (x.required) req.Add(x.name);
            }
            var d = new Dictionary<string, object> { ["type"] = "object", ["properties"] = p };
            if (req.Count > 0) d["required"] = req;
            return d;
        }
    }
}
