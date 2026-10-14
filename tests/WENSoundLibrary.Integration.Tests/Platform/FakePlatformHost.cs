using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WENSoundLibrary.Integration.Tests.Platform;

/// <summary>
/// 进程内 Platform Host 替身（命名管道 + JSON-RPC 最小集）：
/// RegisterApplication / CheckCompatibility / SubscribeEvents / AcknowledgeEvent 内建支持，
/// 其余方法由测试脚本化响应。可向事件订阅连接推送 PlatformEvent 通知。
/// </summary>
internal sealed class FakePlatformHost : IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly Func<string, JsonObject, JsonNode?> _responder;

    /// <summary>替身监听的管道名（客户端 SdkOptions.PipeName 需指向此处）。</summary>
    public string PipeName => _pipeName;

    private readonly List<NamedPipeServerStream> _servers = [];
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly object _gate = new();

    private NamedPipeServerStream? _eventSubscriber;
    private readonly List<string> _calls = [];
    private readonly Dictionary<string, TaskCompletionSource> _callSignals = new(StringComparer.Ordinal);

    private FakePlatformHost(string pipeName, Func<string, JsonObject, JsonNode?> responder)
    {
        _pipeName = pipeName;
        _responder = responder;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>已收到的方法名（按到达序）。</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls.ToList();
            }
        }
    }

    public static FakePlatformHost Start(
        Func<string, JsonObject, JsonNode?>? responder = null,
        string? pipeName = null)
        => new(pipeName ?? ("WEN.Test.Host." + Guid.CreateVersion7().ToString("N")[..12]),
            responder ?? ((_, _) => null));

    /// <summary>指定方法最近一次的参数。</summary>
    public JsonObject? LastParams(string method)
    {
        lock (_gate)
        {
            return _lastParams.TryGetValue(method, out var p) ? p : null;
        }
    }

    private readonly Dictionary<string, JsonObject> _lastParams = new(StringComparer.Ordinal);

    /// <summary>等待某方法被调用（超时抛异常）。</summary>
    public async Task WaitForCallAsync(string method, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            lock (_gate)
            {
                if (_calls.Contains(method))
                {
                    return;
                }
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"FakePlatformHost 未在超时内收到方法调用：{method}");
    }

    /// <summary>向事件订阅连接推送事件通知（可携带任意 EventEnvelope JSON）。</summary>
    public async Task PushEventAsync(JsonObject envelopeParams)
    {
        NamedPipeServerStream? subscriber;
        lock (_gate)
        {
            subscriber = _eventSubscriber;
        }

        if (subscriber is null || !subscriber.IsConnected)
        {
            throw new InvalidOperationException("尚无事件订阅连接，无法推送事件。");
        }

        var notification = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "PlatformEvent",
            ["params"] = envelopeParams,
        };
        await WriteFrameAsync(subscriber, notification.ToJsonString());
    }

    public async Task KillAsync()
    {
        List<NamedPipeServerStream> servers;
        lock (_gate)
        {
            servers = _servers.ToList();
        }

        foreach (var server in servers)
        {
            try
            {
                server.Disconnect();
            }
            catch
            {
                // 已断开时忽略。
            }

            server.Dispose();
        }

        await _cts.CancelAsync();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            lock (_gate)
            {
                server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                _servers.Add(server);
            }

            try
            {
                await server.WaitForConnectionAsync(_cts.Token);
            }
            catch
            {
                return;
            }

            _ = Task.Run(() => ServeConnectionAsync(server), CancellationToken.None);
        }
    }

    private async Task ServeConnectionAsync(NamedPipeServerStream server)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        try
        {
            while (server.IsConnected && !_cts.IsCancellationRequested)
            {
                var read = await server.ReadAsync(chunk, CancellationToken.None);
                if (read == 0)
                {
                    break;
                }

                for (var i = 0; i < read; i++)
                {
                    if (chunk[i] != (byte)'\n')
                    {
                        buffer.WriteByte(chunk[i]);
                        continue;
                    }

                    if (buffer.Length == 0)
                    {
                        continue;
                    }

                    var line = Encoding.UTF8.GetString(buffer.ToArray());
                    buffer.SetLength(0);
                    await HandleRequestAsync(server, line);
                }
            }
        }
        catch
        {
            // 连接关闭：退出读循环。
        }
    }

    private async Task HandleRequestAsync(NamedPipeServerStream server, string line)
    {
        JsonObject? request;
        try
        {
            request = JsonNode.Parse(line) as JsonObject;
        }
        catch
        {
            return;
        }

        if (request is null)
        {
            return;
        }

        var method = request["method"]?.GetValue<string>() ?? string.Empty;
        var id = request["id"];
        var parameters = request["params"] as JsonObject ?? new JsonObject();

        lock (_gate)
        {
            _calls.Add(method);
            _lastParams[method] = parameters.DeepClone().AsObject();
        }

        JsonNode? result = method switch
        {
            "RegisterApplication" => BuildRegistrationResult(),
            "CheckCompatibility" => new JsonObject
            {
                ["compatible"] = true,
                ["protocolVersion"] = "1.0",
                ["minClientProtocolVersion"] = "1.0",
            },
            "AcknowledgeEvent" => null,
            "SubscribeEvents" => null,
            _ => _responder(method, parameters),
        };

        if (method == "SubscribeEvents")
        {
            lock (_gate)
            {
                _eventSubscriber = server;
            }
        }

        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["result"] = result?.DeepClone(),
        };
        await WriteFrameAsync(server, response.ToJsonString());
    }

    private static JsonObject BuildRegistrationResult() => new()
    {
        ["token"] = "test-token-1",
        ["platform"] = new JsonObject
        {
            ["protocolVersion"] = "1.0",
            ["contractVersion"] = "1.0.0",
            ["hostVersion"] = "1.0.0",
            ["minClientProtocolVersion"] = "1.0",
            ["connectedApplications"] = 2,
            ["serverTime"] = "2026-10-13T00:00:00.000Z",
        },
    };

    private static async Task WriteFrameAsync(NamedPipeServerStream server, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var frame = new byte[bytes.Length + 1];
        bytes.CopyTo(frame, 0);
        frame[^1] = (byte)'\n';
        await server.WriteAsync(frame, CancellationToken.None);
        await server.FlushAsync(CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        await KillAsync();
        _cts.Dispose();
    }
}
