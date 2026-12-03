using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Dynamo.Wpf.Extensions;

namespace DynamoMCP
{
    /// <summary>
    /// Dynamo loads this view extension from the package's extra/ folder. On load it starts a local
    /// MCP server so AI clients (Claude, Codex, Cursor, VS Code...) can read and edit the open graph.
    /// Port: DYNAMO_MCP_PORT, else 3963 (the next free one if taken, e.g. a second Revit version).
    /// pkg.json lists no node_libraries, so Dynamo never imports this assembly as nodes.
    /// </summary>
    public class DynamoMcpViewExtension : IViewExtension
    {
        public const int DefaultPort = 3963;

        private McpServer _server;
        private Dyn _dyn;
        private static ClaudeChatWindow _chat;
        private static MenuItem _updateItem;
        private static System.Windows.Threading.Dispatcher _ui;

        public string UniqueId => "5b7e2c1a-9d4f-4e8b-a6c3-2f1d0e9b8a71";

        public string Name => "Dynamo MCP";

        public void Startup(ViewStartupParams viewStartupParams)
        {
        }

        public void Loaded(ViewLoadedParams viewLoadedParams)
        {
            try
            {
                _dyn = new Dyn(viewLoadedParams);
                _ui = viewLoadedParams.DynamoWindow.Dispatcher;
                var dynamoWindow = viewLoadedParams.DynamoWindow;
                // Ask-first tools wait for the person's click in this window (the AI can't approve itself).
                Security.Approver = (name, title, details) =>
                {
                    bool ok = false;
                    _ui.Invoke(new Action(() =>
                    {
                        var w = new ApprovalWindow(title, name, details);
                        try { w.Owner = (_chat != null && _chat.IsVisible) ? (Window)_chat : dynamoWindow; } catch { }
                        w.ShowDialog();
                        ok = w.Allowed;
                        Security.LastAlways = w.Always;
                    }));
                    return ok;
                };
                var unusedToken = Security.Token; // make sure the token file exists for the setup and scripts
                int port = DefaultPort;
                string env = Environment.GetEnvironmentVariable("DYNAMO_MCP_PORT");
                int fromEnv;
                if (!string.IsNullOrWhiteSpace(env) && int.TryParse(env, NumberStyles.Integer, CultureInfo.InvariantCulture, out fromEnv) && fromEnv > 0 && fromEnv < 65536)
                    port = fromEnv;

                McpServer server = null;
                var tools = Tools.Build(_dyn, () => server?.Url);
                server = McpServer.Start(port, tools, _dyn.Log);
                _server = server;
                _dyn.Log("Dynamo MCP " + McpServer.Version + " is listening on " + server.Url + " (" + tools.Count + " tools).");
                try { AddMenu(viewLoadedParams, server.Url, _dyn); } catch { }
                try { StartUpdateCheck(viewLoadedParams.DynamoWindow); } catch { }
            }
            catch (Exception e)
            {
                _dyn?.Log("Dynamo MCP couldn't start: " + e.Message);
                try
                {
                    MessageBox.Show("Dynamo MCP couldn't start:\n" + e.Message, "Dynamo MCP", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch { }
            }
        }

        /// <summary>
        /// Add the "Dynamo MCP" menu. Everything is late-bound: Dynamo 3.x removed AddMenuItem and 2.x has no
        /// AddExtensionMenuItem, and a direct call to a missing method fails before any fallback can run.
        /// </summary>
        private static void AddMenu(ViewLoadedParams p, string url, Dyn dyn)
        {
            try
            {
                var root = new MenuItem { Header = "Dynamo MCP" };
                var chat = new MenuItem { Header = "Open chat..." };
                chat.Click += (s, e) =>
                {
                    try
                    {
                        if (_chat == null) _chat = new ClaudeChatWindow(p.DynamoWindow, () => url, dyn);
                        _chat.ShowOrActivate();
                    }
                    catch (Exception ex)
                    {
                        try { MessageBox.Show("Couldn't open the chat: " + ex.Message, "Dynamo MCP", MessageBoxButton.OK, MessageBoxImage.Warning); } catch { }
                    }
                };
                root.Items.Add(chat);
                var status = new MenuItem { Header = "Listening on " + url + " (click to copy)" };
                status.Click += (s, e) =>
                {
                    try { Clipboard.SetText(url); } catch { }
                };
                root.Items.Add(status);
                var tokenItem = new MenuItem { Header = "Copy access token (for other AI apps)" };
                tokenItem.Click += (s, e) =>
                {
                    try { Clipboard.SetText(Security.Token); } catch { }
                };
                root.Items.Add(tokenItem);
                root.Items.Add(new MenuItem { Header = "Created By TayZar", IsEnabled = false });
                _updateItem = new MenuItem { Header = "Update available", Visibility = Visibility.Collapsed, FontWeight = FontWeights.Bold };
                _updateItem.Click += (s, e) =>
                {
                    var info = UpdateCheck.Latest;
                    UpdateCheck.Open(info != null ? info.PageUrl : UpdateCheck.ReleasesPage);
                };
                root.Items.Insert(0, _updateItem);
                var checkNow = new MenuItem { Header = "Check for updates" };
                checkNow.Click += async (s, e) =>
                {
                    var found = await UpdateCheck.CheckAsync(true);
                    if (found == null)
                    {
                        try { MessageBox.Show("Dynamo MCP " + McpServer.Version + " is the latest version (or GitHub couldn't be reached).", "Dynamo MCP", MessageBoxButton.OK, MessageBoxImage.Information); } catch { }
                    }
                };
                var rules = new MenuItem { Header = "Edit rules… (" + Rules.FilePath + ")" };
                rules.Click += (s, e) =>
                {
                    try
                    {
                        Rules.Current(); // creates the file with defaults the first time
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", "\"" + Rules.FilePath + "\"") { UseShellExecute = true });
                    }
                    catch { }
                };
                root.Items.Add(rules);
                var animate = new MenuItem { Header = "Animate while building", IsCheckable = true };
                try { animate.IsChecked = Rules.Current().Animate; } catch { }
                animate.Click += (s, e) =>
                {
                    try { Rules.SetValue("animate", animate.IsChecked); } catch { }
                };
                root.Items.Add(animate);
                var notify = new MenuItem { Header = "Notify me about updates", IsCheckable = true };
                try { notify.IsChecked = Rules.Current().CheckUpdates; } catch { notify.IsChecked = true; }
                notify.Click += (s, e) =>
                {
                    try { Rules.SetValue("check_updates", notify.IsChecked); } catch { }
                };
                root.Items.Add(notify);
                root.Items.Add(checkNow);

                object ignored;
                if (R.TryCall(p, "AddExtensionMenuItem", out ignored, root)) return;

                var add = p.GetType().GetMethods().FirstOrDefault(m => m.Name == "AddMenuItem" && m.GetParameters().Length >= 2 && m.GetParameters()[0].ParameterType.IsEnum);
                if (add == null) return;
                var menuType = add.GetParameters()[0].ParameterType;
                foreach (var name in new[] { "Extensions", "View", "Packages", "Help" })
                {
                    if (!Enum.IsDefined(menuType, name)) continue;
                    var args = add.GetParameters().Select((pi, i) => i == 0 ? Enum.Parse(menuType, name) : i == 1 ? (object)root : pi.DefaultValue).ToArray();
                    add.Invoke(p, args);
                    break;
                }
            }
            catch
            {
                // A menu is a convenience; the server works without it.
            }
        }

        /// <summary>Once per Dynamo start (and at most once a day): look for a newer release on GitHub.</summary>
        private static void StartUpdateCheck(Window owner)
        {
            UpdateCheck.Found -= OnUpdateFound;
            UpdateCheck.Found += OnUpdateFound;
            _ui = owner.Dispatcher; // Revit has no WPF Application object, so keep Dynamo's own dispatcher
            // wait a little so Dynamo finishes starting before we use the network
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            t.Tick += (s, e) => { t.Stop(); UpdateCheck.CheckAsync(false); };
            t.Start();
        }

        private static void OnUpdateFound(UpdateInfo info)
        {
            try
            {
                _ui?.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (_updateItem != null)
                        {
                            _updateItem.Header = "Update available: v" + info.Version + " (click for download)";
                            _updateItem.Visibility = Visibility.Visible;
                        }
                        _chat?.ShowUpdate(info);
                    }
                    catch { }
                }));
            }
            catch { }
        }

        public void Shutdown()
        {
            Stop();
        }

        public void Dispose()
        {
            Stop();
        }

        private void Stop()
        {
            try { if (_chat != null) _chat.CloseForGood(); } catch { }
            _chat = null;
            try { _server?.Dispose(); } catch { }
            _server = null;
        }
    }
}
