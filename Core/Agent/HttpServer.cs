using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

namespace YzyfBot.Core.Agent
{
    /// <summary>内嵌HTTP服务器：Web管理界面（:8080，Bearer token认证）</summary>
    public class HttpServer : IDisposable
    {
        private HttpListener _listener;
        private readonly MemoryStore _memory;
        private readonly AiGateway _ai;
        private readonly CommandExecutor _exec;
        private CancellationTokenSource _cts;
        public bool IsRunning { get; private set; }
        public int Port { get; private set; }

        public HttpServer(MemoryStore memory, AiGateway ai, CommandExecutor exec)
        {
            _memory = memory;
            _ai = ai;
            _exec = exec;
        }

        public string AuthToken { get; private set; } = "";

        public void Start(int port)
        {
            Port = port;
            var buf = new byte[24]; new System.Security.Cryptography.RNGCryptoServiceProvider().GetBytes(buf); AuthToken = Convert.ToBase64String(buf);
            _cts = new CancellationTokenSource();
            IsRunning = true;
            _ = Task.Run(() => ListenLoop(_cts.Token));
        }

        public void Stop()
        {
            IsRunning = false;
            _cts?.Cancel();
            try { _listener?.Close(); } catch { }
        }

        private async Task ListenLoop(CancellationToken ct)
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add("http://localhost:" + Port + "/");
            try
            {
                _listener.Start();
                while (!ct.IsCancellationRequested)
                {
                    var ctx = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequest(ctx));
                }
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
        }

        private async Task HandleRequest(HttpListenerContext ctx)
        {
            try
            {
                // Token auth check
                var authHeader = ctx.Request.Headers["Authorization"];
                if (string.IsNullOrEmpty(authHeader) || authHeader != "Bearer " + AuthToken)
                {
                    ctx.Response.StatusCode = 401;
                    ctx.Response.ContentType = "application/json";
                    var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { error = "Unauthorized" }));
                    ctx.Response.ContentLength64 = bytes.Length;
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.OutputStream.Close();
                    return;
                }

                var url = ctx.Request.Url.LocalPath;
                var method = ctx.Request.HttpMethod;

                string response;
                string contentType = "application/json";

                if (url == "/" || url == "/index.html")
                {
                    response = GetIndexHtml();
                    contentType = "text/html";
                }
                else if (url == "/api/tasks" && method == "GET")
                    response = GetTasksJson();
                else if (url == "/api/tasks" && method == "POST")
                    response = AddTaskJson(ctx.Request);
                else if (url == "/api/tasks/delete" && method == "POST")
                    response = DeleteTaskJson(ctx.Request);
                else if (url == "/api/memory" && method == "GET")
                    response = GetMemoryJson(ctx.Request);
                else if (url == "/api/chat" && method == "POST")
                    response = await ChatJson(ctx.Request);
                else if (url == "/api/system" && method == "GET")
                    response = GetSystemJson();
                else if (url == "/api/preferences" && method == "GET")
                    response = GetPreferencesJson();
                else if (url == "/api/preferences" && method == "POST")
                    response = SetPreferenceJson(ctx.Request);
                else
                {
                    response = JsonSerializer.Serialize(new { error = "Not found" });
                    ctx.Response.StatusCode = 404;
                }

                var respBytes = Encoding.UTF8.GetBytes(response);
                ctx.Response.ContentType = contentType + "; charset=utf-8";
                ctx.Response.ContentLength64 = respBytes.Length;
                ctx.Response.OutputStream.Write(respBytes, 0, respBytes.Length);
                ctx.Response.OutputStream.Close();
            }
            catch (Exception ex)
            {
                try
                {
                    var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { error = ex.Message }));
                    ctx.Response.StatusCode = 500;
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.OutputStream.Close();
                }
                catch { }
            }
        }

        private string GetIndexHtml()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html><head><meta charset='utf-8'><title>YZYF Bot</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body{background:#121518;color:#e8edf2;font-family:Segoe UI;margin:0}");
            sb.AppendLine(".sidebar{width:200px;background:#1b1f24;float:left;height:100vh;padding:24px}");
            sb.AppendLine(".sidebar h2{color:#50c878;margin-top:0}");
            sb.AppendLine(".sidebar a{display:block;color:#e8edf2;padding:12px;text-decoration:none;border-radius:6px;margin:6px 0}");
            sb.AppendLine(".sidebar a:hover{background:#2a3138}");
            sb.AppendLine(".main{margin-left:200px;padding:24px}");
            sb.AppendLine(".card{background:#1b1f24;border-radius:8px;padding:20px;margin-bottom:16px}");
            sb.AppendLine(".btn{background:#2a7d4f;color:white;border:none;padding:8px 16px;border-radius:4px;cursor:pointer;font-weight:bold}");
            sb.AppendLine(".btn:hover{background:#3a9d6f}");
            sb.AppendLine("input{background:#1b1f24;color:#e8edf2;border:1px solid #2a3138;padding:8px;border-radius:4px}");
            sb.AppendLine("table{width:100%;border-collapse:collapse}");
            sb.AppendLine("th,td{padding:8px;text-align:left;border-bottom:1px solid #2a3138}");
            sb.AppendLine("</style></head><body>");
            sb.AppendLine("<div class='sidebar'><h2>YZYF Bot</h2><a href='#' onclick='loadTasks()'>任务管理</a><a href='#' onclick='loadMemory()'>对话记忆</a><a href='#' onclick='loadSystem()'>系统状态</a></div>");
            sb.AppendLine("<div class='main'>");
            sb.AppendLine("<div class='card'><h2>任务管理 <button class='btn' onclick='addTask()'>新建任务</button></h2><div id='tasks'></div></div>");
            sb.AppendLine("<div class='card'><h2>对话 <input id='chatInput' placeholder='输入消息...' style='width:60%'><button class='btn' onclick='sendChat()'>发送</button></h2><div id='chatLog' style='height:200px;overflow-y:auto;border:1px solid #2a3138;padding:8px;margin-top:8px'></div></div>");
            sb.AppendLine("<div class='card'><h2>系统状态</h2><div id='sysInfo'>加载中...</div></div>");
            sb.AppendLine("<div class='card'><h2>偏好设置</h2><div id='prefs'></div></div>");
            sb.AppendLine("</div>");
            sb.AppendLine("<script>");
            sb.AppendLine("function loadTasks(){fetch('/api/tasks').then(r=>r.json()).then(d=>{var h='<table><tr><th>名称</th><th>调度</th><th>状态</th><th>操作</th></tr>';d.forEach(function(t){h+='<tr><td>'+t.name+'</td><td>'+t.schedule+'</td><td>'+t.status+'</td><td><button onclick='delTask(\"'+t.id+'\\')'>删除</button></td></tr>'});h+='</table>';document.getElementById('tasks').innerHTML=h})}");
            sb.AppendLine("function addTask(){var name=prompt('任务名称'),schedule=prompt('调度'),cmd=prompt('命令'),lang=prompt('语言','cmd');if(!name)return;fetch('/api/tasks',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({name:name,schedule:schedule,command:cmd,language:lang})}).then(loadTasks)}");
            sb.AppendLine("function delTask(id){fetch('/api/tasks/delete',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({id:id})}).then(loadTasks)}");
            sb.AppendLine("function loadMemory(){fetch('/api/memory?limit=20').then(r=>r.json()).then(d=>{var h='';d.forEach(function(m){h+='<div style=\"margin:4px 0\"><b>记忆:</b> '+m.content+'</div>'});document.getElementById('chatLog').innerHTML=h}).catch(function(){})}");
            sb.AppendLine("function loadSystem(){fetch('/api/system').then(r=>r.json()).then(d=>{document.getElementById('sysInfo').innerHTML='OS: '+d.os+'<br>CPU: '+d.cpu+'<br>内存总量: '+(d.totalMemory/1073741824).toFixed(1)+' GB<br>运行时间: '+d.uptime})}");
            sb.AppendLine("function getPrefs(){fetch('/api/preferences').then(r=>r.json()).then(d=>{var h='';for(var k in d){h+='<div style=\"margin:4px 0\"><b>'+k+':</b> '+d[k]+'</div>'}document.getElementById('prefs').innerHTML=h})}");
            sb.AppendLine("function sendChat(){var input=document.getElementById('chatInput'),msg=input.value;if(!msg)return;input.value='';fetch('/api/chat',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({message:msg})}).then(r=>r.json()).then(d=>{document.getElementById('chatLog').innerHTML+='<div style=\"margin:4px 0\"><b>你:</b> '+msg+'</div><div style=\"margin:4px 0;color:#50c878\"><b>AI:</b> '+d.reply+'</div>';document.getElementById('chatLog').scrollTop=999999})}");
            sb.AppendLine("loadTasks();loadSystem();getPrefs();");
            sb.AppendLine("</script></body></html>");
            return sb.ToString();
        }

        private string GetTasksJson()
        {
            var tasks = _memory.GetTasks();
            return JsonSerializer.Serialize(tasks.ConvertAll(t => new Dictionary<string, object>
            {
                ["id"] = t["id"],
                ["name"] = t["name"],
                ["schedule"] = t["schedule"],
                ["command"] = t["command"],
                ["language"] = t["language"],
                ["enabled"] = Convert.ToBoolean(t["enabled"]),
                ["created"] = t["created"],
                ["lastRun"] = t["last_run"],
                ["runCount"] = Convert.ToInt32(t["run_count"]),
                ["lastResult"] = t["last_result"],
                ["status"] = t["status"]
            }));
        }

        private string AddTaskJson(HttpListenerRequest req)
        {
            using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
            var body = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
            if (body == null || !body.TryGetValue("name", out var n) || string.IsNullOrEmpty(n))
                return JsonSerializer.Serialize(new { error = "invalid body: name is required" });

            var id = Guid.NewGuid().ToString("N").Substring(0, 8);
            _memory.UpsertTask(id, n,
                body.TryGetValue("schedule", out var s) ? (s ?? "once") : "once",
                body.TryGetValue("command", out var c) ? (c ?? "") : "",
                body.TryGetValue("language", out var l) ? (l ?? "cmd") : "cmd",
                true);
            return JsonSerializer.Serialize(new { id, success = true });
        }

        private string DeleteTaskJson(HttpListenerRequest req)
        {
            using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
            var body = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
            if (body == null || !body.TryGetValue("id", out var delId) || string.IsNullOrEmpty(delId))
                return JsonSerializer.Serialize(new { error = "invalid body: id is required" });
            _memory.DeleteTask(delId);
            return JsonSerializer.Serialize(new { success = true });
        }

        private string GetMemoryJson(HttpListenerRequest req)
        {
            var limit = 20;
            if (!int.TryParse(req.QueryString["limit"], out var parsed) || parsed <= 0 || parsed > 200) parsed = limit;
            var memories = _memory.GetRecentMemories(parsed, null);
            return JsonSerializer.Serialize(memories.ConvertAll(m => new Dictionary<string, string> { ["content"] = m }));
        }

        private async Task<string> ChatJson(HttpListenerRequest req)
        {
            using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
            var body = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
            if (body == null || !body.TryGetValue("message", out var msg) || string.IsNullOrEmpty(msg))
                return JsonSerializer.Serialize(new { error = "invalid body: message is required" });

            var sysPrompt = _memory.GetPreference("system_prompt", "You are YZYF Bot.");
            var history = _memory.GetRecentMemories(10, null);
            var reply = await _ai.ChatAsync(sysPrompt, msg, history);
            _memory.AddMemory("user", msg, null);
            _memory.AddMemory("assistant", reply, null);
            return JsonSerializer.Serialize(new { reply });
        }

        private string GetSystemJson()
        {
            var psi = new ProcessStartInfo("wmic", "cpu get Name /value")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            var cpu = "Unknown";
            try
            {
                using var p = Process.Start(psi);
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(3000);
                var match = System.Text.RegularExpressions.Regex.Match(output, @"Name=(.+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success) cpu = match.Groups[1].Value.Trim();
            }
            catch { }

            // 真实系统内存（非托管堆）与系统开机时间
            long totalMemory = 0;
            string uptime = "N/A";
            try
            {
                var searcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, LastBootUpTime FROM Win32_OperatingSystem");
                var mo = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (mo != null)
                {
                    if (mo["TotalVisibleMemorySize"] != null)
                        totalMemory = Convert.ToInt64(mo["TotalVisibleMemorySize"]) * 1024;
                    if (mo["LastBootUpTime"] != null)
                    {
                        var up = DateTime.Now - ManagementDateTimeConverter.ToDateTime(mo["LastBootUpTime"].ToString());
                        uptime = (int)up.TotalDays + "天 " + up.Hours + "时 " + up.Minutes + "分";
                    }
                }
            }
            catch { }
            if (totalMemory <= 0) totalMemory = GC.GetTotalMemory(false); // 兜底：查询失败时退回托管堆数值
            if (uptime == "N/A") uptime = TimeSpan.FromMilliseconds(Environment.TickCount).ToString(@"d\d hh\h mm\m");

            return JsonSerializer.Serialize(new
            {
                os = Environment.OSVersion.VersionString,
                cpu,
                totalMemory,
                uptime
            });
        }

        private string GetPreferencesJson()
        {
            return JsonSerializer.Serialize(_memory.GetAllPreferences());
        }

        private string SetPreferenceJson(HttpListenerRequest req)
        {
            using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
            var body = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
            if (body == null || !body.TryGetValue("key", out var key) || string.IsNullOrEmpty(key))
                return JsonSerializer.Serialize(new { error = "invalid body: key is required" });
            _memory.SetPreference(key, body.TryGetValue("value", out var v) ? (v ?? "") : "");
            return JsonSerializer.Serialize(new { success = true });
        }

        public void Dispose()
        {
            Stop();
            _cts?.Dispose();
        }
    }
}
