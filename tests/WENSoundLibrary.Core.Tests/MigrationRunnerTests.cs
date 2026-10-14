using Microsoft.Data.Sqlite;

namespace WENSoundLibrary.Core.Tests;

/// <summary>迁移执行器测试：幂等重放、checksum 防篡改、种子分类。</summary>
[Trait("Data", "Synthetic")]
public sealed class MigrationRunnerTests
{
    [Fact]
    public async Task ApplyAsync_WhenReplayed_IsIdempotent()
    {
        using var test = TestDatabase.Create();
        var source = MigrationRunner.ResolveDefaultMigrationsDirectory();

        // 首次应用全部已发布迁移；立即重放 → 0。
        await using (var conn = test.OpenRawConnection())
        {
            var runner = new MigrationRunner(source);
            Assert.Equal(3, await runner.ApplyAsync(conn, CancellationToken.None));
            Assert.Equal(0, await runner.ApplyAsync(conn, CancellationToken.None));
        }

        // 重新打开数据库（OpenAsync 内部再跑一次迁移）同样无变化，且 schema_migrations 有两行。
        await using (var db = await test.OpenAsync(source))
        {
            var runner = new MigrationRunner(source);
            Assert.Equal(0, await runner.ApplyAsync(db.Connection, CancellationToken.None));

            await using var cmd = db.Connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*), MAX(version) FROM schema_migrations";
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(3L, reader.GetInt64(0));
            Assert.Equal(3L, reader.GetInt64(1));
        }
    }

    /// <summary>
    /// 旧库升级覆盖（V1 封板要求）：0001+0002 的库升级到 0003 后，数据保留、三个
    /// facet 索引就位，且再次重放为 0。0003 内的孤儿 file_tags 自愈语句不得误删有效行。
    /// 全程用裸连接（不经过 OpenAsync 的全量迁移），否则无法观察到"只差 0003"的状态。
    /// </summary>
    [Fact]
    public async Task ApplyAsync_UpgradeFromV2_KeepsDataAndCreatesFacetIndexes()
    {
        using var test = TestDatabase.Create();
        var source = MigrationRunner.ResolveDefaultMigrationsDirectory();

        // 先用 0001+0002 两个文件建"旧版"库，并灌入数据（含标签关联）。
        var legacyDir = Path.Combine(test.Root, "migrations-legacy");
        Directory.CreateDirectory(legacyDir);
        File.Copy(Path.Combine(source, "0001_initial.sql"), Path.Combine(legacyDir, "0001_initial.sql"));
        File.Copy(Path.Combine(source, "0002_global_name_index.sql"), Path.Combine(legacyDir, "0002_global_name_index.sql"));

        await using var conn = test.OpenRawConnection();
        var legacyRunner = new MigrationRunner(legacyDir);
        Assert.Equal(2, await legacyRunner.ApplyAsync(conn, CancellationToken.None));

        await ExecuteAsync(conn,
            "INSERT INTO libraries (id, name, root_path, is_removed, created_at_ms, updated_at_ms) " +
            "VALUES ('lib-upg', '升级库', 'D:\\SynthLibs\\Upg', 0, 1, 1)");
        await ExecuteAsync(conn,
            "INSERT INTO audio_files (id, library_id, path, file_name, extension, file_size, " +
            "modified_time_ms, duration_ms, sample_rate, channels, state, first_seen_at_ms, updated_at_ms) " +
            "VALUES ('af-upg-1', 'lib-upg', 'D:\\SynthLibs\\Upg\\a.wav', 'a.wav', '.wav', 10, 1, 100, 48000, 2, 0, 1, 1)");
        await ExecuteAsync(conn,
            "INSERT INTO tags (id, name, normalized_name, created_at_ms) VALUES ('tag-upg', '升级标签', '升级标签', 1)");
        await ExecuteAsync(conn,
            "INSERT INTO file_tags (audio_file_id, tag_id, source, created_at_ms) VALUES ('af-upg-1', 'tag-upg', 2, 1)");

        // 用完整迁移目录升级：应只应用 0003，保留全部数据，随后重放为 0。
        var runner = new MigrationRunner(source);
        Assert.Equal(1, await runner.ApplyAsync(conn, CancellationToken.None));
        Assert.Equal(0, await runner.ApplyAsync(conn, CancellationToken.None));

        Assert.Equal(1L, await ScalarAsync(conn, "SELECT COUNT(*) FROM audio_files"));
        Assert.Equal(1L, await ScalarAsync(conn, "SELECT COUNT(*) FROM file_tags"));   // 自愈语句未误删
        Assert.Equal(1L, await ScalarAsync(conn, "SELECT COUNT(*) FROM libraries"));
        foreach (var index in new[]
                 {
                     "ix_audio_files_extension",
                     "ix_audio_files_sample_rate",
                     "ix_audio_files_bit_depth",
                 })
        {
            Assert.Equal(
                1L,
                await ScalarAsync(conn, $"SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='{index}'"));
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task ApplyAsync_WhenChecksumMismatch_ThrowsAppError()
    {
        using var test = TestDatabase.Create();
        var source = MigrationRunner.ResolveDefaultMigrationsDirectory();
        var tamperedDir = Path.Combine(test.Root, "migrations");
        Directory.CreateDirectory(tamperedDir);
        var tamperedFile = Path.Combine(tamperedDir, "0001_initial.sql");
        File.Copy(Path.Combine(source, "0001_initial.sql"), tamperedFile);

        // OpenAsync 已用原始 checksum 完成迁移；重放应为 0。
        await using (var db = await test.OpenAsync(tamperedDir))
        {
            var runner = new MigrationRunner(tamperedDir);
            Assert.Equal(0, await runner.ApplyAsync(db.Connection, CancellationToken.None));
        }

        // 手改迁移文件后再重放：必须拒绝（用裸连接，排除 OpenAsync 自身的迁移检查）。
        await File.AppendAllTextAsync(tamperedFile, "\n-- tampered by test\n");
        await using (var conn = test.OpenRawConnection())
        {
            var runner = new MigrationRunner(tamperedDir);
            var error = await Assert.ThrowsAsync<AppError>(
                async () => await runner.ApplyAsync(conn, CancellationToken.None));
            Assert.Equal("MIGRATION_CHECKSUM_MISMATCH", error.Code);
        }
    }

    [Fact]
    public async Task Migration_SeedsEightBuiltInCategories()
    {
        using var test = TestDatabase.Create();
        await using var db = await test.OpenAsync();

        List<(string Name, bool IsCustom)> rows = [];
        await using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = "SELECT name, is_custom FROM categories ORDER BY sort_order";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetString(0), reader.GetInt64(1) != 0));
            }
        }

        Assert.Equal(8, rows.Count);
        Assert.All(rows, r => Assert.False(r.IsCustom));
        Assert.Equal(
            ["UI", "Foley", "Ambience", "Impacts", "Weapons", "Vehicles", "Nature", "Music"],
            rows.Select(r => r.Name));
    }

    [Fact]
    public async Task OpenAsync_AppliesPragmas()
    {
        using var test = TestDatabase.Create();
        await using var db = await test.OpenAsync();

        Assert.Equal("wal", await ScalarAsync(db.Connection, "PRAGMA journal_mode"));
        Assert.Equal(1L, await ScalarAsync(db.Connection, "PRAGMA foreign_keys"));
        Assert.Equal(5000L, await ScalarAsync(db.Connection, "PRAGMA busy_timeout"));
        Assert.Equal(1L, await ScalarAsync(db.Connection, "PRAGMA synchronous"));   // NORMAL=1
        Assert.Equal(-64000L, await ScalarAsync(db.Connection, "PRAGMA cache_size"));
    }

    private static async Task<object> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync())!;
    }
}
