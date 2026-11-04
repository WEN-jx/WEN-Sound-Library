namespace WENSoundLibrary.Core.Models;

/// <summary>列表排序字段（keyset 游标的分候选键；Name 为默认，其余为 Nullable 数值键）。</summary>
public enum AudioSortField
{
    /// <summary>file_name COLLATE NOCASE（默认，命中 ix_audio_files_sort）。</summary>
    Name = 0,

    /// <summary>duration_ms（可空，NULL 在升序时最前、降序时最后）。</summary>
    DurationMs = 1,

    /// <summary>file_size。</summary>
    FileSize = 2,

    /// <summary>modified_time_ms。</summary>
    ModifiedTimeMs = 3,

    /// <summary>first_seen_at_ms（入库时间）。</summary>
    CreatedAtMs = 4,
}

/// <summary>
/// 列表查询参数（AudioFileRepository.QueryListItemsAsync）。
/// 游标语义：传入上一页末行的排序键与 id，实现 keyset 翻页（禁 OFFSET 深翻页，DATA_MODEL §4）。
/// </summary>
public sealed record AudioListItemQuery(
    string LibraryId,
    string? CategoryId = null,
    bool? Favorite = null,
    IReadOnlyList<string>? TagNames = null,
    AudioSortField SortField = AudioSortField.Name,
    bool Descending = false,

    /// <summary>上一页末行 file_name（SortField=Name 时的排序键游标；首页为 null）。</summary>
    string? AfterFileName = null,

    /// <summary>上一页末行 id（排序键重复时的决胜游标，必须随排序键一起提供）。</summary>
    string? AfterId = null,

    /// <summary>上一页末行数值排序键值（时长/大小/时间排序时使用；该键本身为 NULL 时传 null）。</summary>
    long? AfterSortValue = null,
    int Limit = 100);

/// <summary>
/// 列表投影（AudioListItem）：只含虚拟列表页需要的列，
/// 加上分类名与标签名（标签对分页行二次批量查询填充，不在主 SQL 聚合）。
/// </summary>
public sealed record AudioListItem(
    string Id,
    string FileName,
    string? DisplayName,
    string Extension,
    string Path,
    long FileSize,
    long? DurationMs,
    int? SampleRate,
    int? Channels,
    int? BitDepth,
    int? Bitrate,
    string? Codec,
    AudioFileState State,
    bool Favorite,
    string? CategoryId,
    string? CategoryName,
    IReadOnlyList<string> Tags);

/// <summary>
/// 详情面板投影（AudioFileDetails）：技术字段 + Library 权威用户元数据 + 标签 + 分类。
/// </summary>
public sealed record AudioFileDetails(
    AudioFile File,
    string? DisplayName,
    string? CategoryId,
    string? CategoryName,
    string? Description,
    string? Notes,
    bool Favorite,
    long? FavoritedAtMs,
    MetaSource Source,
    long MetaUpdatedAtMs,
    IReadOnlyList<TagRecord> Tags);

/// <summary>
/// 单文件多字段编辑指令（null 表示不修改该字段）。
/// 供 MetadataService.BatchEditAsync 在单事务内批量应用（ARCHITECTURE §5）。
/// </summary>
public sealed record AudioFileFieldEdit(
    string AudioFileId,
    string? DisplayName = null,
    string? CategoryId = null,
    string? Description = null,
    string? Notes = null,
    bool? Favorite = null,
    IReadOnlyList<TagInput>? Tags = null);
