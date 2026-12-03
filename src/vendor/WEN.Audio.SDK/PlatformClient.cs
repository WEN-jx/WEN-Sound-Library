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
    private string? _eventToken;
    private PipeTransport? _eventTransport;

    public PlatformClient(SdkOptions options)
    {
        _options = options;
        _transport = new PipeTransport(options.PipeName);
    }

    public PlatformInfo? Platform { get; private set; }

    public string ApplicationId => _options.ApplicationId;

    public IReadOnlyList<DomainDeclaration> DeclaredDomains => _options.Domains;

    public IReadOnlyList<CapabilityDeclaration> DeclaredCapabilities => _options.CapabilityDeclarations;

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

    public string? Token => _token;

    public bool IsConnected => _transport.IsConnected;

    /// <summary>连接并注册（可选兼容性检查）。</summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        State = ConnectionState.Connecting;
        await _transport.ConnectAsync(_options.HostExecutablePath, _options.AutoStartHost, _options.ConnectTimeoutMs);

        var result = await RegisterAsync(_transport, ct);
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

    /// <summary>v1.1 应用发现：身份、域、能力声明与协议版本。</summary>
    public async Task<IReadOnlyList<ApplicationCapabilities>> ListApplicationsAsync(CancellationToken ct = default) =>
        await CallAsync<List<ApplicationCapabilities>>(Methods.ListApplications,
            TokenParams(), ct);

    /// <summary>Host 是否支持某方法（用于 1.0/1.1 混合环境探测）。</summary>
    public bool SupportsMethod(string method) =>
        Platform?.SupportedMethods.Contains(method, StringComparer.Ordinal) == true;

    /// <summary>Host 是否声明某协议特性。</summary>
    public bool SupportsFeature(string feature) =>
        Platform?.ProtocolFeatures.Contains(feature, StringComparer.Ordinal) == true;

    // ---------------- 本机能力说明书（v1.3 / ADR-015） ----------------

    /// <summary>触发一轮本机能力扫描（需要 platform.capability.discover 声明）。</summary>
    public async Task<DiscoverySummary> DiscoverToolsAsync(
        DiscoveryRequest? request = null, CancellationToken ct = default) =>
        await CallAsync<DiscoverySummary>(Methods.DiscoverTools,
            TokenParams(request ?? new DiscoveryRequest()), ct);

    /// <summary>查询能力说明书条目（需要 platform.capability.read 声明）。</summary>
    public async Task<IReadOnlyList<ToolRecord>> ListToolsAsync(
        ToolQuery? query = null, CancellationToken ct = default) =>
        await CallAsync<List<ToolRecord>>(Methods.ListTools,
            TokenParams(query ?? new ToolQuery()), ct);

    public async Task<ToolRecord> GetToolAsync(string toolId, CancellationToken ct = default) =>
        await CallAsync<ToolRecord>(Methods.GetTool, TokenParams(new { toolId }), ct);

    /// <summary>
    /// 重新验证（需要 platform.capability.verify 声明）。
    /// toolIds 为空表示验证全部；allowProcessProbe 为 true 时才会真正启动 CLI 工具探测。
    /// </summary>
    public async Task<IReadOnlyList<ToolVerificationResult>> VerifyToolsAsync(
        IReadOnlyList<string>? toolIds = null, bool allowProcessProbe = false, CancellationToken ct = default) =>
        await CallAsync<List<ToolVerificationResult>>(Methods.VerifyTools,
            TokenParams(new { toolIds, allowProcessProbe }), ct);

    /// <summary>拉取整份能力说明书（Library / Sound Designer 的主入口）。</summary>
    public async Task<ToolCatalogDocument> GetToolCatalogAsync(
        ToolQuery? query = null, CancellationToken ct = default) =>
        await CallAsync<ToolCatalogDocument>(Methods.GetToolCatalog,
            TokenParams(query ?? new ToolQuery()), ct);

    // ---------------- 扫描历史 / 音源库 / 插件探测（v1.4） ----------------

    /// <summary>最近若干次扫描的账；给定 runId 时返回该次的逐条变化。</summary>
    public async Task<IReadOnlyList<ScanRunInfo>> GetScanHistoryAsync(
        int limit = 10, string? runId = null, CancellationToken ct = default) =>
        await CallAsync<List<ScanRunInfo>>(Methods.GetScanHistory,
            TokenParams(new { limit, runId }), ct);

    public async Task<IReadOnlyList<LibraryRoot>> ListLibraryRootsAsync(CancellationToken ct = default) =>
        await CallAsync<List<LibraryRoot>>(Methods.ListLibraryRoots, TokenParams(), ct);

    /// <summary>添加音源库根目录（需要 platform.capability.configure）。</summary>
    public async Task<LibraryRoot> AddLibraryRootAsync(
        string path, string? label = null, CancellationToken ct = default) =>
        await CallAsync<LibraryRoot>(Methods.AddLibraryRoot, TokenParams(new { path, label }), ct);

    public async Task RemoveLibraryRootAsync(string path, CancellationToken ct = default) =>
        await CallAsync<JsonObject>(Methods.RemoveLibraryRoot, TokenParams(new { path }), ct);

    /// <summary>
    /// 上报插件探测结果（需要 platform.capability.verify）。
    /// 由具备安全宿主能力的产品调用——目前是 WEN Audio Bus。
    /// reportedBy 由 Host 从会话注入，客户端无需也不能指定。
    /// </summary>
    public async Task<PluginProbeApplyResult> ReportPluginProbeAsync(
        PluginProbeReport report, CancellationToken ct = default) =>
        await CallAsync<PluginProbeApplyResult>(Methods.ReportPluginProbe, TokenParams(new
        {
            toolId = report.ToolId,
            cid = report.Cid,
            name = report.Name,
            load = report.Load,
            parametersReadable = report.ParametersReadable,
            parametersWritable = report.ParametersWritable,
            audioProcessed = report.AudioProcessed,
            automationVerified = report.AutomationVerified,
            notes = report.Notes,
        }), ct);

    // ---------------- 资产 ----------------

    public async Task<Asset> CreateAssetAsync(AssetDraft draft, CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.CreateAsset, TokenParams(draft), ct);

    public async Task<Asset> GetAssetAsync(AssetId assetId, CancellationToken ct = default) =>
        await CallAsync<Asset>(Methods.GetAsset, TokenParams(new { assetId = assetId.Value }), ct);

    public async Task<AssetLocationResolveResult> ResolveAssetAsync(AssetId assetId, CancellationToken ct = default) =>
        await CallAsync<AssetLocationResolveResult>(Methods.ResolveAsset, TokenParams(new { assetId = assetId.Value }), ct);

    public async Task<PagedResult<Asset>> SearchAssetsAsync(AssetSearchQuery query, CancellationToken ct = default) =>
        await CallAsync<PagedResult<Asset>>(Methods.SearchAssets, TokenParams(query), ct);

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

    // ---------------- 公共文件身份（v1.2 / ADR-012） ----------------

    /// <summary>把一个物理路径登记到资产下（幂等）。同一资产+路径重复调用返回同一身份。</summary>
    public async Task<AssetFileRecord> BindAssetFileAsync(
        AssetId assetId, string path, string? contentHash = null, long? fileSize = null,
        CancellationToken ct = default) =>
        await CallAsync<AssetFileRecord>(Methods.BindAssetFile,
            TokenParams(new { assetId = assetId.Value, path, contentHash, fileSize }), ct);

    /// <summary>迁移或重命名：FileId 不变，位置与 LocationId 更新。</summary>
    public async Task<AssetFileRecord> MoveAssetFileAsync(
        FileId fileId, string newPath, bool? isRename = null, string? operationId = null,
        string? contentHash = null, long? fileSize = null, CancellationToken ct = default) =>
        await CallAsync<AssetFileRecord>(Methods.MoveAssetFile,
            TokenParams(new
            {
                fileId = fileId.Value, newPath, isRename, operationId, contentHash, fileSize,
            }), ct);

    public async Task<IReadOnlyList<AssetFileRecord>> ListAssetFilesAsync(
        AssetId assetId, bool includeHistory = true, CancellationToken ct = default) =>
        await CallAsync<List<AssetFileRecord>>(Methods.ListAssetFiles,
            TokenParams(new { assetId = assetId.Value, includeHistory }), ct) ?? [];

    /// <summary>标记文件状态（缺失 / 卷离线）。FileId 与历史位置保持不变。</summary>
    public async Task<AssetFileRecord> SetAssetFileStateAsync(
        FileId fileId, AssetFileState state, CancellationToken ct = default) =>
        await CallAsync<AssetFileRecord>(Methods.SetAssetFileState,
            TokenParams(new { fileId = fileId.Value, state = state.ToString() }), ct);

    /// <summary>按路径反查当前绑定。用于 Cleaner 独立扫描后认领 Library 已有资产。</summary>
    public async Task<AssetFileLookup> GetAssetFileByPathAsync(string path, CancellationToken ct = default) =>
        await CallAsync<AssetFileLookup>(Methods.GetAssetFileByPath, TokenParams(new { path }), ct)
        ?? new AssetFileLookup();

    /// <summary>无法送达的事件记录（离线对账用）。事件本体仍在日志中，重连后按游标补拉。</summary>
    public async Task<IReadOnlyList<EventDeliveryFailure>> GetDeliveryFailuresAsync(
        string? applicationId = null, CancellationToken ct = default) =>
        await CallAsync<List<EventDeliveryFailure>>(Methods.GetDeliveryFailures,
            TokenParams(new { applicationId }), ct) ?? [];

    // ---------------- 通用域（v1.1） ----------------

    /// <summary>发布通用领域事件；不要求 Asset ID。</summary>
    public async Task<EventEnvelope> PublishDomainEventAsync(
        DomainEventPublishRequest request, CancellationToken ct = default) =>
        await CallAsync<EventEnvelope>(Methods.PublishDomainEvent, TokenParams(request), ct);

    /// <summary>创建通用领域任务（Type=DomainTask，使用 InputObjects 而非 Asset ID）。</summary>
    public async Task<TaskRecord> CreateDomainTaskAsync(
        string targetApplicationId,
        string taskName,
        string domain,
        IReadOnlyList<PlatformObjectRef>? inputObjects = null,
        JsonObject? parameters = null,
        string? correlationId = null,
        string? parentTaskId = null,
        string? idempotencyKey = null,
        CancellationToken ct = default) =>
        await CreateTaskAsync(new TaskCreateRequest
        {
            Type = TaskType.DomainTask,
            Domain = domain,
            TaskName = taskName,
            TargetApplicationId = targetApplicationId,
            InputObjects = inputObjects ?? [],
            Parameters = parameters,
            CorrelationId = correlationId,
            ParentTaskId = parentTaskId,
            IdempotencyKey = idempotencyKey,
        }, ct);

    /// <summary>
    /// 通用方法调用逃生舱：调用 Host 已声明支持但本 SDK 尚未强类型化的方法。
    /// 仍经过 Host 的令牌与能力授权；仅建议在版本探测后使用。
    /// </summary>
    public async Task<T> InvokeAsync<T>(string method, object? parameters = null, CancellationToken ct = default)
    {
        var jsonParams = JsonDefaults.ToObject(parameters);

        if (_token is not null)
        {
            jsonParams ??= new JsonObject();
            if (!jsonParams.ContainsKey("token"))
            {
                jsonParams["token"] = _token;
            }
        }

        return await CallAsync<T>(method, jsonParams, ct);
    }

    // ---------------- 任务 ----------------

    public async Task<TaskRecord> CreateTaskAsync(TaskCreateRequest request, CancellationToken ct = default) =>
        await CallAsync<TaskRecord>(Methods.CreateTask, TokenParams(request), ct);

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
        if (_eventTransport is not null)
        {
            throw new InvalidOperationException("Events are already subscribed on this client.");
        }

        var eventTransport = new PipeTransport(_options.PipeName);
        try
        {
            await eventTransport.ConnectAsync(_options.HostExecutablePath, _options.AutoStartHost, _options.ConnectTimeoutMs);

            // 注册必须发生在事件连接上：令牌与会话一一对应。若用主管道注册、
            // 再把主管道令牌拿到事件管道上订阅，Host 会判为未注册（此前的实际缺陷）。
            var registration = await RegisterAsync(eventTransport, ct);
            _eventToken = registration.Token;
            _eventTransport = eventTransport;

            // 先挂通知处理器，再发 subscribe：服务端在处理 subscribe 时会立即推送
            // 断线期间的补拉事件，若处理器晚于响应挂载，补拉通知会在窗口期内被丢弃
            // （consumer-offline 场景曾经因此丢事件）。
            eventTransport.NotificationReceived += (_, notification) =>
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

            await eventTransport.CallAsync(
                Methods.SubscribeEvents, new JsonObject { ["token"] = _eventToken }, ct);
        }
        catch
        {
            _eventTransport = null;
            _eventToken = null;
            await eventTransport.DisposeAsync();
            throw;
        }
    }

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

    /// <summary>在指定连接上完成注册。每个连接都要独立注册，令牌不可跨连接复用。</summary>
    private async Task<RegistrationResult> RegisterAsync(PipeTransport transport, CancellationToken ct)
    {
        var registration = new ApplicationRegistration
        {
            ApplicationId = _options.ApplicationId,
            DisplayName = _options.DisplayName,
            Version = _options.Version,
            Kind = _options.Kind,
            Capabilities = _options.Capabilities,
            ProtocolVersion = _options.ClientProtocolVersion,
            CapabilityDeclarations = _options.CapabilityDeclarations,
            Domains = _options.Domains,
        };

        return await CallAsync<RegistrationResult>(transport, Methods.RegisterApplication, registration, ct);
    }

    private JsonObject TokenParams() => new() { ["token"] = _token };

    private JsonObject TokenParams(object values)
    {
        var obj = JsonDefaults.ToObject(values)!;
        obj["token"] = _token;
        return obj;
    }

    private async Task<T> CallAsync<T>(string method, object? parameters, CancellationToken ct) =>
        await CallAsync<T>(_transport, method, parameters, ct);

    private async Task<T> CallAsync<T>(PipeTransport transport, string method, object? parameters, CancellationToken ct)
    {
        await _callGate.WaitAsync(ct);
        try
        {
            var result = await transport.CallAsync(method, JsonDefaults.ToObject(parameters), ct);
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
