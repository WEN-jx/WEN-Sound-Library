namespace WENSoundLibrary.Core.Models;

/// <summary>扫描会话（scan_sessions 表：进度/取消/恢复/错误）。</summary>
public sealed record ScanSession(
    string Id,
    string LibraryId,
    ScanMode Mode,
    long StartedAtMs,
    long? FinishedAtMs,
    ScanSessionStatus Status,
    string? CursorPath,
    int FilesSeen,
    int Added,
    int Updated,
    int Missing,
    int Errors,
    string? ErrorJson);

/// <summary>重要操作登记（operation_log 表；每次"有所谓"的写操作都应留痕，ARCHITECTURE §10）。</summary>
public sealed record OperationLogRecord(
    string Id,
    int Kind,
    int Status,
    string? ScopeJson,
    long StartedAtMs,
    long? FinishedAtMs,
    string? DetailJson);

/// <summary>
/// 重命名历史（rename_history 表）。Undone 状态由 UndoAsync 回写 undone_at_ms；
/// batch_id 支持整批预览/确认/回退（ARCHITECTURE §5 IRenameEngine）。
/// </summary>
public sealed record RenameHistoryEntry(
    string Id,
    string AudioFileId,
    string BatchId,
    string? RuleJson,
    string OldPath,
    string NewPath,
    string OldFileName,
    string NewFileName,
    RenameStatus Status,
    string? Error,
    long CreatedAtMs,
    long? UndoneAtMs);
