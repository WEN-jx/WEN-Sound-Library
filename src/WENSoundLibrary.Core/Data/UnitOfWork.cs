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
/// 成功 COMMIT、任何异常 ROLLBACK 并原样抛出。
///
/// 并发：写事务之间经 <see cref="DbWriteGate"/> 串行化（单一写入通道，ARCHITECTURE §9）。
/// 一条连接同一时刻只能有一个事务，两个线程各自 BEGIN 会直接失败；串行化把这种
/// 「随机抛异常」变成「排队等待」。同一逻辑流程内的嵌套仍按原样拒绝
/// （SQLite 没有嵌套事务，此时不能在这里等待，否则会永久挂住）。
/// </summary>
public sealed class UnitOfWork : IUnitOfWork
{
    private readonly SqliteConnection _connection;
    private readonly DbWriteGate? _gate;
    private bool _running;

    /// <summary>无闸门的独立工作单元（仅供迁移、测试等「确定没有并发写者」的场景）。</summary>
    public UnitOfWork(SqliteConnection connection)
        : this(connection, null)
    {
    }

    /// <summary>由 <see cref="SqliteDatabase"/> 创建，共享实例级写闸门。</summary>
    internal UnitOfWork(SqliteConnection connection, DbWriteGate? gate)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State != System.Data.ConnectionState.Open)
        {
            throw new InvalidOperationException("UnitOfWork 需要已打开的连接。");
        }

        _connection = connection;
        _gate = gate;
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

        // 已经在写事务里（同一逻辑流程）→ 不再等待闸门，让底层抛出嵌套事务错误。
        var alreadyHeld = _gate is null || _gate.IsHeldByCurrentFlow;

        if (!alreadyHeld)
        {
            await _gate!.WaitAsync(ct).ConfigureAwait(false);
            _gate.MarkEntered();
        }

        _running = true;
        try
        {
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
        }
        finally
        {
            _running = false;
            if (!alreadyHeld)
            {
                _gate!.MarkExited();
                _gate.Release();
            }
        }
    }
}
