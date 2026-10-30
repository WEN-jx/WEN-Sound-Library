using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Backup;
using WENSoundLibrary.Core.Data;
using Xunit;

namespace WENSoundLibrary.Integration.Tests.Platform;

/// <summary>
/// 数据层并发：写事务必须串行，读可以并行。
///
/// 事实依据（先用探针量过，不是推测）：
/// · 一条连接上「Reader 没读完时再发命令」在 Microsoft.Data.Sqlite 上不会失败，
///   每条命令各自持有独立语句，所以读并发是安全的；
/// · 真正的冲突在事务：6 个线程各写 20 次、每次一个事务，120 次里 100 次失败，
///   报的是「SqliteConnection does not support nested transactions」/
///   「cannot start a transaction within a transaction」。
///
/// 接入平台事件流后，后台写与界面写会真的同时发生，这组测试就是这个场景的护栏。
/// </summary>
public sealed class DatabaseConcurrencyTests
{
    [Fact]
    public async Task ConcurrentWriteTransactions_NeverFail_AndAllCommit()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();

        var failures = new ConcurrentBag<string>();
        var committed = 0;

        var tasks = new List<Task>();
        for (var t = 0; t < 6; t++)
        {
            var index = t;
            tasks.Add(Task.Run(async () =>
            {
                for (var i = 0; i < 20; i++)
                {
                    try
                    {
                        await db.InTransactionAsync(async (conn, tx) =>
                        {
                            await using var cmd = conn.CreateCommand();
                            cmd.Transaction = tx;
                            cmd.CommandText = "INSERT INTO app_settings (key, value) VALUES ($k, $v)";
                            cmd.Parameters.AddWithValue("$k", $"tx.{index}.{i}");
                            cmd.Parameters.AddWithValue("$v", i.ToString());
                            await cmd.ExecuteNonQueryAsync();

                            // 放大事务窗口，让并发真的叠在一起（真实批量写也是这个形态）。
                            await Task.Delay(5);
                            return 1;
                        }, CancellationToken.None);

                        Interlocked.Increment(ref committed);
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"{ex.GetType().Name}: {ex.Message}");
                    }
                }
            }));
        }

        await Task.WhenAll(tasks);

        Assert.True(failures.IsEmpty, $"{failures.Count} 次写事务失败：\n" + string.Join("\n", failures.Distinct().Take(3)));
        Assert.Equal(120, committed);

        // 每一笔都真的落库了（没有「没报错但丢了」）。
        await using var count = db.Connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM app_settings WHERE key LIKE 'tx.%'";
        Assert.Equal(120L, Convert.ToInt64(await count.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task WriteTransactions_DoNotOverlap()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();

        var inside = 0;
        var maxInside = 0;
        var overlap = 0;

        var tasks = Enumerable.Range(0, 5).Select(index => Task.Run(async () =>
        {
            for (var i = 0; i < 10; i++)
            {
                await db.InTransactionAsync(async (conn, tx) =>
                {
                    // 进入事务体：此刻如果是第二个人，就说明闸门没拦住。
                    if (Interlocked.Increment(ref inside) > 1)
                    {
                        Interlocked.Increment(ref overlap);
                    }

                    InterlockedMax(ref maxInside, Volatile.Read(ref inside));

                    await using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO app_settings (key, value) VALUES ($k, $v)";
                    cmd.Parameters.AddWithValue("$k", $"ov.{index}.{i}");
                    cmd.Parameters.AddWithValue("$v", "1");
                    await cmd.ExecuteNonQueryAsync();
                    await Task.Delay(2);

                    Interlocked.Decrement(ref inside);
                    return 1;
                }, CancellationToken.None);
            }
        }));

        await Task.WhenAll(tasks);

        Assert.Equal(0, overlap);
        Assert.Equal(1, maxInside);
    }

    [Fact]
    public async Task ReadWhileWriteTransactionInFlight_StillWorks()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();

        await SeedAsync(db, 50);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var writer = Task.Run(async () =>
        {
            await db.InTransactionAsync(async (conn, tx) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE app_settings SET value = 'written' WHERE key LIKE 'seed.%'";
                await cmd.ExecuteNonQueryAsync();
                await Task.Delay(80, cts.Token);
                return 1;
            }, cts.Token);
        });

        // 写事务开着的同时做只读遍历（界面列表刷新就是这个形态）。
        var seen = 0;
        for (var round = 0; round < 3; round++)
        {
            await using var cmd = db.Connection.CreateCommand();
            cmd.CommandText = "SELECT key FROM app_settings ORDER BY key";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync(cts.Token))
            {
                seen++;
            }
        }

        await writer;
        Assert.Equal(150, seen);
    }

    [Fact]
    public async Task NestedTransaction_FailsFast_InsteadOfHanging()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();

        // 嵌套事务本来就非法；关键是不能因为等闸门而永久挂住。
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var error = await Record.ExceptionAsync(async () =>
        {
            await db.InTransactionAsync(async (_, _) =>
            {
                await db.InTransactionAsync(async (conn, tx) =>
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO app_settings (key, value) VALUES ('nested', '1')";
                    await cmd.ExecuteNonQueryAsync();
                    return 1;
                }, cts.Token);

                return 1;
            }, cts.Token);
        });

        Assert.NotNull(error);
        Assert.Contains("transaction", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Backup_WhileWriteTransactionInFlight_Succeeds()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedAsync(db, 20);

        var backupPath = Path.Combine(test.Root, "snapshot.db");
        var service = new BackupService(db);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        // 模拟「扫描正在写」。
        var writer = Task.Run(() => db.InTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE app_settings SET value = 'busy' WHERE key LIKE 'seed.%'";
            await cmd.ExecuteNonQueryAsync();
            await Task.Delay(120, cts.Token);
            return 1;
        }, cts.Token));

        await Task.Delay(30, cts.Token);

        // 模拟「用户此刻点备份」：VACUUM 不能与事务并存，必须排队而不是报错。
        var manifest = await service.CreateBackupAsync(backupPath, cts.Token);
        await writer;

        Assert.True(File.Exists(backupPath));
        Assert.NotEqual("0000", manifest.SchemaVersion);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)))
        {
            Interlocked.CompareExchange(ref target, value, current);
        }
    }

    private static async Task SeedAsync(SqliteDatabase db, int rows)
    {
        await db.InTransactionAsync(async (conn, tx) =>
        {
            for (var i = 0; i < rows; i++)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO app_settings (key, value) VALUES ($k, $v)";
                cmd.Parameters.AddWithValue("$k", $"seed.{i:D4}");
                cmd.Parameters.AddWithValue("$v", i.ToString());
                await cmd.ExecuteNonQueryAsync();
            }

            return rows;
        }, CancellationToken.None);
    }
}
