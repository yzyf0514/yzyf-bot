using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent
{
    /// <summary>Persistent task list with auto-retry on failure.</summary>
    public class TaskRunner : IDisposable
    {
        private readonly string _path;
        private readonly CommandExecutor _exec;
        private readonly List<TaskEntry> _tasks = new();

        public class TaskEntry
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Command { get; set; }
            public string Language { get; set; }
            public int RetryCount { get; set; }
            public int MaxRetries { get; set; } = 3;
            public string LastResult { get; set; }
            public DateTime CreatedAt { get; set; }
            public DateTime? LastRun { get; set; }
        }

        public TaskRunner(CommandExecutor exec)
        {
            _exec = exec;
            _path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "YzyfBot", "tasks.json");
            LoadTasks();
        }

        private void LoadTasks()
        {
            try
            {
                if (File.Exists(_path))
                {
                    var json = File.ReadAllText(_path);
                    var loaded = JsonSerializer.Deserialize<List<TaskEntry>>(json);
                    if (loaded != null) _tasks.Clear();
                    if (loaded != null) _tasks.AddRange(loaded);
                }
            }
            catch { _tasks.Clear(); }
        }

        private void SaveTasks()
        {
            try
            {
                var dir = Path.GetDirectoryName(_path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(_path, JsonSerializer.Serialize(_tasks, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        public List<TaskEntry> GetTasks() => _tasks;

        public async Task<string> RunAsync(string taskId)
        {
            var task = _tasks.Find(t => t.Id == taskId);
            if (task == null) return "Task not found.";

            for (var attempt = 0; attempt <= task.MaxRetries; attempt++)
            {
                try
                {
                    var result = await _exec.ExecuteAsync(task.Command, task.Language, 120);
                    if (result.ExitCode == 0)
                    {
                        task.LastResult = $"OK (attempt {attempt + 1})\n{result.Stdout}";
                        task.LastRun = DateTime.Now;
                        SaveTasks();
                        return task.LastResult;
                    }
                    task.LastResult = $"FAIL (exit {result.ExitCode}) attempt {attempt + 1}: {result.Stderr}";
                }
                catch (Exception ex)
                {
                    task.LastResult = $"ERROR attempt {attempt + 1}: {ex.Message}";
                }
            }
            SaveTasks();
            return task.LastResult ?? "Task failed after all retries.";
        }

        public void AddTask(string name, string command, string language)
        {
            _tasks.Add(new TaskEntry
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = name, Command = command, Language = language,
                CreatedAt = DateTime.Now
            });
            SaveTasks();
        }

        public bool RemoveTask(string id)
        {
            var removed = _tasks.RemoveAll(t => t.Id == id);
            if (removed > 0) SaveTasks();
            return removed > 0;
        }

        public void Dispose() { SaveTasks(); }
    }
}
