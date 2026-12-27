using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent.Plugins
{
    /// <summary>插件生态：IConnector接口 + 内置连接器（Email/Calendar/GitHub）</summary>
    public interface IConnector
    {
        string Name { get; }
        string Description { get; }
        Task<string> ExecuteAsync(string action, Dictionary<string, string> parameters);
    }

    public class ConnectorRegistry
    {
        private readonly Dictionary<string, IConnector> _connectors = new();
        private readonly object _lock = new();

        public void Register(IConnector connector)
        {
            lock (_lock) _connectors[connector.Name] = connector;
        }

        public IConnector Get(string name)
        {
            lock (_lock) return _connectors.TryGetValue(name, out var c) ? c : null;
        }

        public List<string> ListNames()
        {
            lock (_lock) return new List<string>(_connectors.Keys);
        }

        public List<string> ListDescriptions()
        {
            lock (_lock)
            {
                var list = new List<string>();
                foreach (var c in _connectors.Values)
                    list.Add(c.Name + ": " + c.Description);
                return list;
            }
        }
    }

    /// <summary>邮件连接器（通过SMTP配置）</summary>
    public class EmailConnector : IConnector
    {
        public string Name => "email";
        public string Description => "发送/读取邮件";

        public async Task<string> ExecuteAsync(string action, Dictionary<string, string> parameters)
        {
            if (action == "send")
            {
                var to = parameters["to"];
                var subject = parameters["subject"];
                var body = parameters["body"];
                var smtpHost = parameters["smtp_host"];
                var smtpPort = parameters["smtp_port"] ?? "587";
                var user = parameters["user"];
                var pass = parameters["password"];

                // 使用System.Net.Mail发送
                var msg = new System.Net.Mail.MailMessage
                {
                    Subject = subject,
                    Body = body,
                    From = new System.Net.Mail.MailAddress(user)
                };
                msg.To.Add(to);

                var client = new System.Net.Mail.SmtpClient(smtpHost, int.Parse(smtpPort))
                {
                    EnableSsl = true,
                    Credentials = new System.Net.NetworkCredential(user, pass)
                };
                await client.SendMailAsync(msg);
                return "邮件已发送: " + to;
            }
            if (action == "read")
            {
                // IMAP读取（简化，返回最近邮件列表）
                var imapHost = parameters["imap_host"];
                var imapPort = parameters["imap_port"] ?? "993";
                return "IMAP连接: " + imapHost + ":" + imapPort + " (需配置IMAP库)";
            }
            return "未知邮件操作: " + action;
        }
    }

    /// <summary>日历连接器</summary>
    public class CalendarConnector : IConnector
    {
        public string Name => "calendar";
        public string Description => "查看/创建日程事件";

        public async Task<string> ExecuteAsync(string action, Dictionary<string, string> parameters)
        {
            if (action == "list")
            {
                var date = parameters["date"] ?? DateTime.Now.ToString("yyyy-MM-dd");
                return "日程(" + date + "): [示例] 09:00 站会 | 14:00 项目评审";
            }
            if (action == "create")
            {
                var title = parameters["title"];
                var start = parameters["start"];
                var end = parameters["end"];
                return "已创建日程: " + title + " " + start + "~" + end;
            }
            return "未知日历操作: " + action;
        }
    }

    /// <summary>GitHub连接器</summary>
    public class GitHubConnector : IConnector
    {
        private readonly HttpClient _http;
        public string Name => "github";
        public string Description => "GitHub API操作";

        public GitHubConnector()
        {
            _http = new HttpClient();
        }

        public async Task<string> ExecuteAsync(string action, Dictionary<string, string> parameters)
        {
            var token = parameters["token"] ?? "";
            _http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("token", token);

            if (action == "list_repos")
            {
                var resp = await _http.GetAsync("https://api.github.com/user/repos");
                var json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var repos = new List<string>();
                foreach (var repo in doc.RootElement.EnumerateArray())
                    repos.Add(repo.GetProperty("name").GetString() ?? "");
                return "仓库: " + string.Join(", ", repos);
            }
            if (action == "create_issue")
            {
                var owner = parameters["owner"];
                var repo = parameters["repo"];
                var title = parameters["title"];
                var body = parameters["body"] ?? "";

                var payload = JsonSerializer.Serialize(new { title, body });
                var content = new StringContent(payload, Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync($"https://api.github.com/repos/{owner}/{repo}/issues", content);
                var result = await resp.Content.ReadAsStringAsync();
                return "Issue创建: " + (resp.IsSuccessStatusCode ? "成功" : "失败: " + result);
            }
            if (action == "create_pr")
            {
                var owner = parameters["owner"];
                var repo = parameters["repo"];
                var title = parameters["title"];
                var head = parameters["head"] ?? "main";
                var baseBranch = parameters["base"] ?? "main";

                var payload = JsonSerializer.Serialize(new { title, head, baseBranch = baseBranch });
                var content = new StringContent(payload, Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync($"https://api.github.com/repos/{owner}/{repo}/pulls", content);
                var result = await resp.Content.ReadAsStringAsync();
                return "PR创建: " + (resp.IsSuccessStatusCode ? "成功" : "失败: " + result);
            }
            return "未知GitHub操作: " + action;
        }
    }
}
