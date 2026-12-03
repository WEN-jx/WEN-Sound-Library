using System.Text.Json.Nodes;

namespace WEN.Audio.Contracts;

/// <summary>
/// 协议版本（ADR-010/ADR-011/ADR-012）。1.x 均为向后兼容的增量子版本：
/// 旧客户端仍可连接；新增能力通过方法/字段/特性发现，不改变既有线格式含义。
/// 1.2 增补：公共文件身份（BindAssetFile/MoveAssetFile/ListAssetFiles/GetAssetFileByPath）
/// 与事件投递失败可见性（GetDeliveryFailures）。
/// </summary>
public static class ProtocolVersions
{
    /// <summary>当前 Host 协议版本。</summary>
    public const string Current = "1.4";

    /// <summary>Host 仍接受的最低客户端协议版本。</summary>
    public const string MinClient = "1.0";

    /// <summary>契约包版本。</summary>
    public const string Contract = "1.4";

    /// <summary>
    /// Host 实现版本。与协议版本同号推进，但语义不同：
    /// 协议版本决定线格式兼容，实现版本只用于排障与日志核对。
    /// </summary>
    public const string Host = "1.4.0";
}

/// <summary>协议特性名（GetPlatformInfo.ProtocolFeatures），用于客户端能力探测。</summary>
public static class ProtocolFeatures
{
    public const string ApplicationDomains = "application-domains";
    public const string CapabilityDeclarations = "capability-declarations";
    public const string ObjectReferences = "object-references";
    public const string DomainEvents = "domain-events";
    public const string DomainTasks = "domain-tasks";
    public const string AudioBus = "audio-bus";

    /// <summary>公共文件身份：Asset ← FileId → LocationId 映射与迁移保身份（v1.2）。</summary>
    public const string FileIdentity = "file-identity";

    /// <summary>事件投递失败可查（GetDeliveryFailures），用于离线对账（v1.2）。</summary>
    public const string DeliveryTracking = "delivery-tracking";

    /// <summary>本机能力说明书：发现/登记/验证/导出（v1.3）。</summary>
    public const string CapabilityCatalog = "capability-catalog";

    /// <summary>插件发现（VST3 / VST2）与插件级验证分级（v1.3）。</summary>
    public const string PluginDiscovery = "plugin-discovery";

    /// <summary>可单独触发的能力验证（VerifyTools）与验证等级（v1.3）。</summary>
    public const string ToolVerification = "tool-verification";

    /// <summary>增量扫描与扫描历史（GetScanHistory）（v1.4）。</summary>
    public const string IncrementalScan = "incremental-scan";

    /// <summary>音源库根目录管理（List/Add/RemoveLibraryRoot）（v1.4）。</summary>
    public const string LibraryRoots = "library-roots";

    /// <summary>插件探测结果上报（ReportPluginProbe）——由具备宿主能力的产品上报（v1.4）。</summary>
    public const string PluginProbe = "plugin-probe";

    public static readonly IReadOnlyList<string> All =
    [
        ApplicationDomains,
        CapabilityDeclarations,
        ObjectReferences,
        DomainEvents,
        DomainTasks,
        AudioBus,
        FileIdentity,
        DeliveryTracking,
        CapabilityCatalog,
        PluginDiscovery,
        ToolVerification,
        IncrementalScan,
        LibraryRoots,
        PluginProbe,
    ];
}

/// <summary>
/// 公共域命名空间。域是身份边界，不是业务数据容器：
/// Platform 只传递域内对象的引用，不接管对象数据。
/// </summary>
public static class PlatformDomains
{
    /// <summary>Cleaner / Library 共用的音频资产域。</summary>
    public const string Asset = "wen.audio.asset";

    /// <summary>Audio Bus 的设备/会话/路由/快照域（不使用 Sound Asset ID）。</summary>
    public const string AudioBus = "wen.audio.bus";
}

/// <summary>各域常用对象类型；域可以声明自己的扩展类型。</summary>
public static class PlatformObjectTypes
{
    // wen.audio.asset
    public const string Asset = "Asset";
    public const string Library = "Library";
    public const string Folder = "Folder";

    // wen.audio.bus
    public const string AudioDevice = "Device";
    public const string AudioSession = "Session";
    public const string AudioRouting = "Routing";
    public const string AudioSnapshot = "Snapshot";
}

/// <summary>
/// 通用能力声明名。v1.1 起，域能力使用可扩展字符串声明；
/// v1.0 的 <see cref="Capability"/> 枚举继续保留，二者在授权时按“或”合并。
/// </summary>
public static class CapabilityNames
{
    public const string PublishEvent = "platform.event.publish";
    public const string TaskInitiator = "platform.task.initiate";
    public const string TaskExecutor = "platform.task.execute";

    public const string AudioDeviceRead = "audio.device.read";
    public const string AudioDeviceControl = "audio.device.control";
    public const string AudioSessionRead = "audio.session.read";
    public const string AudioSessionControl = "audio.session.control";
    public const string AudioRoutingRead = "audio.routing.read";
    public const string AudioRoutingWrite = "audio.routing.write";
    public const string AudioSnapshotRead = "audio.snapshot.read";
    public const string AudioSnapshotManage = "audio.snapshot.manage";

    /// <summary>读取本机能力说明书（Library / Sound Designer 的常规权限）。</summary>
    public const string CapabilityRead = "platform.capability.read";

    /// <summary>触发本机能力扫描（会遍历注册表与插件目录，属较重操作）。</summary>
    public const string CapabilityDiscover = "platform.capability.discover";

    /// <summary>触发能力验证（可能启动被验证的程序）。</summary>
    public const string CapabilityVerify = "platform.capability.verify";

    /// <summary>管理扫描配置（增删音源库根目录）。</summary>
    public const string CapabilityConfigure = "platform.capability.configure";
}

/// <summary>
/// 应用能力声明（可扩展字符串形式）。适合新域和未来 WEN 软件，
/// 不要求每增加一种能力就修改公共枚举。
/// </summary>
public sealed record CapabilityDeclaration
{
    /// <summary>规范能力名，如 "audio.device.control"。</summary>
    public required string Name { get; init; }

    /// <summary>能力语义版本。</summary>
    public string Version { get; init; } = "1.0";

    public string? Description { get; init; }
}

/// <summary>
/// 应用声明的业务域。Platform 用它做发现和边界说明，不复制域内业务数据。
/// </summary>
public sealed record DomainDeclaration
{
    /// <summary>域命名空间，如 "wen.audio.asset" / "wen.audio.bus"。</summary>
    public required string Domain { get; init; }

    /// <summary>该应用在此域中拥有/处理的对象类型。</summary>
    public IReadOnlyList<string> ObjectTypes { get; init; } = [];

    public string Version { get; init; } = "1.0";
}

/// <summary>
/// 跨域对象引用。它是“身份指针”，不是对象数据副本：
/// Platform 不要求 Audio Bus 使用 Asset ID，也不把设备/会话强行映射为 Asset。
/// </summary>
public sealed record PlatformObjectRef
{
    public required string Domain { get; init; }

    public required string Type { get; init; }

    public required string Id { get; init; }

    /// <summary>对象权威应用（可空：公共/平台对象）。</summary>
    public string? ApplicationId { get; init; }

    public string? DisplayName { get; init; }

    /// <summary>可选展示/路由元数据；权威数据仍在所属应用。</summary>
    public JsonObject? Metadata { get; init; }
}

/// <summary>
/// 通用领域事件发布请求（PublishDomainEvent）。
/// 事件身份由 EventEnvelope 承载；本请求只描述业务语义。
/// </summary>
public sealed record DomainEventPublishRequest
{
    /// <summary>事件所属域，如 "wen.audio.bus"。</summary>
    public required string Domain { get; init; }

    /// <summary>稳定事件名，如 "audio-bus.device-added"。</summary>
    public required string EventName { get; init; }

    /// <summary>事件主体（可选）。</summary>
    public PlatformObjectRef? Subject { get; init; }

    /// <summary>其他相关对象引用。</summary>
    public IReadOnlyList<PlatformObjectRef> Objects { get; init; } = [];

    public required JsonObject Payload { get; init; }

    public string? CorrelationId { get; init; }

    public string? CausationId { get; init; }

    public string? TaskId { get; init; }

    /// <summary>可选幂等键；相同键重复发布返回既有事件，不重复追加。</summary>
    public string? IdempotencyKey { get; init; }
}

/// <summary>
/// 通用任务对象变更。资产域仍可使用强类型 <see cref="TaskAssetChange"/>;
/// Audio Bus 等域使用本类型，避免把设备/会话/路由映射成 Asset ID。
/// </summary>
public sealed record TaskObjectChange
{
    public required PlatformObjectRef Object { get; init; }

    /// <summary>变更类型，如 "created" / "updated" / "removed" / "applied"。</summary>
    public required string ChangeKind { get; init; }

    public JsonObject? Before { get; init; }

    public JsonObject? After { get; init; }
}
