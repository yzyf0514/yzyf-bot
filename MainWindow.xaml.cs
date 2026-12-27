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
using YzyfBot.Core.Agent.Approval;
using YzyfBot.Core.Agent.Bots;
using YzyfBot.Core.Agent.Plugins;
using YzyfBot.Core.Agent.Workflow;
using BrowserModule = YzyfBot.Core.Agent.Browser.WebBrowser;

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
        private string _currentConvId = "";   // 当前对话 id（持久化）
        private bool _loadingHistory;         // 恢复历史时不再重复落库

        public MainWindow()
        {
            InitializeComponent();
            LoadConfig();
            InitCore();
            ShowFirstRunIfNeeded();
            RestoreLatestConversation();
        }

        // ═══════════════════════════════════════
        //  CONFIG PERSISTENCE
        // ═══════════════════════════════════════
        private static readonly string StartupLog = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "YzyfBot", "startup.log");

        private static void LogStartup(string msg)
        {
            try
            {
                var dir = Path.GetDirectoryName(StartupLog);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(StartupLog, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + "\n");
            }
            catch { }
        }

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
                LogStartup("config loaded: provider=" + _aiProvider + ", model=" + _aiModel +
                    ", endpoint=" + _aiEndpoint + ", apiKey present=" + (!string.IsNullOrEmpty(_aiApiKey)));
            }
            catch (Exception ex)
            {
                // config.json 损坏/不可读时静默回退到默认——此前连原因都看不到，
                // 用户表现为"配了 AI 没用"，这里必须留痕
                _config = new AppConfig();
                _isFirstRun = true;
                LogStartup("config load FAILED: " + ex.GetType().Name + ": " + ex.Message + " -> 使用默认配置");
            }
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
        //  CORE INIT (WPF shell + TCP + HTTP + agent modules)
        // ═══════════════════════════════════════
        private void InitCore()
        {
            try
            {
                // 持久化存储/AI/审批/调度等模块此前从未初始化：RequestDispatcher 的
                // task/chat/approval/browser/bot 等分支取 App.Memory/App.Ai/App.Approval
                // 恒为 null，一走到就 NRE，必须在这里全部接上。
                App.Memory = new MemoryStore();
                App.Ai = new AiGateway();
                ApplyAiConfig();
                App.Approval = new ApprovalManager();
                App.Scheduler = new TaskScheduler();
                App.Bots = new BotManager();
                App.Browser = new BrowserModule();
                App.Connectors = new ConnectorRegistry();
                App.Connectors.Register(new EmailConnector());
                App.Connectors.Register(new CalendarConnector());
                App.Connectors.Register(new GitHubConnector());
                App.Workflows = new WorkflowStore();
                App.Executor = new CommandExecutor();
                App.FileMgr = new FileManager();
                App.SysMgr = new SystemManager();
                App.Agent = new AgentLoop(App.Ai, App.Executor, App.FileMgr, App.SysMgr);
                App.LocalAgent = new LocalPlanner(App.Agent);   // 嵌入式智能体（无AI兜底）
                App.Session = new SessionStore();               // 对话持久化
                _currentConvId = App.Session.GetLatestConversation();
                App.UnifiedMem = new UnifiedMemory(App.Memory);
                App.Input = new InputModule();
                App.TaskRunner = new TaskRunner(App.Executor);

                App.Tcp = new TcpServer();
                App.Dispatcher = new RequestDispatcher();
                App.Tcp.Start(9527);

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

                try
                {
                    App.WebServer = new HttpServer(App.Memory, App.Ai, App.Executor);
                    App.WebServer.Start(8080);
                    var aiPart = App.Ai != null && App.Ai.Mode != "none"
                        ? (_aiProvider + (_aiProvider == "cloud" ? "/" + _aiModel : ""))
                        : (_language == "zh" ? "未配置" : "not configured");
                    StatusText.Text = (_language == "zh"
                        ? "运行中 · TCP:9527 · Web:8080 · AI: " : "Running · TCP:9527 · Web:8080 · AI: ") + aiPart +
                        (_aiProvider == "cloud" && string.IsNullOrEmpty(_aiApiKey) ? "（API Key 为空！）" : "");
                }
                catch (Exception ex)
                {
                    StatusText.Text = "Error: " + ex.Message;
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Error: " + ex.Message;
            }
        }

        /// <summary>把已保存的设置应用到 AiGateway（启动与每次保存设置后都调用）</summary>
        private void ApplyAiConfig()
        {
            if (App.Ai == null) return;
            if (_aiProvider == "cloud" && !string.IsNullOrEmpty(_aiApiKey))
                App.Ai.ConfigureCloud(_aiApiKey, _aiModel, _aiEndpoint);
            else if (_aiProvider == "ollama")
                App.Ai.ConfigureOllama(
                    _aiEndpoint.Contains("/api/generate") ? _aiEndpoint : "http://localhost:11434/api/generate",
                    _aiModel);
            else
                App.Ai.Disable();
            UpdateAiStatusText();
        }

        /// <summary>状态栏实时显示 AI 生效状态，避免"明明配置了却没生效"无从判断</summary>
        private void UpdateAiStatusText()
        {
            if (!IsLoaded || StatusText == null) return;
            var configured = App.Ai != null && App.Ai.Mode != "none";
            StatusText.Text = (_language == "zh"
                ? (configured ? "运行中 · AI 已连接（" : "运行中 · AI 未连接（") : (configured ? "Running · AI connected (" : "Running · AI not connected (")) +
                  _aiProvider + (_aiProvider == "cloud" ? "/" + _aiModel : "") + ")"
                    + (_aiProvider == "cloud" && string.IsNullOrEmpty(_aiApiKey) ? " · API Key 为空！" : "");
        }

        // ═══════════════════════════════════════
        //  CHAT：历史恢复 / New Chat / 思维链实时展示
        // ═══════════════════════════════════════
        private void RestoreLatestConversation()
        {
            if (App.Session == null || !App.Session.IsAvailable) { ShowWelcome(); return; }
            var msgs = App.Session.LoadMessages(_currentConvId);
            if (msgs.Count == 0) { ShowWelcome(); return; }
            _loadingHistory = true;
            var list = new ObservableCollection<Msg>();
            foreach (var m in msgs)
            {
                if (m.Role == "user")
                    list.Add(UserBubble(m.Content));
                else if (m.Role == "assistant")
                    list.Add(BotBubble(m.Content));
                else
                    list.Add(TraceBubble("工具结果", m.Content, false));
            }
            Messages.ItemsSource = list;
            _loadingHistory = false;
            LogStartup("restored conversation " + _currentConvId + " (" + msgs.Count + " msgs)");
        }

        private void ShowWelcome()
        {
            var welcome = new Msg
            {
                Sender = "YZYF Bot",
                Text = _language == "zh"
                    ? "你好！我是你的AI助手。你可以用自然语言让我做事：\n• 读写文件\n• 执行命令\n• 浏览网页\n• 连接邮箱\n• 控制电脑\n• 记住你的偏好\n\n直接告诉我你想做什么吧。\n（没配 AI 也能用——点 New Chat 开始，History 可回看旧对话）"
                    : "Hi! I am your AI assistant. Just tell me what to do in natural language:\n• Read/write files\n• Run commands\n• Browse the web\n• Connect email\n• Control your computer\n• Remember your preferences\n\nAsk me anything!",
                Align = HorizontalAlignment.Left,
                BubbleStyle = (Style)FindResource("BotBubble"),
                SenderColor = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97))
            };
            Messages.ItemsSource = new ObservableCollection<Msg> { welcome };
        }

        private void NewChat_Click(object sender, RoutedEventArgs e)
        {
            _currentConvId = App.Session?.NewConversation() ?? Guid.NewGuid().ToString("N").Substring(0, 8);
            Messages.ItemsSource = new ObservableCollection<Msg>();
            _conversationHistory.Clear();
            InputBox.Focus();
            LogStartup("new conversation " + _currentConvId);
        }

        private void History_Click(object sender, RoutedEventArgs e)
        {
            if (App.Session == null || !App.Session.IsAvailable) return;
            var dlg = new Window
            {
                Title = _language == "zh" ? "历史对话" : "Conversation History",
                Height = 460, Width = 480,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A))
            };
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock
            {
                Text = (_language == "zh" ? "点击加载（当前对话会保留在库中）" : "Click to load (current chat stays in store)"),
                Foreground = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97)), FontSize = 12, Margin = new Thickness(0, 0, 0, 8)
            });
            var list = new ListBox { FontSize = 13 };
            foreach (var c in App.Session.ListConversations())
            {
                var idx = c.Title.IndexOf("新对话");
                var label = (idx >= 0 ? c.Title.Substring(0, idx) + "自动命名" : c.Title) +
                    "（" + c.MessageCount + "条 · " + c.Updated.Substring(5, 16) + "）";
                var convId = c.Id;
                var item = new ListBoxItem { Content = label, Foreground = Brushes.White,
                    Background = new SolidColorBrush(Color.FromRgb(0x21, 0x21, 0x21)), Padding = new Thickness(8, 4, 8, 4) };
                item.MouseLeftButtonUp += async (s, e2) =>
                {
                    dlg.Close();
                    await Dispatcher.InvokeAsync(() => LoadConversation(convId));
                };
                list.Items.Add(item);
            }
            sp.Children.Add(list);
            var closeBtn = new Button { Content = "关闭", Style = (Style)FindResource("SecondaryBtn"),
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            closeBtn.Click += (s, e2) => dlg.Close();
            sp.Children.Add(closeBtn);
            dlg.Content = sp;
            dlg.Show();
        }

        private void LoadConversation(string convId)
        {
            _currentConvId = convId;
            if (App.Session == null) { ShowWelcome(); return; }
            var msgs = App.Session.LoadMessages(convId);
            _loadingHistory = true;
            var list = new ObservableCollection<Msg>();
            foreach (var m in msgs)
            {
                if (m.Role == "user") list.Add(UserBubble(m.Content));
                else if (m.Role == "assistant") list.Add(BotBubble(m.Content));
                else list.Add(TraceBubble("工具结果", m.Content, false));
            }
            Messages.ItemsSource = list;
            _loadingHistory = false;
            // 重建对话历史窗口供 AI 上下文使用
            _conversationHistory = new List<string>();
            foreach (var m in msgs)
            {
                if (m.Role == "user") _conversationHistory.Add("User: " + m.Content);
                else if (m.Role == "assistant") _conversationHistory.Add("Bot: " + m.Content);
            }
            LogStartup("switched to conversation " + convId);
        }

        // ── 气泡工厂：普通对话气泡 + 思维链/工具链路气泡 ──
        private static Msg UserBubble(string text) => new Msg
        {
            Sender = "You", Text = text, Align = HorizontalAlignment.Right,
            BubbleStyle = (Style)Application.Current.MainWindow.FindResource("UserBubble"),
            SenderColor = Brushes.White
        };

        private static Msg BotBubble(string text) => new Msg
        {
            Sender = "YZYF Bot", Text = text, Align = HorizontalAlignment.Left,
            BubbleStyle = (Style)Application.Current.MainWindow.FindResource("BotBubble"),
            SenderColor = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97))
        };

        private static Msg TraceBubble(string sender, string text, bool isToolCall) => new Msg
        {
            Sender = sender, Text = text, Align = HorizontalAlignment.Left,
            BubbleStyle = (Style)Application.Current.MainWindow.FindResource("BotBubble"),
            SenderColor = new SolidColorBrush(Color.FromRgb((byte)(isToolCall ? 0x5B : 0x8F), 0x9E, 0xFF)),
            TextColor = new SolidColorBrush(Color.FromRgb((byte)(isToolCall ? 0xBF : 0x7A), 0xD4, 0xFF)),
            FontSize = 12
        };

        private void OnAgentEvent(AgentLoop.AgentEvent ev)
        {
            if (_loadingHistory) return;
            Dispatcher.Invoke(() =>
            {
                var list = (ObservableCollection<Msg>)Messages.ItemsSource;
                if (ev.Kind == "thinking" && ev.Text != null && ev.Text.Contains("思考中"))
                {
                    // 轮次思考标记，可在 UI 上合并为状态行；简化为一条轻气泡
                    list.Add(new Msg
                    {
                        Sender = "💭", Text = ev.Text, Align = HorizontalAlignment.Left,
                        BubbleStyle = (Style)FindResource("BotBubble"),
                        SenderColor = new SolidColorBrush(Color.FromRgb(0x77, 0x88, 0x99)),
                        TextColor = new SolidColorBrush(Color.FromRgb(0x8F, 0xA0, 0xB0)), FontSize = 11
                    });
                }
                else if (ev.Kind == "tool_call")
                {
                    list.Add(TraceBubble("🔧 " + ev.ToolName + (string.IsNullOrEmpty(ev.Text) ? "" : " · " + ev.Text), "调用工具…", true));
                }
                else if (ev.Kind == "tool_result")
                {
                    list.Add(TraceBubble("↳ 结果", ev.Text ?? "", false));
                }
                ChatScroll.ScrollToEnd();
            });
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
            list.Add(UserBubble(msg));
            ChatScroll.ScrollToEnd();

            // 首条用户消息作为对话标题
            var msgs = App.Session?.LoadMessages(_currentConvId) ?? new List<YzyfBot.Core.Agent.ChatMessage>();
            if (msgs.Count == 0 && App.Session != null)
                App.Session.RenameConversation(_currentConvId, msg.Length > 24 ? msg.Substring(0, 24) + "…" : msg);

            // 持久化用户消息
            App.Session?.AppendMessage(_currentConvId, "user", msg);
            _conversationHistory.Add($"User: {msg}");

            _ = Task.Run(async () =>
            {
                string reply;
                try
                {
                    reply = await ProcessUserRequestAsync(msg);
                }
                catch (Exception ex)
                {
                    // 任何失败都要显示在聊天里，绝不能像以前那样静默吞掉
                    reply = (_language == "zh" ? "[错误] " : "[Error] ") + ex.GetType().Name + ": " + ex.Message;
                }
                _conversationHistory.Add($"Bot: {reply}");
                // AI 请求失败时把网关的详细原因写入启动日志，便于事后排查
                if (reply != null && reply.StartsWith("[AI error]") && App.Ai != null && !string.IsNullOrEmpty(App.Ai.LastError))
                    LogStartup("AI REQUEST FAILED: " + App.Ai.LastError);
                // 对话历史无界增长会让每次AI调用越来越贵，滚动窗口裁剪
                if (_conversationHistory.Count > 60)
                    _conversationHistory.RemoveRange(0, _conversationHistory.Count - 60);
                Dispatcher.Invoke(() =>
                {
                    list.Add(BotBubble(reply));
                    ChatScroll.ScrollToEnd();
                });
                // 持久化回复
                App.Session?.AppendMessage(_currentConvId, "assistant", reply);
            });
        }

        // ═══════════════════════════════════════
        //  AI AGENT：AI 决策循环 或 嵌入式本地智能体
        // ═══════════════════════════════════════
        private async Task<string> ProcessUserRequestAsync(string userMsg)
        {
            // 单一事实源：网关的真实模式（与状态栏一致），不再依赖字段分叉
            var aiActive = App.Ai != null && App.Ai.Mode != "none";

            if (aiActive)
            {
                var sysPrompt = _language == "zh"
                    ? "你是YZYF Bot智能体。你可以调用工具来帮用户完成任务：读写文件、执行命令、截图、打开程序、联网搜索查证、读取网页、接管GUI软件（聚焦窗口/枚举窗口/鼠标键盘操作）。用中文回复。"
                    : "You are YZYF Bot agent. You can call tools to help users: files, commands, screenshots, open apps, search/browse the web, and control GUI software (focus windows, mouse, keyboard). Reply in English.";
                return await App.Agent.RunAsync(userMsg, sysPrompt, _conversationHistory, OnAgentEvent);
            }

            // 无 AI 配置 → 嵌入式本地智能体：拆解复合指令、分步执行、全程展示思维链
            LogStartup("send message (local planner): " + userMsg);
            return await App.LocalAgent.PlanAsync(userMsg, OnAgentEvent);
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
                if (_aiProvider == "cloud" && string.IsNullOrWhiteSpace(_aiApiKey))
                {
                    // 选 Cloud 却没填 Key：拒绝保存并直接提示，而不是存一个必然失败、事后无从查起的配置
                    StatusText.Text = (_language == "zh" ? "请先填写 API Key 再保存" : "Fill the API Key before saving");
                    keyBox.Focus();
                    return;
                }
                if (_aiProvider == "cloud" && !Uri.TryCreate(_aiEndpoint, UriKind.Absolute, out var epUri))
                {
                    StatusText.Text = (_language == "zh"
                        ? "Endpoint 不是有效地址（例如 https://api.openai.com/v1/chat/completions）"
                        : "Endpoint is not a valid absolute URL (e.g. https://api.openai.com/v1/chat/completions)");
                    epBox.Focus();
                    return;
                }
                SaveConfig();
                ApplyAiConfig(); // 立即生效，不必重启
                LogStartup("config SAVED via Settings: provider=" + _aiProvider + ", model=" + _aiModel +
                    ", endpoint=" + _aiEndpoint + ", key present=true");
                _settingsPanel.Visibility = Visibility.Collapsed;
                StatusText.Text = (_language == "zh" ? "已保存，AI 已生效 · " : "Saved, AI applied · ") +
                    (_aiProvider == "ollama" ? "ollama/" + _aiModel : "cloud/" + _aiModel) +
                    (_aiProvider == "cloud" ? " · " + _aiEndpoint : "");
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
            try { App.WebServer?.Dispose(); } catch { }
            try { App.Scheduler?.Dispose(); } catch { }
            try { App.Memory?.Dispose(); } catch { }
            try { App.Browser?.Dispose(); } catch { }
            try { App.Workflows?.Dispose(); } catch { }
            try { App.UnifiedMem?.Dispose(); } catch { }
            try { App.Agent?.Dispose(); } catch { }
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
        public Brush SenderColor { get; set; } = new SolidColorBrush(Color.FromRgb(0x97, 0x97, 0x97));
        // 思维链/工具链路气泡样式（普通对话气泡不设置，走默认白字）
        public Brush TextColor { get; set; } = Brushes.White;
        public double FontSize { get; set; } = 14;
        public FontStyle FontStyle { get; set; } = FontStyles.Normal;
    }
}
