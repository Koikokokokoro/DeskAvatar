using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeskAvatar;

/// <summary>
/// Lightweight WebSocket server (ws://{host}:{port}/ws) serving the backend Brain LLM
/// (MaiBot BrainRuntime / EdgeDeviceService or any custom agent).
/// Uses TcpListener + WebSocket.CreateFromStream so it binds 0.0.0.0 / Tailscale IP
/// cleanly on Windows with ZERO admin privileges or URLACL registration!
/// </summary>
public sealed class PetWsServer : IDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _authToken;
    private readonly Func<JsonElement, Task<object?>> _onMessage;
    private readonly Func<object> _getHelloPayload;
    private readonly ConcurrentDictionary<Guid, WebSocket> _clients = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public string EndpointUrl => $"ws://{(_host == "0.0.0.0" ? "127.0.0.1" : _host)}:{_port}/ws";
    public bool IsRunning { get; private set; }
    public int ClientCount => _clients.Count;

    public PetWsServer(
        string host,
        int port,
        string authToken,
        Func<JsonElement, Task<object?>> onMessage,
        Func<object> getHelloPayload)
    {
        _host = string.IsNullOrWhiteSpace(host) ? "0.0.0.0" : host.Trim();
        _port = port > 0 ? port : 18393;
        _authToken = authToken?.Trim() ?? "";
        _onMessage = onMessage;
        _getHelloPayload = getHelloPayload;
    }

    public void Start()
    {
        if (IsRunning) return;
        try
        {
            _cts = new CancellationTokenSource();
            var bindIp = _host == "0.0.0.0" ? IPAddress.Any
                       : (IPAddress.TryParse(_host, out var parsed) ? parsed : IPAddress.Any);
            _listener = new TcpListener(bindIp, _port);
            _listener.Start();
            IsRunning = true;
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }
        catch
        {
            IsRunning = false;
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            TcpClient tcp;
            try
            {
                tcp = await _listener.AcceptTcpClientAsync(ct);
            }
            catch
            {
                break;
            }
            _ = Task.Run(() => HandleTcpConnectionAsync(tcp, ct), ct);
        }
    }

    private async Task HandleTcpConnectionAsync(TcpClient tcp, CancellationToken ct)
    {
        using (tcp)
        {
            tcp.NoDelay = true;
            using var stream = tcp.GetStream();

            // Read HTTP upgrade request headers
            var headerBuf = new byte[8192];
            int totalRead = 0;
            string headerText = "";
            while (totalRead < headerBuf.Length)
            {
                int n = await stream.ReadAsync(headerBuf.AsMemory(totalRead, headerBuf.Length - totalRead), ct);
                if (n <= 0) return;
                totalRead += n;
                headerText = Encoding.UTF8.GetString(headerBuf, 0, totalRead);
                if (headerText.Contains("\r\n\r\n", StringComparison.Ordinal)) break;
            }

            var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return;
            var reqParts = lines[0].Split(' ');
            if (reqParts.Length < 2) return;
            var rawTarget = reqParts[1];
            var path = rawTarget.Split('?')[0];
            var query = rawTarget.Contains('?') ? rawTarget[(rawTarget.IndexOf('?') + 1)..] : "";

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                    headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
            }

            // Health check HTTP endpoint
            if (path == "/health")
            {
                var body = JsonSerializer.Serialize(new
                {
                    ok = true,
                    protocol = "maibot-pet-ws/1.0",
                    endpoint = EndpointUrl,
                    clients = _clients.Count
                });
                var bodyBytes = Encoding.UTF8.GetBytes(body);
                var resp = $"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(resp), ct);
                await stream.WriteAsync(bodyBytes, ct);
                return;
            }

            // Check WebSocket upgrade path & headers
            if (path is not ("/ws" or "/") ||
                !headers.TryGetValue("Sec-WebSocket-Key", out var wsKey) ||
                string.IsNullOrWhiteSpace(wsKey))
            {
                var resp404 = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(resp404), ct);
                return;
            }

            // Optional auth token check (?token=... or Authorization: Bearer ...)
            if (!IsAuthorized(query, headers))
            {
                var resp401 = "HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(resp401), ct);
                return;
            }

            // RFC 6455 WebSocket handshake response
            var acceptKey = Convert.ToBase64String(
                SHA1.HashData(Encoding.UTF8.GetBytes(wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"))
            );
            var upgradeResp =
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                $"Sec-WebSocket-Accept: {acceptKey}\r\n\r\n";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(upgradeResp), ct);

            using var ws = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.FromSeconds(25));
            await HandleWebSocketSessionAsync(ws, ct);
        }
    }

    private bool IsAuthorized(string query, Dictionary<string, string> headers)
    {
        if (string.IsNullOrEmpty(_authToken)) return true;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "token" &&
                string.Equals(Uri.UnescapeDataString(kv[1]), _authToken, StringComparison.Ordinal))
                return true;
        }
        if (headers.TryGetValue("Authorization", out var auth) &&
            auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(auth["Bearer ".Length..].Trim(), _authToken, StringComparison.Ordinal))
            return true;
        return false;
    }

    private async Task HandleWebSocketSessionAsync(WebSocket ws, CancellationToken ct)
    {
        var clientId = Guid.NewGuid();
        _clients[clientId] = ws;
        try
        {
            await SendJsonAsync(ws, new
            {
                type = "hello",
                protocol = "maibot-pet-ws/1.0",
                device = "DeskAvatar",
                capabilities = new[] { "text", "audio", "expression", "motion", "gaze", "touch", "chat", "brain_stage", "screenshot" },
                state = _getHelloPayload()
            }, ct);

            var buffer = new byte[64 * 1024];
            using var ms = new MemoryStream();

            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", ct);
                        return;
                    }
                    ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Binary)
                {
                    var b64 = Convert.ToBase64String(ms.ToArray());
                    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { type = "audio", data = b64 }));
                    var res = await _onMessage(doc.RootElement.Clone());
                    await SendJsonAsync(ws, new { type = "ack", ok = true, success = true, data = res }, ct);
                    continue;
                }

                var raw = Encoding.UTF8.GetString(ms.ToArray());
                string? reqId = null;
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("cmd_id", out var cidEl))
                        reqId = cidEl.ValueKind == JsonValueKind.String ? cidEl.GetString() : cidEl.GetRawText();
                    else if (root.TryGetProperty("id", out var idEl))
                        reqId = idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : idEl.GetRawText();

                    var res = await _onMessage(root.Clone());
                    await SendJsonAsync(ws, new
                    {
                        type = "ack",
                        id = reqId,
                        cmd_id = reqId,
                        ok = true,
                        success = true,
                        data = res
                    }, ct);
                }
                catch (Exception ex)
                {
                    await SendJsonAsync(ws, new
                    {
                        type = "ack",
                        id = reqId,
                        cmd_id = reqId,
                        ok = false,
                        success = false,
                        error = ex.Message
                    }, ct);
                }
            }
        }
        catch
        {
            // Client disconnected
        }
        finally
        {
            _clients.TryRemove(clientId, out _);
        }
    }

    public void BroadcastEvent(string eventType, object? payload = null)
    {
        if (_clients.IsEmpty) return;
        var json = JsonSerializer.Serialize(new
        {
            type = eventType,
            ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            data = payload
        });
        var bytes = Encoding.UTF8.GetBytes(json);
        foreach (var kv in _clients)
        {
            if (kv.Value.State == WebSocketState.Open)
            {
                _ = kv.Value.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
            }
        }
    }

    private static async Task SendJsonAsync(WebSocket ws, object obj, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj));
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
    }

    public void Dispose()
    {
        IsRunning = false;
        try { _cts?.Cancel(); } catch { }
        foreach (var kv in _clients)
        {
            try { kv.Value.Dispose(); } catch { }
        }
        _clients.Clear();
        try { _listener?.Stop(); } catch { }
        _cts?.Dispose();
    }
}
