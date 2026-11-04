using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Scan;

/// <summary>
/// 音效库扫描器（开发单 §3.1/§3.2/§9/§10；ARCHITECTURE §9 性能条款）：
/// 多根目录递归枚举 + 增量签名比对（新→探测入库、变→重探测更新、未见→缺失判定）；
/// 缺失判定铁律：先判卷在线（卷探测委托可注入，默认 DriveInfo.IsReady），
/// 卷离线→OfflineVolume（绝不清数据）、卷在线且确实不在→Missing（绝不自动删除）；
/// 取消优雅停止并落盘部分结果，ResumeAsync 按 scan_sessions.cursor_path 续扫；
/// 写库 500 行/批、每批一个事务，失败批次整体回滚重试一次后记录 error 并继续；
/// 探测失败写 probe_status=Failed + probe_error；扫描结束维护 folders 投影。
/// </summary>
public sealed class LibraryScanner : ILibraryScanner
{
    /// <summary>operation_log.kind：扫描（Stage 2 引入，值稳定不再变更）。</summary>
    private const int OperationKindScan = 1;

    /// <summary>operation_log.status：运行中。</summary>
    private const int OperationStatusRunning = 0;

    /// <summary>operation_log.status：成功完成。</summary>
    private const int OperationStatusSuccess = 1;

    /// <summary>operation_log.status：已取消。</summary>
    private const int OperationStatusCancelled = 3;

    private readonly record struct DiskEntry(long Size, long ModifiedMs);

    private readonly IDatabase _database;
    private readonly LibraryRepository _libraries;
    private readonly AudioFileRepository _audioFiles;
    private readonly HistoryRepository _history;
    private readonly FolderRepository _folders;
    private readonly Func<string, bool> _isVolumeReady;
    private readonly Clock _clock;

    /// <param name="database">数据库入口（仓储共用单连接）。</param>
    /// <param name="volumeProbe">卷在线探测委托（根路径 → 是否在线）；默认 new DriveInfo(root).IsReady。
    /// 必须可注入以便测试卷离线路径（施工单 Stage 2 铁律）。</param>
    /// <param name="clock">时钟（UTC，可注入）。</param>
    public LibraryScanner(IDatabase database, Func<string, bool>? volumeProbe = null, Clock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _libraries = new LibraryRepository(database);
        _audioFiles = new AudioFileRepository(database);
        _history = new HistoryRepository(database);
        _folders = new FolderRepository(database);
        _isVolumeReady = volumeProbe ?? DefaultVolumeProbe;
        _clock = clock ?? Clock.System;
    }

    private static bool DefaultVolumeProbe(string root)
    {
        try
        {
            var driveRoot = Path.GetPathRoot(root);
            if (string.IsNullOrEmpty(driveRoot))
            {
                return false;
            }

            return new DriveInfo(driveRoot).IsReady;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    public Task<ScanReport> ScanAsync(ScanOptions options, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(progress);
        if (string.IsNullOrWhiteSpace(options.LibraryId))
        {
            throw new ArgumentException("LibraryId 不能为空。", nameof(options));
        }

        // options.ResumeSessionId 非空时直接委托 ResumeAsync（同一入口两种用法）。
        if (!string.IsNullOrWhiteSpace(options.ResumeSessionId))
        {
            return ResumeAsync(options.ResumeSessionId, progress, ct);
        }

        return ScanNewAsync(options, progress, ct);
    }

    public async Task<ScanReport> ResumeAsync(string sessionId, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(progress);

        var session = await _history.GetSessionAsync(sessionId, ct);
        if (session is null)
        {
            throw new ArgumentException($"扫描会话不存在：{sessionId}", nameof(sessionId));
        }

        if (session.Status is ScanSessionStatus.Completed or ScanSessionStatus.Failed)
        {
            throw new InvalidOperationException($"扫描会话 {sessionId} 已结束（status={(int)session.Status}），无需恢复。");
        }

        var library = await _libraries.GetByIdAsync(session.LibraryId, ct)
            ?? throw new InvalidOperationException($"扫描会话 {sessionId} 指向的音效库不存在：{session.LibraryId}");

        // 注意（偏差记录）：ComputeHash 不落 scan_sessions，恢复会话按施工单默认 false 处理；
        // 需要哈希的调用方应在恢复后以 ComputeHash=true 再扫一次（签名未变则零成本比对）。
        var options = new ScanOptions(
            library.Id,
            Incremental: session.Mode != ScanMode.Full,
            ComputeHash: false,
            BatchSize: AudioFileRepository.BatchSize);

        return await RunScanAsync(library, options, session, session.CursorPath, session, progress, ct);
    }

    private async Task<ScanReport> ScanNewAsync(ScanOptions options, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        var library = await _libraries.GetByIdAsync(options.LibraryId, ct)
            ?? throw new ArgumentException($"音效库不存在：{options.LibraryId}", nameof(options));

        var now = _clock.UtcNowMs();
        var session = new ScanSession(
            Id: Ids.NewId(),
            LibraryId: library.Id,
            Mode: options.Incremental ? ScanMode.Incremental : ScanMode.Full,
            StartedAtMs: now,
            FinishedAtMs: null,
            Status: ScanSessionStatus.Running,
            CursorPath: null,
            FilesSeen: 0,
            Added: 0,
            Updated: 0,
            Missing: 0,
            Errors: 0,
            ErrorJson: null);
        await _history.InsertSessionAsync(session, ct);

        var baseCounts = new ScanSession(session.Id, session.LibraryId, session.Mode, session.StartedAtMs,
            null, session.Status, null, 0, 0, 0, 0, 0, null);

        return await RunScanAsync(library, options, session, resumeCursor: null, baseCounts, progress, ct);
    }

    public async Task<VolumeVerifyResult> VerifyLibraryAsync(string libraryId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);
        var library = await _libraries.GetByIdAsync(libraryId, ct)
            ?? throw new ArgumentException($"音效库不存在：{libraryId}", nameof(libraryId));

        var online = IsVolumeReady(library.RootPath);
        if (!online)
        {
            // 只写状态列：卷离线 → OfflineVolume，绝不清数据、绝不判 Missing。
            await _audioFiles.MarkVolumeOfflineAsync(library.Id, _clock.UtcNowMs(), ct);
        }

        var missing = await _audioFiles.CountMissingAsync(library.Id, ct);
        return new VolumeVerifyResult(library.Id, online, missing);
    }

    private bool IsVolumeReady(string root)
    {
        try
        {
            return _isVolumeReady(root);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or PlatformNotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    // --------------------------------------------------------------------
    // 扫描主流程（ScanAsync / ResumeAsync 共用）
    // --------------------------------------------------------------------

    private async Task<ScanReport> RunScanAsync(
        SoundLibrary library,
        ScanOptions options,
        ScanSession session,
        string? resumeCursor,
        ScanSession baseCounts,
        IProgress<ScanProgress> progress,
        CancellationToken ct)
    {
        var batchSize = Math.Clamp(options.BatchSize, 1, 10_000);
        var fileErrors = new List<ScanFileError>();
        var operationId = Ids.NewId();
        var startedMs = _clock.UtcNowMs();
        if (ct.IsCancellationRequested)
        {
            // 入口即取消：登记会话后直接返回取消报告（不写业务数据）。
            await _history.FinishSessionAsync(session.Id, ScanSessionStatus.Cancelled, null, startedMs, CancellationToken.None);
            return new ScanReport(
                library.Id, session.Id, Completed: false, Cancelled: true,
                FilesSeen: 0, Added: 0, Updated: 0, Missing: 0, OfflineVolume: 0,
                Errors: 0, FileErrors: fileErrors, VolumeStateHint: null);
        }

        await _history.InsertOperationAsync(new OperationLogRecord(
            operationId, OperationKindScan, OperationStatusRunning,
            System.Text.Json.JsonSerializer.Serialize(new { libraryId = library.Id, sessionId = session.Id }),
            startedMs, null, null), ct);

        // ---- 0. 卷在线判定（铁律第一步） ----
        if (!IsVolumeReady(library.RootPath))
        {
            return await FinishOfflineAsync(library, session, operationId, fileErrors);
        }

        // ---- 1. 确定性枚举文件树（DFS 前序，目录/文件各自排序保证顺序稳定） ----
        List<string> orderedFiles;
        List<string> directories;
        try
        {
            (orderedFiles, directories) = EnumerateTree(library.RootPath, fileErrors);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!IsVolumeReady(library.RootPath))
            {
                fileErrors.Add(new ScanFileError(library.RootPath, $"根目录枚举失败，按卷离线处理：{ex.Message}"));
                return await FinishOfflineAsync(library, session, operationId, fileErrors);
            }

            // 卷在线但根目录整体消失：所有既有记录判 Missing（不清数据）。
            return await FinishRootGoneAsync(library, session, operationId, fileErrors, ex, ct);
        }

        // ---- 2. 磁盘签名表（增量比对基准；内存仅为路径→(size,mtime)，约 100 字节/条） ----
        var cancelled = false;
        var disk = new Dictionary<string, DiskEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in orderedFiles)
        {
            if (ct.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            try
            {
                var info = new FileInfo(path);
                disk[path] = new DiskEntry(info.Length,
                    new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
            {
                fileErrors.Add(new ScanFileError(path, $"文件信息读取失败：{ex.Message}"));
            }
        }

        if (cancelled)
        {
            // stat 阶段即被取消：跳过枚举/比对，直接落盘空结果并返回取消报告。
            await _history.FinishSessionAsync(session.Id, ScanSessionStatus.Cancelled, null, _clock.UtcNowMs(), CancellationToken.None);
            return new ScanReport(
                library.Id, session.Id, Completed: false, Cancelled: true,
                FilesSeen: 0, Added: 0, Updated: 0, Missing: 0, OfflineVolume: 0,
                Errors: fileErrors.Count, FileErrors: fileErrors, VolumeStateHint: "Online");
        }

        var dbRowCount = await _audioFiles.CountByLibraryAsync(library.Id, ct);
        var totalEstimate = Math.Max(1L, orderedFiles.Count + dbRowCount);
        var seenFiles = 0L;
        var added = 0L;
        var updated = 0L;
        string? cursorPath = resumeCursor;
        string? currentPath = null;
        var reportProgress = (double fraction) =>
        {
            try
            {
                progress.Report(new ScanProgress(library.Id, currentPath, seenFiles + baseCounts.FilesSeen,
                    added + baseCounts.Added, updated + baseCounts.Updated, 0, fileErrors.Count,
                    Math.Clamp(fraction, 0d, 1d)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // IProgress 回调异常不得影响扫描（施工单：进度回调永不抛）。
            }
        };

        // ---- 3. 签名流比对（流式，不全表物化） ----
        var seenIds = new List<string>();
        var matchedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingIds = new List<string>();
        var missingByDir = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pendingInserts = new List<AudioFile>();
        var pendingRescans = new List<AudioFile>();
        var phaseACompleted = false;

        async Task<bool> FlushAsync(bool force)
        {
            if (!force && pendingInserts.Count < batchSize && pendingRescans.Count < batchSize)
            {
                return true;
            }

            if (pendingInserts.Count == 0 && pendingRescans.Count == 0)
            {
                return true;
            }

            var ok = true;
            string? batchError = null;
            var now = _clock.UtcNowMs();

            if (pendingRescans.Count > 0)
            {
                var batch = pendingRescans.ToList();
                pendingRescans.Clear();
                (ok, batchError) = await TryBatchWriteAsync(() => _database.InTransactionAsync(
                    async (conn, tx) =>
                    {
                        await _audioFiles.UpdateRescannedAsync(batch, session.Id, now, tx, CancellationToken.None);
                        return true;
                    }, CancellationToken.None));
                if (ok)
                {
                    updated += batch.Count;
                }
                else
                {
                    foreach (var f in batch)
                    {
                        fileErrors.Add(new ScanFileError(f.Path, $"重探测批次写入失败（已重试一次）：{batchError}"));
                    }
                }
            }

            if (pendingInserts.Count > 0)
            {
                var batch = pendingInserts.ToList();
                pendingInserts.Clear();

                // audio_files.path 是全局唯一索引：父子库/重叠库会让同一路径再次入库。
                // 这些文件不是"新增"，也不应算错误；直接跳过，保证扫描能正常收尾并回写 last_scan_at。
                var existingPaths = await _audioFiles.FindExistingPathsAsync(
                    batch.Select(f => f.Path).ToList(), CancellationToken.None);
                if (existingPaths.Count > 0)
                {
                    batch = batch.Where(f => !existingPaths.Contains(f.Path)).ToList();
                }

                if (batch.Count > 0)
                {
                    (ok, batchError) = await TryBatchWriteAsync(() => _audioFiles.InsertBatchAsync(batch, CancellationToken.None));
                    if (ok)
                    {
                        added += batch.Count;
                    }
                    else
                    {
                        foreach (var f in batch)
                        {
                            fileErrors.Add(new ScanFileError(f.Path, $"入库批次写入失败（已重试一次）：{batchError}"));
                        }
                    }
                }
            }

            await _history.UpdateSessionProgressAsync(
                session.Id, cursorPath,
                (int)Math.Min(int.MaxValue, seenFiles + baseCounts.FilesSeen),
                (int)Math.Min(int.MaxValue, added + baseCounts.Added),
                (int)Math.Min(int.MaxValue, updated + baseCounts.Updated),
                (int)Math.Min(int.MaxValue, missingIds.Count),
                (int)Math.Min(int.MaxValue, fileErrors.Count),
                CancellationToken.None);
            return ok;
        }

        await foreach (var sig in _audioFiles.StreamSignaturesAsync(library.Id, ct))
        {
            if (ct.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            if (disk.TryGetValue(sig.Path, out var entry))
            {
                // 命中：签名一致→零写；不一致（或 Full 模式）→重探测更新。
                matchedPaths.Add(sig.Path);
                seenIds.Add(sig.Id);
                // 文件没改但上次探测失败/元数据缺失时也要补探：
                // 旧版本只认 .wav/.mp3，升级后新增格式的存量记录必须能自愈，而不是永久显示「--」。
                var unchanged = entry.Size == sig.FileSize && entry.ModifiedMs == sig.ModifiedTimeMs;
                if (!unchanged || !options.Incremental || sig.NeedsProbe)
                {
                    pendingRescans.Add(await ProbeAndBuildAsync(
                        sig.Id, library.Id, sig.Path, entry, session.Id, options.ComputeHash, fileErrors, ct));
                }
            }
            else
            {
                // 卷在线且文件确实不在 → 缺失候选（收尾统一标记）。
                missingIds.Add(sig.Id);
                var dir = Path.GetDirectoryName(sig.Path);
                if (!string.IsNullOrEmpty(dir))
                {
                    missingByDir[dir] = missingByDir.GetValueOrDefault(dir) + 1;
                }
            }

            seenFiles++;
            currentPath = sig.Path;
            if (seenFiles % 200 == 0)
            {
                reportProgress(seenFiles / (double)totalEstimate);
                await FlushAsync(force: false);
            }
        }

        if (!cancelled)
        {
            phaseACompleted = true;
        }

        // ---- 4. 新文件（磁盘有、库里无）→ 探测入库；恢复时跳过 cursor 之前的已处理部分 ----
        // 注意：cursor 跳过判定必须先于"已匹配"判定——恢复时 cursor 之前的记录已在
        // 签名比对阶段处理过，若先判匹配会因 matchedPaths 命中而永远遇不到 cursor 本身，
        // 导致 skipping 永不关闭、cursor 之后的全部新文件被漏扫。
        var skipping = resumeCursor is not null;
        foreach (var path in orderedFiles)
        {
            if (cancelled || ct.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            if (skipping)
            {
                if (string.Equals(path, resumeCursor, StringComparison.OrdinalIgnoreCase))
                {
                    skipping = false;
                }

                continue;
            }

            if (!disk.ContainsKey(path) || matchedPaths.Contains(path))
            {
                continue; // 已与签名匹配（或统计失败），非新文件
            }

            currentPath = path;
            var record = await ProbeAndBuildAsync(
                Ids.NewId(), library.Id, path, disk[path], session.Id, options.ComputeHash, fileErrors, ct);
            pendingInserts.Add(record);
            cursorPath = path; // 每处理一个文件即推进游标（崩溃/取消后续扫更精确）
            seenFiles++;
            if (seenFiles % 200 == 0)
            {
                reportProgress(seenFiles / (double)totalEstimate);
            }

            if (pendingInserts.Count >= batchSize)
            {
                await FlushAsync(force: true);
            }
        }

        // ---- 5. 落盘部分/全部结果（取消时也要持久化已完成批次） ----
        if (pendingInserts.Count > 0 || pendingRescans.Count > 0)
        {
            await FlushAsync(force: true);
            if (!cancelled)
            {
                cursorPath = null; // 全部处理完，游标收敛为"无需续扫"
            }
        }

        // ---- 6. 缺失判定 + 见过复位（同事务；取消时只做安全的部分） ----
        var missing = 0L;
        if (phaseACompleted && missingIds.Count > 0)
        {
            var now = _clock.UtcNowMs();
            missing = await _database.InTransactionAsync(async (conn, tx) =>
                await _audioFiles.MarkMissingByIdsAsync(missingIds, now, tx, CancellationToken.None), CancellationToken.None);
        }

        if (seenIds.Count > 0)
        {
            var now = _clock.UtcNowMs();
            await _database.InTransactionAsync(async (conn, tx) =>
                await _audioFiles.RestoreSeenAsync(library.Id, seenIds, now, tx, CancellationToken.None), CancellationToken.None);
        }

        reportProgress(1d);

        // ---- 7. 结束会话 + folders 投影（仅完整完成时重建投影） ----
        // 回写最终计数（含缺失判定结果），保证 scan_sessions 行与报告一致。
        await _history.UpdateSessionProgressAsync(
            session.Id, cursorPath,
            (int)Math.Min(int.MaxValue, seenFiles + baseCounts.FilesSeen),
            (int)Math.Min(int.MaxValue, added + baseCounts.Added),
            (int)Math.Min(int.MaxValue, updated + baseCounts.Updated),
            (int)Math.Min(int.MaxValue, missing + baseCounts.Missing),
            (int)Math.Min(int.MaxValue, fileErrors.Count),
            CancellationToken.None);

        var finishedMs = _clock.UtcNowMs();
        var status = cancelled ? ScanSessionStatus.Cancelled : ScanSessionStatus.Completed;
        await _history.FinishSessionAsync(session.Id, status, BuildErrorJson(fileErrors), finishedMs, CancellationToken.None);
        await _history.FinishOperationAsync(operationId,
            cancelled ? OperationStatusCancelled : OperationStatusSuccess,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                seenFiles, added, updated, missing, errors = fileErrors.Count,
            }), finishedMs, CancellationToken.None);

        if (!cancelled)
        {
            // folders 投影：文件计数来自完整磁盘签名表（matched+new 均为本库文件），
            // 缺失计数来自签名未匹配路径的目录分布。
            var folders = BuildFolders(library, directories, disk, missingByDir, finishedMs);
            await _folders.ReplaceFoldersAsync(library.Id, folders, CancellationToken.None);
            await _libraries.TouchScannedAsync(library.Id, finishedMs, finishedMs, CancellationToken.None);
        }

        return new ScanReport(
            library.Id,
            session.Id,
            Completed: !cancelled,
            Cancelled: cancelled,
            FilesSeen: seenFiles,
            Added: added,
            Updated: updated,
            Missing: missing,
            OfflineVolume: 0,
            Errors: fileErrors.Count,
            FileErrors: fileErrors,
            VolumeStateHint: "Online");
    }

    // --------------------------------------------------------------------
    // 内部辅助
    // --------------------------------------------------------------------

    /// <summary>批次写入：失败整体回滚后重试一次；仍失败返回 (false, 原因) 由调用方逐条记入报告。</summary>
    private static async Task<(bool Ok, string? Error)> TryBatchWriteAsync(Func<Task> body)
    {
        try
        {
            await body();
            return (true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            try
            {
                await body();
                return (true, null);
            }
            catch (Exception retryEx) when (retryEx is not OperationCanceledException)
            {
                return (false, retryEx.Message);
            }
        }
    }

    /// <summary>探测 +（可选）内容哈希 → 构造待写记录。探测失败/哈希失败均记入报告，不抛异常。</summary>
    private async Task<AudioFile> ProbeAndBuildAsync(
        string id,
        string libraryId,
        string path,
        DiskEntry entry,
        string lastSeenScanId,
        bool computeHash,
        List<ScanFileError> fileErrors,
        CancellationToken ct)
    {
        var probe = ProbeDispatcher.ProbeFile(path, entry.Size);
        if (!probe.Success && probe.Error is not null)
        {
            fileErrors.Add(new ScanFileError(path, probe.Error));
        }

        string? hash = null;
        var hashStatus = HashStatus.Pending;
        long? hashedAtMs = null;
        if (computeHash && !ct.IsCancellationRequested)
        {
            try
            {
                hash = await ContentHasher.ComputeAsync(path, ct);
                hashStatus = HashStatus.Computed;
                hashedAtMs = _clock.UtcNowMs();
            }
            catch (OperationCanceledException)
            {
                // 取消：哈希留待下次（不记错误）。
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException or NotSupportedException)
            {
                hashStatus = HashStatus.Failed;
                fileErrors.Add(new ScanFileError(path, $"内容哈希计算失败：{ex.Message}"));
            }
        }

        var now = _clock.UtcNowMs();
        return new AudioFile(
            Id: id,
            LibraryId: libraryId,
            Path: path,
            FileName: Path.GetFileName(path),
            Extension: Path.GetExtension(path).ToLowerInvariant(),
            FileSize: entry.Size,
            ModifiedTimeMs: entry.ModifiedMs,
            DurationMs: probe.DurationMs is { } duration ? (long)Math.Round(duration) : null,
            SampleRate: probe.SampleRate,
            Channels: probe.Channels,
            BitDepth: probe.BitDepth,
            Bitrate: probe.Bitrate,
            Codec: probe.Codec,
            EmbeddedMetaJson: probe.EmbeddedMetaJson,
            ProbeStatus: probe.Success ? ProbeStatus.Ok : ProbeStatus.Failed,
            ProbeError: probe.Error,
            ContentHash: hash,
            HashStatus: hashStatus,
            HashedAtMs: hashedAtMs,
            PlatformAssetId: null,
            PlatformSyncState: PlatformSyncState.NotRegistered,
            Favorite: false,
            State: AudioFileState.Known,
            FtsRowid: 0,
            FirstSeenAtMs: now,
            UpdatedAtMs: now,
            LastSeenScanId: lastSeenScanId);
    }

    /// <summary>
    /// 确定性枚举文件树：DFS 前序，每层目录条目按 Ordinal 排序（保证跨次扫描顺序稳定，
    /// cursor_path 续扫语义才能对齐）。单个目录不可读（权限/枚举中断）只登记错误并跳过，
    /// 不中断整体扫描（禁止静默忽略：错误进入 ScanReport.FileErrors）。
    /// </summary>
    private static (List<string> Files, List<string> Directories) EnumerateTree(
        string root, List<ScanFileError> fileErrors)
    {
        var files = new List<string>();
        var directories = new List<string>();
        Walk(root);
        return (files, directories);

        void Walk(string dir)
        {
            directories.Add(dir);
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir).OrderBy(p => p, StringComparer.Ordinal))
                {
                    if (ShouldIndex(file))
                    {
                        files.Add(file);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                fileErrors.Add(new ScanFileError(dir, $"目录文件枚举失败：{ex.Message}"));
            }

            string[] subs;
            try
            {
                subs = Directory.EnumerateDirectories(dir).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                fileErrors.Add(new ScanFileError(dir, $"目录子目录枚举失败：{ex.Message}"));
                return;
            }

            foreach (var sub in subs)
            {
                Walk(sub);
            }
        }
    }

    /// <summary>
    /// 是否计入音效库：只收探测器支持的音频扩展名，并跳过 macOS AppleDouble（"._xxx"）与系统文件。
    /// 旧版本把 .sfk/.txt/.pdf 等一并入库，既污染列表又永远探测失败；这里从入口挡掉。
    /// </summary>
    private static bool ShouldIndex(string path)
    {
        var name = Path.GetFileName(path);
        if (name.StartsWith("._", StringComparison.Ordinal))
        {
            return false;
        }

        if (name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return ProbeDispatcher.SupportedExtensions.Contains(Path.GetExtension(path));
    }

    /// <summary>由扫描结果整库重建 folders 投影（含空目录；缺失文件计入 missing_file_count）。</summary>
    private static List<FolderRecord> BuildFolders(
        SoundLibrary library,
        List<string> directories,
        Dictionary<string, DiskEntry> disk,
        Dictionary<string, int> missingByDir,
        long nowMs)
    {
        var fileCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in disk.Keys)
        {
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir))
            {
                continue;
            }

            fileCounts[dir] = fileCounts.GetValueOrDefault(dir) + 1;
        }

        var result = new List<FolderRecord>(directories.Count);
        foreach (var dir in directories)
        {
            var relative = dir.Length > library.RootPath.Length
                ? dir.Substring(library.RootPath.Length).Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : string.Empty;
            var depth = relative.Length == 0
                ? 0
                : relative.Split(
                    [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                    StringSplitOptions.RemoveEmptyEntries).Length;
            var parent = dir.Equals(library.RootPath, StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : Path.GetDirectoryName(dir) ?? string.Empty;
            var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(name))
            {
                name = dir;
            }

            result.Add(new FolderRecord(
                Id: Ids.NewId(),
                LibraryId: library.Id,
                Path: dir,
                ParentPath: parent,
                Name: name,
                Depth: depth,
                FileCount: fileCounts.GetValueOrDefault(dir),
                MissingFileCount: missingByDir.GetValueOrDefault(dir),
                UpdatedAtMs: nowMs));
        }

        return result;
    }

    /// <summary>错误清单 → error_json（封顶 100 条，防止单文件级灾难写爆会话行）。</summary>
    private static string? BuildErrorJson(List<ScanFileError> errors)
    {
        if (errors.Count == 0)
        {
            return null;
        }

        try
        {
            return System.Text.Json.JsonSerializer.Serialize(errors.Take(100));
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>卷离线收尾：整库置 OfflineVolume（绝不清数据），会话正常结束并带卷状态提示。</summary>
    private async Task<ScanReport> FinishOfflineAsync(
        SoundLibrary library,
        ScanSession session,
        string operationId,
        List<ScanFileError> fileErrors)
    {
        var now = _clock.UtcNowMs();
        var offline = await _audioFiles.MarkVolumeOfflineAsync(library.Id, now, CancellationToken.None);
        await _history.FinishSessionAsync(session.Id, ScanSessionStatus.Completed, BuildErrorJson(fileErrors), now, CancellationToken.None);
        await _history.FinishOperationAsync(operationId, OperationStatusSuccess,
            System.Text.Json.JsonSerializer.Serialize(new { offlineVolume = offline }), now, CancellationToken.None);
        return new ScanReport(
            library.Id,
            session.Id,
            Completed: true,
            Cancelled: false,
            FilesSeen: 0,
            Added: 0,
            Updated: 0,
            Missing: 0,
            OfflineVolume: offline,
            Errors: fileErrors.Count,
            FileErrors: fileErrors,
            VolumeStateHint: "Offline");
    }

    /// <summary>根目录消失（卷在线）收尾：全部既有记录判 Missing（不删数据），登记错误后结束。</summary>
    private async Task<ScanReport> FinishRootGoneAsync(
        SoundLibrary library,
        ScanSession session,
        string operationId,
        List<ScanFileError> fileErrors,
        Exception rootError,
        CancellationToken ct)
    {
        fileErrors.Add(new ScanFileError(library.RootPath, $"根目录不可访问：{rootError.Message}"));
        var allIds = new List<string>();
        await foreach (var sig in _audioFiles.StreamSignaturesAsync(library.Id, ct))
        {
            allIds.Add(sig.Id);
        }

        var now = _clock.UtcNowMs();
        var missing = allIds.Count == 0
            ? 0
            : await _database.InTransactionAsync(
                async (conn, tx) => await _audioFiles.MarkMissingByIdsAsync(allIds, now, tx, CancellationToken.None),
                CancellationToken.None);

        await _history.FinishSessionAsync(session.Id, ScanSessionStatus.Completed, BuildErrorJson(fileErrors), now, CancellationToken.None);
        await _history.FinishOperationAsync(operationId, OperationStatusSuccess,
            System.Text.Json.JsonSerializer.Serialize(new { missing }), now, CancellationToken.None);
        return new ScanReport(
            library.Id,
            session.Id,
            Completed: true,
            Cancelled: false,
            FilesSeen: 0,
            Added: 0,
            Updated: 0,
            Missing: missing,
            OfflineVolume: 0,
            Errors: fileErrors.Count,
            FileErrors: fileErrors,
            VolumeStateHint: "Online");
    }
}
