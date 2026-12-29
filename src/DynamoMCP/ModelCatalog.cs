using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace DynamoMCP
{
    internal static class ModelCatalog
    {
        public static bool Safe(string id) => id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._:/+\[\]-]{0,159}\z");

        private static IEnumerable<Row> Rows(Row row, string key) =>
            (row?.Field(key) as List<object>)?.OfType<Row>() ?? Enumerable.Empty<Row>();

        public static Dictionary<string,string> Read(Row data, bool codex)
        {
            var result = new Dictionary<string,string>();
            foreach (var item in Rows(data, "models"))
            {
                if (codex && !Equals(item.Field("visibility"), "list")) continue;
                string id = item.Field(codex ? "slug" : "value") as string;
                if (!Safe(id) || id == "default") continue;
                result[id] = item.Field(codex ? "display_name" : "displayName") as string ?? id;
            }
            return result;
        }

        private static object Field(this Row row, string key) => row.TryGetValue(key, out var value) ? value : null;

        public static Dictionary<string,string> Codex()
        {
            string home = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(home))
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            return Read(Json.Parse(File.ReadAllText(Path.Combine(home, "models_cache.json"))) as Row, true);
        }

        // Query on demand without sending a user prompt or attaching Dynamo tools.
        public static Dictionary<string,string> Discover(bool claude)
        {
            string cli = claude ? ClaudeCli.Find() : AntigravityCli.Find();
            if (cli == null) throw new InvalidOperationException("CLI not found");
            string args = claude
                ? "-p --input-format stream-json --output-format stream-json --verbose --no-session-persistence --strict-mcp-config --tools \"\""
                : AntigravityCli.Arguments;
            var start = new ProcessStartInfo(cli, args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetTempPath()
            };
            if (cli.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                start.FileName = "cmd.exe";
                start.Arguments = "/d /s /c \"\"" + cli + "\" " + args + "\"";
            }
            using (var p = Process.Start(start))
            {
                void Stop() { try { if (!p.HasExited) p.Kill(); } catch { } }
                using var timeout = new Timer(_ => Stop(), null, 15000, Timeout.Infinite);
                try
                {
                    p.BeginErrorReadLine();
                    using var writer = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
                    if (!claude) return new AntigravityCli(p.StandardOutput, writer).Discover(start.WorkingDirectory);
                    writer.WriteLine(Json.Write(new Row { ["type"] = "control_request", ["request_id"] = "catalog", ["request"] = new Row { ["subtype"] = "initialize" } }));
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        var envelope = (Json.Parse(line) as Row)?.Field("response") as Row;
                        if (Equals(envelope?.Field("request_id"), "catalog"))
                            return Read(envelope.Field("response") as Row, false);
                    }
                    throw new IOException();
                }
                finally { Stop(); }
            }
        }
    }
}
