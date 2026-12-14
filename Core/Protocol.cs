using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YzyfBot
{
    /// <summary>TCP通信协议：4字节长度前缀 + UTF-8 JSON</summary>
    public static class Protocol
    {
        public const int HeaderSize = 4;
        public static readonly byte[] EndMarker = new byte[0]; // unused

        public static byte[] Serialize<T>(T obj)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(obj);
            var bytes = System.Text.Encoding.UTF8.GetBytes(json);
            var result = new byte[HeaderSize + bytes.Length];
            BitConverter.GetBytes(bytes.Length).CopyTo(result, 0);
            bytes.CopyTo(result, HeaderSize);
            return result;
        }

        public static T Deserialize<T>(byte[] data)
        {
            var json = System.Text.Encoding.UTF8.GetString(data);
            return System.Text.Json.JsonSerializer.Deserialize<T>(json);
        }
    }

    // ── 请求消息 ──
    public class Request
    {
        [JsonPropertyName("id")] public string Id { get; set; }
        [JsonPropertyName("type")] public string Type { get; set; }      // command|file|system|task|ping
        [JsonPropertyName("action")] public string Action { get; set; }  // run|upload|download|list|kill|info|schedule|...
        [JsonPropertyName("params")] public JsonElement Params { get; set; }
    }

    // ── 响应消息 ──
    public class Response
    {
        [JsonPropertyName("id")] public string Id { get; set; }
        [JsonPropertyName("status")] public string Status { get; set; }  // ok|error
        [JsonPropertyName("data")] public JsonElement Data { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
    }

    // ── 服务端推送（通知） ──
    public class Notification
    {
        [JsonPropertyName("type")] public string Type { get; set; }       // task_started|task_completed|task_failed|client_connected|client_disconnected
        [JsonPropertyName("data")] public JsonElement Data { get; set; }
    }

    // ── 数据模型 ──
    public class ExecResult
    {
        public string Stdout { get; set; }
        public string Stderr { get; set; }
        public int ExitCode { get; set; }
    }

    public class FileEntry
    {
        public string Name { get; set; }
        public long Size { get; set; }
        public bool IsDir { get; set; }
        public DateTime Modified { get; set; }
    }

    public class TaskInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Schedule { get; set; }    // cron表达式或"once"
        public string Command { get; set; }
        public string Language { get; set; }   // batch|powershell|python
        public bool Enabled { get; set; }
        public DateTime Created { get; set; }
        public DateTime? LastRun { get; set; }
        public int RunCount { get; set; }
        public string LastResult { get; set; }
    }

    public class SystemInfo
    {
        public string OS { get; set; }
        public string CPU { get; set; }
        public float CPULoad { get; set; }
        public long TotalMemory { get; set; }
        public long FreeMemory { get; set; }
        public string Uptime { get; set; }
    }

    public class ProcessInfo
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public float MemoryMB { get; set; }
        public float CPU { get; set; }
    }

    public class ServiceInfo
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Status { get; set; }  // Running|Stopped|Paused
        public string StartType { get; set; }  // Auto|Manual|Disabled
    }
}
