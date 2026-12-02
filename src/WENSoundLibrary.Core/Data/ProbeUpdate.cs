using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>一次探测写回的载荷（批量事务用）。</summary>
public sealed record ProbeUpdate(
    string Id,
    ProbeStatus Status,
    string? Error,
    long? DurationMs,
    int? SampleRate,
    int? Channels,
    int? BitDepth,
    int? Bitrate,
    string? Codec);
