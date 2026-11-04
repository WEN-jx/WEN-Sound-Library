using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>重算进度（IProgress 回调，永不抛异常）。</summary>
public sealed record ProbeComputeProgress(int Done, int Total, string? CurrentPath);

/// <summary>单文件重算结果（供 UI 就地刷新列表行）。</summary>
public sealed record ProbeComputeFileResult(
    string Id,
    bool Success,
    string? Error,
    double? DurationMs,
    int? SampleRate,
    int? Channels,
    int? BitDepth,
    int? Bitrate,
    string? Codec);

/// <summary>重算报告：计数 + 每文件结果 + 错误清单（禁止静默忽略）。</summary>
public sealed record ProbeComputeReport(
    int Total,
    int Computed,
    int Failed,
    IReadOnlyList<ProbeComputeFileResult> Results,
    IReadOnlyList<ScanFileError> Errors);

/// <summary>
/// 技术信息重算服务（V7）：对库内已有记录重新执行容器探测并回写六项元数据
/// （时长 / 采样率 / 声道 / 位深 / 码率 / 编码）。两种入口：
/// <list type="bullet">
/// <item><see cref="ComputeByIdsAsync"/>：用户在列表勾选的文件（显式重算）；</item>
/// <item><see cref="ComputeByLibraryAsync"/>：整库补探（onlyMissing 时只补上次失败/字段缺失的行，自愈语义）。</item>
/// </list>
/// 铁律：只读文件头，绝不修改音频文件本身；逐文件错误记入报告不中断；
/// 磁盘上已不存在的文件跳过（不写库、不计失败写入），原因进错误清单。
/// </summary>
public sealed class ProbeComputeService
{
    private readonly AudioFileRepository _audioFiles;
    private readonly Clock _clock;

    public ProbeComputeService(AudioFileRepository audioFiles, Clock clock)
    {
        ArgumentNullException.ThrowIfNull(audioFiles);
        ArgumentNullException.ThrowIfNull(clock);
        _audioFiles = audioFiles;
        _clock = clock;
    }

    /// <summary>按文件 id 逐个重算（用户勾选/多选的文件）。</summary>
    public async Task<ProbeComputeReport> ComputeByIdsAsync(
        IReadOnlyList<string> ids,
        IProgress<ProbeComputeProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new ProbeComputeReport(0, 0, 0, [], []);
        }

        var results = new List<ProbeComputeFileResult>(ids.Count);
        var errors = new List<ScanFileError>();
        var done = 0;
        foreach (var id in ids)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            var file = await _audioFiles.GetByIdAsync(id, ct);
            if (file is null)
            {
                errors.Add(new ScanFileError(id, "记录不存在，跳过"));
                done++;
                continue;
            }

            var result = await ComputeOneAsync(file.Id, file.Path, file.FileSize, errors, ct);
            results.Add(result);
            done++;
            Report(progress, done, ids.Count, file.Path);
        }

        return BuildReport(ids.Count, results, errors);
    }

    /// <summary>
    /// 按音效库重算。<paramref name="onlyMissing"/> 为 true 时只补
    /// probe_status≠0 或 duration_ms 为空的行（升级/扫描失败留下的缺口，自愈语义）；
    /// 为 false 时整库强制重算（用户勾选全库后的显式行为）。
    /// </summary>
    public async Task<ProbeComputeReport> ComputeByLibraryAsync(
        string libraryId,
        bool onlyMissing,
        IProgress<ProbeComputeProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);

        // 先物化待算清单（id/path/size）：进度总数才能准确；签名行本身很小（路径+两个整数）。
        var pending = new List<(string Id, string Path, long Size)>();
        await foreach (var sig in _audioFiles.StreamSignaturesAsync(libraryId, ct))
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            if (!onlyMissing || sig.NeedsProbe)
            {
                pending.Add((sig.Id, sig.Path, sig.FileSize));
            }
        }

        if (ct.IsCancellationRequested)
        {
            return new ProbeComputeReport(pending.Count, 0, 0, [], []);
        }

        var results = new List<ProbeComputeFileResult>(pending.Count);
        var errors = new List<ScanFileError>();
        var done = 0;
        foreach (var (id, path, size) in pending)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            var result = await ComputeOneAsync(id, path, size, errors, ct);
            results.Add(result);
            done++;
            Report(progress, done, pending.Count, path);
        }

        return BuildReport(pending.Count, results, errors);
    }

    /// <summary>探测单文件并回写数据库。文件不存在只记错误不写库；探测失败写 probe_status=Failed + 原因。</summary>
    private async Task<ProbeComputeFileResult> ComputeOneAsync(
        string id,
        string path,
        long fileSize,
        List<ScanFileError> errors,
        CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            errors.Add(new ScanFileError(path, "文件不存在，跳过"));
            return new ProbeComputeFileResult(id, false, "文件不存在，跳过", null, null, null, null, null, null);
        }

        var probe = ProbeDispatcher.ProbeFile(path, fileSize);
        if (!probe.Success && probe.Error is not null)
        {
            errors.Add(new ScanFileError(path, probe.Error));
        }

        var now = _clock.UtcNowMs();
        var persisted = await _audioFiles.UpdateProbeAsync(
            id,
            probe.Success ? ProbeStatus.Ok : ProbeStatus.Failed,
            probe.Error,
            probe.DurationMs is { } duration ? (long)Math.Round(duration) : null,
            probe.SampleRate,
            probe.Channels,
            probe.BitDepth,
            probe.Bitrate,
            probe.Codec,
            now,
            ct);

        // 写回 0 行 = 记录在探测期间被删/被并库替换：必须如实报失败，
        // 不能因为「文件头读成功」就计成功（否则用户在列表里看到算过了、重开却还是空）。
        if (!persisted)
        {
            errors.Add(new ScanFileError(path, "记录已不存在，结果未能写回"));
            return new ProbeComputeFileResult(
                id, false, "记录已不存在，结果未能写回", null, null, null, null, null, null);
        }

        return new ProbeComputeFileResult(
            id,
            probe.Success,
            probe.Error,
            probe.DurationMs,
            probe.SampleRate,
            probe.Channels,
            probe.BitDepth,
            probe.Bitrate,
            probe.Codec);
    }

    private static void Report(IProgress<ProbeComputeProgress>? progress, int done, int total, string? currentPath)
    {
        if (progress is null)
        {
            return;
        }

        // 节流：小批量逐个报，大批量每 ~0.5% 报一次（进度回调永不抛，见扫描器同款处理）。
        var step = Math.Max(1, total / 200);
        if (done % step == 0 || done == total)
        {
            try
            {
                progress.Report(new ProbeComputeProgress(done, total, currentPath));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 进度回调异常不得影响重算。
            }
        }
    }

    private static ProbeComputeReport BuildReport(
        int total,
        List<ProbeComputeFileResult> results,
        List<ScanFileError> errors)
    {
        var computed = results.Count(r => r.Success);
        var failed = results.Count - computed;
        return new ProbeComputeReport(total, computed, failed, results, errors);
    }
}
