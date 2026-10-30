using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// SQLite 数据库（<see cref="IDatabase"/> 实现）：
/// 单共享连接；OpenAsync 应用 §0 PRAGMA（WAL/foreign_keys=ON/busy_timeout/cache_size=-64000）
/// 并执行 <see cref="MigrationRunner"/>。数据库路径由调用方决定（测试传临时目录，App 传
/// %LOCALAPPDATA% 下的正式路径）。
/// </summary>
public sealed class SqliteDatabase : IDatabase, IDisposable, IAsyncDisposable
{
    private readonly string _databasePath;
    private readonly string? _migrationsDirectory;
    private readonly DbWriteGate _writeGate = new();
    private SqliteConnection? _connection;

    private SqliteDatabase(string databasePath, string? migrationsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _databasePath = databasePath;
        _migrationsDirectory = migrationsDirectory;
    }

    /// <summary>创建尚未打开的数据库对象；调用 <see cref="OpenAsync"/> 完成打开与迁移。</summary>
    public static SqliteDatabase Create(string databasePath, string? migrationsDirectory = null)
        => new(databasePath, migrationsDirectory);

    /// <summary>便捷入口：创建并打开（含迁移）数据库。</summary>
    public static async Task<SqliteDatabase> OpenAsync(
        string databasePath,
        string? migrationsDirectory = null,
        CancellationToken ct = default)
    {
        var database = Create(databasePath, migrationsDirectory);
        await database.OpenAsync(ct);
        return database;
    }

    public SqliteConnection Connection =>
        _connection ?? throw new InvalidOperationException("数据库尚未打开，请先调用 OpenAsync。");

    /// <summary>
    /// 创建工作单元。写事务经实例级闸门串行化：一条连接同一时刻只能有一个事务，
    /// 并发 BEGIN 会直接失败（详见 <see cref="DbWriteGate"/>）。
    /// </summary>
    public IUnitOfWork CreateUnitOfWork() => new UnitOfWork(Connection, _writeGate);

    /// <summary>
    /// 以「独占写通道」的方式执行一段操作：期间不会有别的写事务插进来。
    ///
    /// 用途：VACUUM INTO（备份快照）/ wal_checkpoint 这类语句不能与其他事务并存，
    /// 否则直接报「cannot VACUUM from within a transaction」。它们不属于事务，
    /// 所以不能靠 <see cref="CreateUnitOfWork"/> 的闸门，必须显式借用。
    /// </summary>
    public async Task<T> RunExclusiveAsync<T>(Func<SqliteConnection, Task<T>> body, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);

        var alreadyHeld = _writeGate.IsHeldByCurrentFlow;
        if (!alreadyHeld)
        {
            await _writeGate.WaitAsync(ct).ConfigureAwait(false);
            _writeGate.MarkEntered();
        }

        try
        {
            return await body(Connection).ConfigureAwait(false);
        }
        finally
        {
            if (!alreadyHeld)
            {
                _writeGate.MarkExited();
                _writeGate.Release();
            }
        }
    }

    public async Task OpenAsync(CancellationToken ct)
    {
        if (_connection is not null)
        {
            return;
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            // 缺失文件时创建；默认即可，显式声明避免依赖版本间差异。
            Mode = SqliteOpenMode.ReadWriteCreate,
            // 本架构每库单长连接：池化只会让 Close() 之后文件句柄仍被池保留，
            // 导致备份恢复等"关闭后替换数据库文件"的操作在 Windows 上失败
            // （实测 Close() 后 File.Move 覆盖主库报 Access Denied）。
            Pooling = false,
        };

        var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync(ct);
        try
        {
            await ApplyPragmasAsync(connection, ct);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        _connection = connection;

        var migrationsDirectory = _migrationsDirectory ?? MigrationRunner.ResolveDefaultMigrationsDirectory();
        var runner = new MigrationRunner(migrationsDirectory);
        var applied = await runner.ApplyAsync(connection, ct);
        if (applied > 0)
        {
            // 迁移刚完成时做一次 WAL 检查点截断，避免 -wal 文件随体积增长（WAL 模式常规维护）。
            await using var checkpoint = connection.CreateCommand();
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            await checkpoint.ExecuteNonQueryAsync(ct);
        }
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private static async Task ApplyPragmasAsync(SqliteConnection connection, CancellationToken ct)
    {
        // DATA_MODEL.md §0：journal_mode=WAL; synchronous=NORMAL; foreign_keys=ON;
        // busy_timeout=5000; temp_store=MEMORY; cache_size=-64000（64MB 页缓存）。
        string[] pragmas =
        [
            "PRAGMA journal_mode=WAL",
            "PRAGMA synchronous=NORMAL",
            "PRAGMA foreign_keys=ON",
            "PRAGMA busy_timeout=5000",
            "PRAGMA temp_store=MEMORY",
            "PRAGMA cache_size=-64000",
        ];

        foreach (var pragma in pragmas)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = pragma;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
