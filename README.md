YZYF Bot
A self-hosted, always-on AI agent for Windows. One executable on a machine you own — talk to it in plain language and it acts: reads files, runs commands, sees your screen, clicks buttons, remembers you. No cloud, no accounts, no subscription.

自托管的Windows常驻AI智能体。跑在你自己机器上的一个exe——用自然语言跟它说话它就去干活：读文件、执行命令、看屏幕、点按钮、记住你。不用云端、不用账号、不用订阅。

.NET
 Windows
 Chromium
License

EN — scroll down for 中文

English
Why
Cloud agent platforms (OpenAI Dots, Grok Bot, OpenBot) rent you a VM in someone else's datacenter. YZYF Bot is the self-hosted alternative: one process on a machine you own — a spare Win7 laptop works.

Cloud platforms	YZYF Bot
Deployment	SaaS subscription	One .exe
Hardware	Their datacenter	Your machine
Data residency	US-only regions	Stays on your disk
Cost	$30–500/mo	Free
Network	Required	Optional
OS	varies	Windows 7+
Quick Start

# 1. Unzip and run
YzyfBot.exe

# 2. First launch: pick language (English / 中文)
# 3. Settings (top-right): configure AI provider
# 4. Start chatting
No installer, no admin rights, no runtime downloads. .NET Framework 4.8 ships with Win10/11; for Win7 grab it here.

Security
YZYF Bot assumes a hostile LAN — every attack surface is closed before first use:

Layer	Mechanism
TCP :9527	Session opens with {"type":"auth","token":"<random base64>"} — token generated at boot, never persisted
HTTP :8080	Every request requires Authorization: Bearer <token>; missing/invalid → 401
Command execution	Destructive ops (del, format, shutdown, reg delete, … 20+ patterns) block on approval card — 30s timeout auto-rejects. Same operation type auto-approves after 3 prior explicit approvals
Write file	Every write_file tool call requires approval
Paths	..\, UNC (\\), traversal attempts rejected before canonicalization
The Agent Heart: Decision Loop
Unlike chatbots, YZYF Bot's AI acts. Each user message runs through AgentLoop.RunAsync:


user message
   │
   ▼
┌──────────────────────────────────────────────────┐
│ 1. Send messages + tool schemas to model          │
│ 2. Model replies: text  OR  tool_call JSON       │
│    ├─ text → return to user (done)               │
│    └─ tool_call → approval gate (if sensitive)   │
│       → execute → append result to messages      │
│       → back to step 1 (max 10 iterations)       │
└──────────────────────────────────────────────────┘
Ten tools exposed via OpenAI-native tool_calls schema (text protocol as fallback):

Tool	What it does
list_files	List directories and files
run_command	Execute cmd / powershell / python — approval-gated
read_file	Read a text file
write_file	Write a text file — approval-gated
system_info	OS, CPU, memory, uptime
list_processes	Running processes
take_screenshot	BitBlt → base64 PNG fed to vision model
click_at	SendInput left-click at coordinates
type_text	SendInput keyboard typing
click_button	UI Automation: find control by name, invoke
Without an AI provider, a keyword fallback agent handles simple requests (list files in C:\, run dir, system info, remember …).

Computer-Use
Vision: Win32 BitBlt from desktop DC → base64 PNG returned as data:image/png;base64,… inside the tool result — the model sees the actual screen before deciding. PrintWindow(PW_RENDERFULLCONTENT) fallback.
Input: SendInput wrapper for mouse clicks and keyboard typing.
GUI priority: System.Windows.Automation walks the control tree and clicks controls by name; blind coordinate clicking is a last resort.
Browser: CefSharp Chromium (not the IE engine). NavigateAsync / ExecuteJavaScriptAsync / ClickElementAsync(selector) / FillInputAsync(selector, value). HttpClient text scraping retained for model read-only use.
Memory & Persistence
Component	Role
UnifiedMemory	Merges memory.json + SQLite into one store: preferences read JSON-first, SQLite fallback, write-back JSON. Notes timestamped.
TaskRunner	Long-running tasks persisted to %APPDATA%\YzyfBot\tasks.json. On failure auto-retries up to MaxRetries (default 3) instead of just reporting an error.
config.json	AI provider, API key, model, endpoint, language — written on every Settings save.
File	Location	Contents
config.json	%APPDATA%\YzyfBot\	AI provider + key, language
memory.json	%APPDATA%\YzyfBot\	Preferences, notes
tasks.json	%APPDATA%\YzyfBot\	Persistent tasks with retry state
yzyfbot.db	exe directory	SQLite: conversations, events (graceful fallback)
Project Layout

src/YzyfBot/
├── App.xaml(.cs)                    # theme + global module refs
├── MainWindow.xaml(.cs)             # Chat UI, Agent entry, settings panel
├── YzyfBot.csproj                   # net48, CefSharp, x64
└── Core/
    ├── TcpServer.cs                 # :9527 token-authenticated sessions
    ├── HttpServer.cs                # :8080 Bearer-token routes
    ├── Protocol.cs                  # JSON wire format
    ├── CommandExecutor.cs           # cmd/powershell/python runner
    ├── FileManager.cs              # browse/upload/download/delete
    ├── SystemManager.cs            # info/processes/services
    ├── TaskScheduler.cs            # cron-style scheduler
    ├── RequestDispatcher.cs        # request routing
    └── Agent/
        ├── AgentLoop.cs            # decision loop, 10 tools, approval gate, auto-approve
        ├── AiGateway.cs            # OpenAI tool_calls + Ollama, dual channel
        ├── ScreenshotModule.cs     # BitBlt → base64 PNG
        ├── InputModule.cs          # SendInput + UI Automation
        ├── UnifiedMemory.cs        # JSON + SQLite merge
        ├── TaskRunner.cs           # persistent tasks, auto-retry
        ├── MemoryStore.cs          # SQLite null-safe fallback
        ├── ProactiveEngine.cs      # resource watch (CPU/mem/dirs)
        ├── CefSharpBrowser.cs      # Chromium automation (JS/DOM)
        ├── WebBrowser.cs           # HttpClient text scraping
        ├── Bots/  Plugins/  Workflow/  Approval/
Building

git clone <repo-url> && cd src/YzyfBot
dotnet build -c Release
# → bin/Release/net48/YzyfBot.exe
Requirements: .NET SDK 8.0+, Windows SDK. Output net48 targets Win7.

Roadmap
 Token auth (TCP + HTTP)
 Approval gate on run_command / write_file
 Native tool_calls protocol
 Screenshot → vision model
 CefSharp Chromium
 Mobile companion app
 Plugin marketplace + SDK
 Multi-user auth
 Voice I/O
简体中文
为什么
云端智能体平台（OpenAI Dots、Grok Bot、OpenBot）租给你的是别人机房里的虚拟机。YZYF Bot是自托管替代方案：单进程跑在你自己的机器上——一台旧Win7笔记本就行。

云端平台	YZYF Bot
部署	SaaS订阅	一个exe
硬件	对方机房	你的机器
数据	只在美国区域	留在你的硬盘
费用	$30–500/月	免费
网络	必须	可选
系统	看厂商	Windows 7+
快速开始

# 1. 解压运行
YzyfBot.exe

# 2. 首次启动：选语言（English / 中文）
# 3. 右上角 Settings 配置AI提供商
# 4. 开始对话
没有安装程序、不要管理员权限、不下载运行时。.NET Framework 4.8 Win10/11自带；Win7请点此。

安全
YZYF Bot 假定局域网不可信——所有攻击面在首次使用前封死：

层	机制
TCP :9527	连接先发送{"type":"auth","token":"<随机base64>"}——token启动时生成、不落盘
HTTP :8080	每个请求需要Authorization: Bearer <token>；缺失/错误 → 401
命令执行	破坏性操作（del、format、shutdown、reg delete等20+模式）挂审批卡片——30秒超时自动拒绝。同类操作显式批准3次后自动放行
写文件	每次write_file工具调用需审批
路径	..\、\\、穿越尝试在规范化前一律拒绝
Agent心脏：决策循环
YZYF Bot的AI不是陪聊——是行动。每条用户消息走AgentLoop.RunAsync：


用户消息
   │
   ▼
┌──────────────────────────────────────────────────┐
│ 1. 消息 + 工具schema发给模型                       │
│ 2. 模型回复：文本 或 tool_call JSON               │
│    ├─ 文本 → 返回给用户（完成）                   │
│    └─ tool_call → 审批门（敏感则拦）              │
│       → 执行 → 结果追加进消息                     │
│       → 回到第1步（最多10轮）                     │
└──────────────────────────────────────────────────┘
通过OpenAI原生tool_calls暴露10个工具（文本协议做兼容降级）：

工具	作用
list_files	列目录和文件
run_command	执行cmd/powershell/python——需审批
read_file	读文本文件
write_file	写文本文件——需审批
system_info	系统/CPU/内存/运行时间
list_processes	进程列表
take_screenshot	BitBlt → base64 PNG喂视觉模型
click_at	SendInput按坐标左键点击
type_text	SendInput键盘输入
click_button	UI Automation按名字找控件并点击
未配置AI时，关键词回退Agent仍可处理简单指令。

Computer-Use
视觉：Win32 BitBlt从桌面DC取 → base64 PNG以data:image/png;base64,…数据URI进入工具结果——模型决策前真正看到画面。PrintWindow(PW_RENDERFULLCONTENT)回退
输入：SendInput封装鼠标点击和键盘输入
GUI优先：System.Windows.Automation遍历控件树按名字点击；瞎点坐标是最后手段
浏览器：CefSharp Chromium（不是IE内核）。NavigateAsync / ExecuteJavaScriptAsync / ClickElementAsync(selector) / FillInputAsync(selector,value)。HttpClient文本抓取保留供模型只读使用
记忆与持久化
组件	角色
UnifiedMemory	合并memory.json+SQLite：偏好先读JSON、SQLite回退、回写JSON。笔记带时间戳
TaskRunner	长任务存%APPDATA%\YzyfBot\tasks.json。失败自动重试（默认最多3次）而不是只报错误
config.json	AI提供商、Key、模型、语言——每次保存设置即写入
文件	位置	内容
config.json	%APPDATA%\YzyfBot\	AI提供商+Key、语言
memory.json	%APPDATA%\YzyfBot\	偏好、笔记
tasks.json	%APPDATA%\YzyfBot\	持久任务+重试状态
yzyfbot.db	exe同目录	SQLite：对话、事件（优雅降级）
项目结构

src/YzyfBot/
├── App.xaml(.cs)                    # 主题 + 全局模块引用
├── MainWindow.xaml(.cs)             # Chat界面、Agent入口、设置面板
├── YzyfBot.csproj                   # net48、CefSharp、x64
└── Core/
    ├── TcpServer.cs                 # :9527 token认证会话
    ├── HttpServer.cs                # :8080 Bearer路由
    ├── Protocol.cs                 # JSON线格式
    ├── CommandExecutor.cs           # cmd/powershell/python
    ├── FileManager.cs              # 浏览/上传/下载/删除
    ├── SystemManager.cs            # 信息/进程/服务
    ├── TaskScheduler.cs            # 定时调度
    ├── RequestDispatcher.cs        # 请求分发
    └── Agent/
        ├── AgentLoop.cs            # 决策循环、10工具、审批门、自动放行
        ├── AiGateway.cs            # OpenAI tool_calls + Ollama
        ├── ScreenshotModule.cs     # BitBlt → base64 PNG
        ├── InputModule.cs          # SendInput + UI Automation
        ├── UnifiedMemory.cs        # JSON + SQLite合并
        ├── TaskRunner.cs           # 持久任务、自动重试
        ├── MemoryStore.cs          # SQLite null安全降级
        ├── ProactiveEngine.cs      # 资源监控（CPU/内存/目录）
        ├── CefSharpBrowser.cs      # Chromium自动化（JS/DOM）
        ├── WebBrowser.cs           # HttpClient文本抓取
        ├── Bots/  Plugins/  Workflow/  Approval/
从源码构建

git clone <repo-url> && cd src/YzyfBot
dotnet build -c Release
# → bin/Release/net48/YzyfBot.exe
要求：.NET SDK 8.0+、Windows SDK。输出net48保证Win7兼容。

路线图
 Token认证（TCP + HTTP）
 run_command / write_file 审批门
 原生tool_calls协议
 截图 → 视觉模型
 CefSharp Chromium
 移动伴侣应用
 插件市场 + SDK
 多用户认证
 语音输入输出
Made with C# · .NET Framework 4.8 · WPF · Win32 · CefSharp

C# · .NET Framework 4.8 · WPF · Win32 · CefSharp 构
