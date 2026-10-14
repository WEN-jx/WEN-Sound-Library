namespace WENSoundLibrary.Core.Common;

/// <summary>
/// 基于 <see cref="TimeProvider"/> 的时钟（可注入，测试可替换）。时间一律 UTC。
/// 存储统一为 unix 毫秒（<see cref="UtcNowMs"/>）。
/// </summary>
public sealed class Clock
{
    private readonly TimeProvider _timeProvider;

    public Clock(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    public Clock()
        : this(TimeProvider.System)
    {
    }

    public static Clock System { get; } = new();

    public DateTimeOffset UtcNow() => _timeProvider.GetUtcNow();

    /// <summary>当前 UTC 时间的 unix 毫秒表示（所有持久化时间戳的格式）。</summary>
    public long UtcNowMs() => _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
}
