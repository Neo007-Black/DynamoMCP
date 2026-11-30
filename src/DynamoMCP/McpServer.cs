using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace DynamoMCP
{
    /// <summary>
    /// A Model Context Protocol server over Streamable HTTP (JSON responses, no SSE stream), bound to
    /// localhost only. It needs no admin rights: HTTP.sys lets any user listen on http://localhost:port/.
    /// </summary>
    internal sealed class McpServer : IDisposable
    {
        public const string Version = "1.0.0";
        private static readonly string[] Protocols = { "2025-06-18", "2025-03-26", "2024-11-05" };

        private readonly HttpListener _listener;
        private readonly Dictionary<string, ToolDef> _tools;
        private readonly Action<string> _log;
        private readonly object _toolLock = new object();
        private readonly Thread _thread;
        private volatile bool _stopping;

        public int Port { get; }
        public string Url => "http://localhost:" + Port + "/mcp";

        private McpServer(HttpListener listener, int port, IEnumerable<ToolDef> tools, Action<string> log)
        {
            _listener = listener;
            Port = port;
            _tools = tools.ToDictionary(t => t.Name, StringComparer.Ordinal);
            _log = log ?? (_ => { });
            _thread = new Thread(Loop) { IsBackground = true, Name = "Dynamo MCP server" };
            _thread.Start();
        }

        /// <summary>Start on the first free port from <paramref name="firstPort"/> (ten tries), so several Revit versions can run at once.</summary>
        public static McpServer Start(int firstPort, IEnumerable<ToolDef> tools, Action<string> log)
        {
            Exception last = null;
            for (int port = firstPort; port < firstPort + 10; port++)
            {
                var l = new HttpListener();
                l.Prefixes.Add("http://localhost:" + port + "/");
                l.Prefixes.Add("http://127.0.0.1:" + port + "/");
                try
                {
                    l.Start();
                    return new McpServer(l, port, tools, log);
                }
                catch (HttpListenerException e)
                {
                    last = e;
                    try { l.Close(); } catch { }
                    // 127.0.0.1 can need a URL reservation on some machines; localhost alone never does.
                    var l2 = new HttpListener();
                    l2.Prefixes.Add("http://localhost:" + port + "/");
                    try
                    {
                        l2.Start();
                        return new McpServer(l2, port, tools, log);
                    }
                    catch (HttpListenerException e2)
                    {
                        last = e2;
                        try { l2.Close(); } catch { }
                    }
                }
            }
            throw new InvalidOperationException("No free port between " + firstPort + " and " + (firstPort + 9) + ": " + last?.Message);
        }

        private void Loop()
        {
            while (!_stopping)
            {
                HttpListenerContext ctx;
                try { ctx = _listener.GetContext(); }
                catch { if (_stopping) return; continue; }
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
        }

        private void Handle(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            try
            {
                // DNS-rebinding protection: only local pages may call us from a browser.
                string origin = req.Headers["Origin"];
                if (!string.IsNullOrEmpty(origin) && !IsLocal(origin))
                {
                    Reply(res, 403, "text/plain", "Forbidden origin.");
                    return;
                }
                string host = req.Headers["Host"] ?? "";
                if (!(host.StartsWith("localhost:") || host.StartsWith("127.0.0.1:") || host == "localhost" || host == "127.0.0.1"))
                {
                    Reply(res, 403, "text/plain", "Forbidden host.");
                    return;
                }

                string path = req.Url.AbsolutePath.TrimEnd('/');
                if (path != "/mcp" && path != "")
                {
                    Reply(res, 404, "text/plain", "Not found. The MCP endpoint is " + Url);
                    return;
                }

                if (req.HttpMethod == "GET")
                {
                    if (path == "")
                    {
                        Reply(res, 200, "text/plain", "Dynamo MCP " + Version + " is running. MCP endpoint: " + Url);
                        return;
                    }
                    res.AddHeader("Allow", "POST, DELETE");
                    Reply(res, 405, "text/plain", "This server does not open an SSE stream; POST JSON-RPC to " + Url);
                    return;
                }
                if (req.HttpMethod == "DELETE")
                {
                    Reply(res, 200, "text/plain", "");
                    return;
                }
                if (req.HttpMethod != "POST")
                {
                    Reply(res, 405, "text/plain", "Method not allowed.");
                    return;
                }

                // Access token: other programs on this PC can't use the tools without it.
                if (Rules.Current().RequireToken && !Security.Authorized(req.Headers["Authorization"]))
                {
                    res.AddHeader("WWW-Authenticate", "Bearer");
                    Reply(res, 401, "text/plain", "Dynamo MCP needs its access token (Authorization: Bearer <token>). It is in " + Security.TokenFile +
                                                   ". Run the Dynamo MCP setup again to reconnect Claude Desktop, or copy it from Dynamo's Dynamo MCP menu.");
                    return;
                }

                string body;
                using (var r = new StreamReader(req.InputStream, Encoding.UTF8)) body = r.ReadToEnd();

                object parsed;
                try { parsed = Json.Parse(body); }
                catch (Exception e)
                {
                    Reply(res, 400, "application/json", Json.Write(ErrorMsg(null, -32700, "Parse error: " + e.Message)));
                    return;
                }

                if (parsed is List<object> batch)
                {
                    var replies = batch.Select(m => Dispatch(m as Dictionary<string, object>, res)).Where(x => x != null).ToList();
                    if (replies.Count == 0) Reply(res, 202, "text/plain", "");
                    else Reply(res, 200, "application/json", Json.Write(replies));
                    return;
                }

                var reply = Dispatch(parsed as Dictionary<string, object>, res);
                if (reply == null) Reply(res, 202, "text/plain", "");
                else Reply(res, 200, "application/json", Json.Write(reply));
            }
            catch (Exception e)
            {
                _log("Dynamo MCP request failed: " + e.Message);
                try { Reply(res, 500, "text/plain", e.Message); } catch { }
            }
        }

        private static bool IsLocal(string origin)
        {
            Uri u;
            if (!Uri.TryCreate(origin, UriKind.Absolute, out u)) return false;
            return u.Host == "localhost" || u.Host == "127.0.0.1" || u.Host == "[::1]";
        }

        /// <summary>Handle one JSON-RPC message. Returns null for notifications and responses.</summary>
        private Dictionary<string, object> Dispatch(Dictionary<string, object> msg, HttpListenerResponse res)
        {
            if (msg == null) return ErrorMsg(null, -32600, "Invalid request.");
            object id;
            msg.TryGetValue("id", out id);
            string method = msg.TryGetValue("method", out var m) ? m as string : null;
            if (method == null) return null; // a response from the client; nothing to do
            bool isNotification = !msg.ContainsKey("id");
            var prms = msg.TryGetValue("params", out var p) ? p as Dictionary<string, object> : null;

            try
            {
                switch (method)
                {
                    case "initialize":
                        {
                            string asked = prms != null && prms.TryGetValue("protocolVersion", out var pv) ? pv as string : null;
                            string version = Protocols.Contains(asked) ? asked : Protocols[0];
                            try { res.AddHeader("Mcp-Session-Id", Guid.NewGuid().ToString("N")); } catch { }
                            return Ok(id, new Dictionary<string, object>
                            {
                                ["protocolVersion"] = version,
                                ["capabilities"] = new Dictionary<string, object>
                                {
                                    ["tools"] = new Dictionary<string, object> { ["listChanged"] = false },
                                },
                                ["serverInfo"] = new Dictionary<string, object> { ["name"] = "dynamo-mcp", ["title"] = "Dynamo MCP", ["version"] = Version },
                                ["instructions"] = InstructionsWithRules(),
                            });
                        }
                    case "ping":
                        return Ok(id, new Dictionary<string, object>());
                    case "tools/list":
                        {
                            var rules = Rules.Current();
                            return Ok(id, new Dictionary<string, object>
                            {
                                ["tools"] = _tools.Values.Where(rules.Offers).Select(t => t.Describe(rules.AskFirst.Contains(t.Name))).ToList(),
                            });
                        }
                    case "tools/call":
                        {
                            string name = prms != null && prms.TryGetValue("name", out var n) ? n as string : null;
                            ToolDef tool;
                            if (name == null || !_tools.TryGetValue(name, out tool))
                                return ErrorMsg(id, -32602, "Unknown tool: " + name);
                            var args = new Args(prms.TryGetValue("arguments", out var a) ? a as Dictionary<string, object> : null);
                            ToolResult result;
                            var rulesNow = Rules.Current();
                            string refusal = rulesNow.Refusal(tool, args);
                            if (refusal != null) return Ok(id, ToolResult.Error(refusal).ToJson());
                            if (rulesNow.AskFirst.Contains(tool.Name) &&
                                !Security.Approve(tool, prms.TryGetValue("arguments", out var raw) ? raw as Dictionary<string, object> : null))
                                return Ok(id, ToolResult.Error("The person did not allow '" + tool.Name + "' (they clicked Deny in Dynamo's approval window, or didn't answer). Don't try again; ask them what they'd like instead.").ToJson());
                            // One tool at a time: graph edits must not interleave.
                            lock (_toolLock)
                            {
                                try { result = tool.Run(args); }
                                catch (ToolError e) { result = ToolResult.Error(e.Message); }
                                catch (Exception e)
                                {
                                    var inner = e is System.Reflection.TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                                    _log("Dynamo MCP tool '" + name + "' failed: " + inner);
                                    result = ToolResult.Error(name + " failed: " + inner.Message);
                                }
                            }
                            return Ok(id, result.ToJson());
                        }
                    default:
                        if (isNotification || method.StartsWith("notifications/")) return null;
                        return ErrorMsg(id, -32601, "Method not found: " + method);
                }
            }
            catch (Exception e)
            {
                return isNotification ? null : ErrorMsg(id, -32603, e.Message);
            }
        }

        private const string Instructions =
            "This server edits the Dynamo graph that is open on this computer (Dynamo for Revit or Sandbox, versions 2.x-3.x). " +
            "Start with get_status, then get_graph to see what is there. Find exact node names with search_nodes before adding library nodes. " +
            "For anything with more than two nodes use build_graph: it creates nodes and wires them in one call. " +
            "Ports are given by 0-based index or by name. Code Block code is DesignScript (end each statement with ';'). " +
            "Python nodes read inputs from IN[0], IN[1]... and return results by assigning OUT. " +
            "Run with run_graph, then read results and warnings from what it returns, or get_node_values. Use screenshot to see the canvas. " +
            "Edits are on Dynamo's undo stack (undo tool). Save only when the person asks.";

        private static string InstructionsWithRules()
        {
            var rules = Rules.Current();
            var sb = new StringBuilder(Instructions);
            if (rules.Guidelines.Count > 0)
            {
                sb.Append("\n\nThe person's rules (follow them; get_rules shows them again):");
                foreach (var g in rules.Guidelines) sb.Append("\n- ").Append(g);
            }
            if (rules.KnowledgeFolders.Count > 0)
                sb.Append("\n\nThe person's own scripts are indexed. Before building, call knowledge_search and reuse how they already solve the task. ")
                  .Append("When rule 2 calls for a package, prefer packages they already use (knowledge_summary lists them).");
            if (rules.AskFirst.Count > 0)
                sb.Append("\n\nAsk the person before: ").Append(string.Join(", ", rules.AskFirst.OrderBy(x => x))).Append(". When you call one, Dynamo shows the person an Allow / Deny window; tell them what it will do first.");
            if (rules.ReadOnly) sb.Append("\n\nRead-only mode is on: describe changes instead of making them.");
            return sb.ToString();
        }

        private static Dictionary<string, object> Ok(object id, object result)
        {
            return new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        }

        private static Dictionary<string, object> ErrorMsg(object id, int code, string message)
        {
            return new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["error"] = new Dictionary<string, object> { ["code"] = code, ["message"] = message },
            };
        }

        private static void Reply(HttpListenerResponse res, int status, string contentType, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            res.StatusCode = status;
            res.ContentType = contentType + "; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            if (bytes.Length > 0) res.OutputStream.Write(bytes, 0, bytes.Length);
            res.OutputStream.Close();
        }

        public void Dispose()
        {
            _stopping = true;
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
        }
    }
}
