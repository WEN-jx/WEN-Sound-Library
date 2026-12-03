using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WEN.Audio.Contracts;

/// <summary>JSON-RPC 2.0 请求。Id 为 string 或 long。</summary>
public sealed record JsonRpcRequest
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("method")]
    public required string Method { get; init; }

    [JsonPropertyName("params")]
    public JsonObject? Params { get; init; }

    /// <summary>string 或 long；通知（无 Id）为 null。</summary>
    [JsonPropertyName("id")]
    public object? Id { get; init; }
}

/// <summary>JSON-RPC 2.0 响应（成功或错误二选一）。result 可为任意 JSON 值（对象/数组/标量）。</summary>
public sealed record JsonRpcResponse
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("id")]
    public object? Id { get; init; }

    [JsonPropertyName("result")]
    public JsonNode? Result { get; init; }

    [JsonPropertyName("error")]
    public JsonRpcErrorBody? Error { get; init; }

    public static JsonRpcResponse Success(object? id, JsonNode result) =>
        new() { Id = id, Result = result };

    public static JsonRpcResponse Fail(object? id, int code, string message, JsonObject? data = null) =>
        new() { Id = id, Error = new JsonRpcErrorBody { Code = code, Message = message, Data = data } };
}

public sealed record JsonRpcErrorBody
{
    [JsonPropertyName("code")]
    public required int Code { get; init; }

    [JsonPropertyName("message")]
    public required string Message { get; init; }

    [JsonPropertyName("data")]
    public JsonObject? Data { get; init; }
}

/// <summary>JSON-RPC 2.0 通知（Host 推送事件用）。</summary>
public sealed record JsonRpcNotification
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("method")]
    public required string Method { get; init; }

    [JsonPropertyName("params")]
    public required JsonObject Params { get; init; }
}

/// <summary>公共方法名（协议冻结，ADR-008/010）。</summary>
public static class Methods
{
    public const string Ping = "Ping";
    public const string RegisterApplication = "RegisterApplication";
    public const string GetPlatformInfo = "GetPlatformInfo";
    public const string CheckCompatibility = "CheckCompatibility";
    public const string GetApplicationCapabilities = "GetApplicationCapabilities";
    public const string ListApplications = "ListApplications";

    // v1.1 通用域接口
    public const string PublishDomainEvent = "PublishDomainEvent";

    public const string GetAsset = "GetAsset";
    public const string ResolveAsset = "ResolveAsset";
    public const string SearchAssets = "SearchAssets";
    public const string GetAssetLocation = "GetAssetLocation";
    public const string GetAssetRelationships = "GetAssetRelationships";
    public const string CreateAsset = "CreateAsset";
    public const string UpdateMetadata = "UpdateMetadata";
    public const string CreateAssetVersion = "CreateAssetVersion";
    public const string PublishAsset = "PublishAsset";

    public const string SubscribeEvents = "SubscribeEvents";
    public const string AcknowledgeEvent = "AcknowledgeEvent";

    public const string CreateTask = "CreateTask";
    public const string AcceptTask = "AcceptTask";
    public const string UpdateTaskStatus = "UpdateTaskStatus";
    public const string FailTask = "FailTask";
    public const string CompleteTask = "CompleteTask";
    public const string GetTaskResult = "GetTaskResult";
    public const string ListPendingTasks = "ListPendingTasks";
    public const string CancelTask = "CancelTask";

    public const string ReportOperation = "ReportOperation";
    public const string UpdateAssetLocation = "UpdateAssetLocation";

    // v1.2 公共文件身份（ADR-012）：Asset ↔ File ↔ Location 三方映射
    public const string BindAssetFile = "BindAssetFile";
    public const string MoveAssetFile = "MoveAssetFile";
    public const string SetAssetFileState = "SetAssetFileState";
    public const string ListAssetFiles = "ListAssetFiles";
    public const string GetAssetFileByPath = "GetAssetFileByPath";

    // v1.2 事件投递诊断（无法送达的事件记录，用于对账）
    public const string GetDeliveryFailures = "GetDeliveryFailures";

    // v1.3 本机能力说明书（ADR-015）：发现 → 登记 → 验证 → 对外读取
    public const string DiscoverTools = "DiscoverTools";
    public const string ListTools = "ListTools";
    public const string GetTool = "GetTool";
    public const string VerifyTools = "VerifyTools";
    public const string GetToolCatalog = "GetToolCatalog";

    // v1.4 扫描历史 / 音源库根目录 / 插件探测上报
    public const string GetScanHistory = "GetScanHistory";
    public const string ListLibraryRoots = "ListLibraryRoots";
    public const string AddLibraryRoot = "AddLibraryRoot";
    public const string RemoveLibraryRoot = "RemoveLibraryRoot";
    public const string ReportPluginProbe = "ReportPluginProbe";
}

/// <summary>推送用通知方法名。</summary>
public static class NotificationMethods
{
    public const string PlatformEvent = "PlatformEvent";
}

/// <summary>
/// 平台错误码。JSON-RPC 标准码 + 平台自定义区间 -32001..-32099。
/// 完整清单见 docs/Standards/error-codes.md。
/// </summary>
public static class ErrorCodes
{
    // JSON-RPC 标准
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;

    // 安全
    public const int Unauthorized = -32001;
    public const int TokenInvalid = -32002;
    public const int CapabilityDenied = -32003;
    public const int DestructiveOperationNotConfirmed = -32004;

    // 资产
    public const int AssetNotFound = -32010;
    public const int AssetLocationMissing = -32011;
    public const int AssetStateConflict = -32012;
    public const int ContentHashMismatch = -32013;
    public const int AssetAlreadyExists = -32014;
    public const int PendingVerification = -32015;

    // 任务
    public const int TaskNotFound = -32020;
    public const int TaskStateIllegal = -32021;
    public const int TaskNotTargetedAtYou = -32022;
    public const int TaskIdempotencyConflict = -32023;

    /// <summary>调用方既不是任务的发起方也不是执行方：无权读取或改变该任务（ADR-014）。</summary>
    public const int TaskNotAuthorized = -32024;

    // 操作
    public const int OperationNotFound = -32030;
    public const int ApplicationNotRegistered = -32031;
    public const int DuplicateIdempotencyKey = -32032;

    // 版本/迁移
    public const int VersionIncompatible = -32040;
    public const int MigrationInProgress = -32041;
    public const int StorageUnavailable = -32042;

    // 限流
    public const int RateLimited = -32050;

    // 通用域事件/任务（v1.1）
    public const int EventLoopDetected = -32060;

    // 公共文件身份（v1.2 / ADR-012）
    public const int AssetFileNotFound = -32070;
    public const int AssetFilePathConflict = -32071;

    // 本机能力说明书（v1.3 / ADR-015）
    public const int ToolNotFound = -32080;
    public const int DiscoveryFailed = -32081;
    public const int ToolVerificationUnsupported = -32082;

    // 音源库 / 插件探测（v1.4）
    public const int LibraryRootNotFound = -32083;
    public const int LibraryRootUnavailable = -32084;
    public const int PluginProbeRejected = -32085;

    public static string NameOf(int code) => code switch
    {
        ParseError => "PARSE_ERROR",
        InvalidRequest => "INVALID_REQUEST",
        MethodNotFound => "METHOD_NOT_FOUND",
        InvalidParams => "INVALID_PARAMS",
        InternalError => "INTERNAL_ERROR",
        Unauthorized => "UNAUTHORIZED",
        TokenInvalid => "TOKEN_INVALID",
        CapabilityDenied => "CAPABILITY_DENIED",
        DestructiveOperationNotConfirmed => "DESTRUCTIVE_OPERATION_NOT_CONFIRMED",
        AssetNotFound => "ASSET_NOT_FOUND",
        AssetLocationMissing => "ASSET_LOCATION_MISSING",
        AssetStateConflict => "ASSET_STATE_CONFLICT",
        ContentHashMismatch => "CONTENT_HASH_MISMATCH",
        AssetAlreadyExists => "ASSET_ALREADY_EXISTS",
        PendingVerification => "PENDING_VERIFICATION",
        TaskNotFound => "TASK_NOT_FOUND",
        TaskStateIllegal => "TASK_STATE_ILLEGAL",
        TaskNotTargetedAtYou => "TASK_NOT_TARGETED_AT_YOU",
        TaskIdempotencyConflict => "TASK_IDEMPOTENCY_CONFLICT",
        TaskNotAuthorized => "TASK_NOT_AUTHORIZED",
        OperationNotFound => "OPERATION_NOT_FOUND",
        ApplicationNotRegistered => "APPLICATION_NOT_REGISTERED",
        DuplicateIdempotencyKey => "DUPLICATE_IDEMPOTENCY_KEY",
        VersionIncompatible => "VERSION_INCOMPATIBLE",
        MigrationInProgress => "MIGRATION_IN_PROGRESS",
        StorageUnavailable => "STORAGE_UNAVAILABLE",
        RateLimited => "RATE_LIMITED",
        EventLoopDetected => "EVENT_LOOP_DETECTED",
        AssetFileNotFound => "ASSET_FILE_NOT_FOUND",
        AssetFilePathConflict => "ASSET_FILE_PATH_CONFLICT",
        ToolNotFound => "TOOL_NOT_FOUND",
        DiscoveryFailed => "DISCOVERY_FAILED",
        ToolVerificationUnsupported => "TOOL_VERIFICATION_UNSUPPORTED",
        LibraryRootNotFound => "LIBRARY_ROOT_NOT_FOUND",
        LibraryRootUnavailable => "LIBRARY_ROOT_UNAVAILABLE",
        PluginProbeRejected => "PLUGIN_PROBE_REJECTED",
        _ => "UNKNOWN",
    };
}

/// <summary>Host 内部异常：携带平台错误码，Protocol 层统一映射为 JSON-RPC 错误。</summary>
public sealed class PlatformException : Exception
{
    public int Code { get; }

    public JsonObject? ErrorData { get; }

    public PlatformException(int code, string message, JsonObject? data = null)
        : base(message)
    {
        Code = code;
        ErrorData = data;
    }

    public static PlatformException Param(string message) =>
        new(ErrorCodes.InvalidParams, message);

    public static PlatformException AssetNotFound(AssetId id) =>
        new(ErrorCodes.AssetNotFound, $"Asset '{id}' not found.");

    public static PlatformException TaskNotFound(string id) =>
        new(ErrorCodes.TaskNotFound, $"Task '{id}' not found.");

    public static PlatformException TaskStateIllegal(string taskId, TaskStatus from, TaskStatus to) =>
        new(ErrorCodes.TaskStateIllegal,
            $"Illegal task transition for '{taskId}': {from} -> {to}.");

    /// <summary>调用方不是该任务的参与方（既非发起方也非执行方）。</summary>
    public static PlatformException TaskNotAuthorized(string taskId, string applicationId, string source, string target) =>
        new(ErrorCodes.TaskNotAuthorized,
            $"Application '{applicationId}' is neither the source ('{source}') nor the target ('{target}') of task '{taskId}'.");

    public static PlatformException AssetFileNotFound(FileId id) =>
        new(ErrorCodes.AssetFileNotFound, $"Asset file '{id}' not found.");

    public static PlatformException ToolNotFound(string toolId) =>
        new(ErrorCodes.ToolNotFound, $"Tool '{toolId}' not found in the capability catalog.");

    public static PlatformException AssetFilePathConflict(string path, AssetId boundTo, AssetId requested) =>
        new(ErrorCodes.AssetFilePathConflict,
            $"Path '{path}' is already bound to asset '{boundTo}'; refusing to silently rebind to '{requested}'.");
}

/// <summary>公共 JSON 序列化选项（协议冻结：camelCase，枚举为字符串，时间 ISO-8601）。</summary>
public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Wire = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter(),
            new AssetIdConverter(),
            new ContentIdConverter(),
            new StringIdConverterFactory(),
        },
    };

    public static readonly JsonSerializerOptions Indented = new(JsonDefaults.Wire)
    {
        WriteIndented = true,
    };

    /// <summary>
    /// 把任意 DTO 转成线格式 <see cref="JsonObject"/>，用于装配 RPC 参数与事件载荷。
    /// 始终返回新实例（不与他人共享节点），调用方可安全地往结果里补字段。
    /// </summary>
    public static JsonObject? ToObject(object? value) => value switch
    {
        null => null,
        JsonObject obj => (JsonObject)obj.DeepClone(),
        JsonNode node => node.DeepClone() as JsonObject,
        string s => JsonNode.Parse(s) as JsonObject,
        _ => JsonSerializer.SerializeToNode(value, Wire) as JsonObject,
    };
}
