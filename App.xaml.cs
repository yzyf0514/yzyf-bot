using System.Windows;
using YzyfBot.Core.Agent;
using YzyfBot.Core.Agent.Bots;
using YzyfBot.Core.Agent.Browser;
using YzyfBot.Core.Agent.Plugins;
using YzyfBot.Core.Agent.Workflow;
using YzyfBot.Core.Agent.Approval;

namespace YzyfBot
{
    public partial class App : Application
    {
        public static MemoryStore Memory { get; set; }
        public static AiGateway Ai { get; set; }
        public static RequestDispatcher Dispatcher { get; set; }
        public static TcpServer Tcp { get; set; }
        public static TaskScheduler Scheduler { get; set; }
        public static ProactiveEngine Proactive { get; set; }
        public static BotManager Bots { get; set; }
        public static WebBrowser Browser { get; set; }
        public static ConnectorRegistry Connectors { get; set; }
        public static WorkflowStore Workflows { get; set; }
        public static ApprovalManager Approval { get; set; }
        public static CommandExecutor Executor { get; set; }
        public static HttpServer WebServer { get; set; }
    }
}
