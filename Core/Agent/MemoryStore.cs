using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace YzyfBot.Core.Agent
{
    public class MemoryStore : IDisposable
    {
        private SqliteConnection _conn;
        public string DbPath { get; }
        public bool IsAvailable { get { return _conn != null; } }

        public MemoryStore()
        {
            DbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "memory", "yzyfbot.db");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DbPath));
                _conn = new SqliteConnection("Data Source=" + DbPath);
                _conn.Open();
                InitSchema();
            }
            catch { _conn = null; }
        }

        private void InitSchema()
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS tasks (id TEXT PRIMARY KEY, name TEXT, schedule TEXT, command TEXT, language TEXT, enabled INTEGER DEFAULT 1, created TEXT, last_run TEXT, run_count INTEGER DEFAULT 0, last_result TEXT, status TEXT DEFAULT 'pending');
                CREATE TABLE IF NOT EXISTS memories (id INTEGER PRIMARY KEY AUTOINCREMENT, role TEXT, content TEXT, task_id TEXT, created TEXT);
                CREATE TABLE IF NOT EXISTS preferences (key TEXT PRIMARY KEY, value TEXT, updated TEXT);
                CREATE TABLE IF NOT EXISTS events (id INTEGER PRIMARY KEY AUTOINCREMENT, type TEXT, source TEXT, data TEXT, created TEXT, processed INTEGER DEFAULT 0)";
            cmd.ExecuteNonQuery();
        }

        public List<Dictionary<string, object>> GetTasks()
        {
            if (_conn == null) return new List<Dictionary<string, object>>();
            var result = new List<Dictionary<string, object>>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM tasks ORDER BY created DESC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var d = new Dictionary<string, object>();
                for (int i = 0; i < reader.FieldCount; i++) d[reader.GetName(i)] = reader.GetValue(i);
                result.Add(d);
            }
            return result;
        }

        public void UpsertTask(string id, string name, string schedule, string command, string language, bool enabled)
        {
            if (_conn == null) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"INSERT OR REPLACE INTO tasks (id,name,schedule,command,language,enabled,created) VALUES (@id,@name,@schedule,@command,@language,@enabled,@created)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", name);
            cmd.Parameters.AddWithValue("@schedule", schedule);
            cmd.Parameters.AddWithValue("@command", command);
            cmd.Parameters.AddWithValue("@language", language);
            cmd.Parameters.AddWithValue("@enabled", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("@created", DateTime.Now.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        public bool DeleteTask(string id)
        {
            if (_conn == null) return false;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM tasks WHERE id=@id";
            cmd.Parameters.AddWithValue("@id", id);
            return cmd.ExecuteNonQuery() > 0;
        }

        public void UpdateTaskResult(string id, int exitCode, string result)
        {
            if (_conn == null) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"UPDATE tasks SET last_run=@lr, run_count=run_count+1, last_result=@res, status=@st WHERE id=@id";
            cmd.Parameters.AddWithValue("@lr", DateTime.Now.ToString("O"));
            cmd.Parameters.AddWithValue("@res", result);
            cmd.Parameters.AddWithValue("@st", exitCode == 0 ? "completed" : "failed");
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }

        public void AddMemory(string role, string content, string taskId)
        {
            if (_conn == null) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO memories (role,content,task_id,created) VALUES (@r,@c,@t,@cr)";
            cmd.Parameters.AddWithValue("@r", role);
            cmd.Parameters.AddWithValue("@c", content);
            cmd.Parameters.AddWithValue("@t", (object)taskId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@cr", DateTime.Now.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        public List<string> GetRecentMemories(int limit, string taskId)
        {
            if (_conn == null) return new List<string>();
            var result = new List<string>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = taskId != null
                ? "SELECT content FROM memories WHERE task_id=@t ORDER BY id DESC LIMIT @l"
                : "SELECT content FROM memories ORDER BY id DESC LIMIT @l";
            if (taskId != null) cmd.Parameters.AddWithValue("@t", taskId);
            cmd.Parameters.AddWithValue("@l", limit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) result.Add(reader.GetString(0));
            result.Reverse();
            return result;
        }

        public void SetPreference(string key, string value)
        {
            if (_conn == null) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"INSERT OR REPLACE INTO preferences (key,value,updated) VALUES (@k,@v,@u)";
            cmd.Parameters.AddWithValue("@k", key);
            cmd.Parameters.AddWithValue("@v", value);
            cmd.Parameters.AddWithValue("@u", DateTime.Now.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        public string GetPreference(string key, string defaultVal = "")
        {
            if (_conn == null) return defaultVal;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM preferences WHERE key=@k";
            cmd.Parameters.AddWithValue("@k", key);
            return cmd.ExecuteScalar()?.ToString() ?? defaultVal;
        }

        public Dictionary<string, string> GetAllPreferences()
        {
            if (_conn == null) return new Dictionary<string, string>();
            var d = new Dictionary<string, string>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT key,value FROM preferences";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) d[reader.GetString(0)] = reader.GetString(1);
            return d;
        }

        public void LogEvent(string type, string source, string data)
        {
            if (_conn == null) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO events (type,source,data,created) VALUES (@t,@s,@d,@c)";
            cmd.Parameters.AddWithValue("@t", type);
            cmd.Parameters.AddWithValue("@s", source);
            cmd.Parameters.AddWithValue("@d", data);
            cmd.Parameters.AddWithValue("@c", DateTime.Now.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        public List<Dictionary<string, object>> GetUnprocessedEvents()
        {
            if (_conn == null) return new List<Dictionary<string, object>>();
            var result = new List<Dictionary<string, object>>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM events WHERE processed=0 ORDER BY id";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var d = new Dictionary<string, object>();
                for (int i = 0; i < reader.FieldCount; i++) d[reader.GetName(i)] = reader.GetValue(i);
                result.Add(d);
            }
            return result;
        }

        public void MarkEventProcessed(long id)
        {
            if (_conn == null) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE events SET processed=1 WHERE id=@id";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }

        public void Dispose()
        {
            try { _conn?.Close(); } catch { }
        }
    }
}
