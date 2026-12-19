using System;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.Wpf;

namespace YzyfBot.Core.Agent.Browser
{
    /// <summary>Chromium-based browser automation (replaces IE WebBrowser).</summary>
    public class CefSharpBrowser : IDisposable
    {
        private ChromiumWebBrowser _browser;
        private bool _initialized;

        /// <summary>Initialize CEF (call once at startup).</summary>
        public void Initialize()
        {
            if (_initialized) return;
            if (!Cef.IsInitialized)
            {
                var settings = new CefSettings
                {
                    CachePath = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "YzyfBot", "cef_cache")
                };
                Cef.Initialize(settings);
            }
            _initialized = true;
        }

        /// <summary>Create the browser instance for a WPF host.</summary>
        public ChromiumWebBrowser Create(string url = "https://www.baidu.com")
        {
            Initialize();
            _browser = new ChromiumWebBrowser(url);
            _browser.AddressChanged += (s, e) => { };
            return _browser;
        }

        public ChromiumWebBrowser Instance => _browser;

        public async Task<string> NavigateAsync(string url)
        {
            if (_browser == null) return "Browser not created.";
            await _browser.LoadUrlAsync(url);
            return await _browser.GetSourceAsync();
        }

        public async Task<string> GetHtmlAsync()
        {
            if (_browser == null) return "";
            return await _browser.GetSourceAsync();
        }

        public async Task<string> ExecuteJavaScriptAsync(string js)
        {
            if (_browser == null) return "Browser not created.";
            var result = await _browser.EvaluateScriptAsync(js);
            return result.Success ? result.Result?.ToString() ?? "" : "JS error";
        }

        public async Task<string> ClickElementAsync(string selector)
        {
            return await ExecuteJavaScriptAsync(
                $"document.querySelector('{selector}')?.click() ?? 'not found'");
        }

        public async Task<string> FillInputAsync(string selector, string value)
        {
            return await ExecuteJavaScriptAsync(
                $"var el=document.querySelector('{selector}'); if(el){{el.value={System.Text.Json.JsonSerializer.Serialize(value)}; el.dispatchEvent(new Event('input'));}} 'ok'");
        }

        public void Dispose()
        {
            try { _browser?.Dispose(); } catch { }
        }
    }
}
