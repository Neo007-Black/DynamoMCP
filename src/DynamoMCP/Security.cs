using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DynamoMCP
{
    /// <summary>
    /// Two locks on the MCP server (Created By TayZar):
    ///  1. An access token: every MCP request must carry "Authorization: Bearer &lt;token&gt;". The token is made once
    ///     and kept in %APPDATA%\DynamoMCP\token.txt (only this Windows user can read it); the chat panel, Claude
    ///     Desktop (set up by the installer) and the test scripts send it. rules.json "require_token": false turns it off.
    ///  2. A real approval: an ask-first tool waits for the person to click Allow in a Dynamo window, so an AI client
    ///     cannot approve itself.
    /// </summary>
    internal static class Security
    {
        public static string TokenFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamoMCP", "token.txt");

        private static readonly object Gate = new object();
        private static string _token;

        /// <summary>The access token, created on first use.</summary>
        public static string Token
        {
            get
            {
                lock (Gate)
                {
                    if (_token != null) return _token;
                    try
                    {
                        if (File.Exists(TokenFile))
                        {
                            string t = File.ReadAllText(TokenFile).Trim();
                            if (t.Length >= 32) return _token = t;
                        }
                    }
                    catch { }
                    var bytes = new byte[32];
                    using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                    string fresh = string.Concat(bytes.Select(b => b.ToString("x2")));
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(TokenFile));
                        File.WriteAllText(TokenFile, fresh, new UTF8Encoding(false));
                    }
                    catch { }
                    return _token = fresh;
                }
            }
        }

        /// <summary>True when the Authorization header carries the right token (compared in constant time).</summary>
        public static bool Authorized(string authorizationHeader)
        {
            if (string.IsNullOrEmpty(authorizationHeader)) return false;
            string h = authorizationHeader.Trim();
            if (!h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
            string given = h.Substring(7).Trim();
            string want = Token;
            if (given.Length != want.Length) return false;
            int diff = 0;
            for (int i = 0; i < want.Length; i++) diff |= given[i] ^ want[i];
            return diff == 0;
        }

        // ------------------------------------------------------------ approvals

        /// <summary>Shows the approval window on Dynamo's UI thread; set by the extension. Returns true = allowed.</summary>
        public static Func<string, string, string, bool> Approver;

        private static readonly HashSet<string> AllowedThisSession = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Asks the person to allow one ask-first tool call. No approver (no Dynamo window) = not allowed.</summary>
        public static bool Approve(ToolDef tool, Dictionary<string, object> args)
        {
            lock (AllowedThisSession) { if (AllowedThisSession.Contains(tool.Name)) return true; }
            var approver = Approver;
            if (approver == null) return false;
            string details = Summarize(args);
            bool ok;
            LastAlways = false;
            try { ok = approver(tool.Name, tool.Title ?? tool.Name, details); }
            catch { ok = false; }
            if (ok && LastAlways) lock (AllowedThisSession) AllowedThisSession.Add(tool.Name);
            return ok;
        }

        /// <summary>Set by the approval window: the person ticked "don't ask again until Dynamo closes".</summary>
        internal static bool LastAlways;

        private static string Summarize(Dictionary<string, object> args)
        {
            if (args == null || args.Count == 0) return "(no details)";
            var parts = new List<string>();
            foreach (var kv in args)
            {
                if (kv.Key == "confirm") continue;
                string v = kv.Value is string ? (string)kv.Value : Json.Write(kv.Value);
                if (v.Length > 300) v = v.Substring(0, 297) + "...";
                parts.Add(kv.Key + ": " + v);
                if (parts.Count >= 8) { parts.Add("..."); break; }
            }
            return parts.Count == 0 ? "(no details)" : string.Join("\n", parts);
        }
    }

    /// <summary>The Allow / Deny window for an ask-first tool. Deny is the default; it closes as Deny after 3 minutes.</summary>
    internal sealed class ApprovalWindow : Window
    {
        public bool Allowed;
        public bool Always;

        public ApprovalWindow(string toolTitle, string toolName, string details)
        {
            Title = "Dynamo MCP - approval needed";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Topmost = true;
            ShowInTaskbar = true;
            Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B));
            FontFamily = new FontFamily("Segoe UI");
            var text = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6));
            var muted = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));

            var stack = new StackPanel { Margin = new Thickness(20) };
            stack.Children.Add(new TextBlock { Text = "An AI app wants to: " + toolTitle, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = text, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(new TextBlock { Text = "Tool: " + toolName + ". Your rules say to ask before this. Check it's what you asked for.", Foreground = muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) });
            stack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8),
                Child = new TextBox
                {
                    Text = details,
                    IsReadOnly = true,
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xDC, 0xFE)),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 220,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                }
            });
            var always = new CheckBox { Content = "Allow " + toolName + " without asking until Dynamo closes", Foreground = text, Margin = new Thickness(0, 12, 0, 0) };
            stack.Children.Add(always);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var deny = new Button { Content = "Deny", Width = 96, Height = 32, IsCancel = true, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var allow = new Button
            {
                Content = "Allow",
                Width = 96,
                Height = 32,
                Background = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xB8)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };
            deny.Click += (s, e) => { Allowed = false; Close(); };
            allow.Click += (s, e) => { Allowed = true; Always = always.IsChecked == true; Close(); };
            buttons.Children.Add(deny);
            buttons.Children.Add(allow);
            stack.Children.Add(buttons);
            stack.Children.Add(new TextBlock { Text = "Created By TayZar", Foreground = muted, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) });
            Content = stack;

            // nobody answers: treat as Deny so a call can't hang forever
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
            timer.Tick += (s, e) => { timer.Stop(); Allowed = false; try { Close(); } catch { } };
            Loaded += (s, e) => { timer.Start(); deny.Focus(); };
            Closed += (s, e) => timer.Stop();
        }
    }
}
