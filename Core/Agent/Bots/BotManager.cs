using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent.Bots
{
    /// <summary>多Bot团队：管理多个Bot实例，Bot间通信+任务分配</summary>
    public class BotManager
    {
        private readonly Dictionary<string, BotInstance> _bots = new();
        private readonly Dictionary<string, string> _messageQueue = new(); // from -> to -> message
        private readonly object _lock = new();

        public IReadOnlyList<BotInstance> Bots { get { lock (_lock) return new List<BotInstance>(_bots.Values); } }

        public BotInstance CreateBot(string name, string role, string systemPrompt)
        {
            var bot = new BotInstance
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = name,
                Role = role,
                SystemPrompt = systemPrompt,
                Status = "idle",
                CreatedAt = DateTime.Now
            };
            lock (_lock) _bots[bot.Id] = bot;
            return bot;
        }

        public BotInstance GetBot(string id)
        {
            lock (_lock) return _bots.TryGetValue(id, out var b) ? b : null;
        }

        public bool RemoveBot(string id)
        {
            lock (_lock) return _bots.Remove(id);
        }

        public List<BotInstance> ListBots()
        {
            lock (_lock) return new List<BotInstance>(_bots.Values);
        }

        /// <summary>分配任务给指定Bot</summary>
        public async Task<TaskResult> AssignTask(string botId, string taskDescription, Dictionary<string, string> context)
        {
            var bot = GetBot(botId);
            if (bot == null) return new TaskResult { Success = false, Error = "Bot不存在" };

            bot.Status = "working";
            bot.CurrentTask = taskDescription;

            // 构建AI提示词
            var ctxStr = context != null ? " 上下文: " + JsonSerializer.Serialize(context) : "";
            var prompt = bot.SystemPrompt + "\n\n当前任务: " + taskDescription + ctxStr + "\n\n请分析任务并给出执行方案。";

            // 调用AI
            var sysPrompt = App.Memory.GetPreference("system_prompt", "你是YZYF Bot智能体。");
            var history = App.Memory.GetRecentMemories(10, botId);
            var reply = await App.Ai.ChatAsync(sysPrompt, prompt, history);

            bot.Status = "idle";
            bot.LastResult = reply;
            App.Memory.AddMemory("user", prompt, botId);
            App.Memory.AddMemory("assistant", reply, botId);

            return new TaskResult { Success = true, Reply = reply };
        }

        /// <summary>Bot间通信</summary>
        public bool SendMessage(string fromBotId, string toBotId, string message)
        {
            var key = fromBotId + "->" + toBotId + ":" + DateTime.Now.Ticks;
            lock (_lock) _messageQueue[key] = fromBotId + "|" + toBotId + "|" + message;
            return true;
        }

        /// <summary>Bot间协调：大任务拆分给多个Bot</summary>
        public async Task<List<TaskResult>> DelegateTask(string taskDescription, string[] botIds)
        {
            var results = new List<TaskResult>();
            foreach (var botId in botIds)
            {
                var subTask = "子任务(交给" + GetBot(botId)?.Name + "): " + taskDescription;
                var result = await AssignTask(botId, subTask, null);
                results.Add(result);
            }
            return results;
        }
    }

    public class BotInstance
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Role { get; set; }       // 角色：运维/监控/自动化
        public string SystemPrompt { get; set; }
        public string Status { get; set; }     // idle/working/error
        public string CurrentTask { get; set; }
        public string LastResult { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class TaskResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public string Reply { get; set; }
    }
}
