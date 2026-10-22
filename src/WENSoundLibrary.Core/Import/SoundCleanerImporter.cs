using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Import;

/// <summary>Sound Cleaner 中一个可导入库的预览。</summary>
public sealed record SoundCleanerLibraryPreview(
    long SourceLibraryId,
    string Name,
    string RootPath,
    long FileCount,
    string? TargetLibraryId);

/// <summary>Sound Cleaner 只读预览。</summary>
public sealed record SoundCleanerPreview(
    string DatabasePath,
    IReadOnlyList<SoundCleanerLibraryPreview> Libraries,
    long TotalFiles);

/// <summary>导入进度（IProgress 回调，UI 侧只做展示）。</summary>
public sealed record SoundCleanerImportProgress(
    string LibraryName,
    long FilesDone,
    long FilesTotal,
    long FilesImported,
    long FilesSkipped,
    long FilesFailed,
    string? CurrentPath);

/// <summary>导入完成报告；Errors 只保留前 100 条，FilesFailed 是完整计数。</summary>
public sealed record SoundCleanerImportReport(
    string DatabasePath,
    int LibrariesCreated,
    int LibrariesReused,
    long FilesImported,
    long FilesSkipped,
    long FilesFailed,
    IReadOnlyList<string> Errors,
    long ElapsedMs);

/// <summary>
/// Sound Cleaner → WEN Sound Library 只读导入器。
///
/// 设计边界：
/// - 源库始终以 <see cref="SqliteOpenMode.ReadOnly"/> 打开，并设置 query_only，绝不写入 Sound Cleaner；
/// - 不是两个应用长期共用同一个可写数据库，而是一次/多次增量复制，避免写冲突；
/// - 已存在的 audio_files.path 一律跳过，不覆盖用户已有记录/显示名/分类；
/// - 文件夹投影按导入目标库的全部记录重建，保证左侧导航可用。
/// </summary>
/// <remarks>
/// 技术债：这是 Library 对 Sound Cleaner SQLite 的只读直连，属于 1.0.x 的兼容桥。
/// 按 Platform《Step5 Library Integration Spec》§6，Library 不得直接调用 Cleaner 接口，
/// 也不得读写其数据库；待 Platform 的 CreateTask / TaskCompleted 资产登记链路可用后，
/// 应删除本导入器，改由 Platform 承接。短期保留时必须保持只读、不写入源库、不移动素材。
/// </remarks>
public sealed class SoundCleanerImporter
{
    private const int BatchSize = 500;
    private const int MaxErrors = 100;

    private readonly IDatabase _database;
    private readonly LibraryRepository _libraries;
    private readonly AudioFileRepository _audioFiles;
    private readonly FolderRepository _folders;
    private readonly Clock _clock;

    public SoundCleanerImporter(IDatabase database, Clock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _libraries = new LibraryRepository(database);
        _audioFiles = new AudioFileRepository(database);
        _folders = new FolderRepository(database);
        _clock = clock ?? Clock.System;
    }

    /// <summary>
    /// 只读预览：列出 Sound Cleaner 中的库、根路径和可导入文件数，并标记 WEN 中是否已有同根路径的库。
    /// 不写入任何数据库。
    /// </summary>
    public async Task<SoundCleanerPreview> PreviewAsync(string databasePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);

        await using var source = await OpenSourceAsync(fullPath, ct);
        await EnsureSchemaAsync(source, ct);

        var targetByRoot = (await _libraries.ListActiveAsync(ct))
            .GroupBy(l => NormalizeRootSafe(l.RootPath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

        var libraries = new List<SoundCleanerLibraryPreview>();
        long total = 0;
        foreach (var library in await ReadLibrariesAsync(source, ct))
        {
            ct.ThrowIfCancellationRequested();
            var count = await CountImportableFilesAsync(source, library.Id, ct);
            var root = NormalizeRootSafe(library.RootPath);
            targetByRoot.TryGetValue(root, out var targetId);
            libraries.Add(new SoundCleanerLibraryPreview(
                library.Id,
                library.Name,
                root,
                count,
                targetId));
            total += count;
        }

        return new SoundCleanerPreview(fullPath, libraries, total);
    }

    /// <summary>
    /// 执行导入。整个方法不做 UI 线程假设，调用方应放在后台线程（Task.Run）执行。
    /// 源库只读；目标库按批次写入并跳过已存在路径。
    /// </summary>
    public async Task<SoundCleanerImportReport> ImportAsync(
        string databasePath,
        IProgress<SoundCleanerImportProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        var stopwatch = Stopwatch.StartNew();

        await using var source = await OpenSourceAsync(fullPath, ct);
        await EnsureSchemaAsync(source, ct);

        var sourceLibraries = await ReadLibrariesAsync(source, ct);
        var targetLibraries = (await _libraries.ListActiveAsync(ct)).ToList();
        var errors = new List<string>();
        var now = _clock.UtcNowMs();

        long totalFiles = 0;
        foreach (var library in sourceLibraries)
        {
            totalFiles += await CountImportableFilesAsync(source, library.Id, ct);
        }

        long imported = 0;
        long skipped = 0;
        long failed = 0;
        long done = 0;
        var created = 0;
        var reused = 0;

        foreach (var sourceLibrary in sourceLibraries)
        {
            ct.ThrowIfCancellationRequested();
            var fileCount = await CountImportableFilesAsync(source, sourceLibrary.Id, ct);
            if (fileCount == 0)
            {
                continue;
            }

            var root = NormalizeRootSafe(sourceLibrary.RootPath);
            var target = targetLibraries.FirstOrDefault(l =>
                string.Equals(NormalizeRootSafe(l.RootPath), root, StringComparison.OrdinalIgnoreCase));

            if (target is null)
            {
                var name = string.IsNullOrWhiteSpace(sourceLibrary.Name)
                    ? FallbackName(root)
                    : sourceLibrary.Name.Trim();
                var newLibrary = new SoundLibrary(
                    Id: Ids.NewId(),
                    Name: name,
                    RootPath: root,
                    VolumeId: ResolveVolumeId(root),
                    IsRemoved: false,
                    CreatedAtMs: now,
                    UpdatedAtMs: now,
                    LastScanAtMs: null);

                try
                {
                    await _libraries.InsertAsync(newLibrary, ct);
                    targetLibraries.Add(newLibrary);
                    target = newLibrary;
                    created++;
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // UNIQUE
                {
                    // 极小概率：预览后同一根路径被其它入口加入。改为复用。
                    target = await _libraries.GetByRootPathAsync(root, ct);
                    if (target is null)
                    {
                        throw;
                    }

                    targetLibraries.Add(target);
                    reused++;
                }
            }
            else
            {
                reused++;
            }

            var stats = await ImportLibraryAsync(
                source, sourceLibrary, target, now, totalFiles, done, progress, errors, ct);

            imported += stats.Imported;
            skipped += stats.Skipped;
            failed += stats.Failed;
            done += stats.Processed;

            // 先导入文件，再按目标库全部记录重建 folders 投影（含之前已存在但未导入的文件）。
            await RebuildFoldersAsync(target, now, ct);
            await _libraries.TouchScannedAsync(target.Id, now, now, ct);

            progress?.Report(new SoundCleanerImportProgress(
                target.Name, done, totalFiles, imported, skipped, failed, null));
        }

        stopwatch.Stop();
        return new SoundCleanerImportReport(
            fullPath, created, reused, imported, skipped, failed, errors, stopwatch.ElapsedMilliseconds);
    }

    // --------------------------------------------------------------------
    // 单个库导入
    // --------------------------------------------------------------------

    private async Task<LibraryImportStats> ImportLibraryAsync(
        SqliteConnection source,
        SourceLibrary sourceLibrary,
        SoundLibrary target,
        long now,
        long totalFiles,
        long doneBefore,
        IProgress<SoundCleanerImportProgress>? progress,
        List<string> errors,
        CancellationToken ct)
    {
        long imported = 0;
        long skipped = 0;
        long failed = 0;
        long processed = 0;

        var batch = new List<AudioFile>(BatchSize);
        var batchPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? currentPath = null;

        await using var cmd = source.CreateCommand();
        cmd.CommandText =
            "SELECT FullPath, Filename, Extension, FileSize, ModifiedTime, Duration, SampleRate, " +
            "BitDepth, Channels, Format, FileHash, Status, Bitrate " +
            "FROM Files WHERE LibraryId = $id AND Status <> 'DELETED' ORDER BY Id";
        cmd.Parameters.AddWithValue("$id", sourceLibrary.Id);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            processed++;
            currentPath = reader.IsDBNull(0) ? null : reader.GetString(0);

            var record = BuildRecord(reader, target.Id, now);
            if (record is null)
            {
                failed++;
                AddError(errors, $"跳过空路径/空文件名：{currentPath ?? "(null)"}");
                continue;
            }

            // 同一批内先按 NOCASE 去重；跨批由 FindExistingPathsAsync 查目标库。
            if (!batchPaths.Add(record.Path))
            {
                skipped++;
                continue;
            }

            batch.Add(record);
            if (batch.Count < BatchSize)
            {
                continue;
            }

            var flushed = await FlushBatchAsync(batch, errors, ct);
            imported += flushed.Imported;
            skipped += flushed.Skipped;
            failed += flushed.Failed;
            batch.Clear();
            batchPaths.Clear();

            progress?.Report(new SoundCleanerImportProgress(
                target.Name, doneBefore + processed, totalFiles, imported, skipped, failed, currentPath));
        }

        if (batch.Count > 0)
        {
            var flushed = await FlushBatchAsync(batch, errors, ct);
            imported += flushed.Imported;
            skipped += flushed.Skipped;
            failed += flushed.Failed;
        }

        progress?.Report(new SoundCleanerImportProgress(
            target.Name, doneBefore + processed, totalFiles, imported, skipped, failed, currentPath));
        return new LibraryImportStats(processed, imported, skipped, failed);
    }

    private async Task<BatchImportStats> FlushBatchAsync(
        List<AudioFile> batch,
        List<string> errors,
        CancellationToken ct)
    {
        if (batch.Count == 0)
        {
            return new BatchImportStats(0, 0, 0);
        }

        var existing = await _audioFiles.FindExistingPathsAsync(
            batch.Select(f => f.Path).ToList(), ct);
        var toInsert = batch.Where(f => !existing.Contains(f.Path)).ToList();
        var skipped = existing.Count;
        var imported = 0;
        var failed = 0;

        if (toInsert.Count == 0)
        {
            return new BatchImportStats(0, skipped, 0);
        }

        try
        {
            await _audioFiles.InsertBatchAsync(toInsert, ct);
            imported = toInsert.Count;
        }
        catch (SqliteException ex)
        {
            // 整批失败时降级为逐行写入：一条坏记录不该吞掉整批 500 条。
            AddError(errors, $"批量写入失败，降级逐行重试：{ex.Message}");
            foreach (var file in toInsert)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await _audioFiles.InsertBatchAsync([file], ct);
                    imported++;
                }
                catch (SqliteException rowEx)
                {
                    failed++;
                    AddError(errors, $"写入失败：{file.Path} — {rowEx.Message}");
                }
            }
        }

        return new BatchImportStats(imported, skipped, failed);
    }

    private static AudioFile? BuildRecord(SqliteDataReader reader, string libraryId, long now)
    {
        var path = reader.IsDBNull(0) ? null : reader.GetString(0).Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var fileName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1).Trim();
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = Path.GetFileName(path);
        }

        var extension = reader.IsDBNull(2) ? string.Empty : reader.GetString(2).Trim();
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = Path.GetExtension(path);
        }

        extension = extension.ToLowerInvariant();

        var fileSize = reader.IsDBNull(3) ? 0L : reader.GetInt64(3);
        var modifiedTimeMs = reader.IsDBNull(4) ? 0L : ParseModifiedTimeMs(reader.GetString(4));
        var durationSeconds = reader.IsDBNull(5) ? (double?)null : reader.GetDouble(5);
        var sampleRate = reader.IsDBNull(6) ? (int?)null : reader.GetInt32(6);
        var bitDepth = reader.IsDBNull(7) ? (int?)null : reader.GetInt32(7);
        var channels = reader.IsDBNull(8) ? (int?)null : reader.GetInt32(8);
        var format = reader.IsDBNull(9) ? null : reader.GetString(9);
        var hash = reader.IsDBNull(10) ? null : reader.GetString(10);
        var status = reader.IsDBNull(11) ? "ACTIVE" : reader.GetString(11);
        var bitrate = reader.IsDBNull(12) ? (int?)null : reader.GetInt32(12);

        var state = string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase)
            ? AudioFileState.Known
            : AudioFileState.Missing;
        var probeError = state == AudioFileState.Known
            ? null
            : $"Sound Cleaner 标记为 {status}";
        var normalizedHash = IsSha256Hex(hash) ? hash!.ToLowerInvariant() : null;
        var durationMs = durationSeconds is { } d
            ? (long)Math.Round(d * 1000d)
            : (long?)null;

        return new AudioFile(
            Id: Ids.NewId(),
            LibraryId: libraryId,
            Path: path,
            FileName: fileName,
            Extension: extension,
            FileSize: fileSize,
            ModifiedTimeMs: modifiedTimeMs,
            DurationMs: durationMs,
            SampleRate: sampleRate,
            Channels: channels,
            BitDepth: bitDepth,
            Bitrate: bitrate,
            Codec: string.IsNullOrWhiteSpace(format) ? null : format,
            EmbeddedMetaJson: null,
            ProbeStatus: state == AudioFileState.Known ? ProbeStatus.Ok : ProbeStatus.Failed,
            ProbeError: probeError,
            ContentHash: normalizedHash,
            HashStatus: normalizedHash is null ? HashStatus.Pending : HashStatus.Computed,
            HashedAtMs: normalizedHash is null ? null : now,
            PlatformAssetId: null,
            PlatformSyncState: PlatformSyncState.NotRegistered,
            Favorite: false,
            State: state,
            FtsRowid: 0,
            FirstSeenAtMs: now,
            UpdatedAtMs: now,
            LastSeenScanId: null);
    }

    // --------------------------------------------------------------------
    // folders 投影
    // --------------------------------------------------------------------

    private async Task RebuildFoldersAsync(SoundLibrary library, long now, CancellationToken ct)
    {
        var root = NormalizeRootSafe(library.RootPath);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        var fileCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var missingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        await using (var cmd = _database.Connection.CreateCommand())
        {
            cmd.CommandText = "SELECT path, state FROM audio_files WHERE library_id = $l";
            cmd.Parameters.AddWithValue("$l", library.Id);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                ct.ThrowIfCancellationRequested();
                var path = reader.GetString(0);
                var state = (AudioFileState)reader.GetInt32(1);
                var dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir) || !IsSameOrUnder(dir, root))
                {
                    continue;
                }

                fileCounts[dir] = fileCounts.GetValueOrDefault(dir) + 1;
                if (state == AudioFileState.Missing)
                {
                    missingCounts[dir] = missingCounts.GetValueOrDefault(dir) + 1;
                }

                // 向上补齐父目录，直到库根（防止只导入部分目录时导航树断链）。
                var current = dir;
                for (var guard = 0; guard < 512; guard++)
                {
                    directories.Add(current);
                    if (PathEquals(current, root))
                    {
                        break;
                    }

                    var parent = Path.GetDirectoryName(current);
                    if (string.IsNullOrEmpty(parent) || PathEquals(parent, current) || !IsSameOrUnder(parent, root))
                    {
                        break;
                    }

                    current = parent;
                }
            }
        }

        var folders = new List<FolderRecord>(directories.Count);
        foreach (var dir in directories)
        {
            var relative = dir.Length > root.Length
                ? dir[root.Length..].Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : string.Empty;
            var depth = relative.Length == 0
                ? 0
                : relative.Split(
                    [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                    StringSplitOptions.RemoveEmptyEntries).Length;
            var parent = PathEquals(dir, root)
                ? string.Empty
                : Path.GetDirectoryName(dir) ?? string.Empty;
            var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(name))
            {
                name = dir;
            }

            folders.Add(new FolderRecord(
                Id: Ids.NewId(),
                LibraryId: library.Id,
                Path: dir,
                ParentPath: parent,
                Name: name,
                Depth: depth,
                FileCount: fileCounts.GetValueOrDefault(dir),
                MissingFileCount: missingCounts.GetValueOrDefault(dir),
                UpdatedAtMs: now));
        }

        await _folders.ReplaceFoldersAsync(library.Id, folders, ct);
    }

    // --------------------------------------------------------------------
    // 只读源库 / 辅助
    // --------------------------------------------------------------------

    private static async Task<SqliteConnection> OpenSourceAsync(string databasePath, CancellationToken ct)
    {
        if (!File.Exists(databasePath))
        {
            throw new AppError(
                "CLEANER_DB_NOT_FOUND",
                $"找不到 Sound Cleaner 数据库：{databasePath}",
                "可以在 Sound Cleaner 的 Data\\Database 目录下找到 wensoundcleaner.db。");
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        };
        var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync(ct);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA busy_timeout=5000; PRAGMA query_only=ON;";
            await cmd.ExecuteNonQueryAsync(ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task EnsureSchemaAsync(SqliteConnection source, CancellationToken ct)
    {
        await using var cmd = source.CreateCommand();
        cmd.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('Libraries','Files')";
        var count = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        if (count != 2)
        {
            throw new AppError(
                "CLEANER_SCHEMA_UNSUPPORTED",
                "所选数据库不是可识别的 Sound Cleaner 数据库（缺少 Libraries / Files 表）。");
        }
    }

    private static async Task<IReadOnlyList<SourceLibrary>> ReadLibrariesAsync(
        SqliteConnection source, CancellationToken ct)
    {
        var result = new List<SourceLibrary>();
        await using var cmd = source.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, RootPath FROM Libraries ORDER BY Id";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            var root = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            result.Add(new SourceLibrary(reader.GetInt64(0), name, root));
        }

        return result;
    }

    private static async Task<long> CountImportableFilesAsync(
        SqliteConnection source, long sourceLibraryId, CancellationToken ct)
    {
        await using var cmd = source.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Files WHERE LibraryId = $id AND Status <> 'DELETED'";
        cmd.Parameters.AddWithValue("$id", sourceLibraryId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
    }

    private static long ParseModifiedTimeMs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        if (DateTimeOffset.TryParse(
                text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dto))
        {
            return dto.ToUnixTimeMilliseconds();
        }

        if (DateTime.TryParse(
                text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
        {
            return new DateTimeOffset(dt).ToUnixTimeMilliseconds();
        }

        return 0;
    }

    private static bool IsSha256Hex(string? hash)
    {
        if (hash is not { Length: 64 })
        {
            return false;
        }

        foreach (var c in hash)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeRootSafe(string root)
    {
        var trimmed = (root ?? string.Empty).Trim();
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Path.TrimEndingDirectorySeparator(trimmed);
        }
    }

    private static string FallbackName(string root)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        return string.IsNullOrWhiteSpace(name) ? root : name;
    }

    private static bool PathEquals(string left, string right)
        => string.Equals(
            NormalizeRootSafe(left), NormalizeRootSafe(right), StringComparison.OrdinalIgnoreCase);

    private static bool IsSameOrUnder(string path, string root)
    {
        var p = NormalizeRootSafe(path);
        var r = NormalizeRootSafe(root);
        if (string.Equals(p, r, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = r.EndsWith(Path.DirectorySeparatorChar)
            ? r
            : r + Path.DirectorySeparatorChar;
        return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ResolveVolumeId(string root)
    {
        try
        {
            var drive = Path.GetPathRoot(root);
            if (string.IsNullOrWhiteSpace(drive))
            {
                return null;
            }

            return new DriveInfo(drive).IsReady ? drive : null;
        }
        catch (Exception ex) when (
            ex is IOException or ArgumentException or NotSupportedException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static void AddError(List<string> errors, string message)
    {
        if (errors.Count < MaxErrors)
        {
            errors.Add(message);
        }
    }

    private sealed record SourceLibrary(long Id, string Name, string RootPath);
    private sealed record LibraryImportStats(long Processed, long Imported, long Skipped, long Failed);
    private sealed record BatchImportStats(long Imported, long Skipped, long Failed);
}
