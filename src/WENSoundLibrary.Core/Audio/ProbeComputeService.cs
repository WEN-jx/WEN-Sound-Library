using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>重算进度（IProgress 回调，永不抛异常）。</summary>
public sealed record ProbeComputeProgress(int Done, int Total, string? CurrentPath);

/// <summary>
/// 单文件重算结果（供 UI 就地刷新列表行）。
/// <paramref name="Skipped"/> 为 true 表示不是失败：文件不是音频容器（如 .sfk/.txt）
/// 或是 macOS 资源分叉（._xxx.wav），库记录保持原样、不计入失败。
/// </summary>
public sealed record ProbeComputeFileResult(
    string Id,
    bool Success,
    string? Error,
    double? DurationMs,
    int? SampleRate,
    int? Channels,
    int? BitDepth,
    int? Bitrate,
    string? Codec,
    bool Skipped = false,
    string? Path = null);

/// <summary>重算报告：成功 / 失败 / 跳过（非音频）三类分开计数，错误清单只装真实失败。</summary>
public sealed record ProbeComputeReport(
    int Total,
    int Computed,
    int Failed,
    IReadOnlyList<ProbeComputeFileResult> Results,
    IReadOnlyList<ScanFileError> Errors,
    int Skipped = 0);

/// <summary>
/// 技术信息重算服务（V7）：对库内已有记录重新执行容器探测并回写六项元数据
/// （时长 / 采样率 / 声道 / 位深 / 码率 / 编码）。两种入口：
/// <list type="bullet">
/// <item><see cref="ComputeByIdsAsync"/>：用户在列表勾选的文件（显式重算）；</item>
/// <item><see cref="ComputeByLibraryAsync"/>：整库补探（onlyMissing 时只补上次失败/字段缺失的行，自愈语义）。</item>
/// </list>
/// 铁律：只读文件头，绝不修改音频文件本身；逐文件错误记入报告不中断；
/// 磁盘上已不存在的文件跳过（不写库、不计失败写入），原因进错误清单。
/// V8：非音频扩展名与 macOS 资源分叉文件只「跳过」，不再算作失败
/// （旧版扫描误入库的 .sfk/.txt/.url 等曾让全选计算结果显示几百个“失败”）。
/// </summary>
public sealed class ProbeComputeService
{
    /// <summary>批量写回的分块大小：单事务内不宜过大，避免长事务阻塞扫描/备份。</summary>
    private const int WriteBatchSize = 400;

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
        if (ids.Count == 0 || ct.IsCancellationRequested)
        {
            return new ProbeComputeReport(0, 0, 0, [], []);
        }

        // 批量取签名（分块 IN）：全选几十万条时逐条 GetById 的往返不可接受。
        var signatures = await _audioFiles.GetSignaturesByIdsAsync(ids, ct);
        var byId = new Dictionary<string, AudioFileSignature>(signatures.Count, StringComparer.Ordinal);
        foreach (var signature in signatures)
        {
            byId[signature.Id] = signature;
        }

        var results = new List<ProbeComputeFileResult>(ids.Count);
        var errors = new List<ScanFileError>();
        var pending = new List<(AudioFileSignature Sig, ProbeResult Probe)>(WriteBatchSize);
        var done = 0;

        foreach (var id in ids)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            if (!byId.TryGetValue(id, out var signature))
            {
                errors.Add(new ScanFileError(id, "记录不存在，跳过"));
                results.Add(new ProbeComputeFileResult(id, false, "记录不存在，跳过", null, null, null, null, null, null, Path: id));
                done++;
                continue;
            }

            var result = ProbeOne(signature, pending, errors);
            results.Add(result);
            done++;
            Report(progress, done, ids.Count, signature.Path);

            if (pending.Count >= WriteBatchSize)
            {
                await FlushAsync(pending, results, errors, ct);
            }
        }

        await FlushAsync(pending, results, errors, ct);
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
        var pending = new List<AudioFileSignature>();
        await foreach (var sig in _audioFiles.StreamSignaturesAsync(libraryId, ct))
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            if (!onlyMissing || sig.NeedsProbe)
            {
                pending.Add(sig);
            }
        }

        if (ct.IsCancellationRequested)
        {
            return new ProbeComputeReport(pending.Count, 0, 0, [], []);
        }

        var results = new List<ProbeComputeFileResult>(pending.Count);
        var errors = new List<ScanFileError>();
        var writes = new List<(AudioFileSignature Sig, ProbeResult Probe)>(WriteBatchSize);
        var done = 0;
        foreach (var signature in pending)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            var result = ProbeOne(signature, writes, errors);
            results.Add(result);
            done++;
            Report(progress, done, pending.Count, signature.Path);

            if (writes.Count >= WriteBatchSize)
            {
                await FlushAsync(writes, results, errors, ct);
            }
        }

        await FlushAsync(writes, results, errors, ct);
        return BuildReport(pending.Count, results, errors);
    }

    /// <summary>
    /// 探测单文件：非音频/资源分叉直接判跳过；文件不存在记错误不写库；
    /// 其余探测结果进入待写队列（由 <see cref="FlushAsync"/> 批量落库）。
    /// </summary>
    private ProbeComputeFileResult ProbeOne(
        AudioFileSignature signature,
        List<(AudioFileSignature Sig, ProbeResult Probe)> writes,
        List<ScanFileError> errors)
    {
        var path = signature.Path;

        // 非音频容器：旧版扫描误入库的 .sfk/.txt/.url/... —— 跳过，不改库、不算失败。
        if (!ProbeDispatcher.IsSupported(path))
        {
            return Skipped(signature.Id, $"非音频文件（{Path.GetExtension(path)}），已跳过", path);
        }

        // macOS AppleDouble 资源分叉：与音频同名同扩展名，内容却是元数据。
        if (ProbeDispatcher.IsResourceFork(path))
        {
            return Skipped(signature.Id, "系统资源文件（._ 前缀），已跳过", path);
        }

        if (!File.Exists(path))
        {
            errors.Add(new ScanFileError(path, "文件不存在，跳过"));
            return Skipped(signature.Id, "文件不存在，跳过", path);
        }

        ProbeResult probe;
        try
        {
            probe = ProbeDispatcher.ProbeFile(path, signature.FileSize);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 文件被 DAW/杀毒软件占用、权限拒绝、路径异常等：只让这一个失败，整批继续。
            // 这类失败不写库（记录保持原样），下次还能重试。
            var reason = DescribeIoFailure(ex);
            errors.Add(new ScanFileError(path, reason));
            return new ProbeComputeFileResult(signature.Id, false, reason, null, null, null, null, null, null, Path: path);
        }

        if (!probe.Success && probe.Error is not null)
        {
            errors.Add(new ScanFileError(path, probe.Error));
        }

        writes.Add((signature, probe));        return new ProbeComputeFileResult(
            signature.Id,
            probe.Success,
            probe.Error,
            probe.DurationMs,
            probe.SampleRate,
            probe.Channels,
            probe.BitDepth,
            probe.Bitrate,
            probe.Codec,
            Path: path);
    }

    /// <summary>
    /// 把队列里的探测结果批量写回（单事务），并把「记录已不存在」如实改判为该文件失败。
    /// 不能因为文件头读成功就计成功——否则列表显示算过了，重开还是空。
    /// </summary>
    private async Task FlushAsync(
        List<(AudioFileSignature Sig, ProbeResult Probe)> writes,
        List<ProbeComputeFileResult> results,
        List<ScanFileError> errors,
        CancellationToken ct)
    {
        if (writes.Count == 0)
        {
            return;
        }

        var updates = new List<ProbeUpdate>(writes.Count);
        foreach (var (sig, probe) in writes)
        {
            updates.Add(new ProbeUpdate(
                sig.Id,
                probe.Success ? ProbeStatus.Ok : ProbeStatus.Failed,
                probe.Error,
                probe.DurationMs is { } duration ? (long)Math.Round(duration) : null,
                probe.SampleRate,
                probe.Channels,
                probe.BitDepth,
                probe.Bitrate,
                probe.Codec));
        }

        var now = _clock.UtcNowMs();
        IReadOnlyList<bool> hits;
        try
        {
            hits = await _audioFiles.UpdateProbesAsync(updates, now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 写库失败（磁盘满、库被独占等）：这一批记为失败，继续后面的批次，不整体中断。
            for (var i = 0; i < writes.Count; i++)
            {
                var reason = $"写回失败：{ex.Message}";
                errors.Add(new ScanFileError(writes[i].Sig.Path, reason));
                MarkFailed(results, writes[i].Sig.Id, reason);
            }

            writes.Clear();
            return;
        }
        for (var i = 0; i < writes.Count && i < hits.Count; i++)
        {
            if (hits[i])
            {
                continue;
            }

            var id = writes[i].Sig.Id;
            var path = writes[i].Sig.Path;
            errors.Add(new ScanFileError(path, "记录已不存在，结果未能写回"));
            MarkFailed(results, id, "记录已不存在，结果未能写回");
        }

        writes.Clear();
    }

    /// <summary>把 results 里对应 id 的行改判为失败（写回未成功时）。</summary>
    private static void MarkFailed(List<ProbeComputeFileResult> results, string id, string reason)
    {
        for (var r = results.Count - 1; r >= 0; r--)
        {
            if (!string.Equals(results[r].Id, id, StringComparison.Ordinal))
            {
                continue;
            }

            results[r] = results[r] with
            {
                Success = false,
                Error = reason,
                DurationMs = null,
                SampleRate = null,
                Channels = null,
                BitDepth = null,
                Bitrate = null,
                Codec = null,
            };
            return;
        }
    }

    private static ProbeComputeFileResult Skipped(string id, string reason, string? path = null)
        => new(id, false, reason, null, null, null, null, null, null, Skipped: true, Path: path);

    /// <summary>把 IO 异常翻译成用户能理解的原因（不暴露堆栈）。</summary>
    private static string DescribeIoFailure(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "拒绝访问（权限不足或被安全软件拦截）",
        IOException io => $"读取失败：{io.Message}（常见原因：文件被 DAW / 编辑器占用）",
        _ => $"读取失败：{ex.Message}",
    };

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
        var skipped = results.Count(r => r.Skipped);
        var failed = results.Count - computed - skipped;
        return new ProbeComputeReport(total, computed, failed, results, errors, skipped);
    }
}
