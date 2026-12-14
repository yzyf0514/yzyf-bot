YZYF Bot
An always-on AI agent platform. Deploy a single executable on a Windows machine, and your AI assistant runs 24/7 — reading files, executing commands, browsing the web, remembering your preferences, and connecting to external channels.

常驻AI智能体平台。一台Windows设备上部署一个exe，AI助手即可持续运行——读写文件、执行命令、浏览网页、记住你的偏好、连接外部渠道。

.NET
 Windows
 [Build
]License
[blocked]

English / 简体中文
EN — scroll down for 中文

English
What Is YZYF Bot?
YZYF Bot is a lightweight, always-on AI agent that runs as a single Windows executable. Think of it as a personal co-worker living on your machine: you talk to it in plain language, and it acts — whether that means listing files, running scripts, browsing websites, reading your email, or remembering how you like your workspace set up.

Inspired by platforms like OpenBot and Grok Bot, YZYF Bot strips away the cloud infrastructure and ships everything as one process: a server that never stops, plus a chat interface that never talks back.

Quick Start
Requirements: Windows 7 or later, .NET Framework 4.8 (installed automatically with Win10/11; downloadable for Win7).


# 1. Unzip
YzyfBot-Single-v1.0.0.zip

# 2. Run
YzyfBot.exe
That's it. On first launch you'll pick your language (English or 中文), then you're in Chat.

Core Features
Feature	Description
Natural Language Agent	Type "list files in C:\Users" and the bot understands and executes. No scripting required.
Dual AI Providers	Cloud API (OpenAI-compatible) or Local Ollama. Configure once, save forever.
Embedded TCP Server	Runs on port 9527. Other devices connect to this machine over LAN.
Embedded HTTP Server	Runs on port 8080. Receives webhooks from Slack, Discord, Telegram.
Persistent Memory	User preferences saved to %AppData%\YzyfBot\ — survives restarts.
Conversation History	Last 10 messages sent to AI model for context-aware responses.
Multi-Channel	Configure Slack/Discord/Telegram webhooks to route messages through the bot.
Windows 7 Compatible	Pure .NET Framework 4.8. No runtime downloads, no admin rights needed.
Dark Theme UI	Inspired by OpenBot's design language — clean, modern, readable.
How It Works

┌─────────────────────────────────────────────────┐
│              YZYF Bot (one exe)                  │
│                                                   │
│  ┌─────────────┐   ┌─────────────┐               │
│  │   Chat UI  │   │  TCP :9527  │ ← clients    │
│  │  (WPF)     │   │  HTTP :8080 │ ← webhooks   │
│  └─────┬─────┘   └──────┬──────┘               │
│        │                │                       │
│        └───────┬────────┘                       │
│                ▼                               │
│   ┌──────────────────────┐                     │
│   │   AI Agent Core     │                     │
│   │  ┌────────────────┐  │                     │
│   │  │ Understanding  │  │ → OpenAI / Ollama │
│   │  │ (NL → action) │  │                     │
│   │  └────────────────┘  │                     │
│   │  ┌────────────────┐  │                     │
│   │  │ Execution      │  │ → files / cmd / web│
│   │  └────────────────┘  │                     │
│   │  ┌────────────────┐  │                     │
│   │  │ Memory         │  │ → config.json       │
│   │  └────────────────┘  │                     │
│   └──────────────────────┘                     │
└─────────────────────────────────────────────────┘
AI Provider Setup
Click Settings in the top-right corner
Select provider: OpenAI / Cloud or Local Ollama
Enter your API Key (cloud) or leave blank (Ollama)
Adjust model name and endpoint if needed
Click Save — configuration is written to disk immediately
Once configured, the bot understands complex natural language requests:


You:  What files are in D:\Projects and how big are they?
Bot: Found 15 files in D:\Projects:
     config.json (240 B), index.html (4.2 KB), ...
You:  Remember I prefer dark mode and clean code style.
Bot: Remembered: dark mode, clean code style.
Agent Capabilities (no AI needed)
Without an AI provider configured, YZYF Bot still acts on simple keywords:

What You Say	What It Does
list files in C:\Users	Lists directory contents
run dir C:\	Executes a CMD command
system info	Shows OS, CPU, memory
remember I like dark mode	Saves preference to memory.json
With an AI provider, it understands far more — paraphrase, context, multi-step tasks.

Project Structure

YzyfBot/
├── YzyfBot.csproj          # Single-project build (net48)
├── App.xaml(.cs)           # Theme + global static references
├── MainWindow.xaml(.cs)    # Chat UI + Agent logic
├── Core/
│   ├── TcpServer.cs        # Embedded TCP server (:9527)
│   ├── HttpServer.cs       # Embedded HTTP server (:8080)
│   ├── Protocol.cs         # JSON message format
│   ├── CommandExecutor.cs  # Runs cmd/powershell/python
│   ├── FileManager.cs      # Read/write/delete files
│   ├── SystemManager.cs    # OS info, processes, services
│   ├── TaskScheduler.cs    # Scheduled background tasks
│   ├── RequestDispatcher.cs# Routes requests to modules
│   └── Agent/
│       ├── MemoryStore.cs      # SQLite (graceful fallback)
│       ├── AiGateway.cs        # OpenAI + Ollama
│       ├── ProactiveEngine.cs  # Resource monitoring
│       ├── HttpServer.cs       # Webhook receiver
│       ├── Bots/               # Multi-agent team
│       ├── Browser/            # Web scraping
│       ├── Plugins/            # Email/Calendar/GitHub
│       ├── Workflow/           # Reusable task templates
│       └── Approval/           # Sensitive-operation gate
└── bin/Release/net48/       # Output: YzyfBot.exe + DLLs
Configuration Files
File	Location	Contents
config.json	%AppData%\YzyfBot\	AI provider, API key, model, language
memory.json	%AppData%\YzyfBot\	User preferences
yzyfbot.db	memory/ (exe dir)	Task history, conversations, events
Delete config.json to re-run first-run language selection.

Building From Source

git clone <repo>
cd yzyf-bot/src/YzyfBot
dotnet build -c Release
# Output: bin/Release/net48/YzyfBot.exe
Requirements: .NET SDK 8.0+, Windows SDK.

Limitations & Roadmap
No mobile client yet (WPF desktop only)
Browser automation uses system WebBrowser (IE engine)
Single-user scope (no multi-user auth)
Next: CefSharp Chromium integration, mobile companion, plugin marketplace
License
MIT — see LICENSE [blocked].

简体中文
YZYF Bot 是什么？
YZYF Bot 是一个轻量级的常驻AI智能体，以单个Windows可执行文件运行。它相当于住在你机器上的私人同事：你用自然语言跟它交流，它就行动——无论是列出文件、运行脚本、浏览网页、读取邮件，还是记住你的工作区偏好。

受OpenBot和Grok Bot等平台启发，YZYF Bot去掉了云基础设施，把所有功能打包进一个进程：一个永不停机的服务器，加一个永不还嘴的聊天界面。

快速开始
要求： Windows 7及以上，.NET Framework 4.8（Win10/11自带，Win7可下载）


# 1. 解压
YzyfBot-Single-v1.0.0.zip

# 2. 运行
YzyfBot.exe
搞定。首次启动会让你选语言（English 或 中文），然后进入Chat界面。

核心功能
功能	说明
自然语言Agent	输入"列出C:\Users下的文件"，Bot理解并执行，无需脚本
双AI提供商	云端API（OpenAI兼容）或本地Ollama，配置一次永久保存
内嵌TCP服务器	端口9527，其他设备通过局域网连接本机
内嵌HTTP服务器	端口8080，接收Slack/Discord/Telegram webhook
永久记忆	用户偏好保存在%AppData%\YzyfBot\，重启不丢
对话历史	最近10条消息发送给AI模型，实现上下文感知
多渠道接入	配置Slack/Discord/Telegram webhook，消息经Bot路由
Win7兼容	纯.NET Framework 4.8，无需额外运行时，无需管理员权限
深色主题	参考OpenBot设计语言——干净、现代、易读
工作原理

┌─────────────────────────────────────────────────┐
│              YZYF Bot（一个exe）                   │
│                                                   │
│  ┌─────────────┐   ┌─────────────┐               │
│  │   Chat UI  │   │  TCP :9527  │ ← 客户端       │
│  │  (WPF)     │   │  HTTP :8080 │ ← webhook     │
│  └─────┬─────┘   └──────┬──────┘               │
│        │                │                       │
│        └───────┬────────┘                       │
│                ▼                               │
│   ┌──────────────────────┐                     │
│   │   AI Agent 核心      │                     │
│   │  ┌────────────────┐  │                     │
│   │  │ 理解层         │  │ → OpenAI / Ollama  │
│   │  │ (自然语言→行动)│  │                     │
│   │  └────────────────┘  │                     │
│   │  ┌────────────────┐  │                     │
│   │  │ 执行层         │  │ → 文件/命令/网页    │
│   │  └────────────────┘  │                     │
│   │  ┌────────────────┐  │                     │
│   │  │ 记忆层         │  │ → config.json      │
│   │  └────────────────┘  │                     │
│   └──────────────────────┘                     │
└─────────────────────────────────────────────────┘
AI提供商配置
点击右上角 Settings
选择提供商：OpenAI / Cloud 或 Local Ollama
输入API Key（云端）或留空（Ollama）
按需调整模型名和端点
点击 Save —— 配置立即写入磁盘
配置完成后，Bot能理解复杂的自然语言请求：


你：D:\Projects里有哪些文件？多大？
Bot：D:\Projects里找到15个文件：
     config.json (240 B), index.html (4.2 KB), ...
你：记住我喜欢深色模式和简洁的代码风格。
Bot：已记住：深色模式、简洁代码风格。
Agent能力（无需AI配置）
未配置AI提供商时，YZYF Bot仍可通过关键词执行：

你说	它做
list files in C:\Users	列出目录内容
run dir C:\	执行CMD命令
system info	显示系统信息
remember I like dark mode	保存偏好到memory.json
配置AI提供商后，可理解更多——转述、上下文、多步任务。

项目结构

YzyfBot/
├── YzyfBot.csproj          # 单项目构建（net48）
├── App.xaml(.cs)           # 主题 + 全局静态引用
├── MainWindow.xaml(.cs)    # Chat UI + Agent逻辑
├── Core/
│   ├── TcpServer.cs        # 内嵌TCP服务器（:9527）
│   ├── HttpServer.cs       # 内嵌HTTP服务器（:8080）
│   ├── Protocol.cs         # JSON消息格式
│   ├── CommandExecutor.cs  # 运行cmd/powershell/python
│   ├── FileManager.cs      # 读写删除文件
│   ├── SystemManager.cs    # 系统信息、进程、服务
│   ├── TaskScheduler.cs    # 定时后台任务
│   ├── RequestDispatcher.cs# 请求路由分发
│   └── Agent/
│       ├── MemoryStore.cs      # SQLite（优雅降级）
│       ├── AiGateway.cs        # OpenAI + Ollama
│       ├── ProactiveEngine.cs  # 资源监控
│       ├── HttpServer.cs       # Webhook接收
│       ├── Bots/               # 多Agent团队
│       ├── Browser/            # 网页抓取
│       ├── Plugins/            # 邮件/日历/GitHub
│       ├── Workflow/           # 可复用任务模板
│       └── Approval/           # 敏感操作审批
└── bin/Release/net48/       # 输出：YzyfBot.exe + DLLs
配置文件
文件	位置	内容
config.json	%AppData%\YzyfBot\	AI提供商、API Key、模型、语言
memory.json	%AppData%\YzyfBot\	用户偏好
yzyfbot.db	memory/（exe同目录）	任务历史、对话、事件
删除config.json可重新触发首次语言选择。

从源码构建

git clone <repo>
cd yzyf-bot/src/YzyfBot
dotnet build -c Release
# 输出：bin/Release/net48/YzyfBot.exe
要求：.NET SDK 8.0+，Windows SDK。

局限与路线图
暂无移动端客户端（仅WPF桌面）
浏览器自动化使用系统WebBrowser（IE内核）
单用户范围（无多用户认证）
下一步：CefSharp Chromium集成、移动端伴侣、插件市场
许可证
MIT —— 见 LICENSE [blocked]。

Made with C# · .NET Framework 4.8 · WPF

用C#编写 · .NET Framework 4.8 · WPF

12月13日
