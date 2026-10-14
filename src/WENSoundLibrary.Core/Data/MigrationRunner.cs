using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 迁移执行器：版本单调递增；执行前按 SQL 文本 SHA256 校验 checksum（防手改）；
/// 每个迁移包在单事务内执行；已应用迁移跳过（幂等重放）。
/// 校验/版本失败抛 <see cref="AppError"/>（DATA_MODEL.md §5）。
/// </summary>
public sealed class MigrationRunner
{
    /// <summary>迁移文件名模式：4 位版本号 + 下划线 + 名称，如 0001_initial.sql。</summary>
    private static readonly Regex FileNamePattern = new(@"^(\d{4})_(.+)\.sql$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>PRAGMA 语句模式（Multiline：从事务内语句中提取，改为事务外应用：journal_mode 等不允许在事务中切换）。</summary>
    private static readonly Regex PragmaPattern = new(@"^\s*PRAGMA\s+[^;]*;", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private readonly string _migrationsDirectory;
    private readonly Clock _clock;

    public MigrationRunner(string migrationsDirectory, Clock? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(migrationsDirectory);
        if (!Directory.Exists(migrationsDirectory))
        {
            throw new AppError("MIGRATION_DIR_MISSING", "迁移目录不存在。", migrationsDirectory);
        }

        _migrationsDirectory = migrationsDirectory;
        _clock = clock ?? Clock.System;
    }

    /// <summary>
    /// 解析默认迁移目录：从运行目录逐级上溯查找 src/WENSoundLibrary.Core/Data/Migrations，
    /// 再退化为 运行目录/Data/Migrations。供 SqliteDatabase 在未显式指定目录时使用。
    /// </summary>
    public static string ResolveDefaultMigrationsDirectory()
    {
        var candidates = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        foreach (var start in candidates)
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                var nested = Path.Combine(dir.FullName, "src", "WENSoundLibrary.Core", "Data", "Migrations");
                if (Directory.Exists(nested))
                {
                    return nested;
                }

                var flat = Path.Combine(dir.FullName, "Data", "Migrations");
                if (Directory.Exists(flat))
                {
                    return flat;
                }

                dir = dir.Parent;
            }
        }

        throw new AppError("MIGRATION_DIR_MISSING", "未能定位迁移目录（Data/Migrations）。", AppContext.BaseDirectory);
    }

    /// <summary>应用全部未执行的迁移，返回本次执行的迁移数量（已是最新时为 0）。</summary>
    public async Task<int> ApplyAsync(SqliteConnection connection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State != System.Data.ConnectionState.Open)
        {
            throw new AppError("DB_NOT_OPEN", "连接尚未打开，无法执行迁移。");
        }

        var migrations = LoadMigrations();
        var applied = await ReadAppliedAsync(connection, ct);

        // 版本纪律：已应用集合必须是迁移序列的前缀；出现空洞说明中间版本文件被删，必须报错。
        var expectedVersions = migrations.Select(m => m.Version).ToList();
        var prefixCount = 0;
        while (prefixCount < applied.Count && prefixCount < expectedVersions.Count
               && applied[prefixCount] == expectedVersions[prefixCount])
        {
            prefixCount++;
        }

        if (prefixCount < applied.Count)
        {
            throw new AppError(
                "MIGRATION_VERSION_HOLE",
                "已应用的迁移版本与迁移文件不连续（存在被删除的中间版本）。",
                $"applied=[{string.Join(',', applied)}], files=[{string.Join(',', expectedVersions)}]");
        }

        // 已应用部分逐条 checksum 校验（防手改 schema 文件）。
        for (var i = 0; i < prefixCount; i++)
        {
            var expected = migrations.First(m => m.Version == expectedVersions[i]);
            var actualChecksum = await ReadChecksumAsync(connection, expected.Version, ct);
            if (!string.Equals(actualChecksum, expected.Checksum, StringComparison.OrdinalIgnoreCase))
            {
                throw new AppError(
                    "MIGRATION_CHECKSUM_MISMATCH",
                    $"迁移 {expected.Name} 的 checksum 与数据库记录不一致，SQL 文件可能被手改。",
                    $"version={expected.Version}, db={actualChecksum}, file={expected.Checksum}");
            }
        }

        var appliedCount = 0;
        foreach (var migration in migrations.Skip(prefixCount))
        {
            await ApplyOneAsync(connection, migration, ct);
            appliedCount++;
        }

        return appliedCount;
    }

    private static async Task ApplyOneAsync(SqliteConnection connection, Migration migration, CancellationToken ct)
    {
        var (pragmas, statements) = SplitStatements(migration.Sql);

        // PRAGMA（journal_mode=WAL 等）不允许在事务内切换，先于事务应用。
        foreach (var pragma in pragmas)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = pragma;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using var tx = connection.BeginTransaction(System.Data.IsolationLevel.Serializable);
        try
        {
            foreach (var statement in statements)
            {
                await using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = statement;
                await cmd.ExecuteNonQueryAsync(ct);
            }

            // 应用记录与迁移本体同事务：失败整体回滚（DDL 在 SQLite 中可回滚）。
            await using (var recordCmd = connection.CreateCommand())
            {
                recordCmd.Transaction = tx;
                recordCmd.CommandText =
                    "INSERT INTO schema_migrations (version, name, checksum, applied_at_ms) VALUES ($v, $n, $c, $t)";
                recordCmd.Parameters.AddWithValue("$v", migration.Version);
                recordCmd.Parameters.AddWithValue("$n", migration.Name);
                recordCmd.Parameters.AddWithValue("$c", migration.Checksum);
                recordCmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                await recordCmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            throw new AppError(
                "MIGRATION_FAILED",
                $"迁移 {migration.Name} 执行失败，已回滚。",
                ex.Message);
        }
    }

    private List<Migration> LoadMigrations()
    {
        var files = Directory.GetFiles(_migrationsDirectory, "*.sql");
        var migrations = new List<Migration>();
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var match = FileNamePattern.Match(fileName);
            if (!match.Success)
            {
                continue;
            }

            var version = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var name = Path.GetFileNameWithoutExtension(fileName);
            var sql = File.ReadAllText(file, Encoding.UTF8);
            migrations.Add(new Migration(version, name, ComputeChecksum(sql), sql));
        }

        if (migrations.Count == 0)
        {
            throw new AppError("MIGRATION_NONE_FOUND", "迁移目录中没有可执行的迁移文件。", _migrationsDirectory);
        }

        migrations.Sort(static (a, b) => a.Version.CompareTo(b.Version));

        // 版本号必须唯一（单调递增的前提）。
        for (var i = 1; i < migrations.Count; i++)
        {
            if (migrations[i].Version == migrations[i - 1].Version)
            {
                throw new AppError(
                    "MIGRATION_VERSION_DUPLICATE",
                    "存在重复的迁移版本号。",
                    $"version={migrations[i].Version}");
            }
        }

        return migrations;
    }

    private static async Task<List<long>> ReadAppliedAsync(SqliteConnection connection, CancellationToken ct)
    {
        // 全新库上 schema_migrations 尚不存在：视为无已应用迁移，稍后由 0001 迁移原样创建。
        var exists = await ScalarAsync(
            connection,
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='schema_migrations'",
            ct);
        if (Convert.ToInt64(exists, CultureInfo.InvariantCulture) == 0)
        {
            return new List<long>();
        }

        var versions = new List<long>();
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT version FROM schema_migrations ORDER BY version";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                versions.Add(reader.GetInt64(0));
            }
        }

        return versions;
    }

    private static async Task<string> ReadChecksumAsync(SqliteConnection connection, long version, CancellationToken ct)
    {
        var value = await ScalarAsync(
            connection,
            "SELECT checksum FROM schema_migrations WHERE version = $v",
            ct,
            ("$v", version));
        return value?.ToString() ?? string.Empty;
    }

    private static async Task<object?> ScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken ct,
        (string Name, object Value)? parameter = null)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        if (parameter is not null)
        {
            cmd.Parameters.AddWithValue(parameter.Value.Name, parameter.Value.Value);
        }

        return await cmd.ExecuteScalarAsync(ct);
    }

    /// <summary>
    /// 拆分迁移脚本：PRAGMA 语句提取为事务外执行；其余按分号拆条（本仓库迁移文本不含
    /// 字符串内嵌分号，逐条执行保证 Microsoft.Data.Sqlite 下的确定性）。
    /// </summary>
    private static (List<string> Pragmas, List<string> Statements) SplitStatements(string sql)
    {
        var pragmas = new List<string>();
        var statements = new List<string>();

        var remainder = sql;
        var match = PragmaPattern.Match(remainder);
        while (match.Success)
        {
            pragmas.Add(match.Value);
            remainder = remainder.Remove(match.Index, match.Length);
            match = PragmaPattern.Match(remainder);
        }

        foreach (var raw in remainder.Split(';'))
        {
            // 去除整行 -- 注释与首尾空白后判空（跳过纯注释/空片段）。
            var stripped = string.Join(
                '\n',
                raw.Split('\n')
                   .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal))
                   .Select(line => line.Trim()));
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                statements.Add(stripped);
            }
        }

        return (pragmas, statements);
    }

    private static string ComputeChecksum(string sql)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));

    private sealed record Migration(long Version, string Name, string Checksum, string Sql);
}
