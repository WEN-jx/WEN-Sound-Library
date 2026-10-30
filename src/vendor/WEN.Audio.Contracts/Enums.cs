namespace WEN.Audio.Contracts;

/// <summary>资产状态（Platform 公共状态机，宪法 4.5）。</summary>
public enum AssetState
{
    /// <summary>可用：至少一个位置已验证存在。</summary>
    Available = 0,

    /// <summary>缺失：所有已知位置均不存在（未确认删除）。</summary>
    Missing = 1,

    /// <summary>已移动：位置已更新为新路径。</summary>
    Moved = 2,

    /// <summary>待验证：路径/内容匹配不确定，禁止错误合并（宪法 4.1）。</summary>
    PendingVerification = 3,

    /// <summary>已删除（经授权、可追溯的删除记录，非物理文件必然消失）。</summary>
    Deleted = 4,

    /// <summary>已恢复。</summary>
    Restored = 5,

    /// <summary>已知存在但未建立完整索引。</summary>
    Unindexed = 6,

    /// <summary>所在卷当前离线（硬盘未连接不得判 Deleted）。</summary>
    OfflineVolume = 7,

    /// <summary>冲突：多个来源给出不一致信息，需人工/应用裁决。</summary>
    Conflict = 8,
}

/// <summary>内容哈希计算状态（宪法 4.2）。</summary>
public enum HashStatus
{
    Pending = 0,
    Computing = 1,
    Computed = 2,
    Failed = 3,
}

public enum HashAlgorithm
{
    Sha256 = 0,
}

/// <summary>元数据字段来源与写入所有权（宪法 5.1）。</summary>
public enum MetadataSource
{
    Embedded = 0,   // 音频文件内嵌
    Cleaner = 1,    // Cleaner 扫描/整理产出
    User = 2,       // 用户手动确认
    Imported = 3,   // 外部导入（含 UCS 目录等）
    Ai = 4,         // AI 推断（必须可识别，不得冒充用户确认）
    Platform = 5,   // 平台内部维护
}

public enum LocationState
{
    Active = 0,
    Stale = 1,
    OfflineVolume = 2,
}

/// <summary>
/// 资产-文件映射行状态（ADR-012）。一个 FileId 在迁移过程中会留下多行：
/// 只有一行是 Active（当前位置），其余是历史位置，用于"文件去哪了"的追溯与恢复。
/// </summary>
public enum AssetFileState
{
    /// <summary>当前位置，文件中确实存在。</summary>
    Active = 0,

    /// <summary>路径已知但文件缺失（磁盘离线或被人为删除）。身份保留，不得据此删除资产。</summary>
    Missing = 1,

    /// <summary>历史位置：文件已迁往别处，该行仅用于追溯。</summary>
    Superseded = 2,

    /// <summary>所在卷离线（盘未插），与缺失区分开。</summary>
    OfflineVolume = 3,
}

/// <summary>资产版本变化原因（区分路径/元数据/内容变化，宪法 4.3）。</summary>
public enum VersionChangeReason
{
    Initial = 0,
    ContentChanged = 1,
    MetadataChanged = 2,
    PathChanged = 3,
    Derived = 4,
    Restored = 5,
}

public enum RelationshipKind
{
    VersionOf = 0,
    DerivedFrom = 1,
    DuplicateOf = 2,
    AlternateOf = 3,
    PartOf = 4,
    RelatedTo = 5,
}

/// <summary>应用种类。</summary>
public enum ApplicationKind
{
    SoundCleaner = 0,
    SoundLibrary = 1,
    Daw = 2,
    Plugin = 3,
    VideoEditor = 4,
    ThirdParty = 5,
    Tool = 6,

    /// <summary>Windows 音频设备/会话/路由控制器（v1.1）。</summary>
    AudioBus = 7,
}

/// <summary>应用能力发现（宪法 8.4）。</summary>
public enum Capability
{
    Scan = 0,
    Organize = 1,
    Move = 2,
    Rename = 3,
    Restore = 4,
    Hash = 5,
    Search = 6,
    Preview = 7,
    Tag = 8,
    Publish = 9,
    AssetManagement = 10,
    Resolve = 11,
    ImportPlace = 12,
    TimelineRead = 13,
    TimelineWrite = 14,
}

/// <summary>任务生命周期状态（宪法 7.2）。</summary>
public enum TaskStatus
{
    Created = 0,
    Pending = 1,
    Accepted = 2,
    Running = 3,
    Completed = 4,
    Failed = 5,
    Cancelled = 6,
    WaitingForUser = 7,
    Interrupted = 8,
    Recoverable = 9,
}

public enum TaskType
{
    OrganizeLibrary = 0,
    RenameAsset = 1,
    MoveAsset = 2,
    HashAsset = 3,
    RestoreAsset = 4,
    MetadataUpdate = 5,
    Custom = 99,

    /// <summary>v1.1 通用领域任务；具体语义由 TaskName 定义（如 audio-bus.capture-snapshot）。</summary>
    DomainTask = 100,
}

public enum OperationStatus
{
    Started = 0,
    Completed = 1,
    Failed = 2,
    Aborted = 3,
}

public enum OperationType
{
    Scan = 0,
    Hash = 1,
    Move = 2,
    Rename = 3,
    Delete = 4,
    Restore = 5,
    Organize = 6,
    MetadataUpdate = 7,
    Custom = 99,
}

/// <summary>公共事件类型（宪法 6.2）。</summary>
public enum EventType
{
    AssetCreated = 0,
    AssetMoved = 1,
    AssetRenamed = 2,
    AssetDeleted = 3,
    AssetRestored = 4,
    AssetMetadataChanged = 5,
    AssetHashUpdated = 6,
    AssetVersionCreated = 7,
    AssetRelationshipCreated = 8,
    FolderChanged = 9,
    LibraryChanged = 10,
    OperationStarted = 11,
    OperationCompleted = 12,
    OperationFailed = 13,
    TaskCreated = 14,
    TaskAccepted = 15,
    TaskCompleted = 16,
    TaskFailed = 17,
    TaskCancelled = 18,

    /// <summary>v1.1 通用领域事件；具体语义由 EventName + Domain + Subject 定义。</summary>
    DomainEvent = 100,
}

/// <summary>客户端连接状态（用于 UI 规范，宪法第十二部分）。</summary>
public enum ConnectionState
{
    Disconnected = 0,
    Connecting = 1,
    Connected = 2,
    Reconnecting = 3,
    Unavailable = 4,
}
