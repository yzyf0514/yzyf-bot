using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;

namespace YzyfBot.Core.Agent
{
    /// <summary>AI接入层：支持云端API + 本地Ollama双通道，内置代理探测（直连失败自动尝试本地代理）</summary>
    public class AiGateway
    {
        private HttpClient _http;
        private string _mode = "none"; // cloud | ollama | none
        private string _apiKey = "";
        private string _apiEndpoint = "https://api.openai.com/v1/chat/completions";
        private string _ollamaEndpoint = "http://localhost:11434/api/generate";
        private string _ollamaModel = "qwen2.5:7b";
        private string _cloudModel = "gpt-4o-mini";

        // 代理支持
        private Uri _explicitProxy;      // Settings 里显式配置
        private Uri _autoProxy;          // 失败后自动探测并缓存
        private readonly object _proxyLock = new();
        private static readonly int[] CommonLocalProxyPorts = { 7890, 7897, 10808, 10809, 1080, 2080, 33210, 8888 };

        public string Mode => _mode;
        public string CloudModel { get => _cloudModel; set => _cloudModel = value; }
        public string OllamaModel { get => _ollamaModel; set => _ollamaModel = value; }
        public string LastError { get; private set; } = "";
        public Uri EffectiveProxy => _explicitProxy ?? _autoProxy;

        public AiGateway()
        {
            _http = CreateHttpClient();
        }

        public void ConfigureCloud(string apiKey, string model, string endpoint)
        {
            _mode = "cloud";
            _apiKey = apiKey;
            _cloudModel = model;
            if (!string.IsNullOrEmpty(endpoint)) _apiEndpoint = endpoint;
        }

        public void ConfigureOllama(string endpoint, string model)
        {
            _mode = "ollama";
            if (!string.IsNullOrEmpty(endpoint)) _ollamaEndpoint = endpoint;
            if (!string.IsNullOrEmpty(model)) _ollamaModel = model;
        }

        /// <summary>显式配置代理（留空走系统代理）。常见本地代理：http://127.0.0.1:7890</summary>
        public void ConfigureProxy(string proxy)
        {
            _explicitProxy = string.IsNullOrWhiteSpace(proxy) ? null : new Uri(proxy);
            _http = CreateHttpClient();
        }

        private HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler();
            // 部分 API 服务（如 api-maas.teleai.com.cn）要求 TLS 1.2+，默认协商旧版会报
            // "无法连接到远程服务器"——显式放开 TLS1.2/1.3
            handler.SslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13;
            var proxy = _explicitProxy ?? _autoProxy;
            if (proxy != null) handler.Proxy = new WebProxy(proxy); // 显式/已探测代理优先
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        }

        /// <summary>Endpoint 规范化：用户常把基址（…/v1）当完整地址存进来，
        /// 自动补全 /chat/completions，避免 404/连接异常</summary>
        private string NormalizeCloudEndpoint()
        {
            var ep = _apiEndpoint?.TrimEnd('/') ?? "";
            if (ep.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return ep;
            if (ep.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return ep + "/chat/completions";
            if (ep.Contains("/v1/")) return ep + "/chat/completions";
            return ep + "/chat/completions";
        }

        private void RebuildHttp()
        {
            _http = CreateHttpClient();
        }

        public void Disable()
        {
            _mode = "none";
        }

        public async Task<string> ChatAsync(string systemPrompt, string userMessage, List<string> history)
        {
            if (_mode == "none") return "[AI not configured]";
            try
            {
                if (_mode == "cloud") return await ChatCloudAsync(systemPrompt, userMessage, history);
                if (_mode == "ollama") return await ChatOllamaAsync(systemPrompt, userMessage, history);
            }
            catch (Exception ex) { LastError = Describe(ex, _mode == "cloud" ? NormalizeCloudEndpoint() : _ollamaEndpoint); return "[AI error] " + LastError; }
            return "[unknown mode]";
        }

        /// <summary>Chat with tools schema. Returns either text or tool_calls JSON.</summary>
        public async Task<string> ChatWithToolsAsync(List<object> messages, string toolsJson)
        {
            if (_mode == "none") return "[AI not configured]";
            try
            {
                if (_mode == "cloud") return await ChatCloudWithToolsAsync(messages, toolsJson);
                if (_mode == "ollama") return await ChatOllamaWithToolsAsync(messages, toolsJson);
            }
            catch (Exception ex) { LastError = Describe(ex, _mode == "cloud" ? NormalizeCloudEndpoint() : _ollamaEndpoint); return "[AI error] " + LastError; }
            return "[unknown mode]";
        }

        /// <summary>把 HttpRequestException/HTTP 状态码/响应体转成可行动的中文说明（含实际请求的 URL）</summary>
        internal static string Describe(Exception ex, string url)
        {
            if (ex is HttpRequestException)
            {
                var detail = ex.InnerException?.Message ?? ex.Message;
                return "请求发送失败（URL: " + url + "）：" + detail +
                    "。若为直连不通，可尝试在 Settings 填写本地代理（如 http://127.0.0.1:7890）；新版会在直连失败时自动探测本地代理。";
            }
            return ex.Message;
        }

        // ── 请求发送：直连/显式代理失败后，自动探测本地代理并重试一次 ──
        private async Task<HttpResponseMessage> SendWithFallbackAsync(Func<HttpRequestMessage> factory, string url)
        {
            HttpResponseMessage resp = null;
            Exception lastEx = null;
            try
            {
                resp = await _http.SendAsync(factory());
            }
            catch (HttpRequestException ex) { lastEx = ex; }

            if (resp != null) return resp;

            // 直连失败：探测本地代理（环境变量里声明的代理 + 常见本地代理端口）
            var proxy = DiscoverLocalProxy();
            if (proxy != null)
            {
                RebuildHttp(); // 换代理重建 HttpClient
                try { return await _http.SendAsync(factory()); }
                catch (HttpRequestException ex) { lastEx = ex; }
            }
            throw lastEx ?? new HttpRequestException("unknown network failure (URL: " + url + ")");
        }

        /// <summary>探测可用代理：优先环境变量声明的，再逐个探测常见本地代理端口（每次 600ms）</summary>
        private Uri DiscoverLocalProxy()
        {
            lock (_proxyLock)
            {
                if (_autoProxy != null) return _autoProxy;
                foreach (var name in new[] { "HTTPS_PROXY", "https_proxy", "HTTP_PROXY", "http_proxy", "ALL_PROXY", "all_proxy" })
                {
                    var v = Environment.GetEnvironmentVariable(name);
                    if (!string.IsNullOrWhiteSpace(v) && Uri.TryCreate(v, UriKind.Absolute, out var u) && ProbePort(u))
                    {
                        _autoProxy = u;
                        return u;
                    }
                }
                foreach (var port in CommonLocalProxyPorts)
                {
                    var u = new Uri("http://127.0.0.1:" + port);
                    if (ProbePort(u))
                    {
                        _autoProxy = u;
                        return u;
                    }
                }
                return null;
            }
        }

        private static bool ProbePort(Uri proxy)
        {
            try
            {
                using var client = new System.Net.Sockets.TcpClient();
                var ar = client.BeginConnect(proxy.Host, proxy.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(600)) return false;
                client.EndConnect(ar);
                return true;
            }
            catch { return false; }
        }

        private async Task<string> ChatCloudWithToolsAsync(List<object> messages, string toolsJson)
        {
            var json = JsonSerializer.Serialize(new
            {
                model = _cloudModel,
                messages = messages,
                tools = JsonDocument.Parse(toolsJson),
                tool_choice = "auto",
                max_tokens = 1024,
                temperature = 0.7
            });
            var resp = await SendWithFallbackAsync(() =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, NormalizeCloudEndpoint())
                { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                req.Headers.Add("Authorization", "Bearer " + _apiKey);
                return req;
            }, _apiEndpoint);
            CheckCloudResponse(resp);
            var respJson = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(respJson);
            var msg = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
            // If tool_calls present, return raw JSON for AgentLoop to parse
            if (msg.TryGetProperty("tool_calls", out var toolCalls))
                return "tool_call:" + toolCalls.GetRawText();
            return msg.GetProperty("content").GetString() ?? "";
        }

        private async Task<string> ChatOllamaWithToolsAsync(List<object> messages, string toolsJson)
        {
            var sb = new StringBuilder();
            foreach (var m in messages) sb.AppendLine(JsonSerializer.Serialize(m));
            sb.AppendLine("Available tools:\n" + toolsJson);
            sb.AppendLine("If you need to use a tool, respond with 'tool_call:{...}' JSON. Otherwise respond with your answer.");

            var json = JsonSerializer.Serialize(new
            {
                model = _ollamaModel,
                prompt = sb.ToString(),
                stream = false,
                options = new { temperature = 0.7 }
            });
                var resp = await SendWithFallbackAsync(() =>                 new HttpRequestMessage(HttpMethod.Post, _ollamaEndpoint)
                { Content = new StringContent(json, Encoding.UTF8, "application/json") },
                _ollamaEndpoint);
            var respJson = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(respJson);
            return doc.RootElement.GetProperty("response").GetString() ?? "";
        }

        private async Task<string> ChatCloudAsync(string systemPrompt, string userMessage, List<string> history)
        {
            var messages = new List<object>();
            if (!string.IsNullOrEmpty(systemPrompt))
                messages.Add(new { role = "system", content = systemPrompt });
            if (history != null)
            {
                foreach (var h in history)
                {
                    // 与 AgentLoop.BuildMessages 一致的 User:/Bot: 前缀解析；
                    // 无前缀的裸内容保持旧的"全部按 user"语义（HTTP/BotManager 传入的就是裸内容）
                    var idx = h.IndexOf(": ");
                    if (idx > 0 && h.Substring(0, idx) == "User")
                        messages.Add(new { role = "user", content = h.Substring(idx + 2) });
                    else
                        messages.Add(new { role = "user", content = h });
                }
            }
            messages.Add(new { role = "user", content = userMessage });

            var json = JsonSerializer.Serialize(new
            {
                model = _cloudModel,
                messages = messages,
                max_tokens = 1024,
                temperature = 0.7
            });
            var resp = await SendWithFallbackAsync(() =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, NormalizeCloudEndpoint())
                { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                req.Headers.Add("Authorization", "Bearer " + _apiKey);
                return req;
            }, _apiEndpoint);
            CheckCloudResponse(resp);
            var respJson = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(respJson);
            return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
        }

        private async Task<string> ChatOllamaAsync(string systemPrompt, string userMessage, List<string> history)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(systemPrompt))
                sb.AppendLine(systemPrompt);
            if (history != null)
                foreach (var h in history) sb.AppendLine(h);
            sb.AppendLine(userMessage);

            var json = JsonSerializer.Serialize(new
            {
                model = _ollamaModel,
                prompt = sb.ToString(),
                stream = false,
                options = new { temperature = 0.7 }
            });
                var resp = await SendWithFallbackAsync(() =>                 new HttpRequestMessage(HttpMethod.Post, _ollamaEndpoint)
                { Content = new StringContent(json, Encoding.UTF8, "application/json") },
                _ollamaEndpoint);
            var respJson = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(respJson);
            return doc.RootElement.GetProperty("response").GetString() ?? "";
        }

        /// <summary>云端请求失败时抛带状态码+响应体片段的可行动异常</summary>
        private static void CheckCloudResponse(HttpResponseMessage resp)
        {
            if (resp.IsSuccessStatusCode) return;
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var snippet = body.Length > 200 ? body.Substring(0, 200) : body;
            throw new InvalidOperationException(
                "云端 AI 返回 HTTP " + (int)resp.StatusCode + " " + resp.StatusCode +
                "：" + snippet +
                (resp.StatusCode == HttpStatusCode.Unauthorized
                    ? "（API Key 无效或接口路径不对，请检查 Settings 里的 Key 与 Endpoint）"
                    : resp.StatusCode == HttpStatusCode.NotFound
                        ? "（Endpoint 地址不存在，请确认是否为完整的 …/v1/chat/completions 地址）"
                        : ""));
        }

        /// <summary>连接自检：真实发一次最小请求，返回可读结果（供 Settings 的测试按钮）</summary>
        public async Task<string> TestConnectionAsync()
        {
            if (_mode == "none") return "AI 未配置（provider=none）";
            var url = _mode == "cloud" ? NormalizeCloudEndpoint() : _ollamaEndpoint;
            try
            {
                var bodyJson = _mode == "cloud"
                    ? JsonSerializer.Serialize(new { model = _cloudModel, messages = new[] { new { role = "user", content = "ping" } }, max_tokens = 5 })
                    : JsonSerializer.Serialize(new { model = _ollamaModel, prompt = "ping", stream = false });
                var resp = await SendWithFallbackAsync(() =>
                    new HttpRequestMessage(HttpMethod.Post, url)
                    { Content = new StringContent(bodyJson, Encoding.UTF8, "application/json") },
                    url);
                if (resp.IsSuccessStatusCode)
                {
                    var usedProxy = EffectiveProxy != null ? " · 代理 " + EffectiveProxy : " · 直连";
                    return "连接成功（HTTP 200" + usedProxy + "）";
                }
                var errBody = await resp.Content.ReadAsStringAsync();
                return "HTTP " + (int)resp.StatusCode + " " + resp.StatusCode + "：" + (errBody.Length > 150 ? errBody.Substring(0, 150) : errBody);
            }
            catch (Exception ex) { return Describe(ex, url); }
        }
    }
}
