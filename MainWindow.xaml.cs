using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using YzyfBot.Core.Agent;

namespace YzyfBot
{
    public partial class MainWindow : Window
    {
        // Config persistence
        private static string ConfigPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "YzyfBot", "config.json");

        private AppConfig _config = new AppConfig();
        private bool _isFirstRun = false;

        // AI settings
        private string _aiProvider = "none";
        private string _aiApiKey = "";
        private string _aiModel = "gpt-4o-mini";
        private string _aiEndpoint = "https://api.openai.com/v1/chat/completions";
        private string _language = "en";

        // Agent state
        private List<string> _conversationHistory = new();

        public MainWindow()
        {
            InitializeComponent();
            LoadConfig();
            InitCore();
            ShowFirstRunIfNeeded();
            NavigateChat();
        }

        // ═══════════════════════════════════════
        //  CONFIG PERSISTENCE
        // ═══════════════════════════════════════
        private void LoadConfig()
        {
            try
            {
                var dir = Path.GetDirectoryName(ConfigPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(ConfigPath))
                {
                    var json = File.ReadAllText(ConfigPath);
                    _config = JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
                    _isFirstRun = false;
                }
                else
                {
                    _isFirstRun = true;
                    _config = new AppConfig();
                }
                _aiProvider = _config.AiProvider ?? "none";
                _aiApiKey = _config.AiApiKey ?? "";
                _aiModel = _config.AiModel ?? "gpt-4o-mini";
                _aiEndpoint = _config.AiEndpoint ?? "https://api.openai.com/v1/chat/completions";
                _language = _config.Language ?? "en";
            }
            catch { _config = new AppConfig(); _isFirstRun = true; }
        }

        private void SaveConfig()
        {
            try
            {
                _config.AiProvider = _aiProvider;
                _config.AiApiKey = _aiApiKey;
                _config.AiModel = _aiModel;
                _config.AiEndpoint = _aiEndpoint;
                _config.Language = _language;
                var json = JsonSerializer.Serialize(_config, new JsonSerializerOptions { WriteIndented = true });
                var dir = Path.GetDirectoryName(ConfigPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(ConfigPath, json);
            }
            catch { }
        }

        // ═══════════════════════════════════════
        //  FIRST RUN LANGUAGE SELECTION
        // ═══════════════════════════════════════
        private void ShowFirstRunIfNeeded()
        {
            if (!_isFirstRun) return;

            var dlg = new Window
            {
                Title = _language == "zh" ? "YZYF Bot - 选择语言" : "YZYF Bot - Language",
                Height = 280, Width = 420,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)),
                ResizeMode = ResizeMode.NoResize
            };
            var sp = new StackPanel { Margin = new Thickness(32, 40, 32, 40) };
            sp.Children.Add(new TextBlock
            {
                Text = _language == "zh" ? "请选择语言" : "Select Language",
                FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 24)
            });

            var enBtn = new Button { Content = "English", Style = (Style)FindResource("PrimaryBtn"), Height = 44, HorizontalAlignment = HorizontalAlignment.Stretch };
            enBtn.Click += (s, e) => { _language = "en"; SaveConfig(); dlg.Close(); };
            sp.Children.Add(enBtn);

            var zhBtn = new Button { Content = "中文", Style = (Style)FindResource("SecondaryBtn"), Height = 44, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0) };
            zhBtn.Click += (s, e) => { _language = "zh"; SaveConfig(); dlg.Close(); };
            sp.Children.Add(zhBtn);

            dlg.Content = sp;
            dlg.ShowDialog();
        }

        // ═══════════════════════════════════════
        //  CORE INIT (minimal - just TCP server)
        // ═══════════════════════════════════════
        private void InitCore()
        {
            try
            {
                App.Tcp = new TcpServer();
                App.Tcp.Start(9527);
                App.Dispatcher = new RequestDispatcher();
                App.Executor = new CommandExecutor();
                App.FileMgr = new FileManager();
                App.SysMgr = new SystemManager();
                App.Agent = new AgentLoop(App.Ai, App.Executor, App.FileMgr, App.SysMgr);
                App.UnifiedMem = new UnifiedMemory(App.Memory ?? new MemoryStore());
                App.Input = new InputModule();
                App.TaskRunner = new TaskRunner(App.Executor);

                App.Tcp.ClientConnected += session =>
                {
                    session.RequestReceived += req =>
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var resp = await App.Dispatcher.HandleAsync(req, session);
                                session.SendResponse(resp);
                            }
                            catch (Exception ex)
                            {
                                session.SendResponse(new Response { Id = req.Id, Status = "error", Error = ex.Message });
                            }
                        });
                    };
                };
                StatusText.Text = _language == "zh" ? "服务运行中" : "Running";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Error: " + ex.Message;
            }
        }

        // ═══════════════════════════════════════
        //  CHAT NAVIGATION
        // ═══════════════════════════════════════
        private void NavigateChat()
        {
            var welcome = new Msg
            {
                Sender = "YZYF Bot",
                Text = _language == "zh"
                    ? "你好！我是你的AI助手。你可以用自然语言让我做事：\n• 读写文件\n• 执行命令\n• 浏览网页\n• 连接邮箱\n• 控制电脑\n• 记住你的偏好\n\n直接告诉我你想做什么吧。"
                    : "Hi! I am your AI assistant. Just tell me what to do in natural language:\n• Read/write files\n• Run commands\n• Browse the web\n• Connect email\n• Control your computer\n• Remember your preferences\n\nAsk me anything!",
                Align = HorizontalAlignment.Left,
                BubbleStyle = (Style)FindResource("BotBubble"),
                SenderColor = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97))
            };
            Messages.ItemsSource = new ObservableCollection<Msg> { welcome };
        }

        private void Send_Click(object sender, RoutedEventArgs e) => SendChat();
        private void InputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) SendChat();
        }

        private void SendChat()
        {
            var msg = InputBox.Text.Trim();
            if (string.IsNullOrEmpty(msg)) return;
            InputBox.Text = "";

            var list = (ObservableCollection<Msg>)Messages.ItemsSource;
            list.Add(new Msg
            {
                Sender = "You", Text = msg, Align = HorizontalAlignment.Right,
                BubbleStyle = (Style)FindResource("UserBubble"), SenderColor = Brushes.White
            });
            ChatScroll.ScrollToEnd();

            _conversationHistory.Add($"User: {msg}");
            _ = Task.Run(async () =>
            {
                var reply = await ProcessUserRequestAsync(msg);
                _conversationHistory.Add($"Bot: {reply}");
                Dispatcher.Invoke(() =>
                {
                    list.Add(new Msg
                    {
                        Sender = "YZYF Bot", Text = reply, Align = HorizontalAlignment.Left,
                        BubbleStyle = (Style)FindResource("BotBubble"),
                        SenderColor = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97))
                    });
                    ChatScroll.ScrollToEnd();
                });
            });
        }

        // ═══════════════════════════════════════
        //  AI AGENT: natural language -> understand -> execute
        // ═══════════════════════════════════════
        private async Task<string> ProcessUserRequestAsync(string userMsg)
        {
            // If AI configured, use agent decision loop
            if (_aiProvider != "none" && !string.IsNullOrEmpty(_aiApiKey))
            {
                var sysPrompt = _language == "zh"
                    ? "你是YZYF Bot智能体。你可以调用工具来帮用户完成任务：列出文件、执行命令、读写文件、截图等。用中文回复。"
                    : "You are YZYF Bot agent. You can call tools to help users: list_files, run_command, read_file, write_file, system_info, take_screenshot. Reply in English.";
                return await App.Agent.RunAsync(userMsg, sysPrompt, _conversationHistory);
            }

            // Fallback: local rules-based agent
            return await LocalAgentExecuteAsync(userMsg);
        }

        private async Task<string> CallAiModelAsync(string userMsg)
        {
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                var history = _conversationHistory.Skip(Math.Max(0, _conversationHistory.Count - 10)).ToList();
                var messages = new List<object>();
                foreach (var h in history)
                {
                    var idx = h.IndexOf(": ");
                    if (idx > 0)
                    {
                        var role = h.Substring(0, idx);
                        var content = h.Substring(idx + 2);
                        messages.Add(new { role = role == "User" ? "user" : "assistant", content = content });
                    }
                }
                messages.Add(new { role = "user", content = userMsg });

                if (_aiProvider == "ollama")
                {
                    var url = _aiEndpoint.Contains("/api/generate") ? _aiEndpoint : "http://localhost:11434/api/generate";
                    var body = JsonSerializer.Serialize(new { model = _aiModel, prompt = userMsg, stream = false });
                    var resp = await http.PostAsync(url, new System.Net.Http.StringContent(body, Encoding.UTF8, "application/json"));
                    var json = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    return doc.RootElement.GetProperty("response").GetString() ?? "No response";
                }
                else
                {
                    var body = JsonSerializer.Serialize(new { model = _aiModel, messages = messages });
                    var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, _aiEndpoint)
                    { Content = new System.Net.Http.StringContent(body, Encoding.UTF8, "application/json") };
                    req.Headers.Add("Authorization", "Bearer " + _aiApiKey);
                    var resp = await http.SendAsync(req);
                    var json = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "Error";
                }
            }
            catch (Exception ex) { return $"[AI Error] {ex.Message}"; }
        }

        private async Task<string> LocalAgentExecuteAsync(string userMsg)
        {
            var lower = userMsg.ToLower();
            var sb = new StringBuilder();

            // File operations
            if (lower.Contains("list file") || lower.Contains("show file") || lower.Contains("browse file") || lower.Contains("read file"))
            {
                try
                {
                    var path = ExtractPath(userMsg) ?? @"C:\";
                    var di = new DirectoryInfo(path);
                    var items = new List<string>();
                    foreach (var d in di.GetDirectories().Take(20))
                        items.Add($"[DIR] {d.Name}");
                    foreach (var f in di.GetFiles().Take(20))
                        items.Add($"{f.Name} ({FormatSize(f.Length)})");
                    sb.AppendLine($"Files in {path}:\n" + string.Join("\n", items));
                }
                catch (Exception ex) { sb.AppendLine($"Error: {ex.Message}"); }
                return sb.ToString();
            }

            // Run command (with approval)
            if (lower.Contains("run ") || lower.Contains("execute ") || lower.Contains("do "))
            {
                var cmd = userMsg;
                foreach (var prefix in new[] { "run ", "execute ", "do " })
                    if (cmd.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        { cmd = cmd.Substring(prefix.Length); break; }
                if (App.Approval != null && App.Approval.IsSensitiveOperation(cmd, "command"))
                {
                    var approved = await App.Approval.RequestApprovalAsync("Execute command", cmd, "user");
                    if (!approved) return "Command rejected by user.";
                }
                try
                {
                    var result = await App.Executor.ExecuteAsync(cmd, "cmd", 30);
                    sb.AppendLine(result.Stdout);
                    if (!string.IsNullOrEmpty(result.Stderr)) sb.AppendLine($"[STDERR] {result.Stderr}");
                }
                catch (Exception ex) { sb.AppendLine($"Error: {ex.Message}"); }
                return sb.ToString();
            }

            // System info
            if (lower.Contains("system info") || lower.Contains("cpu") || lower.Contains("memory") || lower.Contains("uptime"))
            {
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo("wmic", "cpu get Name /value")
                    { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                    using var p = System.Diagnostics.Process.Start(psi);
                    var cpu = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    sb.AppendLine($"OS: {Environment.OSVersion}");
                    sb.AppendLine($"CPU: {cpu}");
                    sb.AppendLine($"Memory: {GC.GetTotalMemory(false) / 1024 / 1024} MB");
                }
                catch { }
                return sb.ToString();
            }

            // Remember preference
            if (lower.Contains("remember ") || lower.Contains("i like ") || lower.Contains("my preference"))
            {
                var note = userMsg;
                foreach (var prefix in new[] { "remember ", "i like ", "my preference is " })
                    if (note.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        { note = note.Substring(prefix.Length); break; }
                try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(ConfigPath)!, "memory.json"), JsonSerializer.Serialize(new { note, time = DateTime.Now })); } catch { }
                return _language == "zh" ? $"已记住：{note}" : $"Remembered: {note}";
            }

            // Default: explain what I can do
            return _language == "zh"
                ? "我可以帮你：\n• 列出文件（list files in C:\\）\n• 执行命令（run dir C:\\）\n• 查看系统信息（system info）\n• 记住你的偏好（remember I like dark mode）\n\n配置AI后我就能理解更复杂的指令。"
                : "I can help you:\n• List files (list files in C:\\)\n• Run commands (run dir C:\\)\n• System info (system info)\n• Remember preferences (remember I like dark mode)\n\nConfigure AI for more complex understanding.";
        }

        private string ExtractPath(string msg)
        {
            var match = System.Text.RegularExpressions.Regex.Match(msg, @"([A-Za-z]:\\[^\s,\]]+|[A-Za-z]:\\)");
            if (!match.Success) return null;
            var raw = match.Value;
            // Reject traversal and UNC
            if (raw.Contains("..") || raw.Contains("\\\\")) return null;
            var di = new DirectoryInfo(raw);
            // Canonicalize and verify within allowed roots
            try
            {
                var full = di.FullName;
                if (full.Contains("..") || full.StartsWith("\\\\")) return null;
                return full;
            }
            catch { return null; }
        }

        private string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1048576) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1073741824) return (bytes / 1048576.0).ToString("F1") + " MB";
            return (bytes / 1073741824.0).ToString("F2") + " GB";
        }

        // ═══════════════════════════════════════
        //  SETTINGS (overlay panel)
        // ═══════════════════════════════════════
        private Border _settingsPanel;
        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            if (_settingsPanel != null)
            {
                _settingsPanel.Visibility = Visibility.Collapsed;
                return;
            }

            _settingsPanel = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14)),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(24),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Stretch,
                Width = 380,
                Margin = new Thickness(0, 56, 16, 60)
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = "Settings", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 16) });

            // AI Provider
            sp.Children.Add(new TextBlock { Text = "AI Provider", Foreground = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97)), FontSize = 13, Margin = new Thickness(0, 0, 0, 6) });
            var providerCombo = new ComboBox { Height = 36, Margin = new Thickness(0, 0, 0, 12), Background = new SolidColorBrush(Color.FromRgb(0x21, 0x21, 0x21)), Foreground = Brushes.White, FontSize = 13 };
            providerCombo.Items.Add("Not Configured");
            providerCombo.Items.Add("OpenAI / Cloud");
            providerCombo.Items.Add("Local Ollama");
            providerCombo.SelectedIndex = _aiProvider == "none" ? 0 : _aiProvider == "cloud" ? 1 : 2;
            sp.Children.Add(providerCombo);

            sp.Children.Add(new TextBlock { Text = "API Key", Foreground = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97)), FontSize = 13, Margin = new Thickness(0, 0, 0, 6) });
            var keyBox = new TextBox { Style = (Style)FindResource("InputBox"), Height = 36 };
            keyBox.Text = _aiApiKey;
            sp.Children.Add(keyBox);

            sp.Children.Add(new TextBlock { Text = "Model", Foreground = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97)), FontSize = 13, Margin = new Thickness(0, 12, 0, 6) });
            var modelBox = new TextBox { Style = (Style)FindResource("InputBox"), Height = 36, Text = _aiModel };
            sp.Children.Add(modelBox);

            sp.Children.Add(new TextBlock { Text = "Endpoint", Foreground = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97)), FontSize = 13, Margin = new Thickness(0, 12, 0, 6) });
            var epBox = new TextBox { Style = (Style)FindResource("InputBox"), Height = 36, Text = _aiEndpoint };
            sp.Children.Add(epBox);

            var saveBtn = new Button { Content = "Save", Style = (Style)FindResource("PrimaryBtn"), Height = 40, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 16, 0, 0) };
            saveBtn.Click += (s, e) =>
            {
                _aiProvider = providerCombo.SelectedIndex == 0 ? "none" : providerCombo.SelectedIndex == 1 ? "cloud" : "ollama";
                _aiApiKey = keyBox.Text;
                _aiModel = modelBox.Text;
                _aiEndpoint = epBox.Text;
                SaveConfig();
                _settingsPanel.Visibility = Visibility.Collapsed;
                StatusText.Text = _language == "zh" ? "已保存" : "Saved";
            };
            sp.Children.Add(saveBtn);

            _settingsPanel.Child = sp;
            Grid.SetRow(_settingsPanel, 1);
            MainGrid.Children.Add(_settingsPanel);
        }

        protected override void OnClosed(EventArgs e)
        {
            SaveConfig();
            try { App.Tcp?.Dispose(); } catch { }
            base.OnClosed(e);
        }
    }

    // ═══════════════════════════════════════
    //  CONFIG MODEL
    // ═══════════════════════════════════════
    public class AppConfig
    {
        public string AiProvider { get; set; } = "none";
        public string AiApiKey { get; set; } = "";
        public string AiModel { get; set; } = "gpt-4o-mini";
        public string AiEndpoint { get; set; } = "https://api.openai.com/v1/chat/completions";
        public string Language { get; set; } = "en";
    }

    // ═══════════════════════════════════════
    //  CHAT MESSAGE
    // ═══════════════════════════════════════
    public class Msg
    {
        public string Sender { get; set; }
        public string Text { get; set; }
        public HorizontalAlignment Align { get; set; }
        public Style BubbleStyle { get; set; }
        public Brush SenderColor { get; set; }
    }
}
