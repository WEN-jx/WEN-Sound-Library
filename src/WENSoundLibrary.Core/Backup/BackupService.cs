using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Backup;

/// <summary>
/// 数据保护（开发单 §十）：VACUUM INTO 一致性快照（WAL 安全）+ 旁车 manifest；
/// 恢复走"先安全快照当前库 → manifest 校验 → 原子替换"。
/// 注意：Windows 上无法替换仍被连接占用的文件，恢复替换前会关闭注入的连接句柄；
/// 替换完成后调用方必须重开数据库连接（App 重启）以彻底失效旧页缓存。
/// </summary>
public sealed class BackupService : IBackupService
{
    private readonly IDatabase _database;
    private readonly Clock _clock;

    public BackupService(IDatabase database, Clock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _clock = clock ?? Clock.System;
    }

    /// <summary>旁车 manifest 文件名后缀（与 db 备份同目录）。</summary>
    public const string ManifestSuffix = ".manifest.json";

    /// <summary>恢复前的安全快照后缀（与主库同目录，避免被系统临时清理误删）。</summary>
    public const string PreRestoreSuffix = ".pre-restore";

    /// <summary>
    /// 创建一致性备份。
    ///
    /// ⚠️ 全程独占写通道：VACUUM INTO 不能与其他事务并存（否则报
    ///    「cannot VACUUM from within a transaction」）。备份常与扫描/事件处理同时发生，
    ///    以前会随机失败；现在排队等写事务结束（通常只有几十毫秒）。
    /// </summary>
    public Task<BackupManifest> CreateBackupAsync(string targetPath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var fullPath = Path.GetFullPath(targetPath);

        return ExclusiveAsync(conn => CreateBackupCoreAsync(conn, fullPath, ct), ct);
    }

    private async Task<BackupManifest> CreateBackupCoreAsync(
        SqliteConnection conn,
        string fullPath,
        CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // 1. 一致性快照：VACUUM INTO（不能与其他语句同事务；共享连接处于自动提交态）。
        //    先写临时文件再替换，避免残留半成品被误当备份。
        var vacuumTemp = fullPath + ".vacuum-tmp";
        DeleteIfExists(vacuumTemp);
        await ExecuteNonQueryAsync(conn, $"VACUUM INTO {QuoteSqlitePath(vacuumTemp)}", ct);
        if (!File.Exists(vacuumTemp))
        {
            throw new AppError("BACKUP_VACUUM_FAILED", $"VACUUM INTO 未产出备份文件。", vacuumTemp);
        }

        // 2. 计数与版本（快照与主库内容一致：同一独占区间内无并发写）。
        var audioFileCount = await CountAsync(conn, "SELECT COUNT(*) FROM audio_files", ct);
        var libraryCount = await CountAsync(conn, "SELECT COUNT(*) FROM libraries", ct);
        var schemaVersion = await CountAsync(conn, "SELECT COALESCE(MAX(version), 0) FROM schema_migrations", ct);
        var databaseFileHash = ComputeFileHash(vacuumTemp);

        File.Move(vacuumTemp, fullPath, overwrite: true);

        var manifest = new BackupManifest(
            AppVersion: PlatformConstants.AppVersion,
            SchemaVersion: schemaVersion.ToString("D4", CultureInfo.InvariantCulture),
            CreatedAtUtc: _clock.UtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            AudioFileCount: audioFileCount,
            LibraryCount: libraryCount,
            DatabaseFileHash: databaseFileHash,
            LibraryVersion: PlatformConstants.AppVersion);

        await File.WriteAllTextAsync(ManifestPath(fullPath), JsonSerializer.Serialize(manifest, BackupJson.Options), ct);
        return manifest;
    }

    public async Task<BackupVerifyResult> VerifyBackupAsync(string path, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);

        if (!File.Exists(fullPath))
        {
            return new BackupVerifyResult(false, "备份文件不存在。", null);
        }

        var manifestFullPath = ManifestPath(fullPath);
        if (!File.Exists(manifestFullPath))
        {
            return new BackupVerifyResult(false, $"备份清单不存在：{manifestFullPath}", null);
        }

        BackupManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<BackupManifest>(
                await File.ReadAllTextAsync(manifestFullPath, ct), BackupJson.Options);
        }
        catch (JsonException ex)
        {
            return new BackupVerifyResult(false, $"备份清单解析失败（已损坏）：{ex.Message}", null);
        }

        if (manifest is null)
        {
            return new BackupVerifyResult(false, "备份清单为空（已损坏）。", null);
        }

        // db 文件 SHA256 比对。
        var hash = ComputeFileHash(fullPath);
        if (!string.Equals(hash, manifest.DatabaseFileHash, StringComparison.OrdinalIgnoreCase))
        {
            return new BackupVerifyResult(false, "备份数据库文件哈希与清单不一致（文件可能被篡改或损坏）。", manifest);
        }

        // 打开副本做完整性检查 + 版本/计数比对。
        try
        {
            // Pooling=False：校验连接关闭后必须真正释放句柄，否则备份文件会被
            // 连接池持有到进程退出（用户删除/移动备份文件会失败）。
            await using var connection = new SqliteConnection(
                $"Data Source={fullPath};Mode=ReadOnly;Pooling=False");
            await connection.OpenAsync(ct);

            var integrity = await ScalarTextAsync(connection, "PRAGMA integrity_check", ct);
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            {
                return new BackupVerifyResult(false, $"完整性检查失败：{integrity}", manifest);
            }

            var schemaVersion = await CountViaAsync(connection, "SELECT COALESCE(MAX(version), 0) FROM schema_migrations", ct);
            if (schemaVersion.ToString("D4", CultureInfo.InvariantCulture) != manifest.SchemaVersion)
            {
                return new BackupVerifyResult(
                    false,
                    $"Schema 版本不一致：备份 {manifest.SchemaVersion}，文件 {schemaVersion.ToString("D4", CultureInfo.InvariantCulture)}。",
                    manifest);
            }

            var audioFileCount = await CountViaAsync(connection, "SELECT COUNT(*) FROM audio_files", ct);
            var libraryCount = await CountViaAsync(connection, "SELECT COUNT(*) FROM libraries", ct);
            if (audioFileCount != manifest.AudioFileCount || libraryCount != manifest.LibraryCount)
            {
                return new BackupVerifyResult(
                    false,
                    $"计数不一致：备份清单 files={manifest.AudioFileCount}/libs={manifest.LibraryCount}，" +
                    $"文件 files={audioFileCount}/libs={libraryCount}。",
                    manifest);
            }
        }
        catch (SqliteException ex)
        {
            return new BackupVerifyResult(false, $"备份文件无法打开：{ex.Message}", manifest);
        }

        return new BackupVerifyResult(true, null, manifest);
    }

    public async Task RestoreBackupAsync(string path, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);

        // 1. manifest 校验失败拒绝恢复（禁止静默）。
        var verify = await VerifyBackupAsync(fullPath, ct);
        if (!verify.Valid)
        {
            throw new AppError(
                "BACKUP_VERIFY_FAILED",
                $"备份校验失败，已拒绝恢复：{verify.Error ?? "未知原因"}",
                fullPath);
        }

        var databasePath = Path.GetFullPath(_database.Connection.DataSource);

        // 3~4. 独占写通道内完成：安全快照 → 截断 WAL → 关闭连接 → 原子替换。
        //      独占的目的与备份相同：VACUUM / checkpoint 不能与其他事务并存；
        //      同时保证替换文件时没有别的写者还在用旧库。
        await ExclusiveAsync<bool>(async conn =>
        {
            // 先把当前库整体备份到安全快照（防误操作；与主库同目录，命名可预期）。
            DeleteIfExists(databasePath + PreRestoreSuffix);
            await ExecuteNonQueryAsync(
                conn, $"VACUUM INTO {QuoteSqlitePath(databasePath + PreRestoreSuffix)}", ct);

            // 原子替换目标库文件：先落临时副本再替换，替换前截断 WAL 保证主库文件完整。
            // Windows 上无法替换仍被连接占用的文件：命令句柄已随 await using 终结，
            // 此处显式关闭连接释放文件句柄后再替换；ClearPool 双保险（防止连接字符串
            // 将来被改为池化时句柄仍被池保持）；替换后调用方必须重开数据库连接（App 重启）。
            await ExecuteNonQueryAsync(conn, "PRAGMA wal_checkpoint(TRUNCATE)", ct);
            var restoreTemp = fullPath + ".restore-tmp";
            DeleteIfExists(restoreTemp);
            File.Copy(fullPath, restoreTemp, overwrite: true);
            conn.Close();
            SqliteConnection.ClearPool(conn);
            File.Move(restoreTemp, databasePath, overwrite: true);

            // 清理陈旧 WAL 副作用（checkpoint 后 -wal/-shm 已为空；旧文件属于被替换的库）。
            DeleteIfExists(databasePath + "-wal");
            DeleteIfExists(databasePath + "-shm");
            DeleteIfExists(databasePath + "-journal");
            return true;
        }, ct);
    }

    // --------------------------------------------------------------------
    // 内部
    // --------------------------------------------------------------------

    private static string ManifestPath(string databaseBackupPath) => databaseBackupPath + ManifestSuffix;

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>SQLite 字符串字面量转义（单引号翻倍）。</summary>
    private static string QuoteSqlitePath(string path) => "'" + path.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string ComputeFileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>独占写通道执行（非 SqliteDatabase 实现时退化为直连，保持接口兼容）。</summary>
    private Task<T> ExclusiveAsync<T>(Func<SqliteConnection, Task<T>> body, CancellationToken ct)
        => _database is SqliteDatabase sqlite
            ? sqlite.RunExclusiveAsync(body, ct)
            : body(_database.Connection);

    private static async Task ExecuteNonQueryAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> CountAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is null or DBNull
            ? 0L
            : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static async Task<string> ScalarTextAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        var value = await cmd.ExecuteScalarAsync(ct);
        return value?.ToString() ?? string.Empty;
    }

    private static async Task<long> CountViaAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is null or DBNull
            ? 0L
            : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static class BackupJson
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
        };
    }
}
