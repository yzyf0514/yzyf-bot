using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace YzyfBot.Core.Agent.Workflow
{
    /// <summary>工作流例程：将完成的任务存为可复用模板，支持参数化执行</summary>
    public class WorkflowStore : IDisposable
    {
        private SqliteConnection _conn;
        public string DbPath { get; }
        public bool IsAvailable { get { return _conn != null; } }

        public WorkflowStore()
        {
            DbPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "memory", "workflows.db");
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(DbPath));
                _conn = new SqliteConnection("Data Source=" + DbPath);
                _conn.Open();
                InitSchema();
            }
            catch { _conn = null; }
        }

        private void InitSchema()
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS workflows (
                id TEXT PRIMARY KEY, name TEXT, description TEXT,
                steps TEXT, parameters TEXT, created TEXT, run_count INTEGER DEFAULT 0)";
            cmd.ExecuteNonQuery();
        }

        /// <summary>保存工作流</summary>
        public void SaveWorkflow(string name, string description, List<WorkflowStep> steps, List<string> paramNames)
        {
            if (_conn == null) return;
            var id = Guid.NewGuid().ToString("N").Substring(0, 8);
            var stepsJson = JsonSerializer.Serialize(steps);
            var paramsJson = JsonSerializer.Serialize(paramNames);

            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO workflows (id,name,description,steps,parameters,created)
                VALUES (@id,@name,@desc,@steps,@params,@created)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", name);
            cmd.Parameters.AddWithValue("@desc", description);
            cmd.Parameters.AddWithValue("@steps", stepsJson);
            cmd.Parameters.AddWithValue("@params", paramsJson);
            cmd.Parameters.AddWithValue("@created", DateTime.Now.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        /// <summary>获取所有工作流</summary>
        public List<WorkflowInfo> ListWorkflows()
        {
            if (_conn == null) return new List<WorkflowInfo>();
            var result = new List<WorkflowInfo>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT id,name,description,steps,parameters,created,run_count FROM workflows ORDER BY created DESC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new WorkflowInfo
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    Description = reader.GetString(2),
                    Steps = JsonSerializer.Deserialize<List<WorkflowStep>>(reader.GetString(3)) ?? new(),
                    ParameterNames = JsonSerializer.Deserialize<List<string>>(reader.GetString(4)) ?? new(),
                    Created = reader.GetString(5),
                    RunCount = reader.GetInt32(6)
                });
            }
            return result;
        }

        /// <summary>执行工作流</summary>
        public async Task<WorkflowResult> ExecuteWorkflow(string workflowId, Dictionary<string, string> paramValues)
        {
            if (_conn == null) return new WorkflowResult { Success = false, Error = "Database unavailable" };
            var workflow = GetWorkflow(workflowId);
            if (workflow == null) return new WorkflowResult { Success = false, Error = "工作流不存在" };

            var results = new List<string>();
            foreach (var step in workflow.Steps)
            {
                try
                {
                    // 替换参数占位符 {{param_name}}
                    var command = step.Command;
                    foreach (var kv in paramValues)
                        command = command.Replace("{{" + kv.Key + "}}", kv.Value);

                    // 执行命令
                    var exec = new CommandExecutor();
                    var result = await exec.ExecuteAsync(command, step.Language, 120);
                    results.Add($"[{step.Name}] exit={result.ExitCode}\n{result.Stdout}");
                }
                catch (Exception ex)
                {
                    results.Add($"[{step.Name}] ERROR: {ex.Message}");
                }
            }

            // 增加运行次数
            if (_conn != null)
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = "UPDATE workflows SET run_count=run_count+1 WHERE id=@id";
                cmd.Parameters.AddWithValue("@id", workflowId);
                cmd.ExecuteNonQuery();
            }

            return new WorkflowResult { Success = true, Results = results };
        }

        public WorkflowInfo GetWorkflow(string id)
        {
            if (_conn == null) return null;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT id,name,description,steps,parameters,created,run_count FROM workflows WHERE id=@id";
            cmd.Parameters.AddWithValue("@id", id);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new WorkflowInfo
            {
                Id = reader.GetString(0),
                Name = reader.GetString(1),
                Description = reader.GetString(2),
                Steps = JsonSerializer.Deserialize<List<WorkflowStep>>(reader.GetString(3)) ?? new(),
                ParameterNames = JsonSerializer.Deserialize<List<string>>(reader.GetString(4)) ?? new(),
                Created = reader.GetString(5),
                RunCount = reader.GetInt32(6)
            };
        }

        public bool DeleteWorkflow(string id)
        {
            if (_conn == null) return false;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM workflows WHERE id=@id";
            cmd.Parameters.AddWithValue("@id", id);
            return cmd.ExecuteNonQuery() > 0;
        }

        public void Dispose() { _conn?.Close(); }
    }

    public class WorkflowStep
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public string Language { get; set; }  // cmd|powershell|python
    }

    public class WorkflowInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public List<WorkflowStep> Steps { get; set; }
        public List<string> ParameterNames { get; set; }
        public string Created { get; set; }
        public int RunCount { get; set; }
    }

    public class WorkflowResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public List<string> Results { get; set; }
    }
}
