using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;

namespace YzyfBot.Core.Agent
{
    /// <summary>AI接入层：支持云端API + 本地Ollama双通道</summary>
    public class AiGateway
    {
        private readonly HttpClient _http;
        private string _mode = "none"; // cloud | ollama | none
        private string _apiKey = "";
        private string _apiEndpoint = "https://api.openai.com/v1/chat/completions";
        private string _ollamaEndpoint = "http://localhost:11434/api/generate";
        private string _ollamaModel = "qwen2.5:7b";
        private string _cloudModel = "gpt-4o-mini";

        public string Mode => _mode;
        public string CloudModel { get => _cloudModel; set => _cloudModel = value; }
        public string OllamaModel { get => _ollamaModel; set => _ollamaModel = value; }

        public AiGateway()
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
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

        public void Disable()
        {
            _mode = "none";
        }

        public async Task<string> ChatAsync(string systemPrompt, string userMessage, List<string> history)
        {
            if (_mode == "none") return "[AI未配置] 请在设置中配置AI模型（云端API或本地Ollama）";

            try
            {
                if (_mode == "cloud") return await ChatCloudAsync(systemPrompt, userMessage, history);
                if (_mode == "ollama") return await ChatOllamaAsync(systemPrompt, userMessage, history);
            }
            catch (Exception ex)
            {
                return "[AI调用失败] " + ex.Message;
            }
            return "[未知模式]";
        }

        private async Task<string> ChatCloudAsync(string systemPrompt, string userMessage, List<string> history)
        {
            var messages = new List<object>();
            if (!string.IsNullOrEmpty(systemPrompt))
                messages.Add(new { role = "system", content = systemPrompt });
            if (history != null)
            {
                foreach (var h in history)
                    messages.Add(new { role = "user", content = h });
            }
            messages.Add(new { role = "user", content = userMessage });

            var body = new
            {
                model = _cloudModel,
                messages = messages,
                max_tokens = 1024,
                temperature = 0.7
            };

            var json = JsonSerializer.Serialize(body);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var req = new HttpRequestMessage(HttpMethod.Post, _apiEndpoint) { Content = content };
            req.Headers.Add("Authorization", "Bearer " + _apiKey);

            var resp = await _http.SendAsync(req);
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

            var body = new
            {
                model = _ollamaModel,
                prompt = sb.ToString(),
                stream = false,
                options = new { temperature = 0.7 }
            };

            var json = JsonSerializer.Serialize(body);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var resp = await _http.PostAsync(_ollamaEndpoint, content);
            var respJson = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(respJson);
            return doc.RootElement.GetProperty("response").GetString() ?? "";
        }

        public async Task<bool> TestConnectionAsync()
        {
            try
            {
                if (_mode == "cloud")
                {
                    var body = new { model = _cloudModel, messages = new[] { new { role = "user", content = "ping" } }, max_tokens = 5 };
                    var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                    var req = new HttpRequestMessage(HttpMethod.Post, _apiEndpoint) { Content = content };
                    req.Headers.Add("Authorization", "Bearer " + _apiKey);
                    var resp = await _http.SendAsync(req);
                    return resp.IsSuccessStatusCode;
                }
                if (_mode == "ollama")
                {
                    var resp = await _http.GetAsync(_ollamaEndpoint.Replace("/api/generate", "/api/tags"));
                    return resp.IsSuccessStatusCode;
                }
            }
            catch { }
            return false;
        }
    }
}
