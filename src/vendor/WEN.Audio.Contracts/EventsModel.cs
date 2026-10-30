using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WEN.Audio.Contracts;

/// <summary>
/// 公共事件信封（宪法 6.3）。事件一经持久化不可变；
/// Sequence 由 Host 写入时分配（单调递增）。
/// </summary>
public sealed record EventEnvelope
{
    public required string EventId { get; init; }

    public required EventType EventType { get; init; }

    /// <summary>v1.1 通用事件的域；资产事件可留空（由 AssetId 语义隐含）。</summary>
    public string? Domain { get; init; }

    /// <summary>v1.1 通用事件名（如 audio-bus.device-added）；强类型 EventType 事件可留空。</summary>
    public string? EventName { get; init; }

    /// <summary>事件主体引用；v1.1 通用事件使用，资产事件可继续使用 AssetId。</summary>
    public PlatformObjectRef? Subject { get; init; }

    /// <summary>其他相关对象引用。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyList<PlatformObjectRef>? Objects { get; init; }

    /// <summary>Payload 的 Schema 版本（如 "1.0"），与协议版本分离（ADR-010）。</summary>
    public string SchemaVersion { get; init; } = SchemaVersions.EventSchema;

    public required string SourceApplicationId { get; init; }

    public AssetId? AssetId { get; init; }

    public string? ContentId { get; init; }

    public string? OperationId { get; init; }

    public string? TaskId { get; init; }

    /// <summary>全局单调序号。Host 持久化时分配；未持久化为 0。</summary>
    public long Sequence { get; init; }

    /// <summary>事件发生时间（生产者时钟，UTC）。</summary>
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;

    public required JsonObject Payload { get; init; }

    public string? CorrelationId { get; init; }

    /// <summary>因果链：本事件由哪条事件/操作触发（LoopGuard 依据，ADR-007）。</summary>
    public string? CausationId { get; init; }

    /// <summary>幂等键：消费者对同一键不得重复执行破坏性动作。</summary>
    public required string IdempotencyKey { get; init; }
}

// ---------- 事件 Payload（常用事件的强类型载荷；其余事件以 JsonObject 传递） ----------

public sealed record AssetCreatedPayload
{
    public required AssetId AssetId { get; init; }
    public string? ContentId { get; init; }
    public required Asset Asset { get; init; }
    public string? OperationId { get; init; }
}

public sealed record AssetMovedPayload
{
    public required AssetId AssetId { get; init; }
    public required string OldPath { get; init; }
    public required string NewPath { get; init; }
    public string? OperationId { get; init; }
    public string? ContentId { get; init; }
}

public sealed record AssetRenamedPayload
{
    public required AssetId AssetId { get; init; }
    public required string OldFileName { get; init; }
    public required string NewFileName { get; init; }
    public string? OldPath { get; init; }
    public string? NewPath { get; init; }
    public string? OperationId { get; init; }
}

public sealed record AssetDeletedPayload
{
    public required AssetId AssetId { get; init; }
    public string? Path { get; init; }
    public string? OperationId { get; init; }
    public string? Reason { get; init; }
}

public sealed record AssetRestoredPayload
{
    public required AssetId AssetId { get; init; }
    public required string RestoredPath { get; init; }
    public string? OperationId { get; init; }
}

public sealed record AssetMetadataChangedPayload
{
    public required AssetId AssetId { get; init; }
    public required string SourceApplicationId { get; init; }
    public required IReadOnlyList<string> ChangedFields { get; init; }
    public MetadataSource FieldOwner { get; init; }
    public string? OperationId { get; init; }
}

public sealed record AssetHashUpdatedPayload
{
    public required AssetId AssetId { get; init; }
    public required string ContentId { get; init; }
    public HashStatus Status { get; init; }
    public string? OperationId { get; init; }
}

public sealed record AssetVersionCreatedPayload
{
    public required AssetId AssetId { get; init; }
    public required AssetVersion Version { get; init; }
}

public sealed record AssetRelationshipCreatedPayload
{
    public required AssetRelationship Relationship { get; init; }
}

public sealed record OperationStartedPayload
{
    public required string OperationId { get; init; }
    public required OperationType Type { get; init; }
    public IReadOnlyList<AssetId>? AssetIds { get; init; }
    public string? TaskId { get; init; }
}

public sealed record OperationCompletedPayload
{
    public required string OperationId { get; init; }
    public required OperationType Type { get; init; }
    public IReadOnlyList<AssetId>? AssetIds { get; init; }
    public string? TaskId { get; init; }
    public JsonObject? Details { get; init; }
}

public sealed record OperationFailedPayload
{
    public required string OperationId { get; init; }
    public required OperationType Type { get; init; }
    public required TaskError Error { get; init; }
    public IReadOnlyList<AssetId>? AssetIds { get; init; }
    public string? TaskId { get; init; }
}

public sealed record TaskCreatedPayload
{
    public required string TaskId { get; init; }
    public required TaskType Type { get; init; }
    public required string TargetApplicationId { get; init; }
    public IReadOnlyList<AssetId> InputAssets { get; init; } = [];

    /// <summary>v1.1 通用任务域/任务名/对象引用。</summary>
    public string? Domain { get; init; }
    public string? TaskName { get; init; }
    public IReadOnlyList<PlatformObjectRef> InputObjects { get; init; } = [];
}

public sealed record TaskAcceptedPayload
{
    public required string TaskId { get; init; }
    public required string ApplicationId { get; init; }
}

public sealed record TaskCompletedPayload
{
    public required string TaskId { get; init; }
    public required TaskResult Result { get; init; }
}

public sealed record TaskFailedPayload
{
    public required string TaskId { get; init; }
    public required TaskError Error { get; init; }
}

public sealed record TaskCancelledPayload
{
    public required string TaskId { get; init; }
    public string? Reason { get; init; }
}

public sealed record LibraryChangedPayload
{
    public required string LibraryId { get; init; }
    public required string ChangeKind { get; init; }
    public string? Name { get; init; }
    public string? RootPath { get; init; }
}

public sealed record FolderChangedPayload
{
    public required string FolderId { get; init; }
    public required string ChangeKind { get; init; }
    public string? Path { get; init; }
    public string? LibraryId { get; init; }
}

/// <summary>
/// 一次事件投递失败记录（ADR-014）。事件本体已在 events 日志中持久化，
/// 这里只记录"这个应用没收到"，供应用重连后对账，不代表事件丢失。
/// </summary>
public sealed record EventDeliveryFailure
{
    public required string EventId { get; init; }

    public required string ApplicationId { get; init; }

    /// <summary>已尝试次数（含重试）。</summary>
    public required int Attempts { get; init; }

    public required string LastError { get; init; }

    public required DateTimeOffset FirstFailedAt { get; init; }

    public required DateTimeOffset LastFailedAt { get; init; }
}
