namespace WENSoundLibrary.Core.Models;

/// <summary>
/// 音效库根目录（libraries 表）。时间一律 UTC unix 毫秒。
/// 本地记录 ID 为 UUIDv7 文本（Common.Ids），与 Platform Asset ID 严格区分（ARCHITECTURE §6）。
/// </summary>
public sealed record SoundLibrary(
    string Id,
    string Name,
    string RootPath,
    string? VolumeId,
    bool IsRemoved,
    long CreatedAtMs,
    long UpdatedAtMs,
    long? LastScanAtMs);
