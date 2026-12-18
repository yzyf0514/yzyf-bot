using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent.Approval
{
    /// <summary>审批机制：敏感操作检测→审批请求→客户端确认→执行/拒绝</summary>
    public class ApprovalManager
    {
        private readonly List<ApprovalRequest> _pendingRequests = new();
        private readonly Dictionary<string, TaskCompletionSource<bool>> _waiting = new();
        private readonly object _lock = new();

        /// <summary>检查操作是否敏感，需要审批</summary>
        public bool IsSensitiveOperation(string command, string type)
        {
            var sensitivePatterns = new[]
            {
                "rmdir", "del ", "erase ", "format ", "shutdown", "reboot",
                "reg delete", "net user", "net localgroup",
                "taskkill", "sc stop", "sc delete", "sc config",
                "powershell -command remove", "Remove-Item",
                "mklink", "cipher /w", "fsutil behavior",
                "diskpart", "bcdedit", "reg import",
                "sudo ", "runas /user", "wmic shadowcopy delete"
            };

            var cmd = command?.ToLower() ?? "";
            foreach (var pattern in sensitivePatterns)
                if (cmd.Contains(pattern.ToLower())) return true;

            // 文件类型中的删除操作
            if (type == "file" && (command?.Contains("delete") == true || command?.Contains("delete") == true))
                return true;

            return false;
        }

        /// <summary>请求审批（阻塞等待结果）</summary>
        public async Task<bool> RequestApprovalAsync(string operation, string details, string requester)
        {
            var requestId = Guid.NewGuid().ToString("N").Substring(0, 8);
            var tcs = new TaskCompletionSource<bool>();
            var request = new ApprovalRequest
            {
                Id = requestId,
                Operation = operation,
                Details = details,
                Requester = requester,
                RequestedAt = DateTime.Now,
                Status = "pending"
            };

            lock (_lock)
            {
                _pendingRequests.Add(request);
                _waiting[requestId] = tcs;
            }

            // 等待客户端回应（超时30秒自动拒绝）
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(30000));
            if (completed != tcs.Task)
            {
                lock (_lock)
                {
                    _pendingRequests.Remove(request);
                    _waiting.Remove(requestId);
                }
                return false; // 超时自动拒绝
            }

            lock (_lock) _pendingRequests.Remove(request);
            return await tcs.Task;
        }

        /// <summary>客户端响应审批</summary>
        public bool RespondToApproval(string requestId, bool approved, string comment)
        {
            lock (_lock)
            {
                if (!_waiting.TryGetValue(requestId, out var tcs)) return false;
                var req = _pendingRequests.Find(r => r.Id == requestId);
                if (req != null) { req.Status = approved ? "approved" : "rejected"; req.Comment = comment; }
                _waiting.Remove(requestId);
                tcs.SetResult(approved);
                return true;
            }
        }

        /// <summary>获取待审批列表</summary>
        public List<ApprovalRequest> GetPendingApprovals()
        {
            lock (_lock) return new List<ApprovalRequest>(_pendingRequests);
        }
    }

    public class ApprovalRequest
    {
        public string Id { get; set; }
        public string Operation { get; set; }
        public string Details { get; set; }
        public string Requester { get; set; }
        public DateTime RequestedAt { get; set; }
        public string Status { get; set; }  // pending/approved/rejected
        public string Comment { get; set; }
    }
}
