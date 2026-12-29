using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace DynamoMCP
{
    internal static class CodexCli
    {
        private const string AccessTokenVariable = "DYNAMO_MCP_ACCESS_TOKEN";
        public const string InstallHelp =
            "Codex CLI was not found. Install it from https://developers.openai.com/codex/cli, then run codex login in a terminal and send your message again.";

        public static readonly IReadOnlyDictionary<string, string> Models = new Dictionary<string, string>
        {
            ["gpt-6.2-sol"] = "GPT-6.2 Sol",
            ["gpt-6.2-astra"] = "GPT-6.2 Astra",
            ["gpt-6.1-sol"] = "GPT-6.1 Sol",
            ["gpt-6.1-terra"] = "GPT-6.1 Terra",
            ["gpt-6-astra"] = "GPT-6 Astra",
            ["gpt-6-luna"] = "GPT-6 Luna",
        };

        public static string Find()
        {
            string cli = ClaudeCli.FindOnPath("codex.exe", "codex.cmd");
            if (cli != null) return cli;

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string app = Path.Combine(local, "Programs", "OpenAI", "Codex", "bin", "codex.exe");
            if (File.Exists(app)) return app;

            string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "codex.cmd");
            return File.Exists(npm) ? npm : null;
        }

        public static void Configure(ProcessStartInfo start, string url, string sessionId, string model, string accessToken)
        {
            // The prompt goes through stdin. Only validated model IDs, a local URL, and a UUID go on the command line.
            var endpoint = new Uri(url);
            if (endpoint.Scheme != Uri.UriSchemeHttp || !endpoint.IsLoopback || endpoint.AbsolutePath != "/mcp")
                throw new ArgumentException("Expected a local Dynamo MCP URL.", nameof(url));

            // Keep the CLI's sign-in while using this panel's tool configuration.
            string args = "exec --json --skip-git-repo-check --ignore-user-config" +
                " -c sandbox_mode=read-only -c approval_policy=never -c web_search=disabled" +
                " --disable shell_tool --disable apps --disable plugins --disable hooks --disable multi_agent" +
                " -c mcp_servers.dynamo.url=http://localhost:" + endpoint.Port + "/mcp" +
                " -c mcp_servers.dynamo.required=true" +
                " -c mcp_servers.dynamo.bearer_token_env_var=" + AccessTokenVariable;
            start.EnvironmentVariables[AccessTokenVariable] = accessToken;
            bool resume = Guid.TryParse(sessionId, out Guid id);
            if (resume) args += " resume";
            if (model != null && ModelCatalog.Safe(model)) args += " --model " + model;
            if (resume) args += " " + id.ToString("D");
            start.Arguments = args + " -";
        }

        public static bool IsMissingSession(string error)
        {
            return error.IndexOf("no rollout found for thread id", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   error.IndexOf("no session found", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string Hint(string error)
        {
            string detail = error.ToLowerInvariant();
            if (detail.Contains("login") || detail.Contains("logged in") || detail.Contains("authenticat") || detail.Contains("401"))
                return "Check your sign-in with codex login status, or run codex login to sign in again.";
            return "";
        }
    }
}
