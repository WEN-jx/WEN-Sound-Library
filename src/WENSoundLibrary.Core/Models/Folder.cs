namespace WENSoundLibrary.Core.Models;

/// <summary>
/// 文件夹投影（folders 表：导航树/计数/缺失检测）。
/// 由 Scan 阶段按扫描结果整库重建，不手工逐行维护。
/// </summary>
public sealed record FolderRecord(
    string Id,
    string LibraryId,
    string Path,
    string ParentPath,
    string Name,
    int Depth,
    int FileCount,
    int MissingFileCount,
    long UpdatedAtMs);
