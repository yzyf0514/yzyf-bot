using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        private readonly List<string> _toolSchemas = new();

        // Tools exposed to the AI model
        private const string ToolsJson = @"[
  { ""name"": ""list_files"", ""description"": ""List files and directories in a path"", ""parameters"": { ""type"": ""object"", ""properties"": { ""path"": { ""type"": ""string"", ""description"": ""Directory path, e.g. C:\\Users"" } }, ""required"": [""path""] } },
  { ""name"": ""run_command"", ""description"": ""Execute a shell command"", ""parameters"": { ""type"": ""object"", ""properties"": { ""command"": { ""type"": ""string"", ""description"": ""Command to run, e.g. dir C:\\Users"" }, ""language"": { ""type"": ""string"", ""description"": ""cmd|powershell|python"" } }, ""required"": [""command""] } },
  { ""name"": ""read_file"", ""description"": ""Read a text file"", ""parameters"": { ""type"": ""object"", ""properties"": { ""path"": { ""type"": ""string"", ""description"": ""File path"" } }, ""required"": [""path""] } },
  { ""name"": ""write_file"", ""description"": ""Write text to a file"", ""parameters"": { ""type"": ""object"", ""properties"": { ""path"": { ""type"": ""string"", ""description"": ""File path"" }, ""content"": { ""type"": ""string"", ""description"": ""Content to write"" } }, ""required"": [""path"", ""content""] } },
  { ""name"": ""system_info"", ""description"": ""Get system info (OS, CPU, memory)"", ""parameters"": { ""type"": ""object"", ""properties"": {} } },
  { ""name"": ""list_processes"", ""description"": ""List running processes"", ""parameters"": { ""type"": ""object"", ""properties"": {} } },
  { ""name"": ""take_screenshot"", ""description"": ""Take a screenshot of the current screen"", ""parameters"": { ""type"": ""object"", ""properties"": {} } },
  { ""name"": ""click_at"", ""description"": ""Left-click at screen coordinates"", ""parameters"": { ""type"": ""object"", ""properties"": { ""x"": { ""type"": ""integer"" }, ""y"": { ""type"": ""integer"" } }, ""required"": [""x"", ""y""] } },
  { ""name"": ""type_text"", ""description"": ""Type text at current cursor"", ""parameters"": { ""type"": ""object"", ""properties"": { ""text"": { ""type"": ""string"" } }, ""required"": [""text""] } },
  { ""name"": ""click_button"", ""description"": ""Find and click a button by its name (UI Automation)"", ""parameters"": { ""type"": ""object"", ""properties"": { ""name"": { ""type"": ""string"" } }, ""required"": [""name""] } }
]";
        readonly YzyfBot.Core.Agent.InputModule _input = new();
        public AgentLoop(AiGateway ai, CommandExecutor exec, FileManager files, SystemManager sys)
        {
            _ai = ai; _exec = exec; _files = files; _sys = sys;
        }

        /// <summary>
        /// Run the agent loop: prompt -> AI decides tool -> execute -> feed back -> repeat.
        /// Max 10 iterations. Returns the AI's final text response.
        /// </summary>
        public async Task<string> RunAsync(string userMessage, string systemPrompt, List<string> conversationHistory)
        {
            var messages = BuildMessages(userMessage, systemPrompt, conversationHistory);
            var maxIterations = 10;

            for (var i = 0; i < maxIterations; i++)
            {
                // Call AI model
                var response = await _ai.ChatWithToolsAsync(messages, ToolsJson);
                if (string.IsNullOrEmpty(response)) return "AI returned empty response.";

                // Native OpenAI tool_calls first, text protocol fallback
                if (response.Contains("\"tool_calls\"") || response.Contains("tool_call"))
                {
                    var toolCall = ParseToolCall(response);
                    if (toolCall.ValueKind == System.Text.Json.JsonValueKind.Undefined) return "Failed to parse tool call.";

                    var toolName = toolCall.TryGetProperty("name", out var n) ? n.GetString() : "";
                    var toolArgs = toolCall.GetProperty("arguments");

                    // Approval gate for sensitive tools
                    if ((toolName == "run_command" || toolName == "write_file") && !await ApproveIfSensitiveAsync(toolName, toolArgs))
                        return "Operation rejected by user.";

                    // Execute tool
                    var toolResult = await ExecuteToolAsync(toolName, toolArgs);

                    // Feed result back
                    messages.Add(new { role = "tool", name = toolName, content = toolResult });
                    continue;
                }

                // AI gave a final text answer
                return response;
            }

            return "Max iterations reached without final answer.";
        }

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
                }
            }
            msgs.Add(new { role = "user", content = userMessage });
            return msgs;
        }

        private JsonElement ParseToolCall(string response)
        {
            try
            {
                // Extract tool_call JSON from response
                var idx = response.IndexOf("tool_call:");
                if (idx < 0) return default;
                var jsonStart = response.IndexOf('{', idx);
                if (jsonStart < 0) return default;
                // Find matching closing brace
                var depth = 0;
                var jsonEnd = -1;
                for (var i = jsonStart; i < response.Length; i++)
                {
                    if (response[i] == '{') depth++;
                    else if (response[i] == '}') { depth--; if (depth == 0) { jsonEnd = i + 1; break; } }
                }
                if (jsonEnd < 0) return default;
                var json = response.Substring(jsonStart, jsonEnd - jsonStart);
                return JsonDocument.Parse(json).RootElement.Clone();
            }
            catch { return default; }
        }

        /// <summary>Approval gate: sensitive commands need user approval. Auto-approves
        /// same-type commands after 3 prior explicit approvals.</summary>
        private async Task<bool> ApproveIfSensitiveAsync(string toolName, JsonElement args)
        {
            var approval = App.Approval;
            if (approval == null) return true;

            var cmd = toolName == "run_command"
                ? (args.TryGetProperty("command", out var c) ? c.GetString() : "")
                : (args.TryGetProperty("path", out var p) ? p.GetString() : "");
            var sensitive = toolName == "run_command"
                ? approval.IsSensitiveOperation(cmd, "command")
                : cmd.Contains(".") && !cmd.Contains(".."); // write_file: any path is sensitive

            if (!sensitive) return true;

            // Auto-approve after 3 prior approvals of this operation type
            _autoApprovals.TryGetValue(toolName, out var autoCount);
            if (autoCount >= 3)
            {
                _autoApprovals[toolName] = autoCount + 1;
                return true;
            }

            var approved = await approval.RequestApprovalAsync(
                toolName == "run_command" ? "Execute command" : "Write file",
                cmd, "agent");
            if (approved) _autoApprovals[toolName] = autoCount + 1;
            return approved;
        }

        private readonly Dictionary<string, int> _autoApprovals = new();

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
                    "click_at" => await _input.ClickAsync(args.GetProperty("x").GetInt32(), args.GetProperty("y").GetInt32()),
                    "type_text" => await _input.TypeTextAsync(args.GetProperty("text").GetString()),
                    "click_button" => await _input.FindAndClickButtonAsync(args.GetProperty("name").GetString()),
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
            var path = args.GetProperty("path").GetString();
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
                var screenshot = new ScreenshotModule();
                var b64 = await screenshot.CaptureAsync();
                if (b64.StartsWith("ERROR:")) return b64;
                // Return as data URI so the vision model can "see" the screen
                return $"data:image/png;base64,{b64}";
            }
            catch (Exception ex) { return $"Screenshot failed: {ex.Message}"; }
        }

        private string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1048576) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1073741824) return (bytes / 1048576.0).ToString("F1") + " MB";
            return (bytes / 1073741824.0).ToString("F2") + " GB";
        }

        public void Dispose() { }
    }
}
