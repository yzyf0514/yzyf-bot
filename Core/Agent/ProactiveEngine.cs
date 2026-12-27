using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent
{
    /// <summary>主动研究引擎：轮询检查 + 事件触发双驱动</summary>
    public class ProactiveEngine : IDisposable
    {
        private readonly Timer _timer;
        private readonly MemoryStore _memory;
        private readonly CommandExecutor _exec;
        private bool _disposed;
        private int _pollIntervalSec = 60;

        public event Action<string> AlertRaised;

        public ProactiveEngine(MemoryStore memory, CommandExecutor exec)
        {
            _memory = memory;
            _exec = exec;
            _timer = new Timer(PollLoop, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        }

        public void SetPollInterval(int seconds)
        {
            _pollIntervalSec = Math.Max(10, seconds);
            _timer.Change(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(_pollIntervalSec));
        }

        private async void PollLoop(object state)
        {
            try
            {
                // 1. 检查事件队列
                await CheckEvents();

                // 2. 检查系统资源
                await CheckSystemResources();

                // 3. 检查目录变化
                await CheckDirectoryChanges();

                // 4. 检查进程异常
                await CheckProcessAnomalies();
            }
            catch { }
        }

        private async Task CheckEvents()
        {
            var events = _memory.GetUnprocessedEvents();
            foreach (var evt in events)
            {
                var type = evt["type"]?.ToString();
                var source = evt["source"]?.ToString();
                var data = evt["data"]?.ToString();

                // 事件触发规则
                if (type == "file_created" && source?.Contains("logs") == true)
                {
                    await GenerateAlert("日志文件新增", data, "建议检查日志内容");
                }
                else if (type == "process_exited" && data != null)
                {
                    await GenerateAlert("进程退出", data, "可能需要重启该进程");
                }
                else if (type == "disk_low")
                {
                    await GenerateAlert("磁盘空间不足", data, "请清理磁盘空间");
                }

                _memory.MarkEventProcessed(Convert.ToInt64(evt["id"]));
            }
        }

        private async Task CheckSystemResources()
        {
            try
            {
                var psi = new ProcessStartInfo("wmic", "OS get FreePhysicalMemory /value")
                { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                using var p = Process.Start(psi);
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(3000);

                var match = System.Text.RegularExpressions.Regex.Match(output, @"FreePhysicalMemory=(\d+)");
                if (match.Success)
                {
                    var freeMB = Convert.ToInt64(match.Groups[1].Value) / 1024;
                    if (freeMB < 512) // 低于512MB可用内存
                    {
                        await GenerateAlert("内存不足", $"可用内存仅 {freeMB} MB", "建议关闭部分程序释放内存");
                    }
                }
            }
            catch { }

            // CPU负载检查
            try
            {
                var psi = new ProcessStartInfo("wmic", "cpu get loadpercentage /value")
                { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                using var p = Process.Start(psi);
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(3000);
                var match = System.Text.RegularExpressions.Regex.Match(output, @"LoadPercentage=(\d+)");
                if (match.Success)
                {
                    var load = int.Parse(match.Groups[1].Value);
                    if (load > 90)
                        await GenerateAlert("CPU负载过高", $"CPU使用率 {load}%", "可能存在异常进程");
                }
            }
            catch { }
        }

        private async Task CheckDirectoryChanges()
        {
            // 检查预设监控目录（默认C:\logs）
            var watchDir = _memory.GetPreference("watch_dir", @"C:\logs");
            if (!Directory.Exists(watchDir)) return;

            try
            {
                var files = Directory.GetFiles(watchDir);
                var newest = files.Length > 0
                    ? File.GetLastWriteTime(files[0])
                    : DateTime.MinValue;

                foreach (var f in files)
                {
                    var t = File.GetLastWriteTime(f);
                    if (t > newest) newest = t;
                }

                // 如果最近5分钟内有新文件
                if (newest > DateTime.Now.AddMinutes(-5))
                {
                    var lastCheckStr = _memory.GetPreference("last_file_check", "2000-01-01");
                    if (DateTime.TryParse(lastCheckStr, out var lastCheck))
                    {
                        if (newest > lastCheck)
                        {
                            var newFiles = files.Where(f => File.GetLastWriteTime(f) > lastCheck).ToList();
                            if (newFiles.Count > 0)
                            {
                                await GenerateAlert("目录有新文件",
                                    string.Join(",", newFiles.Select(Path.GetFileName)),
                                    $"目录 {watchDir} 有 {newFiles.Count} 个新文件");
                            }
                        }
                    }
                    _memory.SetPreference("last_file_check", DateTime.Now.ToString("O"));
                }
            }
            catch { }
        }

        private async Task CheckProcessAnomalies()
        {
            try
            {
                var criticalProcs = _memory.GetPreference("watch_processes", "explorer;csrss;wininit").Split(';');
                var running = Process.GetProcesses().Select(p => p.ProcessName.ToLower()).Distinct().ToList();

                foreach (var cp in criticalProcs)
                {
                    if (!string.IsNullOrEmpty(cp) && !running.Contains(cp.ToLower()))
                    {
                        await GenerateAlert("关键进程未运行", cp, "该进程未检测到，可能已崩溃");
                    }
                }
            }
            catch { }
        }

        private async Task GenerateAlert(string title, string detail, string suggestion)
        {
            var jsonData = "{\"title\":\"" + title + "\",\"detail\":\"" + detail + "\",\"suggestion\":\"" + suggestion + "\"}";
            _memory.LogEvent("alert", "proactive", jsonData);
            AlertRaised?.Invoke("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + title + ": " + detail + " | " + suggestion);
        }

        public void WatchDirectory(string path)
        {
            _memory.SetPreference("watch_dir", path);
        }

        public void WatchProcesses(string processList)
        {
            _memory.SetPreference("watch_processes", processList);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
        }
    }
}
