using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DynamoMCP
{
    /// <summary>Finds the user's own Claude Code program (installed and signed in by them, as in the login guide).</summary>
    internal static class ClaudeCli
    {
        public const string InstallHelp =
            "Claude Code was not found. Install it from PowerShell:  irm https://claude.ai/install.ps1 | iex  (needs Git for Windows). " +
            "Then open a terminal, run  claude  once, choose \"Claude account with subscription\" and sign in. After that, send your message again.";

        public static string Find()
        {
            string cli = FindOnPath("claude.exe", "claude.cmd");
            if (cli != null) return cli;
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string f1 = Path.Combine(home, ".local", "bin", "claude.exe");
                if (File.Exists(f1)) return f1;
                string f2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd");
                if (File.Exists(f2)) return f2;
            }
            catch { }
            return null;
        }

        public static string FindOnPath(params string[] names)
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var raw in path.Split(Path.PathSeparator))
            {
                string dir = raw.Trim().Trim('"');
                if (dir.Length == 0) continue;
                foreach (var n in names)
                {
                    try
                    {
                        string f = Path.Combine(dir, n);
                        if (File.Exists(f)) return f;
                    }
                    catch { }
                }
            }
            return null;
        }

        /// <summary>Plain-words fix for the usual sign-in / plan / limit problems (from the login guide).</summary>
        public static string Hint(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string t = text.ToLowerInvariant();
            if (t.Contains("login") || t.Contains("logged in") || t.Contains("authenticat") || t.Contains("expired") || t.Contains("sign in") || t.Contains("credential"))
                return "Sign in again: open a terminal, run  claude  then  /login  and use your own Claude account.";
            if (t.Contains("limit") || t.Contains("quota") || t.Contains("credit"))
                return "This looks like a usage limit. Wait a while, or switch the model to Haiku.";
            if (t.Contains("upgrade") || t.Contains("plan"))
                return "Claude Code needs a paid plan (Pro, Max, Team or Enterprise).";
            return "";
        }
    }

    /// <summary>
    /// A chat window inside Dynamo. The selected CLI manages sign-in and connects to this Dynamo MCP server.
    /// </summary>
    internal sealed class ClaudeChatWindow : Window
    {
        private const string SystemPrompt =
            "You are chatting inside Autodesk Dynamo (Revit). Use the dynamo tools to read and edit the open graph. " +
            "The person's rules are given below; follow them. Do not call get_rules or get_status unless you need something not given here. " +
            "Only call get_graph when the request depends on what is already on the canvas. " +
            "Some tools need the person's OK: when you call one, Dynamo shows them an Allow / Deny window. Say in one line what it will do just before calling it; if they deny it, do not retry, ask what they want instead. " +
            "If the request is unclear and a wrong guess would change what you build or remove existing work, do not guess: stop and ask. " +
            "Ask ONE question with two to four short options by ending your reply with a line in exactly this form: [[ask: the question | first option | second option | third option]]. " +
            "The question inside the marker is shown to the person, so do not repeat it elsewhere. Then wait for the answer. " +
            "Do not ask about small details: pick sensible defaults and say what you assumed. " +
            "When you show code, put it in a fenced code block with the language name. " +
            "Keep replies short and in plain words.";

        // ---------- colours (dark, like Dynamo) ----------
        private static readonly Brush BgBrush = Hex("#2B2B2B");
        private static readonly Brush HeaderBrush = Hex("#353535");
        private static readonly Brush FooterBrush = Hex("#303030");
        private static readonly Brush LineBrush = Hex("#1F1F1F");
        private static readonly Brush TextBrush = Hex("#E6E6E6");
        private static readonly Brush MutedBrush = Hex("#9A9A9A");
        private static readonly Brush DimBrush = Hex("#7A7A7A");
        private static readonly Brush MeBrush = Hex("#2F6FB8");
        private static readonly Brush AiBrush = Hex("#3A3A3A");
        private static readonly Brush ChipBrush = Hex("#424242");
        private static readonly Brush ChipHover = Hex("#4E4E4E");
        private static readonly Brush ChipOnBrush = Hex("#1F4E79");
        private static readonly Brush ChipOnText = Hex("#CFE6FF");
        private static readonly Brush InputBrush = Hex("#3A3A3A");
        private static readonly Brush CodeBg = Hex("#1E1E1E");
        private static readonly Brush CodeLine = Hex("#474747");
        private static readonly Brush CodeText = Hex("#9CDCFE");
        private static readonly Brush CardBg = Hex("#2E3B2E");
        private static readonly Brush CardLine = Hex("#3F6B3F");
        private static readonly Brush CardText = Hex("#C9E8C9");
        private static readonly Brush ErrBg = Hex("#4A2A2A");
        private static readonly Brush ErrText = Hex("#F2C4C4");
        private static readonly Brush StopBrush = Hex("#8A3B3B");
        private static readonly Brush SuggestBg = Hex("#353535");
        private static readonly Brush SuggestLine = Hex("#454545");
        private static readonly FontFamily IconFont = new FontFamily("Segoe MDL2 Assets");

        private const string IconSend = "", IconStop = "", IconHistory = "", IconPlus = "",
            IconSettings = "", IconCopy = "", IconUndo = "", IconBolt = "", IconSelect = "",
            IconDown = "", IconCheck = "", IconBuild = "", IconHelp = "", IconList = "", IconGrid = "";

        private static Brush Hex(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        private readonly Func<string> _serverUrl;
        private readonly Dyn _dyn;

        private ScrollViewer _scroll;
        private StackPanel _list;
        private FrameworkElement _welcome;
        private TextBox _input;
        private TextBlock _placeholder;
        private Border _sendBtn;
        private TextBlock _sendIcon;
        private Border _modelChip, _buildChip, _fastChip, _selChip, _historyBtn, _settingsBtn;
        private TextBlock _modelText, _buildText, _selText;
        private TextBlock _status;
        private DispatcherTimer _timer;
        private Border _updateBar;
        private TextBlock _updateText;
        private UpdateInfo _update;

        private string _model = "sonnet";
        private string _modelLabel = "Sonnet";
        private enum ChatProvider { Claude, Codex, Antigravity }
        private ChatProvider _provider;
        private string ProviderName => _provider switch
        {
            ChatProvider.Codex => "Codex CLI",
            ChatProvider.Antigravity => "Antigravity CLI",
            _ => "Claude Code"
        };
        private string _buildMode = "auto";
        private bool _fast = true;

        private Process _proc;
        private int _runId;
        private string _sessionId;
        private TextBlock _cur;
        private StackPanel _curBubble;
        private bool _gotDelta;
        private bool _gotResult;
        private string _cliError;
        private readonly Dictionary<string, (string Name, Dictionary<string, object> Arguments)> _antigravityTools =
            new Dictionary<string, (string, Dictionary<string, object>)>();
        private bool _closeForGood;
        private readonly Stopwatch _clock = new Stopwatch();

        private UIElement _askBlock;
        private string _phase = "Working";
        private UIElement _spinBlock;
        private string _chatId;
        private string _chatTitle;
        private readonly List<Dictionary<string, object>> _msgs = new List<Dictionary<string, object>>();
        private readonly StringBuilder _curText = new StringBuilder();
        private bool _replaying;
        private string _selectionContext;
        private int _selectionCount;

        // what this reply changed (for the summary card and its Undo)
        private int _undoBefore = -1;
        private object _wsBefore;
        private int _addedNodes, _addedWires, _removedNodes, _otherEdits;

        public ClaudeChatWindow(Window owner, Func<string> serverUrl, Dyn dyn)
        {
            _serverUrl = serverUrl;
            _dyn = dyn;
            Title = "Dynamo MCP chat";
            Width = 420;
            Height = 680;
            MinWidth = 340;
            MinHeight = 420;
            ShowInTaskbar = false;
            Background = BgBrush;
            Foreground = TextBrush;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 12.5;
            try { if (owner != null) Owner = owner; } catch { }
            WindowStartupLocation = WindowStartupLocation.Manual;
            try
            {
                var wa = SystemParameters.WorkArea;
                Left = Math.Max(wa.Left, wa.Right - Width - 24);
                Top = wa.Top + 80;
            }
            catch { }
            try { if (owner != null) owner.Closed += (s, e) => CloseForGood(); } catch { }

            BuildUi();
            Welcome();
            if (UpdateCheck.Latest != null) ShowUpdate(UpdateCheck.Latest);
        }

        /// <summary>Shows the "new version available" banner under the header.</summary>
        public void ShowUpdate(UpdateInfo info)
        {
            if (info == null) return;
            _update = info;
            _updateText.Text = "Dynamo MCP v" + info.Version + " is available (you have " + McpServer.Version + "). Close Revit before running the new Setup.";
            _updateBar.Visibility = Visibility.Visible;
        }

        // ---------- small UI helpers ----------

        private static TextBlock Icon(string glyph, double size, Brush fg)
        {
            return new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = size, Foreground = fg, VerticalAlignment = VerticalAlignment.Center };
        }

        private void Clickable(Border b, Action onClick, Brush normal, Brush hover)
        {
            b.Cursor = Cursors.Hand;
            b.Background = normal;
            b.Tag = normal; // the resting colour; SetChipOn / SetBusy change it
            b.MouseEnter += (s, e) => { if (b.IsEnabled) b.Background = hover; };
            b.MouseLeave += (s, e) => b.Background = (b.Tag as Brush) ?? normal;
            b.MouseLeftButtonUp += (s, e) => { if (b.IsEnabled) Guard(onClick); };
        }

        /// <summary>A rounded chip: optional icon, label, optional dropdown arrow.</summary>
        private Border Chip(string glyph, string text, bool arrow, out TextBlock label)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph != null) { var i = Icon(glyph, 11, TextBrush); i.Margin = new Thickness(0, 0, 5, 0); sp.Children.Add(i); }
            label = new TextBlock { Text = text, Foreground = TextBrush, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(label);
            if (arrow) { var a = Icon(IconDown, 8, MutedBrush); a.Margin = new Thickness(5, 1, 0, 0); sp.Children.Add(a); }
            return new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 0), Child = sp, Background = ChipBrush };
        }

        private Border IconButton(string glyph, string tip, Action onClick)
        {
            var b = new Border { Width = 28, Height = 26, CornerRadius = new CornerRadius(6), Child = Icon(glyph, 14, Hex("#BDBDBD")), ToolTip = tip, Margin = new Thickness(2, 0, 0, 0) };
            ((TextBlock)b.Child).HorizontalAlignment = HorizontalAlignment.Center;
            Clickable(b, onClick, Brushes.Transparent, ChipHover);
            return b;
        }

        private void SetChipOn(Border chip, bool on)
        {
            var normal = on ? ChipOnBrush : ChipBrush;
            chip.Background = normal;
            chip.Tag = normal;
            foreach (var tb in FindText(chip)) tb.Foreground = on ? ChipOnText : TextBrush;
        }

        private static IEnumerable<TextBlock> FindText(Border b)
        {
            var sp = b.Child as Panel;
            if (sp == null) yield break;
            foreach (var c in sp.Children.OfType<TextBlock>()) if (c.FontFamily != IconFont || c.Text != IconDown) yield return c;
        }

        private sealed class Fraction : IValueConverter
        {
            private readonly double _f;
            public Fraction(double f) { _f = f; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                double w = value is double ? (double)value : 0;
                return Math.Max(200, w * _f);
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
        }

        private void LimitWidth(FrameworkElement e, double fraction)
        {
            e.SetBinding(FrameworkElement.MaxWidthProperty, new Binding("ActualWidth") { Source = _scroll, Converter = new Fraction(fraction) });
        }

        private void ScrollEnd()
        {
            Dispatcher.BeginInvoke(new Action(() => { try { _scroll.ScrollToEnd(); } catch { } }), DispatcherPriority.Background);
        }

        // ---------- UI ----------

        private void BuildUi()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // header: title, model chip, history, new chat, settings
            var header = new DockPanel { LastChildFill = false };
            var title = new TextBlock { Text = "Dynamo MCP chat", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = TextBrush, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(title, Dock.Left);
            header.Children.Add(title);
            _settingsBtn = IconButton(IconSettings, "Settings", ShowSettings);
            DockPanel.SetDock(_settingsBtn, Dock.Right);
            header.Children.Add(_settingsBtn);
            var newBtn = IconButton(IconPlus, "New chat", NewChat);
            DockPanel.SetDock(newBtn, Dock.Right);
            header.Children.Add(newBtn);
            _historyBtn = IconButton(IconHistory, "History", ShowHistory);
            DockPanel.SetDock(_historyBtn, Dock.Right);
            header.Children.Add(_historyBtn);
            _modelChip = Chip(null, "Sonnet", true, out _modelText);
            _modelChip.ToolTip = "Choose Claude Code, Codex CLI, or Antigravity CLI";
            _modelChip.VerticalAlignment = VerticalAlignment.Center;
            Clickable(_modelChip, ShowModelMenu, ChipBrush, ChipHover);
            DockPanel.SetDock(_modelChip, Dock.Right);
            header.Children.Add(_modelChip);
            var headerBox = new Border { Background = HeaderBrush, Padding = new Thickness(12, 8, 8, 8), BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
            Grid.SetRow(headerBox, 0);
            grid.Children.Add(headerBox);

            // update banner (hidden until a newer release is found)
            var bar = new DockPanel();
            var close = IconButton("\uE711", "Hide", () => { _updateBar.Visibility = Visibility.Collapsed; });
            DockPanel.SetDock(close, Dock.Right);
            bar.Children.Add(close);
            TextBlock t1, t2, t3;
            var skip = Chip(null, "Skip", false, out t1);
            Clickable(skip, () => { UpdateCheck.Skip(_update); _updateBar.Visibility = Visibility.Collapsed; }, ChipBrush, ChipHover);
            DockPanel.SetDock(skip, Dock.Right);
            bar.Children.Add(skip);
            var notes = Chip(null, "What's new", false, out t2);
            Clickable(notes, () => { if (_update != null) UpdateCheck.Open(_update.PageUrl); }, ChipBrush, ChipHover);
            DockPanel.SetDock(notes, Dock.Right);
            bar.Children.Add(notes);
            var get = Chip("\uE896", "Download", false, out t3);
            Clickable(get, () => { if (_update != null) UpdateCheck.Open(_update.DownloadUrl); }, ChipOnBrush, Hex("#265E92"));
            SetChipOn(get, true);
            DockPanel.SetDock(get, Dock.Right);
            bar.Children.Add(get);
            _updateText = new TextBlock { Foreground = ChipOnText, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
            bar.Children.Add(_updateText);
            _updateBar = new Border { Background = Hex("#16324F"), Padding = new Thickness(12, 6, 6, 6), Child = bar, Visibility = Visibility.Collapsed };
            Grid.SetRow(_updateBar, 1);
            grid.Children.Add(_updateBar);

            // messages
            _list = new StackPanel { Margin = new Thickness(12, 10, 12, 10) };
            _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _list, Background = BgBrush };
            Grid.SetRow(_scroll, 2);
            grid.Children.Add(_scroll);

            // footer: chips, input, status + credit
            var foot = new StackPanel();
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            TextBlock ignored;
            _buildChip = Chip(IconBuild, "Build: Auto", true, out _buildText);
            _buildChip.ToolTip = "Auto follows your rules (nodes first). Nodes only never adds Python. Python node writes the logic in one Python Script node.";
            Clickable(_buildChip, ShowBuildMenu, ChipBrush, ChipHover);
            chips.Children.Add(_buildChip);
            _fastChip = Chip(IconBolt, "Fast", false, out ignored);
            _fastChip.ToolTip = "Fast: Claude thinks less before answering (quicker, fine for most graph edits). Turn off for hard problems.";
            _fastChip.Cursor = Cursors.Hand;
            _fastChip.MouseLeftButtonUp += (s, e) => { if (_proc == null) { _fast = !_fast; SetChipOn(_fastChip, _fast); } };
            SetChipOn(_fastChip, true);
            chips.Children.Add(_fastChip);
            _selChip = Chip(IconSelect, "Use selection", false, out _selText);
            _selChip.ToolTip = "Send the nodes selected in Dynamo with your next message";
            Clickable(_selChip, UseSelection, ChipBrush, ChipHover);
            chips.Children.Add(_selChip);
            foot.Children.Add(chips);

            var inputGrid = new Grid();
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var textHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
            _input = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 120,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 13,
                Background = Brushes.Transparent,
                Foreground = TextBrush,
                CaretBrush = TextBrush,
                SelectionBrush = MeBrush,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 4, 0, 4)
            };
            _placeholder = new TextBlock { Text = "Ask about your graph...", Foreground = DimBrush, FontSize = 13, IsHitTestVisible = false, Margin = new Thickness(3, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            _input.TextChanged += (s, e) => _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            textHost.Children.Add(_input);
            textHost.Children.Add(_placeholder);
            Grid.SetColumn(textHost, 0);
            inputGrid.Children.Add(textHost);
            _sendIcon = Icon(IconSend, 13, Brushes.White);
            _sendIcon.HorizontalAlignment = HorizontalAlignment.Center;
            _sendBtn = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Child = _sendIcon, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Send (Enter)" };
            Clickable(_sendBtn, Send, MeBrush, Hex("#3A7FCC"));
            Grid.SetColumn(_sendBtn, 1);
            inputGrid.Children.Add(_sendBtn);
            foot.Children.Add(new Border { Background = InputBrush, CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 4, 4, 4), Child = inputGrid });

            var line = new DockPanel { Margin = new Thickness(2, 6, 2, 0) };
            var credit = new TextBlock { Text = "Created By TayZar", Foreground = DimBrush, FontSize = 10.5 };
            DockPanel.SetDock(credit, Dock.Right);
            line.Children.Add(credit);
            _status = new TextBlock { Text = "", Foreground = DimBrush, FontSize = 10.5 };
            line.Children.Add(_status);
            foot.Children.Add(line);

            var footBox = new Border { Background = FooterBrush, Padding = new Thickness(10, 8, 10, 6), BorderBrush = LineBrush, BorderThickness = new Thickness(0, 1, 0, 0), Child = foot };
            Grid.SetRow(footBox, 3);
            grid.Children.Add(footBox);

            Content = grid;

            _input.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    e.Handled = true;
                    Guard(Send);
                }
            };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && _proc != null) { e.Handled = true; Guard(Cancel); }
            };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        }

        private void ShowModelMenu()
        {
            if (_proc != null) return;
            var menu = new ContextMenu();
            AddProvider(menu, ChatProvider.Claude, "Claude Code");
            AddProvider(menu, ChatProvider.Codex, "Codex CLI");
            AddProvider(menu, ChatProvider.Antigravity, "Antigravity CLI");
            menu.PlacementTarget = _modelChip;
            menu.IsOpen = true;
        }

        private void AddProvider(ContextMenu menu, ChatProvider provider, string title)
        {
            var group = new MenuItem { Header = title, FontWeight = provider == _provider ? FontWeights.Bold : FontWeights.Normal };
            menu.Items.Add(group);
            void Add(string id, string label)
            {
                var item = new MenuItem { Header = label, ToolTip = id, FontWeight = FontWeights.Normal,
                    IsCheckable = true, IsChecked = provider == _provider && id == _model };
                item.Click += (s, e) =>
                {
                    if (_proc != null) return;
                    if (_msgs.Count > 0 && (_provider != provider ||
                        (provider == ChatProvider.Antigravity && id == null && _model != null))) NewChat();
                    _model = id;
                    _modelLabel = id == null ? null : label;
                    SetProvider(provider);
                    SaveChat();
                };
                group.Items.Add(item);
            }
            Add(null, "Default");
            var status = new MenuItem { Header = "Loading models...", IsEnabled = false };
            group.Items.Add(status);
            bool started = false;
            group.SubmenuOpened += async (sender, args) =>
            {
                if (started) return;
                started = true;
                Dictionary<string,string> models = null;
                try
                {
                    models = await Task.Run(() => provider == ChatProvider.Codex
                        ? ModelCatalog.Codex() : ModelCatalog.Discover(provider == ChatProvider.Claude));
                }
                catch (Exception) { /* An offline or unsigned CLI may have no catalog. */ }
                if (models == null || models.Count == 0)
                {
                    status.Header = provider == ChatProvider.Antigravity ? "Check agy login and version (1.5.26+)"
                        : provider == ChatProvider.Codex ? "Cache unavailable - built-in list" : "CLI unavailable - aliases";
                    models = provider == ChatProvider.Codex ? CodexCli.Models.ToDictionary(x => x.Key, x => x.Value)
                        : new Dictionary<string,string>();
                    if (provider == ChatProvider.Claude)
                        foreach (var alias in new[] { "Sonnet", "Opus", "Haiku", "Fable", "Opusplan" })
                            models[alias.ToLowerInvariant()] = alias;
                }
                else group.Items.Remove(status);
                foreach (var pair in models) Add(pair.Key, pair.Value);
                if (_provider == provider && _model != null && !models.ContainsKey(_model))
                    group.Items.Add(new MenuItem { Header = _modelLabel + " (saved, unavailable)", IsEnabled = false });
            };
        }

        private void SetProvider(ChatProvider provider)
        {
            _provider = provider;
            _modelText.Text = _modelLabel ?? ProviderName;
            _modelText.MaxWidth = 145;
            _modelText.TextTrimming = TextTrimming.CharacterEllipsis;
            _modelChip.ToolTip = ProviderName + " - " + (_model ?? "Default");
            _fastChip.Visibility = provider == ChatProvider.Claude ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowBuildMenu()
        {
            if (_proc != null) return;
            var menu = new ContextMenu();
            foreach (var m in new[] { new[] { "auto", "Auto", "follow my rules: nodes, package, then Python" }, new[] { "nodes", "Nodes only", "never add Python" }, new[] { "python", "Python node", "logic in one Python Script node" } })
            {
                string tag = m[0], name = m[1];
                var mi = new MenuItem { Header = name + "  -  " + m[2], IsCheckable = true, IsChecked = _buildMode == tag };
                mi.Click += (s, e) => { _buildMode = tag; _buildText.Text = "Build: " + (tag == "auto" ? "Auto" : tag == "nodes" ? "Nodes" : "Python"); };
                menu.Items.Add(mi);
            }
            menu.PlacementTarget = _buildChip;
            menu.IsOpen = true;
        }

        private void ShowSettings()
        {
            var menu = new ContextMenu();
            var rules = new MenuItem { Header = "Edit rules..." };
            rules.Click += (s, e) => Guard(() =>
            {
                Rules.Current();
                Process.Start(new ProcessStartInfo("notepad.exe", "\"" + Rules.FilePath + "\"") { UseShellExecute = true });
            });
            menu.Items.Add(rules);
            bool animate = false;
            string speed = "normal";
            try { var r = Rules.Current(); animate = r.Animate; speed = r.AnimationSpeed ?? "normal"; } catch { }
            var anim = new MenuItem { Header = "Animate while building", IsCheckable = true, IsChecked = animate };
            anim.Click += (s, e) => Guard(() => Rules.SetValue("animate", anim.IsChecked));
            menu.Items.Add(anim);
            var speedMenu = new MenuItem { Header = "Animation speed" };
            foreach (var sp in new[] { "slow", "normal", "fast" })
            {
                string v = sp;
                var mi = new MenuItem { Header = char.ToUpper(v[0]) + v.Substring(1), IsCheckable = true, IsChecked = string.Equals(speed, v, StringComparison.OrdinalIgnoreCase) };
                mi.Click += (s, e) => Guard(() => Rules.SetValue("animation_speed", v));
                speedMenu.Items.Add(mi);
            }
            menu.Items.Add(speedMenu);
            menu.Items.Add(new Separator());
            bool notify = true;
            try { notify = Rules.Current().CheckUpdates; } catch { }
            var notifyItem = new MenuItem { Header = "Notify me about updates", IsCheckable = true, IsChecked = notify };
            notifyItem.Click += (s, e) => Guard(() => Rules.SetValue("check_updates", notifyItem.IsChecked));
            menu.Items.Add(notifyItem);
            var check = new MenuItem { Header = "Check for updates now" };
            check.Click += async (s, e) =>
            {
                var found = await UpdateCheck.CheckAsync(true);
                if (found != null) ShowUpdate(found);
                else AddNote("You have the latest version (" + McpServer.Version + "), or GitHub couldn't be reached.");
            };
            menu.Items.Add(check);
            menu.Items.Add(new Separator());
            var folder = new MenuItem { Header = "Open chat history folder" };
            folder.Click += (s, e) => Guard(() => Process.Start(new ProcessStartInfo("explorer.exe", "\"" + HistoryDir() + "\"") { UseShellExecute = true }));
            menu.Items.Add(folder);
            menu.Items.Add(new MenuItem { Header = "Created By TayZar", IsEnabled = false });
            menu.PlacementTarget = _settingsBtn;
            menu.IsOpen = true;
        }

        private void Guard(Action a)
        {
            try { a(); }
            catch (Exception e) { AddError("Something went wrong in the chat panel: " + e.Message); }
        }

        public void ShowOrActivate()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            _input.Focus();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_closeForGood)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnClosing(e);
        }

        public void CloseForGood()
        {
            _closeForGood = true;
            try { FlushAssistant(); SaveChat(); } catch { }
            try { _runId++; KillTree(_proc); _proc = null; } catch { }
            try { _timer.Stop(); } catch { }
            try { Close(); } catch { }
        }

        // ---------- transcript ----------

        private void Welcome()
        {
            var panel = new StackPanel { Margin = new Thickness(4, 50, 4, 10) };
            panel.Children.Add(new TextBlock { Text = "What should we build?", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = TextBrush, HorizontalAlignment = HorizontalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = "Uses your CLI sign-in and your Dynamo MCP rules", Foreground = MutedBrush, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 14) });
            var ideas = new[]
            {
                new[] { IconGrid, "Make a 5 x 5 grid of points, 1000 mm apart" },
                new[] { IconList, "Get all walls and list type names and lengths" },
                new[] { IconCopy, "Export a parameter of selected elements to Excel" },
                new[] { IconHelp, "Explain what the selected nodes do" }
            };
            foreach (var idea in ideas)
            {
                string prompt = idea[1];
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var ic = Icon(idea[0], 13, MutedBrush);
                ic.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(ic);
                row.Children.Add(new TextBlock { Text = prompt, Foreground = Hex("#D0D0D0"), TextWrapping = TextWrapping.Wrap });
                var b = new Border { BorderBrush = SuggestLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 7), Child = row };
                Clickable(b, () => { _input.Text = prompt; Send(); }, SuggestBg, Hex("#3E3E3E"));
                panel.Children.Add(b);
            }
            panel.Children.Add(new TextBlock { Text = "Enter sends · Shift+Enter adds a line · Esc stops", Foreground = DimBrush, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) });
            _welcome = panel;
            _list.Children.Add(panel);
        }

        private void RemoveWelcome()
        {
            if (_welcome == null) return;
            _list.Children.Remove(_welcome);
            _welcome = null;
        }

        private void AddUser(string text)
        {
            FlushAssistant();
            RemoveWelcome();
            Record("user", text);
            var bubble = new Border
            {
                Background = MeBrush,
                CornerRadius = new CornerRadius(12, 12, 3, 12),
                Padding = new Thickness(11, 7, 11, 8),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap }
            };
            LimitWidth(bubble, 0.8);
            // a small Copy link under your own message, like the one under Claude's replies
            TextBlock copyLabel;
            var copy = SmallLink(IconCopy, "Copy", out copyLabel);
            copy.HorizontalAlignment = HorizontalAlignment.Right;
            copy.Margin = new Thickness(0, 3, 2, 0);
            string copyText = text;
            copy.MouseLeftButtonUp += (s, e) => CopyWithFeedback(copyText, copyLabel, "Copy");
            var holder = new StackPanel { Margin = new Thickness(40, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Right };
            holder.Children.Add(bubble);
            holder.Children.Add(copy);
            _cur = null;
            _list.Children.Add(holder);
            ScrollEnd();
        }

        private void AddNote(string text)
        {
            HideSpinner();
            FlushAssistant();
            RemoveWelcome();
            _list.Children.Add(new TextBlock { Text = text, Foreground = MutedBrush, FontStyle = FontStyles.Italic, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 3, 4, 5) });
            _cur = null;
            ScrollEnd();
        }

        private void AddStep(string text)
        {
            HideSpinner();
            FlushAssistant();
            Record("step", text);
            // Tool steps are kept in the saved chat but not shown: the animation shows Claude is working.
            _cur = null;
            if (_proc != null && !_replaying) ShowSpinner();
        }

        private void AddError(string text)
        {
            HideSpinner();
            FlushAssistant();
            RemoveWelcome();
            _list.Children.Add(new Border
            {
                Background = ErrBg,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 4, 0, 6),
                Child = new TextBlock { Text = text, Foreground = ErrText, TextWrapping = TextWrapping.Wrap }
            });
            _cur = null;
            ScrollEnd();
        }

        /// <summary>A new Claude bubble; returns the panel its content goes into.</summary>
        private StackPanel NewAssistantBubble()
        {
            var panel = new StackPanel();
            var bubble = new Border
            {
                Background = AiBrush,
                CornerRadius = new CornerRadius(12, 12, 12, 3),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 6, 24, 6),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = panel
            };
            LimitWidth(bubble, 0.9);
            RemoveWelcome();
            _list.Children.Add(bubble);
            return panel;
        }

        private void AppendText(string text, bool streamed)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!_replaying) HideSpinner();
            if (streamed) _gotDelta = true;
            if (_cur == null)
            {
                text = text.TrimStart('\r', '\n');
                if (text.Length == 0) return;
                _curBubble = NewAssistantBubble();
                _cur = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = TextBrush };
                _curBubble.Children.Add(_cur);
            }
            if (!_replaying) _curText.Append(text);
            string[] parts = text.Replace("\r", "").Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) _cur.Inlines.Add(new LineBreak());
                if (parts[i].Length > 0) _cur.Inlines.Add(new Run(parts[i]));
            }
            ScrollEnd();
        }

        // ---------- running the selected CLI ----------

        private void NewChat()
        {
            if (_proc != null) Cancel();
            FlushAssistant();
            SaveChat();
            ResetChatState();
            _list.Children.Clear();
            _welcome = null;
            Welcome();
            _status.Text = "";
            _input.Focus();
        }

        private void SetBusy(bool busy)
        {
            _sendIcon.Text = busy ? IconStop : IconSend;
            _sendBtn.Background = busy ? StopBrush : MeBrush;
            _sendBtn.Tag = _sendBtn.Background;
            _sendBtn.ToolTip = busy ? "Stop (Esc)" : "Send (Enter)";
            foreach (var c in new[] { _modelChip, _buildChip, _fastChip }) c.Opacity = busy ? 0.5 : 1;
            _phase = "Starting " + ProviderName;
            if (busy) { _clock.Restart(); _timer.Start(); }
            else _timer.Stop();
        }

        private static string Q(string s)
        {
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        private static string ChatFolder()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamoMCP", "chat");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private void Send()
        {
            if (_proc != null) { Cancel(); return; }
            string text = _input.Text.Trim();
            if (text.Length == 0) return;

            var provider = _provider;
            string cli = provider switch
            {
                ChatProvider.Codex => CodexCli.Find(),
                ChatProvider.Antigravity => AntigravityCli.Find(),
                _ => ClaudeCli.Find()
            };
            if (cli == null)
            {
                AddError(provider switch
                {
                    ChatProvider.Codex => CodexCli.InstallHelp,
                    ChatProvider.Antigravity => AntigravityCli.InstallHelp,
                    _ => ClaudeCli.InstallHelp
                });
                return;
            }
            string url = null;
            try { url = _serverUrl(); } catch { }
            if (string.IsNullOrEmpty(url)) { AddError("The Dynamo MCP server is not running."); return; }

            RemoveAsk();
            _input.Clear();
            AddUser(text);
            string prompt = text;
            if (!string.IsNullOrEmpty(_selectionContext))
            {
                prompt = "For this message, these are my currently selected nodes in Dynamo (from get_selection; they may have changed since, so call get_selection again if it matters):\n" +
                         _selectionContext + "\n\nMy request: " + text;
                AddNote("Selection of " + _selectionCount + " node(s) attached");
                ClearSelection();
            }

            string modeNote = BuildModeNote(_buildMode);
            if (modeNote != null) prompt = modeNote + "\n\n" + prompt;

            string dir = ChatFolder();
            if (provider == ChatProvider.Antigravity)
            {
                dir = Path.Combine(dir, "antigravity");
                Directory.CreateDirectory(dir);
            }
            var psi = new ProcessStartInfo
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = dir
            };
            string antigravityInstructions = null;
            string accessToken = null;
            string sessionId = _sessionId;
            if (provider == ChatProvider.Codex)
            {
                CodexCli.Configure(psi, url, _sessionId, _model, Security.Token);
                prompt = BuildSystemPrompt(_buildMode) + DynamoContext() + "\n\nUser request from the Dynamo chat:\n" + prompt;
            }
            else if (provider == ChatProvider.Antigravity)
            {
                psi.Arguments = AntigravityCli.Arguments;
                accessToken = Security.Token;
                antigravityInstructions = BuildSystemPrompt(_buildMode) + DynamoContext() +
                    " Use only the dynamo_chat MCP tools for Dynamo work. If those tools are unavailable, say so.";
                // Include current rules each turn even when Antigravity retains the session's initial instructions.
                prompt = antigravityInstructions + "\n\nUser request from the Dynamo chat:\n" + prompt;
            }
            else ConfigureClaude(psi, url);

            if (cli.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || cli.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            {
                psi.FileName = "cmd.exe";
                string cmdFlags = provider == ChatProvider.Claude ? "/c" : "/d /s /c";
                psi.Arguments = cmdFlags + " \"" + Q(cli) + " " + psi.Arguments + "\"";
            }
            else psi.FileName = cli;

            _gotDelta = false;
            _gotResult = false;
            _cliError = null;
            _antigravityTools.Clear();
            _addedNodes = _addedWires = _removedNodes = _otherEdits = 0;
            _undoBefore = UndoDepth();
            _wsBefore = CurrentWorkspace();
            int runId = ++_runId;
            var proc = new Process { StartInfo = psi };
            var err = new StringBuilder();
            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null) lock (err) err.AppendLine(e.Data);
            };
            try { proc.Start(); }
            catch { proc.Dispose(); throw; }
            _proc = proc;
            SetBusy(true);
            _status.Text = "";
            ShowSpinner();
            proc.BeginErrorReadLine();

            Task.Run(() =>
            {
                if (provider == ChatProvider.Antigravity)
                {
                    RunAntigravity(proc, runId, dir, url, accessToken, sessionId, antigravityInstructions, prompt, err);
                    return;
                }
                var sendPrompt = Task.Run(() =>
                {
                    try
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(prompt);
                        proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        proc.StandardInput.BaseStream.Flush();
                    }
                    catch (IOException) { } // The process may exit before reading all of stdin.
                    finally { proc.StandardInput.Close(); }
                });
                try
                {
                    string line;
                    while ((line = proc.StandardOutput.ReadLine()) != null)
                    {
                        string l = line;
                        Dispatcher.BeginInvoke(new Action(() => Guard(() => HandleLine(l, runId))));
                    }
                    proc.WaitForExit();
                }
                catch { }
                try { sendPrompt.GetAwaiter().GetResult(); } catch { }
                int code = -1;
                try { code = proc.ExitCode; } catch { }
                string errText;
                lock (err) errText = err.ToString();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    proc.Dispose();
                    Guard(() => Finished(runId, code, errText));
                }));
            });
        }

        private void RunAntigravity(Process proc, int runId, string dir, string url, string token, string sessionId,
            string instructions, string prompt, StringBuilder stderr)
        {
            string error = null;
            try
            {
                // Use BOM-free UTF-8 for ACP framing on both Dynamo target frameworks.
                using (var writer = new StreamWriter(proc.StandardInput.BaseStream, new UTF8Encoding(false)))
                {
                    writer.NewLine = "\n";
                    var client = new AntigravityCli(proc.StandardOutput, writer);
                    client.RunTurn(dir, url, token, sessionId, instructions, prompt,
                        id => Post(() => _sessionId = id), change => Post(() => HandleAntigravityUpdate(change)), _model);
                }
                Post(() => { _gotResult = true; TryShowAsk(); });
            }
            catch (Exception ex) { error = ex.Message; }

            int exit = -1;
            try
            {
                if (proc.WaitForExit(5000)) { proc.WaitForExit(); exit = proc.ExitCode; }
                else KillTree(proc);
            }
            catch { }
            finally { proc.Dispose(); }
            lock (stderr)
            {
                if (error == null || error.StartsWith("Antigravity closed its connection", StringComparison.Ordinal))
                {
                    string detail = stderr.ToString().Trim();
                    if (detail.Length > 0) error = (error == null ? "" : error + "\n") + detail;
                }
            }
            if (!string.IsNullOrEmpty(token)) error = error?.Replace(token, "[redacted]");
            Post(() => Finished(runId, exit, error));

            void Post(Action action)
            {
                Dispatcher.BeginInvoke(new Action(() => { if (runId == _runId) Guard(action); }));
            }
        }

        private void ConfigureClaude(ProcessStartInfo start, string url)
        {
            string mcp = Path.Combine(start.WorkingDirectory, "mcp.json");
            File.WriteAllText(mcp, "{\"mcpServers\":{\"dynamo\":{\"type\":\"http\",\"url\":" + Json.Write(url) +
                                   ",\"headers\":{\"Authorization\":" + Json.Write("Bearer " + Security.Token) + "}}}}", new UTF8Encoding(false));

            var args = new StringBuilder("-p --output-format stream-json --verbose --include-partial-messages");
            if (_model != null) args.Append(" --model ").Append(_model);
            args.Append(" --strict-mcp-config --mcp-config ").Append(Q(mcp));
            args.Append(" --allowedTools mcp__dynamo");
            args.Append(" --disallowedTools ").Append(Q("Bash,Edit,Write,NotebookEdit,WebFetch,WebSearch,Read,Glob,Grep,Task"));
            args.Append(" --max-turns 60");
            args.Append(" --append-system-prompt ").Append(Q(BuildSystemPrompt(_buildMode) + DynamoContext()));
            if (!string.IsNullOrEmpty(_sessionId)) args.Append(" --resume ").Append(_sessionId);
            start.Arguments = args.ToString();
            if (_fast) start.EnvironmentVariables["MAX_THINKING_TOKENS"] = "1024";
            start.EnvironmentVariables["ENABLE_TOOL_SEARCH"] = "false";
            // Revit may have started before Setup added the bundled Git Bash to the user's environment.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH")))
            {
                string bash = Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH", EnvironmentVariableTarget.User);
                string bundled = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamoMCP", "tools", "git", "bin", "bash.exe");
                if (string.IsNullOrEmpty(bash) && File.Exists(bundled)) bash = bundled;
                if (!string.IsNullOrEmpty(bash) && File.Exists(bash)) start.EnvironmentVariables["CLAUDE_CODE_GIT_BASH_PATH"] = bash;
            }
        }

        private void Cancel()
        {
            _runId++;
            FlushAssistant();
            KillTree(_proc);
            _proc = null;
            HideSpinner();
            SetBusy(false);
            _status.Text = "Stopped";
            AddNote("Stopped.");
            ShowChangeCard();
            SaveChat();
        }

        private static void KillTree(Process p)
        {
            if (p == null) return;
            try
            {
                if (p.HasExited) return;
                Process.Start(new ProcessStartInfo("taskkill", "/PID " + p.Id + " /T /F") { CreateNoWindow = true, UseShellExecute = false });
            }
            catch
            {
                try { p.Kill(); } catch { }
            }
        }

        private void Finished(int runId, int exitCode, string errText)
        {
            if (runId != _runId) return;
            _proc = null;
            HideSpinner();
            SetBusy(false);
            FlushAssistant();
            double secs = _clock.Elapsed.TotalSeconds;
            if (!_gotResult)
            {
                string detail = (_cliError ?? errText ?? "").Trim();
                if (detail.IndexOf("No conversation found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (_provider == ChatProvider.Codex && CodexCli.IsMissingSession(detail)) ||
                    (_provider == ChatProvider.Antigravity && AntigravityCli.IsMissingSession(detail)))
                {
                    _sessionId = null;
                    AddNote(ProviderName + " no longer has that conversation stored. Send your message again to start a new session.");
                }
                else
                {
                    AddError(ProviderName + " stopped without an answer (exit " + exitCode + ")." + (detail.Length > 0 ? "\n" + detail : ""));
                    string hint = _provider switch
                    {
                        ChatProvider.Codex => CodexCli.Hint(detail),
                        ChatProvider.Antigravity => AntigravityCli.Hint(detail),
                        _ => ClaudeCli.Hint(detail)
                    };
                    if (hint.Length > 0) AddNote(hint);
                }
                _status.Text = "Failed";
                ShowChangeCard();
                SaveChat();
                return;
            }
            ShowChangeCard();
            SaveChat();
            _status.Text = "Done in " + secs.ToString("0.0", CultureInfo.InvariantCulture) + " s";
            _input.Focus();
        }

        // ---------- what changed, and Undo ----------

        private object CurrentWorkspace()
        {
            try { return _dyn != null ? (object)_dyn.Ws : null; } catch { return null; }
        }

        private static object Member(object o, string name)
        {
            if (o == null) return null;
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var p = t.GetProperty(name, F);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o, null);
                var f = t.GetField(name, F);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }

        /// <summary>How many steps are on the open graph's undo stack (-1 if this Dynamo doesn't let us see it).</summary>
        private int UndoDepth()
        {
            try
            {
                var rec = Member(CurrentWorkspace(), "UndoRecorder");
                var stack = Member(rec, "undoStack") as System.Collections.ICollection;
                return stack != null ? stack.Count : -1;
            }
            catch { return -1; }
        }

        /// <summary>Counts what a tool call changes, for the summary card (the undo stack decides whether there is one).</summary>
        private void CountChange(string name, Dictionary<string, object> input)
        {
            string n = name ?? "";
            if (n.StartsWith("mcp__dynamo__", StringComparison.Ordinal)) n = n.Substring(13);
            switch (n)
            {
                case "build_graph":
                    var nodes = G(input, "nodes") as List<object>;
                    var wires = G(input, "connections") as List<object>;
                    _addedNodes += nodes != null ? nodes.Count : 0;
                    _addedWires += wires != null ? wires.Count : 0;
                    break;
                case "add_node": case "add_code_block": case "add_python_node": case "add_note":
                    _addedNodes++;
                    break;
                case "connect":
                    _addedWires++;
                    break;
                case "delete_nodes":
                    var ids = G(input, "ids") as List<object> ?? G(input, "nodes") as List<object>;
                    _removedNodes += ids != null ? ids.Count : 1;
                    break;
                case "disconnect": case "set_node_value": case "set_code": case "rename_node": case "move_node": case "create_group":
                case "set_lacing": case "set_input_count": case "undo": case "redo":
                    _otherEdits++;
                    break;
            }
        }

        private string ChangeSummary()
        {
            var parts = new List<string>();
            if (_addedNodes > 0) parts.Add(_addedNodes + (_addedNodes == 1 ? " node" : " nodes"));
            if (_addedWires > 0) parts.Add(_addedWires + (_addedWires == 1 ? " wire" : " wires"));
            string s = parts.Count > 0 ? string.Join(", ", parts) + " added" : "";
            if (_removedNodes > 0) s += (s.Length > 0 ? ", " : "") + _removedNodes + (_removedNodes == 1 ? " node removed" : " nodes removed");
            if (s.Length == 0) s = "Graph updated";
            else if (_otherEdits > 0) s += " + edits";
            return s;
        }

        /// <summary>After a reply that changed the graph: a green card with what changed and an Undo for exactly those steps.</summary>
        private void ShowChangeCard()
        {
            int after = UndoDepth();
            object ws = CurrentWorkspace();
            bool known = _undoBefore >= 0 && after >= 0 && ReferenceEquals(ws, _wsBefore);
            int steps = known ? after - _undoBefore : -1;
            bool counted = _addedNodes + _addedWires + _removedNodes + _otherEdits > 0;
            if (steps == 0 || (steps < 0 && !counted)) return;
            string summary = ChangeSummary();
            Record("card", summary);
            AddCard(summary, steps > 0 ? steps : 0, ws, after);
        }

        private void AddCard(string summary, int steps, object ws, int depthAfter)
        {
            var dock = new DockPanel();
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var check = Icon(IconCheck, 12, CardText);
            check.Margin = new Thickness(0, 0, 7, 0);
            left.Children.Add(check);
            var label = new TextBlock { Text = summary, Foreground = CardText, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(label);
            if (steps > 0 && _dyn != null)
            {
                TextBlock undoText;
                var undo = Chip(IconUndo, "Undo", false, out undoText);
                undo.Margin = new Thickness(8, 0, 0, 0);
                undo.ToolTip = "Undo the " + steps + " step(s) this reply made";
                DockPanel.SetDock(undo, Dock.Right);
                Clickable(undo, () =>
                {
                    if (_proc != null) return;
                    if (!ReferenceEquals(CurrentWorkspace(), ws) || UndoDepth() != depthAfter)
                    {
                        undo.IsEnabled = false;
                        undo.Opacity = 0.4;
                        AddNote("The graph has changed since this reply, so this Undo is off. Use Dynamo's Undo (Ctrl+Z) instead.");
                        return;
                    }
                    for (int i = 0; i < steps; i++) _dyn.Exec(_dyn.Cmd("UndoRedoCommand", "Undo"));
                    label.Text = "Undone: " + summary;
                    undo.Visibility = Visibility.Collapsed;
                }, ChipBrush, ChipHover);
                dock.Children.Add(undo);
            }
            dock.Children.Add(left);
            _list.Children.Add(new Border
            {
                Background = CardBg,
                BorderBrush = CardLine,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 6, 6),
                Margin = new Thickness(0, 2, 0, 6),
                Child = dock
            });
            _cur = null;
            ScrollEnd();
        }

        // ---------- thinking animation ----------

        private void ShowSpinner()
        {
            if (_spinBlock != null)
            {
                if (_list.Children.Count > 0 && _list.Children[_list.Children.Count - 1] == _spinBlock) return;
                HideSpinner();
            }
            _spinBlock = BuildWiringAnimation();
            _list.Children.Add(_spinBlock);
            ScrollEnd();
        }

        /// <summary>
        /// "Graph building": a small graph assembles node by node, its wires draw in, then it fades and repeats.
        /// Each part runs its own 2.4 s loop, started a little later than the one before.
        /// </summary>
        private static FrameworkElement BuildWiringAnimation()
        {
            var nodeBrush = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xA8));
            var wireBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0x90, 0xD9));
            var canvas = new Canvas { Width = 160, Height = 56, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 6, 0, 8) };

            Action<double, double, double, double, double> node = (x, y, w, h, delay) =>
            {
                var r = new System.Windows.Shapes.Rectangle
                {
                    Width = w, Height = h, RadiusX = 4, RadiusY = 4, Stroke = nodeBrush, StrokeThickness = 1.5,
                    Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5)
                };
                var scale = new ScaleTransform(0.6, 0.6);
                r.RenderTransform = scale;
                Canvas.SetLeft(r, x);
                Canvas.SetTop(r, y);
                var begin = TimeSpan.FromSeconds(delay);
                r.BeginAnimation(UIElement.OpacityProperty, Keys(begin, new[] { 0, 0.24, 0.48, 2.04, 2.4 }, new[] { 0.0, 0, 1, 1, 0 }));
                var grow = Keys(begin, new[] { 0, 0.24, 0.48, 2.4 }, new[] { 0.6, 0.6, 1, 1 });
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow.Clone());
                canvas.Children.Add(r);
            };

            Action<string, double> wire = (data, delay) =>
            {
                var w = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(data), Stroke = wireBrush, StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 20, 20 }, StrokeDashOffset = 20
                };
                var begin = TimeSpan.FromSeconds(delay);
                w.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, Keys(begin, new[] { 0, 0.48, 0.84, 2.4 }, new[] { 20.0, 20, 0, 0 }));
                w.BeginAnimation(UIElement.OpacityProperty, Keys(begin, new[] { 0, 2.04, 2.4 }, new[] { 1.0, 1, 0 }));
                canvas.Children.Add(w);
            };

            wire("M 36,28 L 64,12", 0.3);
            wire("M 36,28 L 64,44", 0.5);
            wire("M 96,12 L 124,28", 0.8);
            wire("M 96,44 L 124,28", 0.8);
            node(4, 18, 32, 20, 0.0);
            node(64, 3, 32, 18, 0.4);
            node(64, 35, 32, 18, 0.6);
            node(124, 18, 32, 20, 1.0);
            return canvas;
        }

        /// <summary>A looping key-frame animation over one 2.4 s cycle: times in seconds, values to reach at each.</summary>
        private static DoubleAnimationUsingKeyFrames Keys(TimeSpan begin, double[] times, double[] values)
        {
            var a = new DoubleAnimationUsingKeyFrames
            {
                BeginTime = begin,
                Duration = TimeSpan.FromSeconds(2.4),
                RepeatBehavior = RepeatBehavior.Forever
            };
            for (int i = 0; i < times.Length; i++)
                a.KeyFrames.Add(new LinearDoubleKeyFrame(values[i], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(times[i]))));
            return a;
        }

        private void HideSpinner()
        {
            if (_spinBlock == null) return;
            try { _list.Children.Remove(_spinBlock); } catch { }
            _spinBlock = null;
        }

        // ---------- prompt + rendering ----------

        /// <summary>This Dynamo's version and Python engine, so Python code fits it without asking get_status.</summary>
        private string DynamoContext()
        {
            if (_dyn == null) return "";
            try
            {
                var py = _dyn.PythonInfo();
                var engines = py["available_engines"] as List<string>;
                return " THIS DYNAMO: version " + _dyn.DynamoVersion() + ". Python nodes use the " + py["default_engine"] + " engine by default" +
                       (engines != null && engines.Count > 1 ? " (also available: " + string.Join(", ", engines) + ")" : "") +
                       ". Write Python for it: " + py["language"] + " Leave add_python_node's engine argument out unless the person asks for another engine.";
            }
            catch { return ""; }
        }

        /// <summary>The build mode, written into the message itself so it outweighs the general node-order rules.</summary>
        private static string BuildModeNote(string buildMode)
        {
            if (buildMode == "python")
                return "[Build mode chosen in the panel: PYTHON NODE. Do the work in one Python Script node (add_python_node) with only the input nodes it needs and one Watch. Do not build it from a chain of built-in nodes, even if they could do it. If the same logic already exists as nodes on the canvas, ask before replacing them.]";
            if (buildMode == "nodes")
                return "[Build mode chosen in the panel: NODES ONLY. Use Dynamo nodes (built-in first, then a package if needed). Do not create or edit Python Script nodes.]";
            return null;
        }

        private static string BuildSystemPrompt(string buildMode)
        {
            var sb = new StringBuilder(SystemPrompt);
            sb.Append(" Always aim for the fewest nodes that give a correct, robust result.");
            if (buildMode == "nodes")
                sb.Append(" BUILD MODE (chosen by the person in the panel): Nodes only. Build with Dynamo nodes (built-in first, then a package if needed). Do not create or edit Python Script nodes; if something truly cannot be done without Python, say so and ask.");
            else if (buildMode == "python")
                sb.Append(" BUILD MODE (chosen by the person in the panel): Python node. Do the logic in one Python Script node (add_python_node) instead of a chain of nodes. Keep only the input nodes the script needs (with clear titles) and one Watch for the result. This overrides the nodes-first rules.");
            try
            {
                var r = Rules.Current();
                sb.Append(" RULES (from rules.json):");
                if (r.ReadOnly) sb.Append(" Read-only mode is ON: do not change the graph.");
                if (r.AskFirst.Count > 0) sb.Append(" Tools that need the person's OK first: ").Append(string.Join(", ", r.AskFirst)).Append('.');
                if (r.Disabled.Count > 0) sb.Append(" Disabled tools: ").Append(string.Join(", ", r.Disabled)).Append('.');
                if (buildMode == "python")
                    sb.Append(" NOTE: the person chose Python node mode in the panel, so the node-order guidelines below (built-in nodes first, then packages, then Python, and fewest nodes) do NOT apply to this request; all other guidelines do.");
                else if (buildMode == "nodes")
                    sb.Append(" NOTE: the person chose Nodes only mode in the panel, so never use Python, whatever the guidelines below allow.");
                int i = 1;
                foreach (var g in r.Guidelines) sb.Append(' ').Append(i++).Append(") ").Append(g);
            }
            catch { sb.Append(" Call get_rules once at the start and follow them."); }
            return sb.ToString().Replace("\r", " ").Replace("\n", " ");
        }

        private static readonly System.Text.RegularExpressions.Regex FenceRx = new System.Text.RegularExpressions.Regex(
            @"```[ \t]*([A-Za-z0-9_+#.-]*)[ \t]*\r?\n?(.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline);

        /// <summary>Fills a Claude bubble: text with light markdown, code in boxes with Copy, and a Copy row for the whole reply.</summary>
        private void RenderReply(StackPanel panel, string text, bool actions)
        {
            panel.Children.Clear();
            text = (text ?? "").Replace("\r", "");
            int pos = 0;
            foreach (System.Text.RegularExpressions.Match m in FenceRx.Matches(text))
            {
                AddProse(panel, text.Substring(pos, m.Index - pos));
                panel.Children.Add(CodeBox(m.Groups[1].Value, m.Groups[2].Value.TrimEnd('\n')));
                pos = m.Index + m.Length;
            }
            AddProse(panel, text.Substring(pos));
            if (!actions) return;
            string copyText = text.Trim();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            TextBlock label;
            var copy = SmallLink(IconCopy, "Copy", out label);
            copy.MouseLeftButtonUp += (s, e) => CopyWithFeedback(copyText, label, "Copy");
            row.Children.Add(copy);
            panel.Children.Add(row);
        }

        private static void AddProse(StackPanel panel, string text)
        {
            text = text.Trim('\n');
            if (text.Trim().Length == 0) return;
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = TextBrush, Margin = new Thickness(0, 2, 0, 2) };
            RenderInto(tb, text);
            panel.Children.Add(tb);
        }

        private static StackPanel SmallLink(string glyph, string text, out TextBlock label)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var ic = Icon(glyph, 11, MutedBrush);
            ic.Margin = new Thickness(0, 0, 4, 0);
            sp.Children.Add(ic);
            label = new TextBlock { Text = text, Foreground = MutedBrush, FontSize = 11 };
            sp.Children.Add(label);
            return sp;
        }

        private void CopyWithFeedback(string text, TextBlock label, string normal)
        {
            try { Clipboard.SetText(text); label.Text = "Copied"; }
            catch { label.Text = "Couldn't copy"; }
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (s, e) => { t.Stop(); label.Text = normal; };
            t.Start();
        }

        private FrameworkElement CodeBox(string lang, string code)
        {
            var dock = new DockPanel();
            var bar = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
            TextBlock label;
            var copy = SmallLink(IconCopy, "Copy", out label);
            copy.MouseLeftButtonUp += (s, e) => CopyWithFeedback(code, label, "Copy");
            DockPanel.SetDock(copy, Dock.Right);
            bar.Children.Add(copy);
            bar.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(lang) ? "Code" : char.ToUpper(lang[0]) + lang.Substring(1), Foreground = MutedBrush, FontSize = 11 });
            var barBox = new Border { BorderBrush = CodeLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
            DockPanel.SetDock(barBox, Dock.Top);
            dock.Children.Add(barBox);
            dock.Children.Add(new TextBox
            {
                Text = code,
                IsReadOnly = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = CodeText,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(6, 5, 6, 6),
                SelectionBrush = MeBrush
            });
            return new Border { Background = CodeBg, BorderBrush = CodeLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 5, 0, 3), Child = dock };
        }

        /// <summary>Shows **bold**, `code`, # headings and - lists without the raw symbols.</summary>
        private static void RenderInto(TextBlock p, string text)
        {
            p.Inlines.Clear();
            string[] lines = (text ?? "").Replace("\r", "").Trim('\n').Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                if (li > 0) p.Inlines.Add(new LineBreak());
                string line = lines[li];
                string trimmed = line.TrimStart();
                string indent = line.Substring(0, line.Length - trimmed.Length);
                bool heading = false;
                if (trimmed.StartsWith("#"))
                {
                    trimmed = trimmed.TrimStart('#').TrimStart();
                    heading = true;
                }
                else if (trimmed.StartsWith("- ") || trimmed.StartsWith("* "))
                {
                    trimmed = "• " + trimmed.Substring(2);
                }
                if (indent.Length > 0) p.Inlines.Add(new Run(new string(' ', Math.Min(indent.Length, 8) * 2)));
                AddInlines(p, trimmed, heading);
            }
        }

        private static void AddInlines(TextBlock p, string s, bool allBold)
        {
            int i = 0;
            var plain = new StringBuilder();
            Action flush = () =>
            {
                if (plain.Length == 0) return;
                p.Inlines.Add(new Run(plain.ToString()) { FontWeight = allBold ? FontWeights.SemiBold : FontWeights.Normal });
                plain.Clear();
            };
            while (i < s.Length)
            {
                if (i + 1 < s.Length && s[i] == '*' && s[i + 1] == '*')
                {
                    int end = s.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        flush();
                        p.Inlines.Add(new Run(s.Substring(i + 2, end - i - 2)) { FontWeight = FontWeights.SemiBold });
                        i = end + 2;
                        continue;
                    }
                }
                if (s[i] == '`')
                {
                    int end = s.IndexOf('`', i + 1);
                    if (end > i + 1)
                    {
                        flush();
                        p.Inlines.Add(new Run(s.Substring(i + 1, end - i - 1)) { FontFamily = new FontFamily("Consolas"), Foreground = CodeText, Background = CodeBg });
                        i = end + 1;
                        continue;
                    }
                }
                plain.Append(s[i]);
                i++;
            }
            flush();
        }

        // ---------- questions back to the person ----------

        private static readonly System.Text.RegularExpressions.Regex AskRx = new System.Text.RegularExpressions.Regex(
            @"\[\[ask:(.*?)\]\]",
            System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private void RemoveAsk()
        {
            if (_askBlock == null) return;
            try { _list.Children.Remove(_askBlock); } catch { }
            _askBlock = null;
        }

        /// <summary>
        /// Claude ends a reply with [[ask: question | option | option]] when it needs a decision. The marker is replaced
        /// by the question text and the options become chips; a click sends that option as the next message.
        /// </summary>
        private void TryShowAsk()
        {
            if (_cur == null || _curBubble == null || _curText.Length == 0) return;
            string all = _curText.ToString();
            var found = AskRx.Matches(all);
            if (found.Count == 0) return;
            var m = found[found.Count - 1];
            var parts = m.Groups[1].Value.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            if (parts.Count == 0) return;
            string question = parts[0];
            var options = parts.Skip(1).Take(4).ToList();

            string before = all.Substring(0, m.Index).TrimEnd();
            string after = all.Substring(m.Index + m.Length).Trim();
            string cleaned = (before.Length > 0 ? before + "\n\n" : "") + "**" + question + "**" + (after.Length > 0 ? "\n\n" + after : "");
            _curText.Clear();
            _curText.Append(cleaned);
            RenderReply(_curBubble, cleaned, false);

            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (options.Count > 0)
            {
                var wrap = new WrapPanel();
                foreach (var opt in options)
                {
                    string choice = opt;
                    var b = new Border
                    {
                        CornerRadius = new CornerRadius(14),
                        Padding = new Thickness(12, 5, 12, 5),
                        Margin = new Thickness(0, 0, 6, 6),
                        BorderBrush = Hex("#3A7FCC"),
                        BorderThickness = new Thickness(1),
                        MaxWidth = 360,
                        Child = new TextBlock { Text = choice, Foreground = ChipOnText, TextWrapping = TextWrapping.Wrap }
                    };
                    Clickable(b, () => { _input.Text = choice; Send(); }, ChipOnBrush, Hex("#265E92"));
                    wrap.Children.Add(b);
                }
                panel.Children.Add(wrap);
            }
            panel.Children.Add(new TextBlock { Text = "or type your own answer below", Foreground = DimBrush, FontSize = 11 });
            RemoveAsk();
            _askBlock = panel;
            _list.Children.Add(panel);
            ScrollEnd();
            _input.Focus();
        }

        // ---------- history ----------

        private static string HistoryDir()
        {
            string dir = Path.Combine(ChatFolder(), "history");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private void Record(string kind, string text)
        {
            if (_replaying) return;
            if (_chatId == null)
            {
                _chatId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
                string t = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                _chatTitle = t.Length > 50 ? t.Substring(0, 50) + "..." : (t.Length > 0 ? t : "Chat");
            }
            _msgs.Add(new Dictionary<string, object> { ["kind"] = kind, ["text"] = text ?? "" });
            if (kind == "user") SaveChat();
        }

        private void FlushAssistant()
        {
            if (_curText.Length == 0) return;
            string t = _curText.ToString();
            _curText.Clear();
            if (_curBubble != null) RenderReply(_curBubble, t, true);
            Record("assistant", t);
        }

        private void SaveChat()
        {
            if (_chatId == null || _msgs.Count == 0) return;
            try
            {
                var d = new Dictionary<string, object>
                {
                    ["id"] = _chatId,
                    ["title"] = _chatTitle ?? "Chat",
                    ["provider"] = _provider.ToString().ToLowerInvariant(),
                    ["session_id"] = _sessionId ?? "",
                    ["updated"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    ["messages"] = _msgs
                };
                if (_model != null) { d["model"] = _model; d["model_label"] = _modelLabel; }
                string dir = HistoryDir();
                File.WriteAllText(Path.Combine(dir, "chat-" + _chatId + ".json"), Json.Write(d), new UTF8Encoding(false));
                // keep the 30 most recent chats
                var old = new DirectoryInfo(dir).GetFiles("chat-*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(30).ToList();
                foreach (var f in old) { try { f.Delete(); } catch { } }
            }
            catch { }
        }

        private void ResetChatState()
        {
            _sessionId = null;
            _cur = null;
            _curBubble = null;
            _chatId = null;
            _chatTitle = null;
            _askBlock = null;
            _spinBlock = null;
            _msgs.Clear();
            _curText.Clear();
            ClearSelection();
        }

        private void ShowHistory()
        {
            var menu = new ContextMenu();
            FileInfo[] files = new FileInfo[0];
            try { files = new DirectoryInfo(HistoryDir()).GetFiles("chat-*.json").OrderByDescending(f => f.LastWriteTimeUtc).Take(15).ToArray(); } catch { }
            if (files.Length == 0) menu.Items.Add(new MenuItem { Header = "No saved chats yet", IsEnabled = false });
            foreach (var f in files)
            {
                string path = f.FullName;
                string title = f.Name;
                string updated = "";
                try
                {
                    var d = Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                    title = S(d, "title") ?? title;
                    updated = S(d, "updated") ?? "";
                }
                catch { }
                var mi = new MenuItem { Header = new TextBlock { Text = (updated.Length > 0 ? updated + "   " : "") + title } };
                if (_chatId != null && path.EndsWith("chat-" + _chatId + ".json", StringComparison.OrdinalIgnoreCase)) mi.FontWeight = FontWeights.Bold;
                mi.Click += (s, e) => Guard(() => LoadChat(path));
                menu.Items.Add(mi);
            }
            if (_chatId != null)
            {
                menu.Items.Add(new Separator());
                var del = new MenuItem { Header = "Delete this chat" };
                del.Click += (s, e) => Guard(DeleteChat);
                menu.Items.Add(del);
            }
            menu.PlacementTarget = _historyBtn;
            menu.IsOpen = true;
        }

        private void DeleteChat()
        {
            if (_chatId == null) return;
            if (MessageBox.Show(this, "Delete this chat from the saved history?", "Dynamo MCP", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                string path = Path.Combine(HistoryDir(), "chat-" + _chatId + ".json");
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
            _chatId = null;
            _msgs.Clear();
            _curText.Clear();
            NewChat();
        }

        private void LoadChat(string path)
        {
            var d = Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
            if (d == null) { AddError("That saved chat couldn't be read."); return; }
            if (_proc != null) Cancel();
            FlushAssistant();
            SaveChat();

            var loaded = new List<Dictionary<string, object>>();
            var list = G(d, "messages") as List<object>;
            if (list != null)
            {
                foreach (var o in list)
                {
                    var m = o as Dictionary<string, object>;
                    if (m != null) loaded.Add(new Dictionary<string, object> { ["kind"] = S(m, "kind") ?? "", ["text"] = S(m, "text") ?? "" });
                }
            }

            ResetChatState();
            string savedModel = S(d, "model");
            _model = S(d, "provider") == "antigravity" || ModelCatalog.Safe(savedModel) ? savedModel : null;
            _modelLabel = _model == null ? null : S(d, "model_label") ?? _model;
            SetProvider(S(d, "provider") switch
            {
                "codex" => ChatProvider.Codex,
                "antigravity" => ChatProvider.Antigravity,
                _ => ChatProvider.Claude
            });
            _chatId = S(d, "id");
            _chatTitle = S(d, "title");
            string sid = S(d, "session_id");
            _sessionId = string.IsNullOrEmpty(sid) ? null : sid;
            _list.Children.Clear();
            _welcome = null;
            _replaying = true;
            try
            {
                foreach (var m in loaded)
                {
                    string kind = (string)m["kind"];
                    string text = (string)m["text"];
                    if (kind == "user") AddUser(text);
                    else if (kind == "step") AddStep(text);
                    else if (kind == "card") AddCard(text, 0, null, -1);
                    else if (kind == "assistant")
                    {
                        var panel = NewAssistantBubble();
                        RenderReply(panel, text, true);
                        _cur = null;
                    }
                }
            }
            finally { _replaying = false; }
            _msgs.Clear();
            _msgs.AddRange(loaded);
            if (_sessionId == null) AddNote("This chat has no saved " + ProviderName + " session, so your next message starts a new session.");
            _status.Text = "";
            _input.Focus();
        }

        // ---------- "use my selection" ----------

        private void ClearSelection()
        {
            _selectionContext = null;
            _selectionCount = 0;
            if (_selText != null) _selText.Text = "Use selection";
            if (_selChip != null) SetChipOn(_selChip, false);
        }

        /// <summary>Asks this Dynamo MCP server for the selected nodes (off the UI thread, so the server can use it).</summary>
        private void UseSelection()
        {
            if (_selectionCount > 0) { ClearSelection(); return; }
            string url = null;
            try { url = _serverUrl(); } catch { }
            if (string.IsNullOrEmpty(url)) { AddError("The Dynamo MCP server is not running."); return; }
            _selChip.IsEnabled = false;
            _selChip.Opacity = 0.6;
            Task.Run(() =>
            {
                string text = null;
                string error = null;
                try
                {
                    string body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"get_selection\",\"arguments\":{}}}";
                    using (var wc = new WebClient())
                    {
                        wc.Encoding = Encoding.UTF8;
                        wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                        wc.Headers[HttpRequestHeader.Authorization] = "Bearer " + Security.Token;
                        string reply = wc.UploadString(url, "POST", body);
                        var o = Json.Parse(reply) as Dictionary<string, object>;
                        var result = G(o, "result") as Dictionary<string, object>;
                        var content = G(result, "content") as List<object>;
                        var first = content != null && content.Count > 0 ? content[0] as Dictionary<string, object> : null;
                        text = S(first, "text");
                    }
                }
                catch (Exception e) { error = e.Message; }
                Dispatcher.BeginInvoke(new Action(() => Guard(() => SelectionReady(text, error))));
            });
        }

        private void SelectionReady(string text, string error)
        {
            _selChip.IsEnabled = true;
            _selChip.Opacity = 1;
            if (error != null) { AddError("Couldn't read the selection from Dynamo: " + error); return; }
            int count = 0;
            try
            {
                var l = Json.Parse(text ?? "[]") as List<object>;
                if (l != null) count = l.Count;
            }
            catch { }
            if (string.IsNullOrWhiteSpace(text) || count == 0)
            {
                ClearSelection();
                AddNote("Nothing is selected in Dynamo. Select nodes on the canvas, then click Use selection again.");
                return;
            }
            _selectionContext = text.Length > 6000 ? text.Substring(0, 6000) + " ...(cut)" : text;
            _selectionCount = count;
            _selText.Text = "Selection: " + count;
            SetChipOn(_selChip, true);
        }

        // ---------- stream-json events ----------

        private static object G(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        private static string S(Dictionary<string, object> d, string key)
        {
            return G(d, key) as string;
        }

        private void HandleLine(string line, int runId)
        {
            if (runId != _runId) return;
            Dictionary<string, object> o = null;
            try { o = Json.Parse(line) as Dictionary<string, object>; } catch { }
            if (o == null) return;
            if (_provider == ChatProvider.Codex) { HandleCodexEvent(o); return; }
            string type = S(o, "type");

            if (type == "system")
            {
                string sid = S(o, "session_id");
                if (!string.IsNullOrEmpty(sid)) _sessionId = sid;
            }
            else if (type == "stream_event")
            {
                var ev = G(o, "event") as Dictionary<string, object>;
                string et = S(ev, "type");
                if (et == "message_start") { FlushAssistant(); _cur = null; _phase = "Thinking"; ShowSpinner(); }
                else if (et == "content_block_start")
                {
                    var cb = G(ev, "content_block") as Dictionary<string, object>;
                    string ct = S(cb, "type");
                    if (ct == "thinking") _phase = "Thinking";
                    else if (ct == "text") _phase = "Writing";
                    else if (ct == "tool_use") _phase = "Using " + (S(cb, "name") ?? "tool");
                }
                else if (et == "content_block_delta")
                {
                    var d = G(ev, "delta") as Dictionary<string, object>;
                    if (S(d, "type") == "text_delta") AppendText(S(d, "text"), true);
                }
            }
            else if (type == "user")
            {
                _phase = "Thinking";
            }
            else if (type == "assistant")
            {
                var msg = G(o, "message") as Dictionary<string, object>;
                var content = G(msg, "content") as List<object>;
                if (content != null)
                {
                    foreach (var b in content)
                    {
                        var block = b as Dictionary<string, object>;
                        string bt = S(block, "type");
                        if (bt == "text" && !_gotDelta) AppendText(S(block, "text"), false);
                        else if (bt == "tool_use")
                        {
                            var input = G(block, "input") as Dictionary<string, object>;
                            CountChange(S(block, "name"), input);
                            AddStep(DescribeTool(S(block, "name"), input));
                        }
                    }
                }
                _gotDelta = false;
            }
            else if (type == "result")
            {
                HideSpinner();
                _gotResult = true;
                string sid = S(o, "session_id");
                if (!string.IsNullOrEmpty(sid)) _sessionId = sid;
                bool isError = G(o, "is_error") is bool && (bool)G(o, "is_error");
                if (!isError) TryShowAsk();
                if (isError)
                {
                    string r = S(o, "result") ?? "Claude reported an error.";
                    AddError(r);
                    string hint = ClaudeCli.Hint(r);
                    if (hint.Length > 0) AddNote(hint);
                }
            }
        }

        private void HandleCodexEvent(Dictionary<string, object> ev)
        {
            string type = S(ev, "type");
            switch (type)
            {
                case "thread.started":
                    if (Guid.TryParse(S(ev, "thread_id"), out Guid id)) _sessionId = id.ToString("D");
                    return;
                case "turn.started":
                    _phase = "Thinking";
                    return;
                case "turn.completed":
                    _gotResult = true;
                    HideSpinner();
                    TryShowAsk();
                    return;
                case "turn.failed":
                    _cliError = S(G(ev, "error") as Dictionary<string, object>, "message") ?? _cliError;
                    return;
                case "error":
                    _cliError = S(ev, "message") ?? _cliError;
                    return;
            }

            var item = G(ev, "item") as Dictionary<string, object>;
            string itemType = S(item, "type");
            if (type == "item.completed" && itemType == "agent_message")
            {
                FlushAssistant();
                _cur = null;
                AppendText(S(item, "text"), false);
            }
            else if (itemType == "mcp_tool_call" && S(item, "server") == "dynamo")
            {
                string tool = S(item, "tool");
                if (type == "item.started") _phase = "Using " + tool;
                if (type != "item.completed") return;

                var input = G(item, "arguments") as Dictionary<string, object>;
                if (S(item, "status") == "completed") CountChange(tool, input);
                AddStep(DescribeTool(tool, input));
                _phase = "Thinking";
            }
        }

        private void HandleAntigravityUpdate(Dictionary<string, object> update)
        {
            string kind = S(update, "sessionUpdate");
            if (kind == "agent_message_chunk")
            {
                var content = G(update, "content") as Dictionary<string, object>;
                if (S(content, "type") == "text") AppendText(S(content, "text"), true);
                return;
            }
            if (kind != "tool_call" && kind != "tool_call_update") return;

            string id = S(update, "toolCallId");
            if (id == null) return;
            string name = AntigravityCli.DynamoTool(update, out var arguments);
            if (name != null)
            {
                _antigravityTools[id] = (name, arguments);
                _phase = "Using " + name;
            }
            string status = S(update, "status");
            if ((status == "completed" || status == "failed") && _antigravityTools.TryGetValue(id, out var call))
            {
                _antigravityTools.Remove(id);
                if (status == "completed") CountChange(call.Name, call.Arguments);
                AddStep(DescribeTool(call.Name, call.Arguments));
                _phase = "Thinking";
            }
        }

        /// <summary>A short, readable line for a tool call, e.g. "add_node (Point.ByCoordinates)".</summary>
        private static string DescribeTool(string name, Dictionary<string, object> input)
        {
            string n = name ?? "tool";
            if (n.StartsWith("mcp__dynamo__", StringComparison.Ordinal)) n = n.Substring("mcp__dynamo__".Length);
            string extra = null;
            if (input != null)
            {
                if (n == "build_graph")
                {
                    var nodes = G(input, "nodes") as List<object>;
                    extra = nodes != null ? nodes.Count + " nodes" : null;
                }
                else
                {
                    extra = S(input, "name") ?? S(input, "title") ?? S(input, "query") ?? S(input, "group");
                }
            }
            if (!string.IsNullOrEmpty(extra))
            {
                if (extra.Length > 60) extra = extra.Substring(0, 57) + "...";
                return n + " (" + extra + ")";
            }
            return n;
        }
    }
}
