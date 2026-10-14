using Microsoft.Data.Sqlite;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 数据库入口（ARCHITECTURE §5 冻结契约）：
/// 单共享连接；WAL；foreign_keys=ON；显式 BEGIN IMMEDIATE 事务由 <see cref="CreateUnitOfWork"/> 提供。
/// </summary>
public interface IDatabase
{
    /// <summary>全库唯一共享连接（仓储全部复用此连接；调用方不得关闭）。</summary>
    SqliteConnection Connection { get; }

    /// <summary>创建工作单元（显式 BEGIN IMMEDIATE ... COMMIT/ROLLBACK）。</summary>
    IUnitOfWork CreateUnitOfWork();
}
