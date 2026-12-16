An always-on AI agent that lives on your Windows machine. One executable, no cloud, no accounts — talk to it in plain language and it acts: reads files, runs commands, clicks buttons, remembers you.

常驻AI智能体：一个exe跑在Windows上。不用云端、不用账号——用自然语言跟它说话，它就去干活：读文件、执行命令、点按钮、记住你。

.NET
 Windows
Status
[blocked]License

EN / 中文
English
Why YZYF Bot?
Cloud agent platforms (OpenAI Dots, Grok Bot, OpenBot) rent you a VM in someone else's datacenter. YZYF Bot is the self-hosted alternative: it runs as a single process on a machine you own — an old Win7 laptop in the corner of your room works fine.

Cloud platforms	YZYF Bot
Deployment	SaaS subscription	One .exe
Hardware	Their datacenter	Your machine
Data residency	US-only regions	Stays on your disk
Cost	$30–500/mo	Free
Internet	Required	Optional
OS	macOS/Linux根据厂商	Windows 7+
Quick Start

# 1. Unzip and run
YzyfBot.exe

# 2. First launch: pick language (English / 中文)
# 3. Click Settings (top-right) to configure your AI provider
# 4. Start chatting
That's the whole install. No installer, no admin rights, no runtime downloads. .NET Framework 4.8 ships with Windows 10/11; for Win7 grab it here.

Security Model
YZYF Bot assumes a hostile LAN, so the attack surface is closed before first use:

Layer	Mechanism
TCP :9527	Session must open with {"type":"auth","token":"<random 32-byte base64>"} — token generated at boot, never persisted
HTTP :8080	Every request requires Authorization: Bearer <token>; missing/invalid → 401
Command execution	Destructive operations (del, format, shutdown, reg delete, … 20+ patterns) block on an approval card — 30s timeout auto-rejects
Path arguments	..\, UNC (\\), and traversal attempts rejected before DirectoryInfo canonicalization
Nothing in the LAN can reach the shell without the token. The token lives in process memory only.

The Agent Heart: Decision Loop
YZYF Bot's AI doesn't chat — it acts. When configured with a provider (OpenAI-compatible cloud or local Ollama), each user message runs through AgentLoop.RunAsync:


user message
   │
   ▼
┌─────────────────────────────────────────────┐
│ 1. Send messages + tool schemas to model     │
│ 2. Model replies: text OR tool_calls JSON    │
│    ├─ text → return to user (done)          │
│    └─ tool_call → execute → append result    │
│       → back to step 1 (max 10 iterations)  │
└─────────────────────────────────────────────┘
Ten tools are exposed via JSON schema:

Tool	What it does
list_files	List directories and files
run_command	Execute cmd / powershell / python (approval-gated)
read_file	Read a text file
write_file	Write a text file
system_info	OS, CPU, memory, uptime
list_processes	Running processes
take_screenshot	BitBlt + PrintWindow fallback → PNG
click_at	SendInput left-click at coordinates
type_text	SendInput keyboard typing
click_button	UI Automation: find control by name, invoke
Without an AI provider configured, a keyword fallback agent still handles simple requests (list files in C:\, run dir, system info, remember …).

Computer-Use Layer
Screenshot: Win32 BitBlt from the desktop DC; on failure falls back to PrintWindow(PW_RENDERFULLCONTENT). Saved as PNG in %TEMP%.
Input: SendInput wrapper for mouse and keyboard.
GUI priority: System.Windows.Automation walks the control tree and clicks controls by name — no blind coordinate clicking unless the model has no better option.
Memory & Persistence
Two legacy stores (memory.json + SQLite) are merged into one:

Component	Role
UnifiedMemory	Reads preferences from JSON first, falls back to SQLite, writes back to JSON. Notes get timestamps.
TaskRunner	Long-running tasks persisted to %AppData%\YzyfBot\tasks.json. On failure, automatically retries up to MaxRetries (default 3) instead of just reporting an error.
config.json	AI provider, API key, model, endpoint, language — written on every Settings save, survives restarts.
File	Location	Contents
config.json	%APPDATA%\YzyfBot\	AI provider + key, language
memory.json	%APPDATA%\YzyfBot\	Preferences, notes
tasks.json	%APPDATA%\YzyfBot\	Persistent tasks with retry state
yzyfbot.db	exe directory	SQLite: conversations, events (graceful fallback if native lib fails)
Project Layout

src/YzyfBot/
├── App.xaml(.cs)                  # theme + global module refs
├── MainWindow.xaml(.cs)           # Chat UI, Agent entry, settings panel
├── YzyfBot.csproj                 # net48, single-project build
└── Core/
    ├── TcpServer.cs               # :9527, token-authenticated sessions
    ├── Agent/
    │   ├── HttpServer.cs          # :8080, Bearer-token routes + webhooks
    │   ├── AgentLoop.cs           # decision loop, 10-tool schema
    │   ├── AiGateway.cs           # OpenAI-compatible cloud + Ollama
    │   ├── ScreenshotModule.cs    # BitBlt / PrintWindow
    │   ├── InputModule.cs         # SendInput + UI Automation
    │   ├── UnifiedMemory.cs       # JSON+SQLite merge
    │   ├── TaskRunner.cs          # persistent tasks, auto-retry
    │   ├── MemoryStore.cs         # SQLite with null-safe fallback
    │   ├── ProactiveEngine.cs     # resource watch (CPU/mem/dirs)
    │   ├── Bots/  Browser/  Plugins/  Workflow/  Approval/
    ├── CommandExecutor.cs         # cmd/powershell/python runner
    ├── FileManager.cs             # browse/upload/download/delete
    ├── SystemManager.cs           # info/processes/services
    ├── TaskScheduler.cs           # cron-style scheduler
    └── RequestDispatcher.cs       # request routing
Building From Source

git clone <repo-url> && cd src/YzyfBot
dotnet build -c Release
# → bin/Release/net48/YzyfBot.exe
Requirements: .NET SDK 8.0+, Windows SDK. Output targets net48 for Win7 compatibility.

Roadmap
 CefSharp Chromium (replace IE-engine WebBrowser)
 Mobile companion app
 Plugin marketplace + SDK
 Multi-user auth
 Voice input/output
简体中文
为什么用 YZYF Bot？
云端智能体平台（OpenAI Dots、Grok Bot、OpenBot）租给你的是别人机房里的虚拟机。YZYF Bot 是自托管替代方案：以单进程跑在你自己的机器上——角落里那台旧Win7笔记本就行。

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
整个安装就这些。没有安装程序、不要管理员权限、不下载运行时。.NET Framework 4.8 Win10/11自带；Win7请点此。

安全模型
YZYF Bot 假定局域网不可信，所有攻击面在首次使用前封死：

层	机制
TCP :9527	连接必须先发送{"type":"auth","token":"<32字节随机base64>"}——token启动时生成、不落盘
HTTP :8080	每个请求需要Authorization: Bearer <token>；缺失/错误 → 401
命令执行	破坏性操作（del、format、shutdown、reg delete等20+模式）挂起审批卡片——30秒超时自动拒绝
路径参数	..\、UNC（\\）、穿越尝试在DirectoryInfo规范化前一律拒绝
局域网内拿不到token就摸不到shell。token只存在进程内存里。

Agent心脏：决策循环
YZYF Bot的AI不是陪聊——是行动。配置好提供商（OpenAI兼容云端或本地Ollama）后，每条用户消息走AgentLoop.RunAsync：


用户消息
   │
   ▼
┌─────────────────────────────────────────────┐
│ 1. 消息 + 工具schema发给模型                  │
│ 2. 模型回复：文本 或 tool_calls JSON         │
│    ├─ 文本 → 返回给用户（完成）             │
│    └─ tool_call → 执行 → 追加结果           │
│       → 回到第1步（最多10轮）                │
└─────────────────────────────────────────────┘
通过JSON schema暴露10个工具：

工具	作用
list_files	列目录和文件
run_command	执行cmd/powershell/python（需审批）
read_file	读文本文件
write_file	写文本文件
system_info	系统/CPU/内存/运行时间
list_processes	进程列表
take_screenshot	BitBlt + PrintWindow回退 → PNG
click_at	SendInput按坐标左键点击
type_text	SendInput键盘输入
click_button	UI Automation按名字找控件并点击
未配置AI时，关键词回退Agent仍可处理简单指令（list files in C:\、run dir、system info、remember…）。

Computer-Use层
截图：Win32 BitBlt从桌面DC取，失败回退PrintWindow(PW_RENDERFULLCONTENT)，存PNG到%TEMP%
输入：SendInput封装鼠标键盘
GUI优先：System.Windows.Automation遍历控件树按名字点击——模型没有更好选择时才退回坐标点击
记忆与持久化
两套旧存储（memory.json + SQLite）合并为一：

组件	角色
UnifiedMemory	偏好先读JSON，miss回退SQLite，再回写JSON；笔记带时间戳
TaskRunner	长任务存%AppData%\YzyfBot\tasks.json，失败自动重试（默认最多3次）而不是只报错误
config.json	AI提供商、Key、模型、语言——每次保存设置即写入，重启不丢
文件	位置	内容
config.json	%APPDATA%\YzyfBot\	AI提供商+Key、语言
memory.json	%APPDATA%\YzyfBot\	偏好、笔记
tasks.json	%APPDATA%\YzyfBot\	持久任务+重试状态
yzyfbot.db	exe同目录	SQLite：对话、事件（原生库加载失败时优雅降级）
项目结构

src/YzyfBot/
├── App.xaml(.cs)                  # 主题 + 全局模块引用
├── MainWindow.xaml(.cs)           # Chat界面、Agent入口、设置面板
├── YzyfBot.csproj                 # net48 单项目构建
└── Core/
    ├── TcpServer.cs               # :9527 token认证会话
    ├── Agent/
    │   ├── HttpServer.cs          # :8080 Bearer路由 + webhook
    │   ├── AgentLoop.cs           # 决策循环、10工具schema
    │   ├── AiGateway.cs           # 云端OpenAI兼容 + Ollama
    │   ├── ScreenshotModule.cs    # BitBlt / PrintWindow
    │   ├── InputModule.cs         # SendInput + UI Automation
    │   ├── UnifiedMemory.cs       # JSON+SQLite合并
    │   ├── TaskRunner.cs          # 持久任务、自动重试
    │   ├── MemoryStore.cs         # SQLite null安全降级
    │   ├── ProactiveEngine.cs     # 资源监控（CPU/内存/目录）
    │   ├── Bots/  Browser/  Plugins/  Workflow/  Approval/
    ├── CommandExecutor.cs         # cmd/powershell/python
    ├── FileManager.cs            # 浏览/上传/下载/删除
    ├── SystemManager.cs          # 信息/进程/服务
    ├── TaskScheduler.cs          # 定时任务调度
    └── RequestDispatcher.cs       # 请求分发
从源码构建

git clone <repo-url> && cd src/YzyfBot
dotnet build -c Release
# → bin/Release/net48/YzyfBot.exe
要求：.NET SDK 8.0+、Windows SDK。输出目标net48保证Win7兼容。

路线图
 CefSharp Chromium（替代IE内核WebBrowser）
 移动伴侣应用
 插件市场 + SDK
 多用户认证
 语音输入输出
Made with C# · .NET Framework 4.8 · WPF · Win32

C# · .NET Framework 4.8 · WPF · Win32 构建
