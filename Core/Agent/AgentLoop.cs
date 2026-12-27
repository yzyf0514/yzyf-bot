using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent
{
    /// <summary>
    /// Agent loop: AI decides which tool to call -> execute -> feed result -> replan.
    /// Replaces one-shot Q&A with a decision-making cycle.
    /// </summary>
    public class AgentLoop : IDisposable
    {
        private readonly AiGateway _ai;
        private readonly CommandExecutor _exec;
        private readonly FileManager _files;
        private readonly SystemManager _sys;
        private readonly ScreenshotModule _screenshot = new();
        private readonly List<string> _toolSchemas = new();

        // Tools exposed to the AI model
        // OpenAI 标准包装格式 {"type":"function","function":{...}}——部分服务（teleai 等）
        // 严格校验并拒绝平铺格式，因此统一用标准格式（模型侧解析无差别）
        private const string ToolsJson = @"[
  { ""type"": ""function"", ""function"": { ""name"": ""list_files"", ""description"": ""List files and directories in a path"", ""parameters"": { ""type"": ""object"", ""properties"": { ""path"": { ""type"": ""string"", ""description"": ""Directory path, e.g. C:\\Users"" } }, ""required"": [""path""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""run_command"", ""description"": ""Execute a shell command"", ""parameters"": { ""type"": ""object"", ""properties"": { ""command"": { ""type"": ""string"", ""description"": ""Command to run, e.g. dir C:\\Users"" }, ""language"": { ""type"": ""string"", ""description"": ""cmd|powershell|python"" } }, ""required"": [""command""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""read_file"", ""description"": ""Read a text file"", ""parameters"": { ""type"": ""object"", ""properties"": { ""path"": { ""type"": ""string"", ""description"": ""File path"" } }, ""required"": [""path""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""write_file"", ""description"": ""Write text to a file"", ""parameters"": { ""type"": ""object"", ""properties"": { ""path"": { ""type"": ""string"", ""description"": ""File path"" }, ""content"": { ""type"": ""string"", ""description"": ""Content to write"" } }, ""required"": [""path"", ""content""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""system_info"", ""description"": ""Get system info (OS, CPU, memory)"", ""parameters"": { ""type"": ""object"", ""properties"": {} } } },
  { ""type"": ""function"", ""function"": { ""name"": ""list_processes"", ""description"": ""List running processes"", ""parameters"": { ""type"": ""object"", ""properties"": {} } } },
  { ""type"": ""function"", ""function"": { ""name"": ""take_screenshot"", ""description"": ""Take a screenshot of the current screen"", ""parameters"": { ""type"": ""object"", ""properties"": {} } } },
  { ""type"": ""function"", ""function"": { ""name"": ""click_at"", ""description"": ""Left-click at screen coordinates"", ""parameters"": { ""type"": ""object"", ""properties"": { ""x"": { ""type"": ""integer"" }, ""y"": { ""type"": ""integer"" } }, ""required"": [""x"", ""y""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""type_text"", ""description"": ""Type text at current cursor"", ""parameters"": { ""type"": ""object"", ""properties"": { ""text"": { ""type"": ""string"" } }, ""required"": [""text""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""click_button"", ""description"": ""Find and click a button by its name (UI Automation)"", ""parameters"": { ""type"": ""object"", ""properties"": { ""name"": { ""type"": ""string"" } }, ""required"": [""name""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""open_app"", ""description"": ""Launch a program by name or full path (e.g. notepad, calc, explorer)"", ""parameters"": { ""type"": ""object"", ""properties"": { ""name"": { ""type"": ""string"", ""description"": ""Program name like notepad, or a full path"" } }, ""required"": [""name""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""search_web"", ""description"": ""Search the web for information: use when you are unsure about APIs, libraries, errors, or need up-to-date references"", ""parameters"": { ""type"": ""object"", ""properties"": { ""query"": { ""type"": ""string"", ""description"": ""What to search for"" } }, ""required"": [""query""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""browse_web"", ""description"": ""Open a web page and read its main text content (documentation, tutorials, articles)"", ""parameters"": { ""type"": ""object"", ""properties"": { ""url"": { ""type"": ""string"", ""description"": ""Full http(s) URL to read"" } }, ""required"": [""url""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""focus_window"", ""description"": ""Bring a software window to the foreground by part of its title (e.g. 记事本, Chrome) — first step of controlling software"", ""parameters"": { ""type"": ""object"", ""properties"": { ""title"": { ""type"": ""string"", ""description"": ""Part of the window title"" } }, ""required"": [""title""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""list_windows"", ""description"": ""List visible open windows so you can find which software to control"", ""parameters"": { ""type"": ""object"", ""properties"": {} } } },
  { ""type"": ""function"", ""function"": { ""name"": ""right_click"", ""description"": ""Right-click at screen coordinates"", ""parameters"": { ""type"": ""object"", ""properties"": { ""x"": { ""type"": ""integer"" }, ""y"": { ""type"": ""integer"" } }, ""required"": [""x"", ""y""] } } },
  { ""type"": ""function"", ""function"": { ""name"": ""mouse_move"", ""description"": ""Move the mouse cursor without clicking"", ""parameters"": { ""type"": ""object"", ""properties"": { ""x"": { ""type"": ""integer"" }, ""y"": { ""type"": ""integer"" } }, ""required"": [""x"", ""y""] } } }
]";
        readonly YzyfBot.Core.Agent.InputModule _input = new();
        private readonly YzyfBot.Core.Agent.Browser.WebBrowser _browser = new();
        public AgentLoop(AiGateway ai, CommandExecutor exec, FileManager files, SystemManager sys)
        {
            _ai = ai; _exec = exec; _files = files; _sys = sys;
            LoadAutoApprovals();
        }

        /// <summary>
        /// Run the agent loop: prompt -> AI decides tool -> execute -> feed back -> repeat.
        /// Max 10 iterations. Returns the AI's final text response.
        /// events（可为 null）：实时回调思考/工具调用过程，供界面展示思维链。
        /// </summary>
        public async Task<string> RunAsync(string userMessage, string systemPrompt, List<string> conversationHistory, Action<AgentEvent> events = null)
        {
            // 复杂任务（编程/研究/开发）→ 自动启用深推理策略：分解→查证→写码→执行验证→迭代
            var prompt = systemPrompt;
            if (IsComplexTask(userMessage)) prompt += DeepTaskStrategy;
            var messages = BuildMessages(userMessage, prompt, conversationHistory);
            var maxIterations = 10;
            var lastResponse = "";
            string lastToolKey = "";
            var dupCount = 0;

            for (var i = 0; i < maxIterations; i++)
            {
                // Drop all but the latest screenshot from context (token explosion guard)
                PruneOldScreenshots(messages);

                events?.Invoke(new AgentEvent { Kind = "thinking", Text = "思考中…（第 " + (i + 1) + " 轮）" });

                // Call AI model
                var response = await _ai.ChatWithToolsAsync(messages, ToolsJson);
                if (string.IsNullOrWhiteSpace(response)) return "AI returned empty response.";
                lastResponse = response;

                // Native OpenAI tool_calls first, text protocol fallback
                if (response.Contains("tool_call"))
                {
                    var toolCall = ParseToolCall(response);
                    // 解析不出有效 tool_call JSON 时，把本次回复当作最终文本答案返回，
                    // 而不是直接判失败（模型偶发把 tool_call 字样写进正文不应中断对话）
                    if (toolCall.ValueKind == System.Text.Json.JsonValueKind.Undefined)
                        return response;

                    // OpenAI 原生 tool_calls 的 name/arguments 嵌在 function 包装里：
                    // {"id":"...","type":"function","function":{"name":"...","arguments":"..."}}
                    // 文本协议则是扁平的 {"name":"...","arguments":"..."}，统一扁平化。
                    if (toolCall.ValueKind == System.Text.Json.JsonValueKind.Object &&
                        toolCall.TryGetProperty("function", out var fn) &&
                        fn.ValueKind == System.Text.Json.JsonValueKind.Object)
                        toolCall = fn.Clone();

                    var toolName = toolCall.TryGetProperty("name", out var n) ? n.GetString() : "";
                    if (string.IsNullOrEmpty(toolName))
                        return response;

                    var toolArgs = toolCall.TryGetProperty("arguments", out var argsEl)
                        ? argsEl
                        : default;
                    // OpenAI 规范里 arguments 是 JSON 编码字符串（"{\"command\":...}"），
                    // 必须先反序列化为对象再交给工具层，否则 TryGetProperty 全部抛错
                    if (toolArgs.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        try { toolArgs = JsonDocument.Parse(toolArgs.GetString()).RootElement.Clone(); }
                        catch { toolArgs = default; }
                    }

                    // 收敛保护：同一工具+同一参数连续调用 3 次仍未收敛（模型卡循环），
                    // 直接停止并把当前上下文交给模型总结，避免空转耗尽轮次
                    var toolKey = toolName + ":" + (toolArgs.ValueKind == System.Text.Json.JsonValueKind.Object ? toolArgs.GetRawText() : "");
                    if (toolKey == lastToolKey) dupCount++; else { lastToolKey = toolKey; dupCount = 1; }
                    if (dupCount >= 3)
                    {
                        LogLoop("loop-abort: repeated tool '" + toolName + "' 3x; asking model to summarize");
                        messages.Add(new { role = "user", content = "Stop calling tools. Give your final answer based on what you have so far." });
                        return await _ai.ChatWithToolsAsync(messages, ToolsJson) ?? lastResponse;
                    }

                    events?.Invoke(new AgentEvent
                    {
                        Kind = "tool_call",
                        ToolName = toolName,
                        Text = SummarizeArgs(toolArgs)
                    });

                    // Approval gate for sensitive tools
                    if (!await ApproveIfSensitiveAsync(toolName, toolArgs))
                    {
                        events?.Invoke(new AgentEvent { Kind = "tool_result", ToolName = toolName, Text = "已被用户拒绝" });
                        return "Operation rejected by user.";
                    }

                    // Execute tool
                    var toolResult = await ExecuteToolAsync(toolName, toolArgs);
                    toolResult = TruncateToolResult(toolResult);
                    LogLoop("round " + (i + 1) + ": tool=" + toolName + ", resultLen=" + toolResult.Length +
                        (toolResult.StartsWith("Tool error") || toolResult.StartsWith("Error") ? " [ERROR RESULT]" : ""));
                    events?.Invoke(new AgentEvent { Kind = "tool_result", ToolName = toolName, Text = toolResult.Length > 300 ? toolResult.Substring(0, 300) + "…" : toolResult });

                    // Feed result back
                    messages.Add(new ToolMessage { name = toolName, content = toolResult });
                    continue;
                }

                // AI gave a final text answer
                return response;
            }

            // 耗尽诊断：记录每一轮调用了什么，并强制让模型基于上下文给出总结
            LogLoop("LOOP EXHAUSTED after " + maxIterations + " rounds; lastResponse=" + lastResponse);
            messages.Add(new { role = "user", content = "Stop calling tools. Give your final answer based on what you have so far." });
            var summary = await _ai.ChatWithToolsAsync(messages, ToolsJson);
            return !string.IsNullOrWhiteSpace(summary) ? summary : (lastResponse.Length > 2000 ? lastResponse.Substring(0, 2000) + "…" : lastResponse);
        }

        private static void LogLoop(string msg)
        {
            try
            {
                var path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "YzyfBot", "agentloop.log");
                var dir = System.IO.Path.GetDirectoryName(path);
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss") + " " + msg + "\n");
            }
            catch { }
        }

        /// <summary>实时事件：thinking=思考中 / tool_call=调用工具 / tool_result=工具结果</summary>
        public class AgentEvent
        {
            public string Kind { get; set; }
            public string ToolName { get; set; }
            public string Text { get; set; }
        }

        /// <summary>把工具参数压缩成一行可读摘要（思维链展示用）</summary>
        private static string SummarizeArgs(JsonElement args)
        {
            if (args.ValueKind != System.Text.Json.JsonValueKind.Object) return "";
            var sb = new StringBuilder();
            foreach (var p in args.EnumerateObject())
            {
                if (sb.Length > 0) sb.Append(" · ");
                var v = p.Value.ValueKind == System.Text.Json.JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText();
                sb.Append(p.Name).Append('=').Append(v?.Length > 60 ? v.Substring(0, 60) + "…" : v ?? "");
            }
            return sb.ToString();
        }

        /// <summary>Tool-result message types are tracked so older screenshots can be
        /// pruned from context before each model call (token explosion guard).</summary>
        private sealed class ToolMessage
        {
            public string role { get; set; } = "tool";
            public string name { get; set; }
            public string content { get; set; }
        }

        /// <summary>复杂任务判定：编程/研究/开发类指令触发深推理策略</summary>
        private static bool IsComplexTask(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return false;
            var k = msg.ToLower();
            return k.Contains("编程") || k.Contains("代码") || k.Contains("开发") || k.Contains("实现")
                || k.Contains("脚本") || k.Contains("写个程序") || k.Contains("做个程序")
                || k.Contains("研究") || k.Contains("调研") || k.Contains("调试") || k.Contains("debug")
                || k.Contains("write code") || k.Contains("build") || k.Contains("implement");
        }

        /// <summary>深推理策略提示词：复杂任务按 Claude 式工作流执行</summary>
        private const string DeepTaskStrategy = @"

【复杂任务策略（编程/研究/开发类）】
1. 分解：先把任务拆成清晰的子步骤，简要说明你的计划。
2. 查证：不确定的 API、库用法、报错信息，用 search_web 搜最新资料，必要时 browse_web 读原文——不要凭记忆编造。
3. 实现：代码用 write_file 写到 .py/.cs/.js 等文件，不要只在聊天里贴大段代码。
4. 验证：写完用 run_command 实际执行（编译/运行），报错就读出来、修正、再跑——至少迭代一次再下结论。
5. 接管 GUI 软件：先 take_screenshot 看当前界面，focus_window / list_windows 找到目标软件，再 click_at / mouse_move / type_text / right_click 操作；每步关键操作前重新截图确认。
6. 用中文逐步汇报进展与结论。";

        private List<object> BuildMessages(string userMessage, string systemPrompt, List<string> history)
        {
            var msgs = new List<object>();
            if (!string.IsNullOrEmpty(systemPrompt))
                msgs.Add(new { role = "system", content = systemPrompt });
            // Include recent history
            if (history != null)
            {
                var recent = history.Skip(Math.Max(0, history.Count - 6)).ToList();
                foreach (var h in recent)
                {
                    var idx = h.IndexOf(": ");
                    if (idx > 0)
                    {
                        var role = h.Substring(0, idx);
                        var content = h.Substring(idx + 2);
                        msgs.Add(new { role = role == "User" ? "user" : "assistant", content = content });
                    }
                    else if (!string.IsNullOrWhiteSpace(h))
                    {
                        msgs.Add(new { role = "user", content = h });
                    }
                }
            }
            msgs.Add(new { role = "user", content = userMessage });
            return msgs;
        }

        /// <summary>
        /// Extract a tool call from the model response. Three strategies, in order:
        /// 1) whole response is OpenAI-style JSON containing tool_calls;
        /// 2) text protocol: 'tool_call:' marker followed by a balanced JSON object or array
        ///    (string/escape aware, so braces inside string values won't confuse matching);
        /// 3) nothing valid -> returns default(JsonElement) so the caller falls back to treating
        ///    the response as a final text answer.
        /// </summary>
        private static JsonElement ParseToolCall(string response)
        {
            try
            {
                // 1) Native tool_calls: response is (or embeds) the OpenAI message JSON
                var trimmed = response.TrimStart();
                if (trimmed.StartsWith("{"))
                {
                    using var doc = JsonDocument.Parse(response);
                    if (doc.RootElement.TryGetProperty("choices", out var choices))
                    {
                        if (choices.GetArrayLength() > 0 &&
                            choices[0].TryGetProperty("message", out var msg) &&
                            msg.TryGetProperty("tool_calls", out var tc))
                            return tc.ValueKind == JsonValueKind.Array ? tc[0].Clone() : tc.Clone();
                    }
                    if (doc.RootElement.TryGetProperty("tool_calls", out var rootTc))
                        return rootTc.ValueKind == JsonValueKind.Array ? rootTc[0].Clone() : rootTc.Clone();
                }

                // 2) Text protocol
                var idx = response.IndexOf("tool_call:", StringComparison.Ordinal);
                if (idx >= 0)
                {
                    var rest = response.Substring(idx + "tool_call:".Length).TrimStart();
                    var json = ExtractBalancedJson(rest);
                    if (json != null)
                    {
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                            return root[0].Clone();
                        if (root.ValueKind == JsonValueKind.Object)
                            return root.Clone();
                    }
                }
            }
            catch { }
            return default;
        }

        /// <summary>Find the first balanced '{...}' or '[...]' at the start of s,
        /// skipping over quoted strings (with escapes). Null when unbalanced/invalid.</summary>
        private static string ExtractBalancedJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var open = s[0];
            if (open != '{' && open != '[') return null;
            var close = open == '{' ? '}' : ']';
            var depth = 0;
            var inString = false;
            var escaped = false;
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') { inString = true; continue; }
                if (c == open) { depth++; continue; }
                if (c == close)
                {
                    depth--;
                    if (depth == 0) return s.Substring(0, i + 1);
                }
            }
            return null;
        }

        /// <summary>Drop all but the most recent screenshot data-URI tool messages from
        /// context before the next model call (keeps vision working for the latest frame
        /// without re-sending every prior screenshot).</summary>
        private static void PruneOldScreenshots(List<object> messages)
        {
            var lastScreenshot = -1;
            for (var i = 0; i < messages.Count; i++)
            {
                if (messages[i] is ToolMessage tm && tm.content.StartsWith("data:image", StringComparison.Ordinal))
                    lastScreenshot = i;
            }
            for (var i = 0; i < messages.Count; i++)
            {
                if (i == lastScreenshot) continue;
                if (messages[i] is ToolMessage tm && tm.content.StartsWith("data:image", StringComparison.Ordinal))
                    tm.content = "[previous screenshot omitted from context to save tokens]";
            }
        }

        /// <summary>Cap a single tool result so one huge output (read_file etc.)
        /// can't blow the context window.</summary>
        private const int MaxToolResultChars = 12000;
        private static string TruncateToolResult(string result)
        {
            if (result == null || result.Length <= MaxToolResultChars) return result;
            return result.Substring(0, MaxToolResultChars) + "\n...[result truncated]";
        }

        /// <summary>Approval gate: sensitive commands need user approval. Auto-approves
        /// same-type commands after 3 prior explicit approvals (counter persisted so it
        /// survives restarts).</summary>
        private async Task<bool> ApproveIfSensitiveAsync(string toolName, JsonElement args)
        {
            var approval = App.Approval;
            if (approval == null) return true;

            string cmd;
            if (toolName == "run_command")
                cmd = args.TryGetProperty("command", out var c) ? c.GetString() : "";
            else if (toolName == "write_file")
                cmd = args.TryGetProperty("path", out var p) ? p.GetString() : "";
            else
                return true;

            var sensitive = toolName == "run_command"
                ? approval.IsSensitiveOperation(cmd, "command")
                : true; // write_file: 任何路径都需审批（与README一致）

            if (!sensitive) return true;

            // Auto-approve after 3 prior approvals of this operation type
            int autoCount;
            lock (_autoLock)
            {
                _autoApprovals.TryGetValue(toolName, out autoCount);
                if (autoCount >= 3)
                {
                    _autoApprovals[toolName] = autoCount + 1;
                    SaveAutoApprovals();
                    return true;
                }
            }

            var approved = await approval.RequestApprovalAsync(
                toolName == "run_command" ? "Execute command" : "Write file",
                cmd ?? "", "agent");
            if (approved)
            {
                lock (_autoLock) { _autoApprovals[toolName] = autoCount + 1; }
                SaveAutoApprovals();
            }
            return approved;
        }

        // ── auto-approval counters, persisted across restarts ──
        private readonly Dictionary<string, int> _autoApprovals = new();
        private readonly object _autoLock = new();
        private readonly string _autoApprovalsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "YzyfBot", "autoapprovals.json");

        private void LoadAutoApprovals()
        {
            try
            {
                if (File.Exists(_autoApprovalsPath))
                {
                    var json = File.ReadAllText(_autoApprovalsPath);
                    var loaded = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(json);
                    if (loaded != null) lock (_autoLock) { foreach (var kv in loaded) _autoApprovals[kv.Key] = kv.Value; }
                }
            }
            catch { }
        }

        private void SaveAutoApprovals()
        {
            try
            {
                var dir = Path.GetDirectoryName(_autoApprovalsPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                lock (_autoLock)
                    File.WriteAllText(_autoApprovalsPath,
                        System.Text.Json.JsonSerializer.Serialize(_autoApprovals));
            }
            catch { }
        }

        /// <summary>公开的工具执行入口（供本地智能体复用同一套工具）</summary>
        public async Task<string> RunToolAsync(string name, JsonElement args)
        {
            return await ExecuteToolAsync(name, args);
        }

        private async Task<string> ExecuteToolAsync(string name, JsonElement args)
        {
            try
            {
                return name switch
                {
                    "list_files" => await ToolListFilesAsync(args),
                    "run_command" => await ToolRunCommandAsync(args),
                    "read_file" => await ToolReadFileAsync(args),
                    "write_file" => await ToolWriteFileAsync(args),
                    "system_info" => await ToolSystemInfoAsync(),
                    "list_processes" => await ToolListProcessesAsync(),
                    "take_screenshot" => await ToolScreenshotAsync(),
                    "click_at" => await ToolClickAtAsync(args),
                    "type_text" => await ToolTypeTextAsync(args),
                    "click_button" => await ToolClickButtonAsync(args),
                    "open_app" => await ToolOpenAppAsync(args),
                    "search_web" => await ToolSearchWebAsync(args),
                    "browse_web" => await ToolBrowseWebAsync(args),
                    "focus_window" => await ToolFocusWindowAsync(args),
                    "list_windows" => await ToolListWindowsAsync(),
                    "right_click" => await ToolRightClickAsync(args),
                    "mouse_move" => await ToolMouseMoveAsync(args),
                    _ => $"Unknown tool: {name}"
                };
            }
            catch (Exception ex) { return $"Tool error: {ex.Message}"; }
        }

        private async Task<string> ToolListFilesAsync(JsonElement args)
        {
            var path = args.TryGetProperty("path", out var p) ? p.GetString() : @"C:\";
            if (path.Contains("..") || path.Contains("\\\\")) return "Invalid path.";
            try
            {
                var di = new DirectoryInfo(path);
                var items = new List<string>();
                foreach (var d in di.GetDirectories().Take(30)) items.Add($"[DIR] {d.Name}");
                foreach (var f in di.GetFiles().Take(30)) items.Add($"{f.Name} ({FormatSize(f.Length)})");
                return string.Join("\n", items);
            }
            catch (Exception ex) { return $"Error: {ex.Message}"; }
        }

        private async Task<string> ToolRunCommandAsync(JsonElement args)
        {
            if (!args.TryGetProperty("command", out var cmdEl) || cmdEl.ValueKind == System.Text.Json.JsonValueKind.Null)
                return "Missing required parameter: command";
            var cmd = cmdEl.GetString();
            if (string.IsNullOrEmpty(cmd)) return "Empty command.";
            var lang = args.TryGetProperty("language", out var l) ? l.GetString() : "cmd";
            var result = await _exec.ExecuteAsync(cmd, lang ?? "cmd", 30);
            return result.Stdout + (string.IsNullOrEmpty(result.Stderr) ? "" : $"\n[STDERR] {result.Stderr}");
        }

        private async Task<string> ToolReadFileAsync(JsonElement args)
        {
            if (!args.TryGetProperty("path", out var pathEl) || pathEl.ValueKind == System.Text.Json.JsonValueKind.Null)
                return "Missing required parameter: path.";
            var path = pathEl.GetString();
            if (path.Contains("..") || path.Contains("\\\\")) return "Invalid path.";
            try { return File.ReadAllText(path); }
            catch (Exception ex) { return $"Error: {ex.Message}"; }
        }

        private async Task<string> ToolWriteFileAsync(JsonElement args)
        {
            if (!args.TryGetProperty("path", out var pathEl) || pathEl.ValueKind == System.Text.Json.JsonValueKind.Null)
                return "Missing required parameter: path.";
            var path = pathEl.GetString();
            if (!args.TryGetProperty("content", out var contentEl) || contentEl.ValueKind == System.Text.Json.JsonValueKind.Null)
                return "Missing required parameter: content.";
            var content = contentEl.GetString();
            if (path.Contains("..") || path.Contains("\\\\")) return "Invalid path.";
            try { File.WriteAllText(path, content ?? ""); return "Written successfully."; }
            catch (Exception ex) { return $"Error: {ex.Message}"; }
        }

        private async Task<string> ToolSystemInfoAsync()
        {
            var info = await _sys.GetSystemInfoAsync();
            return $"OS: {info.OS}\nCPU: {info.CPU}\nTotal mem: {info.TotalMemory}\nFree mem: {info.FreeMemory}\nUptime: {info.Uptime}";
        }

        private async Task<string> ToolListProcessesAsync()
        {
            var procs = await _sys.GetProcessesAsync();
            var items = new List<string>();
            foreach (var p in procs.Take(20))
                items.Add($"{p.Id} | {p.Name} | {p.MemoryMB:F1} MB");
            return string.Join("\n", items);
        }

        private async Task<string> ToolScreenshotAsync()
        {
            try
            {
                var b64 = await _screenshot.CaptureAsync();
                if (b64.StartsWith("ERROR:")) return b64;
                // Downscale + re-encode as JPEG before handing to the vision model:
                // a full-screen PNG data URI per iteration quickly explodes the token budget.
                b64 = DownscaleAndReencode(b64);
                // 数据URI交给视觉模型看屏；循环里只保留最新一张（见PruneOldScreenshots）
                return $"data:image/jpeg;base64,{b64}";
            }
            catch (Exception ex) { return $"Screenshot failed: {ex.Message}"; }
        }

        private const int MaxScreenshotDim = 1280;
        private const long JpegQuality = 70;

        /// <summary>Resize so the longest edge is at most MaxScreenshotDim and re-encode
        /// as JPEG to shrink the base64 payload (a 1080p PNG is ~1-3 MB of base64;
        /// a 1280px JPEG q70 is typically 100-200 KB).</summary>
        private static string DownscaleAndReencode(string b64Png)
        {
            var pngBytes = Convert.FromBase64String(b64Png);
            using var src = new MemoryStream(pngBytes);
            using var img = Image.FromStream(src);
            var w = img.Width;
            var h = img.Height;
            var scale = (double)MaxScreenshotDim / Math.Max(w, h);
            if (scale > 1.0) scale = 1.0;
            var nw = Math.Max(1, (int)Math.Round(w * scale));
            var nh = Math.Max(1, (int)Math.Round(h * scale));

            using var bmp = new Bitmap(nw, nh, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(img, 0, 0, nw, nh);
            }
            using var outMs = new MemoryStream();
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
            var encoderParams = new EncoderParameters(1);
            encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (byte)JpegQuality);
            bmp.Save(outMs, codec, encoderParams);
            return Convert.ToBase64String(outMs.ToArray());
        }

        private async Task<string> ToolClickAtAsync(JsonElement args)
        {
            if (!args.TryGetProperty("x", out var xEl) || !args.TryGetProperty("y", out var yEl))
                return "Missing required parameter: x / y.";
            if (xEl.ValueKind != System.Text.Json.JsonValueKind.Number || yEl.ValueKind != System.Text.Json.JsonValueKind.Number)
                return "Parameters x / y must be numbers.";
            return await _input.ClickAsync(xEl.GetInt32(), yEl.GetInt32());
        }

        private async Task<string> ToolTypeTextAsync(JsonElement args)
        {
            if (!args.TryGetProperty("text", out var tEl) || tEl.ValueKind == System.Text.Json.JsonValueKind.Null)
                return "Missing required parameter: text.";
            return await _input.TypeTextAsync(tEl.GetString());
        }

        private async Task<string> ToolClickButtonAsync(JsonElement args)
        {
            if (!args.TryGetProperty("name", out var nEl) || nEl.ValueKind == System.Text.Json.JsonValueKind.Null || string.IsNullOrEmpty(nEl.GetString()))
                return "Missing required parameter: name.";
            return await _input.FindAndClickButtonAsync(nEl.GetString());
        }

        private async Task<string> ToolOpenAppAsync(JsonElement args)
        {
            if (!args.TryGetProperty("name", out var nEl) || nEl.ValueKind == System.Text.Json.JsonValueKind.Null || string.IsNullOrWhiteSpace(nEl.GetString()))
                return "Missing required parameter: name.";
            var name = nEl.GetString().Trim();
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(name) { UseShellExecute = true });
                return "已启动程序: " + name;
            }
            catch (Exception ex) { return "启动失败: " + ex.Message; }
        }

        /// <summary>联网搜索（Bing 结果页解析）；供 AI 和本地智能体共用</summary>
        public static async Task<string> SearchWebPublic(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return "搜索内容为空";
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var url = "https://www.bing.com/search?q=" + Uri.EscapeDataString(query) + "&setlang=zh-hans";
                var html = await http.GetStringAsync(url);
                var results = new List<string>();
                var blocks = System.Text.RegularExpressions.Regex.Matches(html, @"<li class=""b_algo"".*?</li>", System.Text.RegularExpressions.RegexOptions.Singleline);
                foreach (System.Text.RegularExpressions.Match m in blocks)
                {
                    if (results.Count >= 5) break;
                    var link = System.Text.RegularExpressions.Regex.Match(m.Value, @"<h2[^>]*><a[^>]+href=""([^""]+)""[^>]*>(.*?)</a>", System.Text.RegularExpressions.RegexOptions.Singleline);
                    var snippet = System.Text.RegularExpressions.Regex.Match(m.Value, @"<p[^>]*>(.*?)</p>", System.Text.RegularExpressions.RegexOptions.Singleline);
                    var title = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(link.Groups[2].Value, @"<[^>]+>", ""));
                    var snip = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(snippet.Groups[1].Value, @"<[^>]+>", ""));
                    if (title.Length > 0)
                        results.Add((results.Count + 1) + ". " + title + "\n   " + link.Groups[1].Value + "\n   " + snip);
                }
                return results.Count > 0 ? string.Join("\n\n", results) : "没搜到结果（可能被反爬拦截，可换关键词再试）";
            }
            catch (Exception ex) { return "搜索失败: " + ex.Message; }
        }

        private async Task<string> ToolSearchWebAsync(JsonElement args)
        {
            if (!args.TryGetProperty("query", out var q) || q.ValueKind == System.Text.Json.JsonValueKind.Null || string.IsNullOrWhiteSpace(q.GetString()))
                return "Missing required parameter: query.";
            return await SearchWebPublic(q.GetString());
        }

        private async Task<string> ToolBrowseWebAsync(JsonElement args)
        {
            if (!args.TryGetProperty("url", out var u) || u.ValueKind == System.Text.Json.JsonValueKind.Null || string.IsNullOrWhiteSpace(u.GetString()))
                return "Missing required parameter: url.";
            var url = u.GetString();
            try
            {
                var html = await _browser.NavigateAsync(url);
                var text = _browser.ExtractText(html);
                return text.Length > 6000 ? text.Substring(0, 6000) + "\n…（页面很长，已截断，可用 browse_web 分段继续读）" : text;
            }
            catch (Exception ex) { return "打开页面失败: " + ex.Message + "（browse_web 仅支持 http(s) 页面）"; }
        }

        private async Task<string> ToolFocusWindowAsync(JsonElement args)
        {
            if (!args.TryGetProperty("title", out var t) || t.ValueKind == System.Text.Json.JsonValueKind.Null || string.IsNullOrWhiteSpace(t.GetString()))
                return "Missing required parameter: title.";
            return await _input.FocusWindowAsync(t.GetString());
        }

        private async Task<string> ToolListWindowsAsync()
        {
            return await _input.ListWindowsAsync();
        }

        private async Task<string> ToolRightClickAsync(JsonElement args)
        {
            if (!args.TryGetProperty("x", out var xEl) || !args.TryGetProperty("y", out var yEl))
                return "Missing required parameter: x / y.";
            if (xEl.ValueKind != System.Text.Json.JsonValueKind.Number || yEl.ValueKind != System.Text.Json.JsonValueKind.Number)
                return "Parameters x / y must be numbers.";
            return await _input.RightClickAsync(xEl.GetInt32(), yEl.GetInt32());
        }

        private async Task<string> ToolMouseMoveAsync(JsonElement args)
        {
            if (!args.TryGetProperty("x", out var xEl) || !args.TryGetProperty("y", out var yEl))
                return "Missing required parameter: x / y.";
            if (xEl.ValueKind != System.Text.Json.JsonValueKind.Number || yEl.ValueKind != System.Text.Json.JsonValueKind.Number)
                return "Parameters x / y must be numbers.";
            return await _input.MouseMoveAsync(xEl.GetInt32(), yEl.GetInt32());
        }

        private string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1048576) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1073741824) return (bytes / 1048576.0).ToString("F1") + " MB";
            return (bytes / 1073741824.0).ToString("F2") + " GB";
        }

        public void Dispose()
        {
            SaveAutoApprovals();
        }
    }
}
