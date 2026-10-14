namespace WENSoundLibrary.Core.Models;

// ============================================================================
// 固定枚举词汇表（Stage 1 冻结，后续阶段共用）。
// Platform 契约的 TaskStatus → TaskProjectionStatus 的映射只在 Platform
// 适配层进行，Core 内部只使用本文件的枚举值。
// ============================================================================

/// <summary>音频文件物理/生命周期状态（audio_files.state）。</summary>
public enum AudioFileState
{
    /// <summary>已索引且上次扫描确认存在。</summary>
    Known = 0,

    /// <summary>上次扫描未发现（卷在线但文件消失）。</summary>
    Missing = 1,

    /// <summary>所在卷整体离线，绝不能自动判 Missing（ARCHITECTURE §9）。</summary>
    OfflineVolume = 2,

    /// <summary>本地与平台信息冲突，等待用户/平台消解。</summary>
    Conflict = 3,
}

/// <summary>技术信息探测状态（audio_files.probe_status）。</summary>
public enum ProbeStatus
{
    Ok = 0,
    Failed = 1,
}

/// <summary>内容哈希状态（audio_files.hash_status）。仅 Computed 才可用于同内容提示。</summary>
public enum HashStatus
{
    Pending = 0,
    Computing = 1,
    Computed = 2,
    Failed = 3,
}

/// <summary>平台同步状态（audio_files.platform_sync_state）。</summary>
public enum PlatformSyncState
{
    NotRegistered = 0,
    Queued = 1,
    Registered = 2,
    Projected = 3,
    Error = 4,
}

/// <summary>重命名条目状态（rename_history.status）。</summary>
public enum RenameStatus
{
    Applied = 0,
    Undone = 1,
    Failed = 2,
}

/// <summary>扫描会话状态（scan_sessions.status）。</summary>
public enum ScanSessionStatus
{
    Running = 0,
    Completed = 1,
    Failed = 2,
    Cancelled = 3,
    Interrupted = 4,
}

/// <summary>扫描模式（scan_sessions.mode）。</summary>
public enum ScanMode
{
    Full = 0,
    Incremental = 1,
}

/// <summary>离线发件箱状态（outbox_messages.status）。</summary>
public enum OutboxStatus
{
    Pending = 0,
    Done = 1,
    FailedPermanent = 2,
}

/// <summary>
/// Cleaner 整理任务本地投影状态（task_projection.status）。
/// 覆盖 ARCHITECTURE §7 的全状态模型（待整理/已提交/执行中/部分成功/已完成/失败/等待用户/已取消/可恢复）。
/// </summary>
public enum TaskProjectionStatus
{
    WaitingSubmit = 0,
    Submitted = 1,
    Accepted = 2,
    Running = 3,
    PartialSuccess = 4,
    Completed = 5,
    Failed = 6,
    WaitingForUser = 7,
    Cancelled = 8,
    Recoverable = 9,
}

/// <summary>
/// 元数据来源（file_user_meta.source / file_tags.source，列默认 2=User）。
/// 非 Stage 1 冻结词表，按 DATA_MODEL.md 列默认值语义补充。
/// </summary>
/// <summary>
/// 元数据来源与写入所有权（开发单 §五：Embedded/Cleaner/User/Imported/Ai/Platform）。
/// 数值与 Platform 契约 MetadataSource 严格一致（WEN.Audio.Contracts.MetadataSource），
/// 本地存储 = 投影时零转换。User=2 是用户确认的唯一合法来源（宪法 5.1）。
/// </summary>
public enum MetaSource
{
    Embedded = 0,
    Cleaner = 1,
    User = 2,
    Imported = 3,
    Ai = 4,
    Platform = 5,
}
