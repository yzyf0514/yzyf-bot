using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace YzyfBot
{
    public class TcpServer : IDisposable
    {
        private TcpListener _listener;
        private readonly List<ClientSession> _clients = new();
        private readonly object _lock = new();
        private CancellationTokenSource _cts;
        public bool IsRunning { get; private set; }
        public int Port { get; private set; }
        public int ClientCount { get { lock (_lock) return _clients.Count; } }

        public event Action<ClientSession> ClientConnected;
        public event Action<ClientSession> ClientDisconnected;

        public void Start(int port)
        {
            Port = port;
            _cts = new CancellationTokenSource();
            IsRunning = true;
            _ = Task.Run(() => AcceptLoop(_cts.Token));
        }

        public void Stop()
        {
            IsRunning = false;
            _cts?.Cancel();
            _listener?.Stop();
            lock (_lock)
            {
                foreach (var c in _clients) c.Dispose();
                _clients.Clear();
            }
        }

        private async Task AcceptLoop(CancellationToken ct)
        {
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var tcp = await _listener.AcceptTcpClientAsync();
                    var session = new ClientSession(tcp, this);
                    lock (_lock) _clients.Add(session);
                    ClientConnected?.Invoke(session);
                    _ = session.RunAsync();
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        public void RemoveClient(ClientSession session)
        {
            lock (_lock) _clients.Remove(session);
            ClientDisconnected?.Invoke(session);
        }

        public void Broadcast(Notification notification)
        {
            var bytes = Protocol.Serialize(notification);
            lock (_lock)
            {
                foreach (var c in _clients) c.SendRaw(bytes);
            }
        }

        public void Dispose()
        {
            Stop();
            _cts?.Dispose();
        }
    }

    public class ClientSession : IDisposable
    {
        private readonly TcpClient _tcp;
        private readonly TcpServer _server;
        private readonly byte[] _header = new byte[Protocol.HeaderSize];
        private NetworkStream _stream;

        public string ClientId { get; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public DateTime ConnectedAt { get; } = DateTime.Now;
        public string RemoteEndPoint { get; }

        public event Action<Request> RequestReceived;
        public event Action<ClientSession> Disconnected;

        public ClientSession(TcpClient tcp, TcpServer server)
        {
            _tcp = tcp;
            _server = server;
            _stream = tcp.GetStream();
            RemoteEndPoint = tcp.Client.RemoteEndPoint?.ToString() ?? "unknown";
        }

        public async Task RunAsync()
        {
            try
            {
                while (_tcp.Connected && _server.IsRunning)
                {
                    var json = await ReadJsonAsync();
                    if (json == null) break;
                    RequestReceived?.Invoke(DeserializeRequest(json));
                }
            }
            catch { }
            finally
            {
                _server.RemoveClient(this);
                Disconnected?.Invoke(this);
                Dispose();
            }
        }

        private static Request DeserializeRequest(string json)
        {
            return System.Text.Json.JsonSerializer.Deserialize<Request>(json);
        }

        private async Task<string> ReadJsonAsync()
        {
            await ReadExactAsync(_header);
            var length = BitConverter.ToInt32(_header, 0);
            if (length <= 0 || length > 10 * 1024 * 1024) return null;
            var buf = new byte[length];
            await ReadExactAsync(buf);
            return System.Text.Encoding.UTF8.GetString(buf);
        }

        private async Task ReadExactAsync(byte[] buf)
        {
            var offset = 0;
            while (offset < buf.Length)
            {
                var n = await _stream.ReadAsync(buf, offset, buf.Length - offset);
                if (n == 0) throw new System.IO.IOException("Connection closed");
                offset += n;
            }
        }

        public void SendRaw(byte[] data)
        {
            try { _stream.Write(data, 0, data.Length); } catch { }
        }

        public void SendResponse(Response resp)
        {
            SendRaw(Protocol.Serialize(resp));
        }

        public void Dispose()
        {
            try { _stream?.Close(); } catch { }
            try { _tcp?.Close(); } catch { }
        }
    }
}
