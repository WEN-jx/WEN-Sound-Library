namespace WENSoundLibrary.Core.Models;

/// <summary>
/// 音频文件主记录（audio_files 表全部列，字段与 DATA_MODEL.md §3 一一对应）。
/// 不可变；更新一律通过仓储的状态更新方法落库。
/// </summary>
public sealed record AudioFile(
    string Id,
    string LibraryId,
    string Path,
    string FileName,
    string Extension,
    long FileSize,
    long ModifiedTimeMs,
    long? DurationMs,
    int? SampleRate,
    int? Channels,
    int? BitDepth,
    int? Bitrate,
    string? Codec,
    string? EmbeddedMetaJson,
    ProbeStatus ProbeStatus,
    string? ProbeError,
    string? ContentHash,
    HashStatus HashStatus,
    long? HashedAtMs,
    string? PlatformAssetId,
    PlatformSyncState PlatformSyncState,
    bool Favorite,
    AudioFileState State,
    long FtsRowid,
    long FirstSeenAtMs,
    long UpdatedAtMs,
    string? LastSeenScanId);

/// <summary>
/// 增量扫描签名（audio_files 的 (id, path, file_size, modified_time_ms) 投影）。
/// <see cref="RowId"/> 仅为流式翻页游标使用，不承载业务语义。
/// </summary>
public sealed record AudioFileSignature(
    long RowId,
    string Id,
    string Path,
    long FileSize,
    long ModifiedTimeMs,

    /// <summary>上次探测失败或关键字段缺失（如升级后新支持的容器格式）：与文件是否改动无关，扫描时应补探。</summary>
    bool NeedsProbe = false);
