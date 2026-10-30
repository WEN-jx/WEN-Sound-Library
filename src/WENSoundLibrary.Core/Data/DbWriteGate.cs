namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 写事务串行闸门：保证同一时刻只有一条写事务在跑。
///
/// 为什么需要它：本架构是「单共享连接」。SQLite 一条连接同一时刻只能有一个事务，
/// 两个线程各自 BEGIN 时后者直接失败 ——
/// 「SqliteConnection does not support nested transactions」/
/// 「cannot start a transaction within a transaction」。
/// 接入平台事件流之前，写事务基本都在界面线程上顺序执行，撞不上；
/// 事件处理与发件箱移到后台线程后，就变成随机失败。
///
/// 为什么不是「再开一条连接」：读操作并发是安全的（每条命令各自持有独立语句），
/// 冲突只发生在事务上。多开连接会把问题从「进程内竞争」变成「跨连接 SQLITE_BUSY」，
/// 反而更难定位，还要额外处理文件句柄占用（备份/恢复需要独占替换文件）。
///
/// 可重入：事务体内再发起事务是非法操作（SQLite 没有嵌套事务）。这里让它在
/// 「已持有闸门的同一逻辑流程」里直接放行，由底层抛出原本那条清晰的错误，
/// 而不是在这里永久等待。
/// </summary>
internal sealed class DbWriteGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>
    /// 当前逻辑流程已持有闸门的层数。写在 <see cref="UnitOfWork"/> 里而不是这里：
    /// AsyncLocal 的赋值只在赋值方所在的方法内随 await 流传，由获取方自己记录才不会丢。
    /// </summary>
    private readonly AsyncLocal<int> _depth = new();

    /// <summary>当前逻辑流程是否已经在写事务里。</summary>
    public bool IsHeldByCurrentFlow => _depth.Value > 0;

    /// <summary>进入写事务前调用；<see cref="IsHeldByCurrentFlow"/> 为 true 时应跳过。</summary>
    public void MarkEntered() => _depth.Value++;

    /// <summary>退出写事务时调用，与 <see cref="MarkEntered"/> 成对。</summary>
    public void MarkExited() => _depth.Value--;

    public Task WaitAsync(CancellationToken ct) => _semaphore.WaitAsync(ct);

    public void Release() => _semaphore.Release();
}
