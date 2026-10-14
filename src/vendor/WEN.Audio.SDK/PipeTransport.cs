using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WEN.Audio.Contracts;

namespace WEN.Audio.SDK;

/// <summary>SDK 传输异常：携带 JSON-RPC 错误码。</summary>
public sealed class PlatformCallException : Exception
{
    public int Code { get; }
    public JsonObject? ErrorData { get; }

    public PlatformCallException(int code, string message, JsonObject? data = null)
        : base(message)
    {
        Code = code;
        ErrorData = data;
    }

    public override string ToString() => $"[{ErrorCodes.NameOf(Code)} ({Code})] {Message}";
}

/// <summary>底层管道连接：帧读写 + 请求/响应匹配。</summary>
public sealed class PipeTransport : IAsyncDisposable
{
    private readonly NamedPipeClientStream _stream;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Dictionary<object, TaskCompletionSource<JsonNode?>> _pending = new();
    private long _nextId;
    private Task? _readLoop;

    public PipeTransport(string pipeName)
    {
        _stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        PipeName = pipeName;
    }

    public string PipeName { get; }

    public bool IsConnected => _stream.IsConnected;

    public async Task ConnectAsync(string? hostExecutablePath, bool autoStart, int timeoutMs)
    {
        try
        {
            await _stream.ConnectAsync(timeoutMs);
        }
        catch (TimeoutException) when (autoStart && hostExecutablePath is not null)
        {
            TryStartHost(hostExecutablePath);
            await _stream.ConnectAsync(timeoutMs);
        }

        _readLoop = Task.Run(ReadLoopAsync);
    }

    private static void TryStartHost(string hostExecutablePath)
    {
        if (!File.Exists(hostExecutablePath))
        {
            throw new FileNotFoundException($"Host executable not found: {hostExecutablePath}");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = hostExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        Process.Start(startInfo);
        // 给 Host 一点启动时间（Cleaner 单实例唤醒同款语义：Connect 自带等待）
        Thread.Sleep(500);
    }

    public async Task<JsonNode?> CallAsync(string method, JsonObject? parameters, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var request = new JsonRpcRequest { Method = method, Params = parameters, Id = id };
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pending)
        {
            _pending[id] = tcs;
        }

        await SendAsync(JsonSerializer.Serialize(request, JsonDefaults.Wire), ct);
        // 防御性默认超时：调用方传 CancellationToken.None 时不得无限挂起
        // （Host 崩溃/管道半开时客户端必须能报错而非静默卡死）。
        if (!ct.CanBeCanceled)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await tcs.Task.WaitAsync(cts.Token);
        }

        return await tcs.Task.WaitAsync(ct);
    }

    public async Task SendNotificationAsync(string method, JsonObject parameters, CancellationToken ct)
    {
        var notification = new JsonRpcNotification { Method = method, Params = parameters };
        await SendAsync(JsonSerializer.Serialize(notification, JsonDefaults.Wire), ct);
    }

    private async Task SendAsync(string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var frame = new byte[bytes.Length + 1];
        bytes.CopyTo(frame, 0);
        frame[^1] = (byte)'\n';

        await _writeLock.WaitAsync(ct);
        try
        {
            await _stream.WriteAsync(frame, ct);
            await _stream.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        try
        {
            while (_stream.IsConnected)
            {
                var read = await _stream.ReadAsync(chunk);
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
                    HandleLine(line);
                }
            }
        }
        catch
        {
            // 连接断开：唤醒所有等待者
        }
        finally
        {
            lock (_pending)
            {
                foreach (var tcs in _pending.Values)
                {
                    tcs.TrySetException(new IOException("Platform connection closed."));
                }

                _pending.Clear();
            }
        }
    }

    private void HandleLine(string line)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(line);
        }
        catch
        {
            return;
        }

        var obj = node as JsonObject;
        if (obj is null)
        {
            return;
        }

        // 响应：含 id
        if (obj["id"] is JsonValue idValue && !obj.ContainsKey("method"))
        {
            object key = idValue.TryGetValue<long>(out var numeric) ? numeric : idValue.ToString();
            lock (_pending)
            {
                if (_pending.TryGetValue(key, out var tcs))
                {
                    _pending.Remove(key);
                    if (obj["error"] is JsonObject error)
                    {
                        tcs.TrySetException(new PlatformCallException(
                            error["code"]?.GetValue<int>() ?? ErrorCodes.InternalError,
                            error["message"]?.GetValue<string>() ?? "error"));
                    }
                    else
                    {
                        tcs.TrySetResult(obj["result"]);
                    }
                }
            }

            return;
        }

        // 通知：交给事件流（若注册）
        NotificationReceived?.Invoke(this, obj);
    }

    public event EventHandler<JsonObject>? NotificationReceived;

    public async ValueTask DisposeAsync()
    {
        _stream.Dispose();
        if (_readLoop is not null)
        {
            try
            {
                await _readLoop;
            }
            catch
            {
                // 关闭中
            }
        }

        _writeLock.Dispose();
    }
}
