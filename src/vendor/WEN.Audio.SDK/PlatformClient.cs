using System.Text.Json;
using System.Text.Json.Nodes;
using WEN.Audio.Contracts;
using TaskStatus = WEN.Audio.Contracts.TaskStatus;

namespace WEN.Audio.SDK;

/// <summary>
/// WEN Audio Platform 公共客户端 SDK。
/// 连接 → 注册 → 资产/任务 API + 事件订阅。协议语言无关，本 SDK 为 .NET 首发实现（ADR-008）。
/// </summary>
public sealed class PlatformClient : IAsyncDisposable
{
    private readonly SdkOptions _options;
    private readonly PipeTransport _transport;
    private readonly SemaphoreSlim _callGate = new(1, 1);
    private string? _token;
    private PipeTransport? _eventTransport;

    public PlatformClient(SdkOptions options)
    {
        _options = options;
        _transport = new PipeTransport(options.PipeName);
    }

    public PlatformInfo? Platform { get; private set; }

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

    public string? Token => _token;

    public bool IsConnected => _transport.IsConnected;

    /// <summary>连接并注册（可选兼容性检查）。</summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        State = ConnectionState.Connecting;
        await _transport.ConnectAsync(_options.HostExecutablePath, _options.AutoStartHost, _options.ConnectTimeoutMs);

        var registration = new ApplicationRegistration
        {
            ApplicationId = _options.ApplicationId,
            DisplayName = _options.DisplayName,
            Version = _options.Version,
            Kind = _options.Kind,
            Capabilities = _options.Capabilities,
        };

        var result = await CallAsync<RegistrationResult>(Methods.RegisterApplication, registration, ct);
        _token = result.Token;
        Platform = result.Platform;

        var compatibility = await CheckCompatibilityAsync(_options.ClientProtocolVersion, ct);
        if (!compatibility.Compatible)
        {
            State = ConnectionState.Unavailable;
            throw new PlatformCallException(ErrorCodes.VersionIncompatible,
                compatibility.Reason ?? "Version incompatible.");
        }

        State = ConnectionState.Connected;
    }

    // ---------------- 平台 ----------------

    public async Task<PlatformInfo> GetPlatformInfoAsync(CancellationToken ct = default) =>
        await CallAsync<PlatformInfo>(Methods.GetPlatformInfo, null, ct);

    public async Task<CompatibilityResult> CheckCompatibilityAsync(string clientProtocolVersion, CancellationToken ct = default) =>
        await CallAsync<CompatibilityResult>(Methods.CheckCompatibility,
            new { clientProtocolVersion }, ct);

    public async Task<IReadOnlyList<ApplicationCapabilities>> GetApplicationCapabilitiesAsync(CancellationToken ct = default) =>
        await CallAsync<List<ApplicationCapabilities>>(Methods.GetApplicationCapabilities,
            TokenParams(), ct);

    // ---------------- 资产 ----------------

    public async Task<Asset> CreateAssetAsync(AssetDraft draft, CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.CreateAsset, WithToken(draft), ct);

    public async Task<Asset> GetAssetAsync(AssetId assetId, CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.GetAsset, TokenParams(new { assetId = assetId.Value }), ct);

    public async Task<AssetLocationResolveResult> ResolveAssetAsync(AssetId assetId, CancellationToken ct = default) =>
        await CallAsync<AssetLocationResolveResult>(Methods.ResolveAsset, TokenParams(new { assetId = assetId.Value }), ct);

    public async Task<PagedResult<Asset>> SearchAssetsAsync(AssetSearchQuery query, CancellationToken ct = default) =>
        await CallAsync<PagedResult<Asset>>(Methods.SearchAssets, WithToken(query), ct);

    public async Task<IReadOnlyList<AssetRelationship>> GetAssetRelationshipsAsync(AssetId assetId, CancellationToken ct = default) =>
        await CallAsync<List<AssetRelationship>>(Methods.GetAssetRelationships,
            TokenParams(new { assetId = assetId.Value }), ct);

    public async Task<Asset> UpdateAssetLocationAsync(
        AssetId assetId, string newPath, string? oldPath = null, string? operationId = null, CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.UpdateAssetLocation,
            TokenParams(new { assetId = assetId.Value, newPath, oldPath, operationId }), ct);

    public async Task<Asset> UpdateMetadataAsync(
        AssetId assetId, AssetMetadata? metadata = null, UserMetadata? user = null,
        string? idempotencyKey = null, CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.UpdateMetadata,
            TokenParams(new { assetId = assetId.Value, metadata, user, idempotencyKey }), ct);

    public async Task<Asset> CreateAssetVersionAsync(
        AssetId assetId, VersionChangeReason reason, string? contentHash = null,
        JsonObject? processingParameters = null, string? processingTool = null,
        AssetId? sourceAssetId = null, string? operationId = null, string? taskId = null,
        CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.CreateAssetVersion,
            TokenParams(new
            {
                assetId = assetId.Value,
                reason = reason.ToString(),
                contentHash,
                processingParameters,
                processingTool,
                sourceAssetId = sourceAssetId?.Value,
                operationId,
                taskId,
            }), ct);

    public async Task<Asset> PublishAssetAsync(
        string path, AssetId sourceAssetId, string? contentHash = null, string? displayName = null,
        string? tool = null, JsonObject? parameters = null, string? taskId = null, CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.PublishAsset,
            TokenParams(new
            {
                path,
                sourceAssetId = sourceAssetId.Value,
                contentHash, displayName, tool, parameters, taskId,
            }), ct);

    // ---------------- 任务 ----------------

    public async Task<TaskRecord> CreateTaskAsync(TaskCreateRequest request, CancellationToken ct = default) =>
        await CallAsync<TaskRecord>(Methods.CreateTask, WithToken(request), ct);

    public async Task<TaskRecord> AcceptTaskAsync(string taskId, CancellationToken ct = default) =>
        await CallAsync<TaskRecord>(Methods.AcceptTask, TokenParams(new { taskId }), ct);

    public async Task<TaskRecord> UpdateTaskStatusAsync(
        string taskId, TaskStatus status, string? waitingReason = null, CancellationToken ct = default) =>
        await CallAsync<TaskRecord>(Methods.UpdateTaskStatus,
            TokenParams(new { taskId, status = status.ToString(), waitingReason }), ct);

    public async Task<TaskRecord> CompleteTaskAsync(
        string taskId, TaskResult result, string? idempotencyKey = null, CancellationToken ct = default) =>
        await CallAsync<TaskRecord>(Methods.CompleteTask,
            TokenParams(new { taskId, result, idempotencyKey }), ct);

    public async Task<TaskRecord> FailTaskAsync(string taskId, TaskError error, CancellationToken ct = default) =>
        await CallAsync<TaskRecord>(Methods.FailTask, TokenParams(new { taskId, error }), ct);

    public async Task<TaskRecord> CancelTaskAsync(string taskId, string? reason = null, CancellationToken ct = default) =>
        await CallAsync<TaskRecord>(Methods.CancelTask, TokenParams(new { taskId, reason }), ct);

    public async Task<TaskRecord?> GetTaskAsync(string taskId, CancellationToken ct = default) =>
        await CallAsync<TaskRecord?>(Methods.GetTaskResult, TokenParams(new { taskId }), ct);

    public async Task<IReadOnlyList<TaskRecord>> ListPendingTasksAsync(CancellationToken ct = default) =>
        await CallAsync<List<TaskRecord>>(Methods.ListPendingTasks, TokenParams(), ct);

    // ---------------- 操作 ----------------

    public async Task<string> ReportOperationStartedAsync(
        OperationType type, IReadOnlyList<AssetId>? assetIds = null, string? taskId = null,
        string? batchId = null, CancellationToken ct = default)
    {
        var result = await CallAsync<JsonObject>(Methods.ReportOperation,
            TokenParams(new
            {
                operationType = type.ToString(),
                assetIds = assetIds?.Select(a => a.Value).ToArray(),
                taskId, batchId,
            }), ct);
        return result["operationId"]?.GetValue<string>() ?? string.Empty;
    }

    public async Task CompleteOperationAsync(
        string operationId, OperationStatus status, JsonObject? details = null, CancellationToken ct = default)
    {
        await CallAsync<JsonObject>(Methods.ReportOperation,
            TokenParams(new { operationId, status = status.ToString(), details }), ct);
    }

    // ---------------- 事件 ----------------

    /// <summary>订阅事件流：独立连接 + 后台读取；自动补拉断线事件。</summary>
    public async Task SubscribeEventsAsync(Func<EventEnvelope, Task> handler, CancellationToken ct = default)
    {
        _eventTransport = new PipeTransport(_options.PipeName);
        await _eventTransport.ConnectAsync(_options.HostExecutablePath, _options.AutoStartHost, _options.ConnectTimeoutMs);

        var registration = new ApplicationRegistration
        {
            ApplicationId = _options.ApplicationId,
            DisplayName = _options.DisplayName,
            Version = _options.Version,
            Kind = _options.Kind,
            Capabilities = _options.Capabilities,
        };
        var result = await CallAsync<RegistrationResult>(Methods.RegisterApplication, registration, ct);
        _eventToken = result.Token;

        // 先挂通知处理器，再发 subscribe：服务端在处理 subscribe 时会立即推送
        // 断线期间的补拉事件，若处理器晚于响应挂载，补拉通知会在窗口期内被丢弃
        // （consumer-offline 场景曾经因此丢事件）。
        _eventTransport.NotificationReceived += (_, notification) =>
        {
            if (notification["method"]?.GetValue<string>() != NotificationMethods.PlatformEvent)
            {
                return;
            }

            var envelope = notification["params"]?.Deserialize<EventEnvelope>(JsonDefaults.Wire);
            if (envelope is not null)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await handler(envelope);
                        await AcknowledgeEventAsync(envelope.Sequence);
                    }
                    catch
                    {
                        // 处理失败不 ACK：重连后按游标重投（至少一次 + 消费者幂等）
                    }
                }, CancellationToken.None);
            }
        };

        await _eventTransport.CallAsync(Methods.SubscribeEvents, TokenParams(), ct);
    }

    private string? _eventToken;

    public async Task AcknowledgeEventAsync(long sequence, CancellationToken ct = default)
    {
        var transport = _eventTransport ?? _transport;
        var token = _eventToken ?? _token;
        var parameters = new JsonObject
        {
            ["token"] = token,
            ["sequence"] = sequence,
        };
        await transport.CallAsync(Methods.AcknowledgeEvent, parameters, ct);
    }

    // ---------------- 内部 ----------------

    private JsonObject TokenParams() => new() { ["token"] = _token };

    private JsonObject TokenParams(object values)
    {
        var obj = JsonNode.Parse(JsonSerializer.Serialize(values, JsonDefaults.Wire))!.AsObject();
        obj["token"] = _token;
        return obj;
    }

    private JsonObject WithToken(object values) => TokenParams(values);

    private async Task<T> CallAsync<T>(string method, object? parameters, CancellationToken ct)
    {
        await _callGate.WaitAsync(ct);
        try
        {
            JsonObject? jsonParams = parameters switch
            {
                null => null,
                JsonObject jo => jo,
                string s => JsonNode.Parse(s)!.AsObject(),
                _ => JsonNode.Parse(JsonSerializer.Serialize(parameters, JsonDefaults.Wire))!.AsObject(),
            };

            var result = await _transport.CallAsync(method, jsonParams, ct);
            if (typeof(T) == typeof(JsonNode) || typeof(T) == typeof(JsonObject))
            {
                return (T)(object)result!;
            }

            if (result is null)
            {
                return default!;
            }

            return result.Deserialize<T>(JsonDefaults.Wire)!;
        }
        finally
        {
            _callGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _transport.DisposeAsync();
        if (_eventTransport is not null)
        {
            await _eventTransport.DisposeAsync();
        }

        _callGate.Dispose();
    }
}
