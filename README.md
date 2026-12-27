# YZYF Bot

> **A self-hosted, always-on AI agent for Windows.** One executable on a machine you own — talk to it in plain language and it acts: reads files, runs commands, sees your screen, searches the web, writes and executes code, takes over software. No cloud subscription, no accounts, no data leaves your disk.

> **自托管的 Windows 常驻 AI 智能体。跑在你自己机器上的一个 exe——用自然语言跟它说话，它就去干活：读写文件、执行命令、看屏幕、联网查资料、写代码并执行、接管软件。不租机房、不交订阅费，数据不出门。**

[![.NET](https://img.shields.io/badge/.NET-Framework%204.8-blue)](https://dotnet.microsoft.com/)
[![Windows](https://img.shields.io/badge/Windows-Win7%2B-lightgrey)](https://www.microsoft.com/windows)
[![Embedded Browser](https://img.shields.io/badge/Browser-Chromium%20109%20%28CefSharp%29-orange)](https://cefsharp.github.io/)
[![License](https://img.shields.io/badge/license-MIT-yellow)](./LICENSE)

---

## English

### Why

| | Cloud agent platforms | **YZYF Bot** |
|---|---|---|
| Deployment | SaaS subscription | **One .exe** |
| Hardware | Their datacenter | **Your machine** |
| Data residency | Their regions | **Stays on your disk** |
| Cost | $30–500/mo | **Free** |
| Network | Required | **Optional — runs fully offline** |
| OS | Their VM | **Windows 7+** |

Cloud platforms rent you a VM in someone else's datacenter. YZYF Bot is the self-hosted alternative: one process on a machine you own — a spare Win7 laptop works.

### Quick Start

```bash
# 1. Unzip and run
YzyfBot.exe

# 2. First launch: pick language (English / 中文)
# 3. Settings (top-right): optionally configure an OpenAI-compatible endpoint
# 4. Start chatting — works with or without AI configured
```

No installer, no admin rights, no runtime downloads. `.NET Framework 4.8` ships with Win10/11; for Win7 [grab it here](https://dotnet.microsoft.com/download/dotnet-framework/net48).

### Core Features

**🧠 Decision loop with a visible thinking chain**

Every message runs through `AgentLoop.RunAsync`:

```
user message
   │
   ▼
┌──────────────────────────────────────────────────────────────┐
│ background reasoning   💭 bubbles streamed live into chat     │
│ model replies:  text  OR  tool_call  ├─ text → answer (done) │
│                          └─ tool_call → approval gate (if     │
│                              sensitive) → execute → result     │
│                              appended → loop (max 10, with    │
│                              repeat-call protection)            │
└──────────────────────────────────────────────────────────────┘
```

You watch the agent **work**: thinking rounds, tool calls and results appear as trace bubbles (💭 / 🔧 / ↳) in real time.

**💾 Persistent sessions**

- All conversations persist to SQLite — closing and reopening **restores your last chat** (messages, replies and tool traces included)
- **New Chat** starts a fresh session; **History** lists every past conversation — click to switch back, nothing is ever lost
- First user message auto-becomes the conversation title; approval counters and preferences survive restarts

**🤖 Embedded local agent (no AI required)**

No endpoint configured? A rule-based planner still works: pure regex NLU, zero ML dependencies, cheap on low-spec PCs and Win7.

- Compound instructions: *"list C:\ then find the biggest file"* → decompose → execute both steps
- *"run ipconfig then open notepad"* → multi-step execution with Chinese app-name mapping
- Unknown wording but **"how-to"-shaped tasks** (write a script / batch rename / organize files…) trigger an **automatic online research loop**: translate the need into a technical query → search → read pages → extract code (fenced or `<pre>` blocks with shape validation) → write a real script → execute → **if it errors, re-search with the error and patch the script** (up to 2 correction rounds)
- Complex tasks (programming / research) switch to a deep-reasoning strategy: **decompose → research online → write code to file → execute & verify → iterate**

**🛠 17 tools**

| Tool | What it does |
|------|-------------|
| `list_files` / `read_file` / `write_file` | Browse, read, write files — write is approval-gated |
| `run_command` | cmd / powershell / python — **approval-gated** |
| `system_info` / `list_processes` | OS, CPU, memory, uptime / process inventory |
| `take_screenshot` | BitBlt capture → downscaled JPEG for vision models |
| `click_at` / `type_text` / `right_click` / `mouse_move` | SendInput mouse & keyboard control |
| `click_button` | UI Automation: find control **by name**, invoke |
| `open_app` | Launch a program by name (notepad, calc, …) |
| `search_web` | Bing search — auto research when unsure |
| `browse_web` | Open a page, read its text |
| `focus_window` / `list_windows` | Foreground any window / enumerate windows to locate software |
| `open_browser` | Embedded Chromium 109 window (Win7-compatible) |

**🛡 Security**

| Layer | Mechanism |
|-------|-----------|
| TCP `:9527` | First message must be `{"type":"auth","token":"<random base64>"}` — generated at boot, never persisted |
| HTTP `:8080` | Every request needs `Authorization: Bearer <token>`; missing/invalid → `401` |
| Destructive ops | `del`, `format`, `shutdown`, … 20+ patterns **block on an approval card** — 30 s timeout auto-rejects; same op auto-approves after 3 prior approvals (counter persisted) |
| Paths | `..\`, UNC and traversal attempts rejected before canonicalization |
| Data | Everything stays on your disk — SQLite + config files; API key lives only in `%APPDATA%` |

### Project Layout

```
src/YzyfBot/
├── App.xaml(.cs)                 # theme + global module refs
├── MainWindow.xaml(.cs)          # chat UI, New Chat / History, trace bubbles, settings
├── YzyfBot.csproj                # net48, CefSharp 109, WPF, x64
├── Core/
│   ├── TcpServer.cs              # :9527 token-authenticated sessions
│   ├── HttpServer.cs             # :8080 Bearer routes + built-in web admin UI
│   ├── Protocol.cs / CommandExecutor.cs / FileManager.cs / SystemManager.cs
│   ├── SessionStore.cs           # conversations + messages (SQLite)
│   ├── TaskScheduler.cs          # cron-style scheduling
│   └── Agent/
│       ├── AgentLoop.cs          # decision loop, 17 tools, event stream, approval gate
│       ├── AiGateway.cs          # OpenAI tool_calls + TLS 1.2+ + proxy fallback + JSON diagnostics
│       ├── LocalPlanner.cs       # embedded agent: decompose + online research loop
│       ├── ScreenshotModule.cs / InputModule.cs   # capture + window takeover
│       ├── MemoryStore.cs / UnifiedMemory.cs      # SQLite + JSON merge
│       └── Bots/ Plugins/ Workflow/ Approval/
```

### Building

```bash
git clone <repo-url> && cd src/YzyfBot
dotnet build -c Release
# → bin/Release/net48/YzyfBot.exe
```

Requirements: .NET SDK 8.0+, Windows SDK. Output targets `net48` for Win7 compatibility; CefSharp pinned to Chromium 109 — the last version supporting Windows 7.

### Roadmap

- [x] Token auth (TCP + HTTP)
- [x] Approval gate with persisted auto-approve
- [x] Native tool_calls protocol (fixed: TLS negotiation, endpoint normalization, arguments decoding)
- [x] Screenshot → vision with downscaled JPEG + context pruning
- [x] Persistent conversations + New Chat / History
- [x] Visible thinking-chain trace bubbles
- [x] Embedded local agent with online research loop and self-correction
- [x] GUI takeover: window focus, right-click, mouse move
- [x] Win7 support with Chromium 109 embedded browser
- [ ] Local model support (Ollama on-prem)
- [ ] Plugin marketplace + SDK
- [ ] Voice I/O

---

## 简体中文

### 为什么

| | 云端智能体平台 | **YZYF Bot** |
|---|---|---|
| 部署 | SaaS 订阅 | **一个 exe** |
| 硬件 | 对方机房 | **你自己的机器** |
| 数据 | 只在其机房区域 | **留在你的硬盘** |
| 费用 | $30–500/月 | **免费** |
| 网络 | 必须 | **可选——完全离线可用** |
| 系统 | 对方的虚拟机 | **Windows 7+** |

云端平台租给你的是别人机房里的虚拟机。YZYF Bot 是自托管方案：单进程跑在你自己的机器上——一台旧 Win7 笔记本就行。

### 快速开始

```bash
# 1. 解压运行
YzyfBot.exe

# 2. 首次启动：选语言（English / 中文）
# 3. 右上角 Settings：可选填 OpenAI 兼容端点
# 4. 开始对话——不配 AI 也能用
```

没有安装程序、不要管理员权限、不下载运行时。.NET Framework 4.8 Win10/11 自带；Win7 请[点此安装](https://dotnet.microsoft.com/download/dotnet-framework/net48)。

### 核心功能

**🧠 决策循环 + 思维链可见**

每条消息走 `AgentLoop.RunAsync`：

```
用户消息
   │
   ▼
┌──────────────────────────────────────────────────────────────┐
│ 后台推理   💭 思考气泡实时流进聊天区                          │
│ 模型回复：文本 或 tool_call ├─ 文本 → 回复用户（完成）        │
│                      └─ tool_call → 审批门（敏感则拦）→ 执行  │
│                          → 结果回喂 → 循环（最多 10 轮，      │
│                          含重复调用保护）                      │
└──────────────────────────────────────────────────────────────┘
```

你看着它**干活**：每轮思考、每次工具调用、每个结果都以追踪气泡（💭 / 🔧 / ↳）实时出现在聊天区。

**💾 对话持久化**

- 全部对话存 SQLite——关闭重开**自动恢复上次的对话**（消息、回复、工具链路都在）
- **New Chat** 开新对话；**History** 列出所有旧对话，点击即切回，旧对话永不丢失
- 首条用户消息自动成为对话标题；审批计数与偏好跨重启保留

**🤖 embedded 智能体（不配 AI 也能干活）**

规则式规划器，纯正则 NLU、零 ML 依赖，低配机和 Win7 上轻量运行：

- 复合指令：“列出 C:\ 然后找出最大的文件” → 拆解 → 两步执行
- “执行 ipconfig 然后打开记事本” → 多步执行（中文程序名自动映射）
- 规则未命中但**“怎么做”类任务**（写脚本/批量重命名/整理归档…）→ **自动联网学习闭环**：需求翻译成技术查询 → 搜索 → 读页面 → 提取代码（围栏或 `<pre>` 块，形状校验）→ 写入真脚本 → 执行 → **报错就带着错误重新搜索修补**（最多 2 轮纠错）
- 复杂任务（编程/研究）自动启用深推理策略：**分解 → 联网查证 → 写码到文件 → 执行验证 → 迭代**

**🛠 17 个工具**

| 工具 | 作用 |
|------|------|
| `list_files` / `read_file` / `write_file` | 浏览、读、写文件——写需审批 |
| `run_command` | cmd / powershell / python——**需审批** |
| `system_info` / `list_processes` | 系统/CPU/内存/运行时间、进程列表 |
| `take_screenshot` | BitBlt 截图 → 缩放 JPEG 喂视觉模型 |
| `click_at` / `type_text` / `right_click` / `mouse_move` | SendInput 鼠标键盘控制 |
| `click_button` | UI Automation **按名字**找控件并点击 |
| `open_app` | 按名字启动程序（记事本、计算器…） |
| `search_web` | Bing 搜索——拿不准时自动查证 |
| `browse_web` | 打开页面读正文 |
| `focus_window` / `list_windows` | 聚焦任意窗口 / 枚举窗口定位软件 |
| `open_browser` | 内嵌 Chromium 109 浏览器窗口（Win7 兼容） |

**🛡 安全**

| 层 | 机制 |
|----|------|
| TCP `:9527` | 连接必须先发 `{"type":"auth","token":"<随机base64>"}`——启动时生成、不落盘 |
| HTTP `:8080` | 每个请求需 `Authorization: Bearer <token>`；缺失/错误 → `401` |
| 破坏性操作 | `del`、`format`、`shutdown` 等 20+ 模式**挂审批卡片**——30 秒超时自动拒绝；同类操作显式批准 3 次后自动放行（计数持久化） |
| 路径 | `..\`、`\\`、穿越尝试在规范化前一概拒绝 |
| 数据 | 全部留在你硬盘——SQLite + 配置文件；API Key 仅存于 `%APPDATA%` |

### 项目结构

```
src/YzyfBot/
├── App.xaml(.cs)                 # 主题 + 全局模块引用
├── MainWindow.xaml(.cs)          # 聊天 UI、New Chat / History、追踪气泡、设置
├── YzyfBot.csproj                # net48、CefSharp 109、WPF、x64
├── Core/
│   ├── TcpServer.cs              # :9527 token 认证会话
│   ├── HttpServer.cs             # :8080 Bearer 路由 + 内嵌 Web 管理界面
│   ├── Protocol.cs / CommandExecutor.cs / FileManager.cs / SystemManager.cs
│   ├── SessionStore.cs           # 对话 + 消息（SQLite）
│   ├── TaskScheduler.cs          # 定时调度
│   └── Agent/
│       ├── AgentLoop.cs          # 决策循环、17 工具、事件流、审批门
│       ├── AiGateway.cs          # OpenAI tool_calls + TLS 1.2+ + 代理回退 + 诊断
│       ├── LocalPlanner.cs       # 本地智能体：拆解 + 联网学习闭环
│       ├── ScreenshotModule.cs / InputModule.cs   # 截图 + 窗口接管
│       ├── MemoryStore.cs / UnifiedMemory.cs      # SQLite + JSON 合并
│       └── Bots/  Plugins/  Workflow/  Approval/
```

### 从源码构建

```bash
git clone <repo-url> && cd src/YzyfBot
dotnet build -c Release
# → bin/Release/net48/YzyfBot.exe
```

要求：.NET SDK 8.0+、Windows SDK。输出 `net48` 保 Win7 兼容；CefSharp 固定 Chromium 109——最后一个支持 Windows 7 的版本。

### 路线图

- [x] Token 认证（TCP + HTTP）
- [x] 审批门 + 自动放行计数持久化
- [x] 原生 tool_calls 协议（已修：TLS 协商、Endpoint 补全、arguments 反序列化）
- [x] 截图 → 视觉模型（缩放 JPEG + 上下文裁剪）
- [x] 对话持久化 + New Chat / History
- [x] 思维链实时展示
- [x] 本地智能体联网学习闭环 + 自纠错
- [x] GUI 接管：窗口聚焦、右键、鼠标移动
- [x] Win7 支持（Chromium 109 内嵌浏览器）
- [ ] 本地模型支持（Ollama 本地部署）
- [ ] 插件市场 + SDK
- [ ] 语音输入输出

---

<div align="center">

**Made with C# · .NET Framework 4.8 · WPF · Win32 · Chromium 109 · Zero cloud dependency**

**C# · .NET Framework 4.8 · WPF · Win32 · Chromium 109 · 零云端依赖**

</div>
