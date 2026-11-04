namespace WENSoundLibrary.Core.Scan;

/// <summary>音频容器格式规范（Core.Audio 实现）。</summary>
public enum AudioFormat { Wav, Mp3, Aiff, Flac, Ogg, Mp4, Other }

/// <summary>探测结果：成功字段可空（未知元数据），失败必须带 Error（禁止静默忽略，开发单 §3.2）。</summary>
public sealed record ProbeResult(
    AudioFormat Format,
    bool Success,
    string? Error,
    double? DurationMs,
    int? SampleRate,
    int? Channels,
    int? BitDepth,
    int? Bitrate,
    string? Codec,
    string? EmbeddedMetaJson)
{
    public static ProbeResult Fail(AudioFormat format, string error) =>
        new(format, false, error, null, null, null, null, null, null, null);
}

public interface IAudioProbe
{
    AudioFormat Format { get; }
    ProbeResult Probe(string path, long fileSize);
}

/// <summary>扫描选项。</summary>
public sealed record ScanOptions(
    string LibraryId,
    bool Incremental = true,
    bool ComputeHash = false,
    int BatchSize = 500,
    string? ResumeSessionId = null);

/// <summary>扫描进度（IProgress 回调，永不抛异常）。</summary>
public sealed record ScanProgress(
    string LibraryId,
    string? CurrentPath,
    long FilesSeen,
    long Added,
    long Updated,
    long Missing,
    long Errors,
    double Fraction);

/// <summary>扫描报告：结束后汇总；errors 逐条列出（路径 + 原因）。</summary>
public sealed record ScanReport(
    string LibraryId,
    string SessionId,
    bool Completed,
    bool Cancelled,
    long FilesSeen,
    long Added,
    long Updated,
    long Missing,
    long OfflineVolume,
    long Errors,
    IReadOnlyList<ScanFileError> FileErrors,
    string? VolumeStateHint);

public sealed record ScanFileError(string Path, string Error);

public interface ILibraryScanner
{
    Task<ScanReport> ScanAsync(ScanOptions options, IProgress<ScanProgress> progress, CancellationToken ct);
    Task<ScanReport> ResumeAsync(string sessionId, IProgress<ScanProgress> progress, CancellationToken ct);
    /// <summary>只读校验：卷在线状态 + 缺失计数，除状态列外不写业务数据。</summary>
    Task<VolumeVerifyResult> VerifyLibraryAsync(string libraryId, CancellationToken ct);
}

public sealed record VolumeVerifyResult(string LibraryId, bool VolumeOnline, long MissingFiles);
