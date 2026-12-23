using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PigaibangShout.Models;

namespace PigaibangShout.Services;

/// <summary>
/// 在 127.0.0.1:端口 上开一个极简 HTTP 服务，接收批改邦客户端转发过来的喊话。
/// POST /shout  body: {"id":"","message":"","senderName":"","durationMs":0}
/// GET  /ping   用来自检
/// </summary>
public sealed class ShoutBridgeServer
{
    private const int MaxRequestBytes = 1024 * 1024;

    private readonly PluginSettings _settings;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly object _dedupeGate = new();
    private string _lastId = "";
    private DateTime _lastIdAt = DateTime.MinValue;

    public ShoutBridgeServer(PluginSettings settings)
    {
        _settings = settings;
    }

    public void Start()
    {
        try
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Loopback, _settings.Port);
            _listener.Start();
            PluginLog.Write($"喊话接口已启动：http://127.0.0.1:{_settings.Port}/shout");
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token), CancellationToken.None);
        }
        catch (Exception ex)
        {
            PluginLog.Write($"喊话接口启动失败（端口 {_settings.Port}）：{ex.Message}");
        }
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
            _listener?.Stop();
        }
        catch
        {
            // 忽略
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                PluginLog.Write("接受连接失败：" + ex.Message);
                return;
            }

            _ = Task.Run(() => HandleClientAsync(client), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 4000;
                using var stream = client.GetStream();
                var (head, body) = await ReadRequestAsync(stream);
                var requestLine = head.Count > 0 ? head[0] : "";
                var parts = requestLine.Split(' ');
                var method = parts.Length > 0 ? parts[0].ToUpperInvariant() : "";
                var path = parts.Length > 1 ? parts[1].Split('?')[0] : "";

                if (!path.Equals("/ping", StringComparison.OrdinalIgnoreCase))
                {
                    var preview = body.Length > 400 ? body[..400] + "..." : body;
                    PluginLog.Write($"请求 {method} {path}  body={preview}");
                }

                // 浏览器（批改邦网页版）会先发 OPTIONS 预检，必须回 CORS 头，否则它发不出 POST。
                if (method == "OPTIONS")
                {
                    await WriteResponseAsync(stream, 204, "", preflight: true);
                    return;
                }

                if (path.Equals("/ping", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteResponseAsync(stream, 200, "{\"ok\":true}");
                    return;
                }

                if (!path.Equals("/shout", StringComparison.OrdinalIgnoreCase) || method != "POST")
                {
                    await WriteResponseAsync(stream, 404, "{\"ok\":false}");
                    return;
                }

                var payload = JsonSerializer.Deserialize<ShoutPayload>(body,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (payload == null || string.IsNullOrWhiteSpace(payload.Message))
                {
                    await WriteResponseAsync(stream, 400, "{\"ok\":false,\"error\":\"empty message\"}");
                    return;
                }

                PluginLog.Write($"收到喊话：{payload.SenderName} / {payload.Message}");

                // 同一条喊话可能既被网页版直接投递、又被主进程补丁转发一次，用 id 去重。
                var duplicate = false;
                if (!string.IsNullOrWhiteSpace(payload.Id))
                {
                    lock (_dedupeGate)
                    {
                        if (payload.Id == _lastId && DateTime.Now - _lastIdAt < TimeSpan.FromSeconds(15))
                        {
                            duplicate = true;
                        }
                        else
                        {
                            _lastId = payload.Id;
                            _lastIdAt = DateTime.Now;
                        }
                    }
                }

                if (duplicate)
                {
                    PluginLog.Write($"重复的喊话 {payload.Id}，忽略");
                    await WriteResponseAsync(stream, 200,
                        _settings.SuppressDesktopPopup
                            ? "{\"ok\":true,\"suppress\":true,\"duplicate\":true}"
                            : "{\"ok\":true,\"suppress\":false,\"duplicate\":true}");
                    return;
                }

                // 批改邦里老师选「长时间显示」时，payload 的 durationMs 是 0（源码注释：「0 表示老师设了长时间显示」），
                // 只有这种才是真正的长期保留；其余带正数时长的都算普通通知。
                var explicitDuration = payload.DurationMs.HasValue;
                var rawMs = payload.DurationMs.GetValueOrDefault();
                var permanent = explicitDuration && rawMs <= 0;
                var requestedMs = _settings.AlwaysUseOwnDuration || rawMs <= 0
                    ? _settings.DefaultDurationSeconds * 1000
                    : rawMs;

                // 普通通知最长显示时间，默认 900 秒（15 分钟）；0 = 不限制。
                var maxSeconds = _settings.MaxDurationSeconds;
                var durationMs = permanent
                    ? 0
                    : (maxSeconds <= 0 ? requestedMs : Math.Min(requestedMs, maxSeconds * 1000));

                PluginLog.Write(permanent
                    ? "老师在批改邦选了长时间显示（durationMs=0），这条长期保留到关机"
                    : $"普通喊话：批改邦给 {requestedMs / 1000.0:0.#} 秒，上限 {maxSeconds} 秒，实际停留 {durationMs / 1000.0:0.#} 秒");

                var provider = ShoutNotificationProvider.Instance;
                if (provider == null)
                {
                    PluginLog.Write("提醒提供方还没就绪，本次喊话未显示");
                }
                else
                {
                    provider.ShowShout(payload, durationMs, permanent);
                }

                var reply = _settings.SuppressDesktopPopup
                    ? "{\"ok\":true,\"suppress\":true}"
                    : "{\"ok\":true,\"suppress\":false}";
                await WriteResponseAsync(stream, 200, reply);
            }
            catch (Exception ex)
            {
                PluginLog.Write("处理喊话请求失败：" + ex.Message);
            }
        }
    }

    private static async Task<(List<string> Head, string Body)> ReadRequestAsync(NetworkStream stream)
    {
        var buffer = new byte[4096];
        var raw = new MemoryStream();
        var headerEnd = -1;

        while (raw.Length < MaxRequestBytes)
        {
            var read = await stream.ReadAsync(buffer, 0, buffer.Length);
            if (read <= 0)
            {
                break;
            }

            raw.Write(buffer, 0, read);
            var data = raw.ToArray();
            headerEnd = IndexOfHeaderEnd(data);
            if (headerEnd >= 0)
            {
                break;
            }
        }

        var all = raw.ToArray();
        if (headerEnd < 0)
        {
            return (new List<string>(), "");
        }

        var headerText = Encoding.UTF8.GetString(all, 0, headerEnd);
        var head = new List<string>(headerText.Split(new[] { "\r\n" }, StringSplitOptions.None));

        var contentLength = 0;
        foreach (var line in head)
        {
            var idx = line.IndexOf(':');
            if (idx <= 0)
            {
                continue;
            }

            if (line[..idx].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(line[(idx + 1)..].Trim(), out var length))
            {
                contentLength = length;
            }
        }

        var bodyStart = headerEnd + 4;
        var have = all.Length - bodyStart;
        if (contentLength <= 0)
        {
            return (head, "");
        }

        var bodyBytes = new MemoryStream();
        if (have > 0)
        {
            bodyBytes.Write(all, bodyStart, Math.Min(have, contentLength));
        }

        while (bodyBytes.Length < contentLength)
        {
            var read = await stream.ReadAsync(buffer, 0, buffer.Length);
            if (read <= 0)
            {
                break;
            }

            bodyBytes.Write(buffer, 0, read);
        }

        return (head, Encoding.UTF8.GetString(bodyBytes.ToArray()));
    }

    private static int IndexOfHeaderEnd(byte[] data)
    {
        for (var i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task WriteResponseAsync(NetworkStream stream, int status, string json,
        bool preflight = false)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var reason = status switch
        {
            200 => "OK",
            204 => "No Content",
            400 => "Bad Request",
            404 => "Not Found",
            _ => "ERROR"
        };

        // 批改邦网页版是 https 页面往 127.0.0.1 发请求，必须给足 CORS 头，
        // 包括 Chrome 的 Private Network Access 专用头，否则预检直接失败。
        var head = Encoding.UTF8.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            "Access-Control-Allow-Methods: POST, GET, OPTIONS\r\n" +
            "Access-Control-Allow-Headers: Content-Type, Authorization\r\n" +
            "Access-Control-Allow-Private-Network: true\r\n" +
            "Access-Control-Max-Age: 86400\r\n" +
            (preflight ? "" : "Content-Type: application/json; charset=utf-8\r\n") +
            $"Content-Length: {body.Length}\r\n" +
            "Connection: close\r\n\r\n");
        await stream.WriteAsync(head, 0, head.Length);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body, 0, body.Length);
        }

        await stream.FlushAsync();
    }
}
