namespace WENSoundLibrary.Core.Models;

/// <summary>
/// Platform 离线发件箱（outbox_messages 表）。所有上线操作经此队列幂等重放
/// （ARCHITECTURE §7）。Kind 为整数业务类型，具体常量在 Platform 阶段定义。
/// </summary>
public sealed record OutboxMessage(
    string Id,
    int Kind,
    string PayloadJson,
    string IdempotencyKey,
    long CreatedAtMs,
    int Attempts,
    long NextAttemptAtMs,
    string? LastError,
    OutboxStatus Status);

/// <summary>
/// Cleaner 整理任务本地投影（task_projection 表）。
/// Type 为整数任务类型，具体常量在 Platform 阶段定义；
/// Status 使用 Models.Enums.TaskProjectionStatus（平台 TaskStatus 的映射只在 Platform 适配层进行）。
/// </summary>
public sealed record TaskProjection(
    string Id,
    int Type,
    TaskProjectionStatus Status,
    string TargetApplicationId,
    string? CorrelationId,
    string? IdempotencyKey,
    int InputCount,
    int SuccessCount,
    int FailureCount,
    int SkippedCount,
    string? WaitingReason,
    string? ErrorJson,
    string? ResultJson,
    long CreatedAtMs,
    long UpdatedAtMs,
    long? CompletedAtMs);

/// <summary>
/// 任务资产变更（task_asset_change 表）：Cleaner 结果中单个资产的物理位置变更。
/// Applied=false 的条目由 RenameExecutor 后续应用到本地 audio_files。
/// </summary>
public sealed record TaskAssetChange(
    string TaskId,
    string AssetId,
    string? OldPath,
    string? NewPath,
    int? NewState,
    string? OperationId,
    bool Applied,
    long? AppliedAtMs);
