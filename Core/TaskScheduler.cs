using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YzyfBot
{
    public class TaskScheduler : IDisposable
    {
        private readonly List<TaskInfo> _tasks = new();
        private readonly object _lock = new();
        private readonly Timer _timer;
        private readonly CommandExecutor _executor = new();
        private readonly string _dataDir;
        private bool _disposed;

        public TaskScheduler()
        {
            _dataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tasks");
            Directory.CreateDirectory(_dataDir);
            LoadTasks();
            _timer = new Timer(CheckTasks, null, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        }

        private void LoadTasks()
        {
            var file = Path.Combine(_dataDir, "tasks.json");
            try
            {
                if (File.Exists(file))
                {
                    var json = File.ReadAllText(file);
                    var list = JsonSerializer.Deserialize<List<TaskInfo>>(json);
                    if (list != null) lock (_lock) { _tasks.Clear(); _tasks.AddRange(list); }
                }
            }
            catch { }
        }

        public void SaveTasks()
        {
            try
            {
                var json = JsonSerializer.Serialize(_tasks);
                File.WriteAllText(Path.Combine(_dataDir, "tasks.json"), json);
            }
            catch { }
        }

        public List<TaskInfo> GetAllTasks()
        {
            lock (_lock) return _tasks.Select(t => new TaskInfo
            {
                Id = t.Id, Name = t.Name, Schedule = t.Schedule, Command = t.Command,
                Language = t.Language, Enabled = t.Enabled, Created = t.Created,
                LastRun = t.LastRun, RunCount = t.RunCount, LastResult = t.LastResult
            }).ToList();
        }

        public TaskInfo AddTask(string name, string schedule, string command, string language)
        {
            var task = new TaskInfo
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = name, Schedule = schedule, Command = command, Language = language,
                Enabled = true, Created = DateTime.Now
            };
            lock (_lock) _tasks.Add(task);
            SaveTasks();
            return task;
        }

        public bool RemoveTask(string id)
        {
            lock (_lock)
            {
                var removed = _tasks.RemoveAll(t => t.Id == id);
                if (removed > 0) SaveTasks();
                return removed > 0;
            }
        }

        public bool ToggleTask(string id, bool enabled)
        {
            lock (_lock)
            {
                var t = _tasks.FirstOrDefault(x => x.Id == id);
                if (t == null) return false;
                t.Enabled = enabled;
                SaveTasks();
                return true;
            }
        }

        private async void CheckTasks(object state)
        {
            // async void：内部必须吞掉所有异常，否则未处理异常直接终止进程
            try
            {
                List<TaskInfo> snapshot;
                lock (_lock) snapshot = _tasks.Where(t => t.Enabled).ToList();
                foreach (var task in snapshot)
                {
                    if (!ShouldRun(task)) continue;
                    await ExecuteTaskAsync(task);
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(_dataDir, "scheduler-errors.log"), DateTime.Now.ToString("HH:mm:ss") + " " + ex + "\n"); } catch { }
            }
        }

        private bool ShouldRun(TaskInfo task)
        {
            if (task.Schedule == "once") return DateTime.Now - (task.LastRun ?? DateTime.MinValue) > TimeSpan.FromMinutes(5);
            var parts = task.Schedule.Split(new[]{' '}, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return false;
            var timeParts = parts[1].Split(':');
            if (timeParts.Length < 2 || !int.TryParse(timeParts[0], out var h) || !int.TryParse(timeParts[1], out var m)) return false;
            if (task.LastRun.HasValue)
            {
                var lastDate = task.LastRun.Value.Date;
                var nowDate = DateTime.Now.Date;
                if (lastDate == nowDate && task.LastRun.Value.Hour == DateTime.Now.Hour && task.LastRun.Value.Minute == m) return false;
            }
            var now = DateTime.Now;
            if (now.Hour != h || now.Minute != m) return false;
            if (parts[0] == "每天") return true;
            if (parts[0].StartsWith("每周"))
            {
                var dayMap = new Dictionary<string, int> { {"一",1},{"二",2},{"三",3},{"四",4},{"五",5},{"六",6},{"日",0} };
                var chars = parts[0].ToCharArray();
                var dayChar = chars[chars.Length - 1].ToString();
                if (dayMap.TryGetValue(dayChar, out var targetDay))
                    return now.DayOfWeek == (DayOfWeek)targetDay;
                return false;
            }
            if (parts[0].StartsWith("每月"))
            {
                var numStr = parts[0].Substring(2);
                if (!int.TryParse(numStr, out var day)) return false;
                return now.Day == day;
            }
            return false;
        }

        private async Task ExecuteTaskAsync(TaskInfo task)
        {
            var result = await _executor.ExecuteAsync(task.Command, task.Language, 120);
            lock (_lock)
            {
                var t = _tasks.FirstOrDefault(x => x.Id == task.Id);
                if (t != null)
                {
                    t.LastRun = DateTime.Now;
                    t.RunCount++;
                    t.LastResult = "exit=" + result.ExitCode + " " + (result.ExitCode == 0 ? "OK" : "FAIL");
                    SaveTasks();
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
        }
    }
}
