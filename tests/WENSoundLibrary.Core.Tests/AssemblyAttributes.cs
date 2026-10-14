using Xunit;

// 本程序集全部用例共享 SQLitePCL 原生句柄与连接池：TestDatabase.Dispose() 会调用
// SqliteConnection.ClearAllPools()，与并行类的在飞连接竞争时会抛出
// ObjectDisposedException(SQLitePCL.sqlite3)。 suite 规模小（<1s/用例），
// 禁用并行换取确定性；这是原生资源测试套件的标准做法（xUnit CollectionBehavior）。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
