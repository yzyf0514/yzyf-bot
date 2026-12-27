using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace YzyfBot
{
    /// <summary>请求分发器：接收Request → 调用对应模块 → 返回Response</summary>
    public class RequestDispatcher
    {
        private readonly CommandExecutor _exec = new();
        private readonly FileManager _files = new();
        private readonly SystemManager _sys = new();

        public async Task<Response> HandleAsync(Request req, ClientSession session)
        {
            try
            {
                switch (req.Type)
                {
                    case "ping":
                        return Ok(req.Id, new { message = "pong", serverTime = DateTime.Now.ToString("O") });

                    case "command":
                        return await HandleCommand(req);

                    case "file":
                        return await HandleFile(req);

                    case "system":
                        return await HandleSystem(req);

                    case "chat":
                        return await HandleChat(req);

                    case "task":
                        return await HandleTask(req);

                    case "bot":
                        return await HandleBot(req);

                    case "browser":
                        return await HandleBrowser(req);

                    case "plugin":
                        return await HandlePlugin(req);

                    case "workflow":
                        return await HandleWorkflow(req);

                    case "approval":
                        return await HandleApproval(req);

                    default:
                        return Error(req.Id, "未知请求类型: " + req.Type);
                }
            }
            catch (Exception ex)
            {
                return Error(req.Id, ex.Message);
            }
        }

        private async Task<Response> HandleCommand(Request req)
        {
            if (req.Action == "run")
            {
                var cmd = req.Params.GetProperty("command").GetString();
                var lang = req.Params.GetProperty("language").GetString() ?? "cmd";
                var timeout = req.Params.TryGetProperty("timeout", out var tp) ? tp.GetInt32() : 30;

                // 审批机制：敏感操作需用户确认
                if (App.Approval != null && App.Approval.IsSensitiveOperation(cmd, "command"))
                {
                    var approved = await App.Approval.RequestApprovalAsync("执行敏感命令", cmd, "client");
                    if (!approved)
                        return Error(req.Id, "敏感操作已被拒绝: " + cmd);
                }

                var result = await _exec.ExecuteAsync(cmd, lang, timeout);
                return Ok(req.Id, new
                {
                    stdout = result.Stdout,
                    stderr = result.Stderr,
                    exitCode = result.ExitCode
                });
            }
            return Error(req.Id, "未知命令动作: " + req.Action);
        }

        private async Task<Response> HandleFile(Request req)
        {
            switch (req.Action)
            {
                case "list":
                    var path = req.Params.GetProperty("path").GetString();
                    var files = await _files.ListAsync(path);
                    return Ok(req.Id, new { files = files.ConvertAll(f => new { f.Name, f.Size, f.IsDir, Modified = f.Modified.ToString("O") }) });

                case "upload":
                    var uploadPath = req.Params.GetProperty("path").GetString();
                    var uploadSize = req.Params.GetProperty("size").GetInt32();
                    // 上传数据通过upload_data动作发送
                    return Ok(req.Id, new { accepted = true, path = uploadPath, size = uploadSize });

                case "upload_data":
                    var dataPath = req.Params.GetProperty("path").GetString();
                    var b64 = req.Params.GetProperty("data").GetString();
                    var bytes = Convert.FromBase64String(b64 ?? "");
                    var ok = await _files.UploadAsync(dataPath, bytes);
                    return ok ? Ok(req.Id, new { success = true })
                              : Error(req.Id, "文件上传失败");

                case "download":
                    var dlPath = req.Params.GetProperty("path").GetString();
                    var data = await _files.DownloadAsync(dlPath);
                    if (data == null) return Error(req.Id, "文件不存在或无法读取");
                    return Ok(req.Id, new { data = Convert.ToBase64String(data), size = data.Length });

                case "delete":
                    var delPath = req.Params.GetProperty("path").GetString();
                    if (App.Approval != null && App.Approval.IsSensitiveOperation(delPath, "file"))
                    {
                        var approved = await App.Approval.RequestApprovalAsync("删除文件/目录", delPath, "client");
                        if (!approved) return Error(req.Id, "删除操作已被拒绝");
                    }
                    var deleted = await _files.DeleteAsync(delPath);
                    return deleted ? Ok(req.Id, new { success = true })
                                   : Error(req.Id, "删除失败");

                case "mkdir":
                    var mkPath = req.Params.GetProperty("path").GetString();
                    var mkOk = await _files.CreateDirectoryAsync(mkPath);
                    return mkOk ? Ok(req.Id, new { success = true })
                                : Error(req.Id, "创建目录失败");

                default:
                    return Error(req.Id, "未知文件动作: " + req.Action);
            }
        }

        private async Task<Response> HandleSystem(Request req)
        {
            switch (req.Action)
            {
                case "info":
                    var info = await _sys.GetSystemInfoAsync();
                    return Ok(req.Id, new
                    {
                        os = info.OS,
                        cpu = info.CPU,
                        cpuLoad = info.CPULoad,
                        totalMemory = info.TotalMemory,
                        freeMemory = info.FreeMemory,
                        uptime = info.Uptime
                    });

                case "processes":
                    var procs = await _sys.GetProcessesAsync();
                    return Ok(req.Id, new { processes = procs.ConvertAll(p => new { p.Id, p.Name, p.MemoryMB, p.CPU }) });

                case "kill":
                    var pid = req.Params.GetProperty("pid").GetInt32();
                    var killed = await _sys.KillProcessAsync(pid);
                    return killed ? Ok(req.Id, new { success = true })
                                  : Error(req.Id, "终止进程失败");

                case "services":
                    var svcs = await _sys.GetServicesAsync();
                    return Ok(req.Id, new { services = svcs.ConvertAll(s => new { s.Name, s.DisplayName, s.Status, s.StartType }) });

                case "service_control":
                    var svcName = req.Params.GetProperty("name").GetString();
                    var action = req.Params.GetProperty("action").GetString();
                    var ok = await _sys.ControlServiceAsync(svcName, action);
                    return ok ? Ok(req.Id, new { success = true })
                              : Error(req.Id, "服务操作失败");

                default:
                    return Error(req.Id, "未知系统动作: " + req.Action);
            }
        }

        private Task<Response> HandleTask(Request req)
        {
            if (App.Scheduler == null) return Task.FromResult(Error(req.Id, "调度模块未初始化"));
            switch (req.Action)
            {
                case "list":
                    return Task.FromResult(Ok(req.Id, new { tasks = App.Scheduler.GetAllTasks().ConvertAll(t => new
                    {
                        t.Id, t.Name, t.Schedule, t.Command, t.Language, t.Enabled,
                        t.RunCount, t.LastResult, LastRun = t.LastRun?.ToString("O")
                    }) }));

                case "add":
                    var name = req.Params.GetProperty("name").GetString();
                    var schedule = req.Params.GetProperty("schedule").GetString();
                    var command = req.Params.GetProperty("command").GetString();
                    var language = req.Params.GetProperty("language").GetString();
                    var task = App.Scheduler.AddTask(name, schedule, command, language);
                    return Task.FromResult(Ok(req.Id, new { taskId = task.Id, name = task.Name }));

                case "delete":
                    var tid = req.Params.GetProperty("id").GetString();
                    var removed = App.Scheduler.RemoveTask(tid);
                    return Task.FromResult(removed ? Ok(req.Id, new { success = true })
                                                   : Error(req.Id, "任务不存在"));

                case "toggle":
                    var toggleId = req.Params.GetProperty("id").GetString();
                    var enabled = req.Params.GetProperty("enabled").GetBoolean();
                    var toggled = App.Scheduler.ToggleTask(toggleId, enabled);
                    return Task.FromResult(toggled ? Ok(req.Id, new { success = true })
                                                    : Error(req.Id, "任务不存在"));

                case "run":
                    var runCmd = req.Params.GetProperty("command").GetString();
                    var runLang = req.Params.GetProperty("language").GetString();
                    _ = Task.Run(async () =>
                    {
                        var result = await _exec.ExecuteAsync(runCmd, runLang, 120);
                        App.Scheduler.SaveTasks(); // 触发状态变更
                    });
                    return Task.FromResult(Ok(req.Id, new { queued = true }));

                default:
                    return Task.FromResult(Error(req.Id, "未知任务动作: " + req.Action));
            }
        }

        private async Task<Response> HandleChat(Request req)
        {
            if (req.Action == "send")
            {
                var message = req.Params.GetProperty("message").GetString();
                if (App.Memory == null || App.Ai == null) return Error(req.Id, "记忆/AI模块未初始化");
                var sysPrompt = App.Memory.GetPreference("system_prompt", "你是YZYF Bot，一个远程设备管理智能体。");
                var history = App.Memory.GetRecentMemories(10, null);
                var reply = await App.Ai.ChatAsync(sysPrompt, message, history);
                App.Memory.AddMemory("user", message, null);
                App.Memory.AddMemory("assistant", reply, null);
                return Ok(req.Id, new { reply = reply });
            }
            return Error(req.Id, "未知聊天动作: " + req.Action);
        }

        private async Task<Response> HandleApproval(Request req)
        {
            if (App.Approval == null) return Error(req.Id, "审批模块未初始化");
            switch (req.Action)
            {
                case "pending":
                    return Ok(req.Id, new { requests = App.Approval.GetPendingApprovals().ConvertAll(a => new { a.Id, a.Operation, a.Details, a.Requester, a.RequestedAt, a.Status }) });

                case "respond":
                    var approveId = req.Params.GetProperty("id").GetString();
                    var approve = req.Params.GetProperty("approved").GetBoolean();
                    var comment = req.Params.TryGetProperty("comment", out var cp) ? cp.GetString() ?? "" : "";
                    var responded = App.Approval.RespondToApproval(approveId, approve, comment);
                    return responded ? Ok(req.Id, new { success = true }) : Error(req.Id, "审批请求不存在或已处理");

                default:
                    return Error(req.Id, "未知审批动作: " + req.Action);
            }
        }

        private async Task<Response> HandleWorkflow(Request req)
        {
            if (App.Workflows == null) return Error(req.Id, "工作流模块未初始化");
            switch (req.Action)
            {
                case "list":
                    return Ok(req.Id, new { workflows = App.Workflows.ListWorkflows().ConvertAll(w => new { w.Id, w.Name, w.Description, w.ParameterNames, w.RunCount, w.Created }) });

                case "create":
                    var wfName = req.Params.GetProperty("name").GetString();
                    var wfDesc = req.Params.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                    var stepsJson = req.Params.GetProperty("steps").GetRawText();
                    var steps = JsonSerializer.Deserialize<List<YzyfBot.Core.Agent.Workflow.WorkflowStep>>(stepsJson) ?? new();
                    var paramNamesJson = req.Params.TryGetProperty("parameters", out var p) ? p.GetRawText() : "[]";
                    var paramNames = JsonSerializer.Deserialize<List<string>>(paramNamesJson) ?? new();
                    App.Workflows.SaveWorkflow(wfName, wfDesc, steps, paramNames);
                    return Ok(req.Id, new { success = true });

                case "run":
                    var wfId = req.Params.GetProperty("id").GetString();
                    var paramValuesJson = req.Params.TryGetProperty("values", out var pv) ? pv.GetRawText() : "{}";
                    var paramValues = JsonSerializer.Deserialize<Dictionary<string, string>>(paramValuesJson) ?? new();
                    var wfResult = await App.Workflows.ExecuteWorkflow(wfId, paramValues);
                    return wfResult.Success ? Ok(req.Id, new { results = wfResult.Results }) : Error(req.Id, wfResult.Error);

                case "delete":
                    var delWfId = req.Params.GetProperty("id").GetString();
                    return App.Workflows.DeleteWorkflow(delWfId) ? Ok(req.Id, new { success = true }) : Error(req.Id, "工作流不存在");

                default:
                    return Error(req.Id, "未知工作流动作: " + req.Action);
            }
        }

        private async Task<Response> HandlePlugin(Request req)
        {
            if (App.Connectors == null) return Error(req.Id, "插件模块未初始化");
            switch (req.Action)
            {
                case "list":
                    return Ok(req.Id, new { connectors = App.Connectors.ListDescriptions() });

                case "execute":
                    var pluginName = req.Params.GetProperty("name").GetString();
                    var pluginAction = req.Params.GetProperty("action").GetString();
                    var connector = App.Connectors.Get(pluginName);
                    if (connector == null) return Error(req.Id, "连接器不存在: " + pluginName);
                    var parameters = new Dictionary<string, string>();
                    if (req.Params.TryGetProperty("parameters", out var pp) && pp.ValueKind == JsonValueKind.Object)
                        foreach (var prop in pp.EnumerateObject())
                            parameters[prop.Name] = prop.Value.GetString() ?? "";
                    var result = await connector.ExecuteAsync(pluginAction, parameters);
                    return Ok(req.Id, new { result });

                default:
                    return Error(req.Id, "未知插件动作: " + req.Action);
            }
        }

        private async Task<Response> HandleBrowser(Request req)
        {
            if (App.Browser == null) return Error(req.Id, "浏览器模块未初始化");
            switch (req.Action)
            {
                case "navigate":
                    var url = req.Params.GetProperty("url").GetString();
                    var html = await App.Browser.NavigateAsync(url);
                    return Ok(req.Id, new { url = App.Browser.LastUrl, title = App.Browser.ExtractTitle(html), text = App.Browser.ExtractText(html), length = html.Length });

                case "submit_form":
                    var formUrl = req.Params.GetProperty("url").GetString();
                    var formData = new Dictionary<string, string>();
                    if (req.Params.TryGetProperty("data", out var fd) && fd.ValueKind == JsonValueKind.Object)
                        foreach (var prop in fd.EnumerateObject())
                            formData[prop.Name] = prop.Value.GetString() ?? "";
                    var formResult = await App.Browser.SubmitFormAsync(formUrl, formData);
                    return Ok(req.Id, new { result = App.Browser.ExtractText(formResult), length = formResult.Length });

                case "extract_links":
                    var linksHtml = req.Params.TryGetProperty("html", out var lh) ? lh.GetString() : App.Browser.LastHtml;
                    return Ok(req.Id, new { links = App.Browser.ExtractLinks(linksHtml ?? "") });

                case "extract_form":
                    var fieldsHtml = req.Params.TryGetProperty("html", out var fh) ? fh.GetString() : App.Browser.LastHtml;
                    return Ok(req.Id, new { fields = App.Browser.ExtractFormFields(fieldsHtml ?? "") });

                case "set_cookie":
                    var cName = req.Params.GetProperty("name").GetString();
                    var cValue = req.Params.GetProperty("value").GetString();
                    App.Browser.SetCookie(cName, cValue);
                    return Ok(req.Id, new { success = true });

                default:
                    return Error(req.Id, "未知浏览器动作: " + req.Action);
            }
        }

        private async Task<Response> HandleBot(Request req)
        {
            if (App.Bots == null || App.Memory == null || App.Ai == null) return Error(req.Id, "Bot团队模块未初始化");
            switch (req.Action)
            {
                case "list":
                    return Ok(req.Id, new { bots = App.Bots.ListBots().ConvertAll(b => new { b.Id, b.Name, b.Role, b.Status, b.LastResult }) });

                case "create":
                    var bName = req.Params.GetProperty("name").GetString();
                    var bRole = req.Params.GetProperty("role").GetString();
                    var bPrompt = req.Params.TryGetProperty("system_prompt", out var bp) ? bp.GetString() : "你是YZYF Bot智能体。";
                    var bot = App.Bots.CreateBot(bName, bRole, bPrompt);
                    return Ok(req.Id, new { botId = bot.Id, name = bot.Name, role = bot.Role });

                case "task":
                    var botId = req.Params.GetProperty("bot_id").GetString();
                    var taskDesc = req.Params.GetProperty("task").GetString();
                    var context = new Dictionary<string, string>();
                    if (req.Params.TryGetProperty("context", out var ctx) && ctx.ValueKind == JsonValueKind.Object)
                        foreach (var prop in ctx.EnumerateObject())
                            context[prop.Name] = prop.Value.GetString() ?? "";
                    var taskResult = await App.Bots.AssignTask(botId, taskDesc, context);
                    return taskResult.Success ? Ok(req.Id, new { reply = taskResult.Reply }) : Error(req.Id, taskResult.Error);

                case "message":
                    var fromId = req.Params.GetProperty("from").GetString();
                    var toId = req.Params.GetProperty("to").GetString();
                    var msg = req.Params.GetProperty("message").GetString();
                    App.Bots.SendMessage(fromId, toId, msg);
                    return Ok(req.Id, new { sent = true });

                case "delete":
                    var delBotId = req.Params.GetProperty("id").GetString();
                    return App.Bots.RemoveBot(delBotId) ? Ok(req.Id, new { success = true }) : Error(req.Id, "Bot不存在");

                default:
                    return Error(req.Id, "未知Bot动作: " + req.Action);
            }
        }

        private static Response Ok(string id, object data)
            => new Response { Id = id, Status = "ok", Data = JsonSerializer.SerializeToElement(data) };

        private static Response Error(string id, string error)
            => new Response { Id = id, Status = "error", Error = error };
    }
}
