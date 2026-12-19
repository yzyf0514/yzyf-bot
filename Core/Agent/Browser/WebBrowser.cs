using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Text.Json;

namespace YzyfBot.Core.Agent.Browser
{
    /// <summary>AI自主浏览：HttpClient抓取+表单提交+页面解析</summary>
    public class WebBrowser : IDisposable
    {
        private readonly HttpClient _http;
        private readonly Dictionary<string, string> _cookies = new();
        private string _lastUrl = "";
        private string _lastHtml = "";

        public string LastUrl => _lastUrl;
        public string LastHtml => _lastHtml;

        public WebBrowser()
        {
            _http = new HttpClient(new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = true
            });
            _http.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0.0.0 Safari/537.36");
            _http.Timeout = TimeSpan.FromSeconds(30);
        }

        /// <summary>导航到URL并返回页面内容</summary>
        public async Task<string> NavigateAsync(string url)
        {
            var content = await FetchAsync(url);
            _lastUrl = url;
            _lastHtml = content;
            return content;
        }

        /// <summary>POST表单</summary>
        public async Task<string> SubmitFormAsync(string url, Dictionary<string, string> formData, string contentType = "application/x-www-form-urlencoded")
        {
            var formBody = new List<string>();
            foreach (var kv in formData)
                formBody.Add(Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value));
            var body = string.Join("&", formBody);

            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType)
            };
            AddCookies(req);
            var resp = await _http.SendAsync(req);
            var result = await resp.Content.ReadAsStringAsync();
            _lastUrl = url;
            _lastHtml = result;
            return result;
        }

        /// <summary>提取页面中的链接</summary>
        public List<string> ExtractLinks(string html)
        {
            var links = new List<string>();
            var matches = Regex.Matches(html, @"<a\s+href=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            foreach (Match m in matches)
                links.Add(m.Groups[1].Value);
            return links;
        }

        /// <summary>提取页面标题</summary>
        public string ExtractTitle(string html)
        {
            var match = Regex.Match(html, @"<title[^>]*>([^<]+)</title>", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.Trim() : "";
        }

        /// <summary>提取页面正文文本（去除HTML标签）</summary>
        public string ExtractText(string html)
        {
            var text = Regex.Replace(html, @"<script[^>]*>.*?</script>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"<style[^>]*>.*?</style>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"<[^>]+>", " ");
            text = Regex.Replace(text, @"\s+", " ");
            return text.Trim();
        }

        /// <summary>提取表单字段</summary>
        public List<FormField> ExtractFormFields(string html)
        {
            var fields = new List<FormField>();
            var inputMatches = Regex.Matches(html, @"<input[^>]+>", RegexOptions.IgnoreCase);
            foreach (Match m in inputMatches)
            {
                var name = GetAttr(m.Value, "name");
                var type = GetAttr(m.Value, "type");
                var value = GetAttr(m.Value, "value");
                if (!string.IsNullOrEmpty(name))
                    fields.Add(new FormField { Name = name, Type = type ?? "text", Value = value ?? "" });
            }
            return fields;
        }

        /// <summary>设置Cookie</summary>
        public void SetCookie(string name, string value)
        {
            _cookies[name] = value;
        }

        /// <summary>获取Cookie</summary>
        public string GetCookie(string name)
        {
            _cookies.TryGetValue(name, out var v);
            return v;
        }

        private void AddCookies(HttpRequestMessage req)
        {
            if (_cookies.Count > 0)
            {
                var cookieStr = string.Join("; ", _cookies);
                req.Headers.Add("Cookie", cookieStr);
            }
        }

        private async Task<string> FetchAsync(string url)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            AddCookies(req);
            var resp = await _http.SendAsync(req);
            return await resp.Content.ReadAsStringAsync();
        }

        private static string GetAttr(string tag, string attr)
        {
            var match = Regex.Match(tag, attr + @"=""([^""]+)""", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : "";
        }

        public void Dispose() { _http?.Dispose(); }
    }

    public class FormField
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Value { get; set; }
    }
}
