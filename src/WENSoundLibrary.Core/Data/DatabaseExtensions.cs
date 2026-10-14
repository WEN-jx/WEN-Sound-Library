using Microsoft.Data.Sqlite;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// <see cref="IDatabase"/> 的事务扩展：以默认实现提供 IUnitOfWork.InTransactionAsync 的便捷入口，
/// 不改变 ARCHITECTURE §5 冻结的 IDatabase 接口形态（Connection + CreateUnitOfWork）。
/// </summary>
public static class DatabaseExtensions
{
    public static Task<T> InTransactionAsync<T>(
        this IDatabase database,
        Func<SqliteConnection, SqliteTransaction, Task<T>> body,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(body);
        return database.CreateUnitOfWork().InTransactionAsync(body, ct);
    }
}
