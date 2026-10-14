using Microsoft.Data.Sqlite;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 工作单元契约（Stage 1 施工单硬性要求 4）：
/// 供仓储与后续服务层在同一连接上组合显式事务。
/// </summary>
public interface IUnitOfWork
{
    Task<T> InTransactionAsync<T>(Func<SqliteConnection, SqliteTransaction, Task<T>> body, CancellationToken ct);
}

/// <summary>
/// 基于单共享连接的工作单元：BEGIN IMMEDIATE（Microsoft.Data.Sqlite 默认非延迟事务即 IMMEDIATE），
/// 成功 COMMIT、任何异常 ROLLBACK 并原样抛出。并发/嵌套使用直接拒绝
/// （单一写入通道，ARCHITECTURE §9）。
/// </summary>
public sealed class UnitOfWork : IUnitOfWork
{
    private readonly SqliteConnection _connection;
    private bool _running;

    public UnitOfWork(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State != System.Data.ConnectionState.Open)
        {
            throw new InvalidOperationException("UnitOfWork 需要已打开的连接。");
        }

        _connection = connection;
    }

    public async Task<T> InTransactionAsync<T>(Func<SqliteConnection, SqliteTransaction, Task<T>> body, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (_running)
        {
            // Microsoft.Data.Sqlite 的 Connection.Transaction 为 internal，无法直接探测；
            // 这里以标志位捕获同工作单元的嵌套（真正并发场景仍会由 SQLite 事务嵌套错误兜底）。
            throw new InvalidOperationException("检测到嵌套事务：请在同一个工作单元内组合写操作。");
        }

        _running = true;
        await using var tx = _connection.BeginTransaction(System.Data.IsolationLevel.Serializable);
        try
        {
            var result = await body(_connection, tx);
            await tx.CommitAsync(ct);
            return result;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            _running = false;
        }
    }
}
