using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace YzyfBot.Core.Agent
{
    /// <summary>对话持久化：Conversations + Messages 双表。关闭后重开可恢复之前的
    /// 全部对话内容；New Chat 新建会话，旧对话保留在库中可随时切换回来。</summary>
    public class SessionStore : IDisposable
    {
        private SqliteConnection _conn;
        public string DbPath { get; }

        public SessionStore()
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
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS conversations (
                id TEXT PRIMARY KEY, title TEXT, created TEXT, updated TEXT, message_count INTEGER DEFAULT 0);
                CREATE TABLE IF NOT EXISTS chat_messages (
                id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id TEXT, role TEXT,
                content TEXT, created TEXT)";
            cmd.ExecuteNonQuery();
        }

        public bool IsAvailable => _conn != null;

        /// <summary>新建对话，返回 id；标题缺省时用首条用户消息截取</summary>
        public string NewConversation()
        {
            var id = Guid.NewGuid().ToString("N").Substring(0, 8);
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO conversations (id,title,created,updated) VALUES (@id,@t,@c,@c)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@t", "新对话 " + DateTime.Now.ToString("MM-dd HH:mm"));
            cmd.Parameters.AddWithValue("@c", DateTime.Now.ToString("O"));
            cmd.ExecuteNonQuery();
            return id;
        }

        /// <summary>保存/更新一条消息（role: user/assistant/tool）</summary>
        public void AppendMessage(string conversationId, string role, string content)
        {
            if (_conn == null || string.IsNullOrEmpty(conversationId)) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO chat_messages (conversation_id,role,content,created) VALUES (@cid,@r,@c,@cr)";
            cmd.Parameters.AddWithValue("@cid", conversationId);
            cmd.Parameters.AddWithValue("@r", role);
            cmd.Parameters.AddWithValue("@c", content ?? "");
            cmd.Parameters.AddWithValue("@cr", DateTime.Now.ToString("O"));
            cmd.ExecuteNonQuery();
            using var upd = _conn.CreateCommand();
            upd.CommandText = "UPDATE conversations SET message_count=message_count+1, updated=@u WHERE id=@id";
            upd.Parameters.AddWithValue("@u", DateTime.Now.ToString("O"));
            upd.Parameters.AddWithValue("@id", conversationId);
            upd.ExecuteNonQuery();
        }

        /// <summary>更新对话标题</summary>
        public void RenameConversation(string conversationId, string title)
        {
            if (_conn == null) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE conversations SET title=@t WHERE id=@id";
            cmd.Parameters.AddWithValue("@t", title ?? "");
            cmd.Parameters.AddWithValue("@id", conversationId);
            cmd.ExecuteNonQuery();
        }

        /// <summary>列出全部对话（按最近更新倒序）</summary>
        public List<ConversationInfo> ListConversations()
        {
            var result = new List<ConversationInfo>();
            if (_conn == null) return result;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT id,title,created,updated,message_count FROM conversations ORDER BY updated DESC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new ConversationInfo
                {
                    Id = reader.GetString(0),
                    Title = reader.GetString(1),
                    Created = reader.GetString(2),
                    Updated = reader.GetString(3),
                    MessageCount = reader.GetInt32(4)
                });
            return result;
        }

        /// <summary>加载某对话的全部消息（恢复上下文 + UI 展示）</summary>
        public List<ChatMessage> LoadMessages(string conversationId)
        {
            var result = new List<ChatMessage>();
            if (_conn == null) return result;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT role,content FROM chat_messages WHERE conversation_id=@cid ORDER BY id";
            cmd.Parameters.AddWithValue("@cid", conversationId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new ChatMessage { Role = reader.GetString(0), Content = reader.GetString(1) });
            return result;
        }

        public void DeleteConversation(string conversationId)
        {
            if (_conn == null) return;
            using var d1 = _conn.CreateCommand();
            d1.CommandText = "DELETE FROM chat_messages WHERE conversation_id=@id";
            d1.Parameters.AddWithValue("@id", conversationId);
            d1.ExecuteNonQuery();
            using var d2 = _conn.CreateCommand();
            d2.CommandText = "DELETE FROM conversations WHERE id=@id";
            d2.Parameters.AddWithValue("@id", conversationId);
            d2.ExecuteNonQuery();
        }

        /// <summary>最久未用的对话 id（无记录时创建）</summary>
        public string GetLatestConversation()
        {
            if (_conn == null) return NewConversation();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT id FROM conversations ORDER BY updated DESC LIMIT 1";
            return cmd.ExecuteScalar()?.ToString() ?? NewConversation();
        }

        public void Dispose()
        {
            try { _conn?.Close(); } catch { }
        }
    }

    public class ConversationInfo
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Created { get; set; }
        public string Updated { get; set; }
        public int MessageCount { get; set; }
    }

    public class ChatMessage
    {
        public string Role { get; set; }
        public string Content { get; set; }
    }
}
