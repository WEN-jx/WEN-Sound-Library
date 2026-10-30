using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WEN.Audio.Contracts;

/// <summary>跨应用任务记录（宪法 7.1）。</summary>
public sealed record TaskRecord
{
    public required string TaskId { get; init; }

    public required TaskType Type { get; init; }

    /// <summary>任务对象 Schema 版本（v1.1 领域任务为 1.1）。</summary>
    public string SchemaVersion { get; init; } = SchemaVersions.Task;

    /// <summary>v1.1 通用任务所属域；资产任务可留空。</summary>
    public string? Domain { get; init; }

    /// <summary>v1.1 通用任务名（如 audio-bus.capture-snapshot）。</summary>
    public string? TaskName { get; init; }

    public required string SourceApplicationId { get; init; }

    public required string TargetApplicationId { get; init; }

    public required TaskStatus Status { get; init; }

    public IReadOnlyList<AssetId> InputAssets { get; init; } = [];

    /// <summary>v1.1 通用输入对象引用（不要求 Asset ID）。</summary>
    public IReadOnlyList<PlatformObjectRef> InputObjects { get; init; } = [];

    public IReadOnlyList<AssetId> OutputAssets { get; init; } = [];

    /// <summary>v1.1 通用输出对象引用。</summary>
    public IReadOnlyList<PlatformObjectRef> OutputObjects { get; init; } = [];

    /// <summary>任务参数（规则、分类、保护清单等）。</summary>
    public JsonObject? Parameters { get; init; }

    public TaskResult? Result { get; init; }

    public TaskError? Error { get; init; }

    public string? CorrelationId { get; init; }

    public string? ParentTaskId { get; init; }

    /// <summary>WaitingForUser 时的原因（人类可读）。</summary>
    public string? WaitingReason { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? CompletedAt { get; init; }
}

/// <summary>任务结果（宪法 7.3 第五步）。</summary>
public sealed record TaskResult
{
    public required int SuccessCount { get; init; }
    public required int FailureCount { get; init; }
    public required int SkippedCount { get; init; }

    /// <summary>部分完成：有失败或跳过（与"完成"区分，宪法 7.3）。</summary>
    [JsonIgnore]
    public bool IsPartial => FailureCount > 0 || SkippedCount > 0;

    public IReadOnlyList<TaskAssetChange> Changes { get; init; } = [];

    /// <summary>v1.1 通用对象变更（Audio Bus 等非资产域）。</summary>
    public IReadOnlyList<TaskObjectChange> ObjectChanges { get; init; } = [];

    /// <summary>v1.1 通用输出对象引用。</summary>
    public IReadOnlyList<PlatformObjectRef> OutputObjects { get; init; } = [];

    public IReadOnlyList<string> OperationIds { get; init; } = [];

    public IReadOnlyList<TaskError> Errors { get; init; } = [];

    public JsonObject? Summary { get; init; }
}

public sealed record TaskAssetChange
{
    public required AssetId AssetId { get; init; }
    public string? OldLocation { get; init; }
    public string? NewLocation { get; init; }
    public AssetState? State { get; init; }
    public string? OperationId { get; init; }
}

public sealed record TaskError
{
    public required string Code { get; init; }
    public required string Message { get; init; }
    public string? AssetId { get; init; }
    public string? Detail { get; init; }
}

/// <summary>任务创建请求（公共契约）。</summary>
public sealed record TaskCreateRequest
{
    public required TaskType Type { get; init; }

    /// <summary>v1.1 通用任务所属域。</summary>
    public string? Domain { get; init; }

    /// <summary>v1.1 通用任务名；Type=DomainTask 时必填。</summary>
    public string? TaskName { get; init; }

    public required string TargetApplicationId { get; init; }

    public IReadOnlyList<AssetId> InputAssets { get; init; } = [];

    /// <summary>v1.1 通用输入对象引用；与 InputAssets 二选一或并存。</summary>
    public IReadOnlyList<PlatformObjectRef> InputObjects { get; init; } = [];

    public JsonObject? Parameters { get; init; }

    public string? CorrelationId { get; init; }

    public string? ParentTaskId { get; init; }

    /// <summary>可选任务 Schema 版本；领域任务默认 1.1。</summary>
    public string? SchemaVersion { get; init; }

    /// <summary>幂等键：重复提交同一键返回同一任务（宪法 7.3 幂等性）。</summary>
    public string? IdempotencyKey { get; init; }
}

/// <summary>任务状态机：合法转换（宪法 7.2）。</summary>
public static class TaskStateMachine
{
    private static readonly Dictionary<TaskStatus, TaskStatus[]> Legal = new()
    {
        // Created 与 Pending 均为可接手态（IsClaimable）：CreateTask 后任务立即可被 AcceptTask 领取，
        // 无需先经 Pending（Pending 保留给显式的"延后/排队"流程）。
        [TaskStatus.Created] = [TaskStatus.Pending, TaskStatus.Accepted, TaskStatus.Cancelled],
        [TaskStatus.Pending] = [TaskStatus.Accepted, TaskStatus.Cancelled],
        [TaskStatus.Accepted] = [TaskStatus.Running, TaskStatus.WaitingForUser, TaskStatus.Cancelled],
        [TaskStatus.Running] = [TaskStatus.Completed, TaskStatus.Failed, TaskStatus.WaitingForUser, TaskStatus.Cancelled, TaskStatus.Interrupted],
        [TaskStatus.WaitingForUser] = [TaskStatus.Running, TaskStatus.Cancelled, TaskStatus.Failed],
        [TaskStatus.Interrupted] = [TaskStatus.Running, TaskStatus.Failed, TaskStatus.Recoverable, TaskStatus.Cancelled],
        [TaskStatus.Recoverable] = [TaskStatus.Running, TaskStatus.Failed, TaskStatus.Cancelled],
        [TaskStatus.Completed] = [],
        [TaskStatus.Failed] = [TaskStatus.Recoverable],
        [TaskStatus.Cancelled] = [],
    };

    public static bool CanTransition(TaskStatus from, TaskStatus to)
    {
        if (from == to)
        {
            // 允许幂等重放同一状态（重复提交不报错），但 Completed/Failed/Cancelled 不再前进。
            return IsTerminal(from) == false;
        }

        return Legal.TryGetValue(from, out var next) && next.Contains(to);
    }

    public static IReadOnlyList<TaskStatus> LegalTransitions(TaskStatus from) =>
        Legal.TryGetValue(from, out var next) ? next : [];

    public static bool IsTerminal(TaskStatus status) =>
        status is TaskStatus.Completed or TaskStatus.Failed or TaskStatus.Cancelled;

    /// <summary>可被目标应用"接手"的状态。</summary>
    public static bool IsClaimable(TaskStatus status) => status is TaskStatus.Created or TaskStatus.Pending;
}

/// <summary>操作记录（宪法 6.4：操作意图登记 → 执行 → 验证 → 提交 → 事件）。</summary>
public sealed record OperationRecord
{
    public required string OperationId { get; init; }

    public required OperationType Type { get; init; }

    public required string SourceApplicationId { get; init; }

    public required OperationStatus Status { get; init; }

    public IReadOnlyList<AssetId> AssetIds { get; init; } = [];

    public string? TaskId { get; init; }

    /// <summary>外部批次号（如 Cleaner Operations.BatchId），用于跨系统对账。</summary>
    public string? BatchId { get; init; }

    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? CompletedAt { get; init; }

    public JsonObject? Details { get; init; }
}
