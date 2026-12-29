using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DynamoMCP
{
    /// <summary>One Dynamo chat turn over Antigravity's newline-delimited Agent Client Protocol.</summary>
    internal sealed class AntigravityCli
    {
        private const string ServerName = "dynamo_chat";
        private static readonly Version MinimumVersion = new Version(1, 5, 26);
        public const string Arguments = "acp --include-default-customizations=false --sandbox";
        public const string InstallHelp = "Antigravity CLI was not found. Install it from https://antigravity.google/docs/cli/ and sign in with agy login.";
        private const string UpdateHelp = "Update Antigravity CLI to 1.5.26 or later with agy update.";
        private readonly TextReader _input;
        private readonly TextWriter _output;
        private int _nextId;

        public AntigravityCli(TextReader input, TextWriter output)
        {
            _input = input;
            _output = output;
        }

        public static string Find()
        {
            string cli = ClaudeCli.FindOnPath("agy.exe", "agy.cmd");
            if (cli != null) return cli;
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
            return File.Exists(local) ? local : null;
        }

        private void Initialize()
        {
            var hello = Request("initialize", Map(("protocolVersion", 1), ("clientCapabilities", Map()),
                ("clientInfo", Map(("name", "dynamo-mcp"), ("version", McpServer.Version)))));
            string version = S(O(hello, "agentInfo"), "version")?.Split('-')[0];
            var capabilities = O(hello, "agentCapabilities");
            if (!Version.TryParse(version, out Version installed) || installed < MinimumVersion ||
                !Equals(G(O(capabilities, "mcpCapabilities"), "http"), true))
                throw new InvalidOperationException(UpdateHelp);

        }

        public Dictionary<string,string> Discover(string directory)
        {
            Initialize();
            var opened = Request("session/new", Map(("cwd", directory), ("mcpServers", new object[0])));
            return Options(opened, out _);
        }

        internal static Dictionary<string,string> Options(Dictionary<string,object> opened, out string config)
        {
            var choices = new Dictionary<string,string>();
            config = null;
            IEnumerable<Dictionary<string,object>> Rows(object rows) =>
                (rows as List<object>)?.OfType<Dictionary<string,object>>() ?? Enumerable.Empty<Dictionary<string,object>>();
            void AddOptions(object options)
            {
                foreach (var item in Rows(options))
                {
                    if (G(item, "options") != null) AddOptions(G(item, "options"));
                    else if (S(item, "value") is string id) choices[id] = S(item, "name") ?? id;
                }
            }
            foreach (var option in Rows(G(opened, "configOptions")))
                if (S(option, "category") == "model" || S(option, "id") == "model")
                {
                    AddOptions(G(option, "options"));
                    if (choices.Count > 0) { config = S(option, "id"); return choices; }
                }
            foreach (var item in Rows(G(O(opened, "models"), "availableModels")))
                if (S(item, "modelId") is string id) choices[id] = S(item, "name") ?? id;
            return choices;
        }

        public void RunTurn(string cwd, string url, string accessToken, string sessionId, string instructions, string prompt,
            Action<string> sessionReady, Action<Dictionary<string, object>> update, string model = null)
        {
            Initialize();
            var server = Map(("type", "http"), ("name", ServerName), ("url", url),
                ("headers", new[] { Map(("name", "Authorization"), ("value", "Bearer " + accessToken)) }));
            var meta = Map(("antigravity", Map(("systemPrompt", Map(("append", instructions))),
                ("eagerMcpServers", new[] { ServerName }))));
            var session = Map(("cwd", cwd), ("mcpServers", new[] { server }), ("_meta", meta));
            bool resume = !string.IsNullOrWhiteSpace(sessionId);
            if (resume) session["sessionId"] = sessionId;
            var opened = Request(resume ? "session/resume" : "session/new", session);
            sessionId = S(opened, "sessionId") ?? sessionId;
            if (string.IsNullOrWhiteSpace(sessionId)) throw new InvalidOperationException("Antigravity did not return a session ID.");
            sessionReady(sessionId);

            var modes = O(opened, "modes");
            if (modes != null && S(modes, "currentModeId") != "default")
                Request("session/set_mode", Map(("sessionId", sessionId), ("modeId", "default")));

            if (model != null)
            {
                if (!Options(opened, out string config).ContainsKey(model))
                    throw new InvalidOperationException("Model unavailable. Refresh Antigravity models or choose Default.");
                if (config != null)
                    Request("session/set_config_option", Map(("sessionId", sessionId), ("configId", config), ("value", model)));
                else Request("session/set_model", Map(("sessionId", sessionId), ("modelId", model)));
            }

            var result = Request("session/prompt", Map(("sessionId", sessionId),
                ("prompt", new[] { Map(("type", "text"), ("text", prompt)) })), sessionId, update);
            string reason = S(result, "stopReason");
            if (reason != "end_turn" && reason != "stop_sequence")
                throw new InvalidOperationException("Antigravity ended the turn: " + (reason ?? "unknown reason"));
        }

        private Dictionary<string, object> Request(string method, Dictionary<string, object> parameters,
            string sessionId = null, Action<Dictionary<string, object>> update = null)
        {
            string id = (++_nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Send(Map(("jsonrpc", "2.0"), ("id", id), ("method", method), ("params", parameters)));
            string line;
            while ((line = _input.ReadLine()) != null)
            {
                var message = Json.Parse(line) as Dictionary<string, object>;
                string incoming = S(message, "method");
                object responseId = G(message, "id");
                if (incoming != null)
                {
                    var data = O(message, "params");
                    if (responseId != null)
                    {
                        var reply = Map(("jsonrpc", "2.0"), ("id", responseId));
                        if (incoming == "session/request_permission")
                            reply["result"] = PermissionResult(data, sessionId);
                        else reply["error"] = Map(("code", -32601), ("message", "Unsupported client request"));
                        Send(reply);
                    }
                    else if (incoming == "session/update" && update != null && S(data, "sessionId") == sessionId)
                    {
                        var change = O(data, "update");
                        if (change != null) update(change);
                    }
                    continue;
                }
                if (!Equals(responseId, id)) continue;
                var error = O(message, "error");
                if (error != null) throw new InvalidOperationException(S(error, "message") ?? "Antigravity reported a protocol error.");
                return O(message, "result") ?? Map();
            }
            throw new IOException("Antigravity closed its connection during " + method + ".");
        }

        private void Send(Dictionary<string, object> message)
        {
            _output.WriteLine(Json.Write(message));
            _output.Flush();
        }

        private static Dictionary<string, object> PermissionResult(Dictionary<string, object> request, string sessionId)
        {
            var tool = O(request, "toolCall");
            // Dynamo's MCP server still enforces its own Allow / Deny dialogs. Decline other host permission requests.
            bool allowed = sessionId != null && S(request, "sessionId") == sessionId && DynamoTool(tool, out _) != null;
            var options = G(request, "options") as List<object>;
            string kind = allowed ? "allow_once" : "reject_once";
            var choice = options?.OfType<Dictionary<string, object>>().FirstOrDefault(o => S(o, "kind") == kind);
            string optionId = S(choice, "optionId");
            return Map(("outcome", optionId == null ? Map(("outcome", "cancelled")) : Map(("outcome", "selected"), ("optionId", optionId))));
        }

        public static string DynamoTool(Dictionary<string, object> update, out Dictionary<string, object> arguments)
        {
            arguments = O(update, "rawInput");
            string name = S(update, "name");
            if (name == "call_mcp_tool")
            {
                if (S(arguments, "ServerName") != ServerName) return null;
                name = S(arguments, "ToolName");
                arguments = O(arguments, "Arguments");
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
            foreach (string prefix in new[] { "mcp__" + ServerName + "__", "mcp_" + ServerName + "_", ServerName + "/" })
                if (name != null && name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length)
                    return name.Substring(prefix.Length);
            return null;
        }

        public static string Hint(string detail) => detail.IndexOf("authenticat", StringComparison.OrdinalIgnoreCase) >= 0 ||
            detail.IndexOf("sign in", StringComparison.OrdinalIgnoreCase) >= 0 ? "Run agy login in a terminal, then send your message again." : "";

        public static bool IsMissingSession(string detail) => detail.IndexOf("conversation not found", StringComparison.OrdinalIgnoreCase) >= 0 ||
            detail.IndexOf("session not found", StringComparison.OrdinalIgnoreCase) >= 0;

        private static Dictionary<string, object> Map(params (string Key, object Value)[] fields) => fields.ToDictionary(f => f.Key, f => f.Value);
        private static object G(Dictionary<string, object> value, string key) => value != null && value.TryGetValue(key, out var item) ? item : null;
        private static string S(Dictionary<string, object> value, string key) => G(value, key) as string;
        private static Dictionary<string, object> O(Dictionary<string, object> value, string key) => G(value, key) as Dictionary<string, object>;
    }
}
