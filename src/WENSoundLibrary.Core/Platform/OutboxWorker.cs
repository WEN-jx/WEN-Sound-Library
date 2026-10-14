using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// 发件箱消息处理器（在线执行体）。实现方负责把消息翻译成平台调用，
/// 并在成功后落本地镜像；失败抛异常即可，退避/熔断由 <see cref="OutboxWorker"/> 统一处理。
/// </summary>
public interface IOutboxMessageProcessor
{
    /// <summary>是否能处理该 kind（未知 kind 由 Worker 直接判永久失败并提示用户）。</summary>
    bool CanExecute(int kind);

    Task ExecuteAsync(OutboxMessage message, IPlatformGateway gateway, CancellationToken ct);

    /// <summary>连续失败达到阈值后的收尾（如把本地同步状态置 Error，禁止静默）。</summary>
    Task OnPermanentFailureAsync(OutboxMessage message, CancellationToken ct);
}

/// <summary>
/// 发件箱工人（开发单 E）：
/// 取 due（status=Pending 且 next_attempt_at_ms&lt;=now）→ 网关在线则执行 →
/// 成功 MarkDone / 失败指数退避（2s 起步逐次翻倍、5min 封顶）→ 离线原样不动；
/// 连续失败 N 次（默认 8）→ FailedPermanent + Notice（用户可见，不静默）。
/// </summary>
public sealed class OutboxWorker
{
    /// <summary>默认连续失败阈值（开发单 E）。</summary>
    public const int DefaultMaxConsecutiveFailures = 8;

    private readonly IPlatformGateway _gateway;
    private readonly PlatformRepository _outbox;
    private readonly IOutboxMessageProcessor _processor;
    private readonly Clock _clock;
    private readonly IAppLog _log;
    private readonly int _batchSize;
    private readonly int _maxConsecutiveFailures;
    private readonly int _pollIntervalMs;

    public OutboxWorker(
        IPlatformGateway gateway,
        PlatformRepository outbox,
        IOutboxMessageProcessor processor,
        Clock? clock = null,
        IAppLog? log = null,
        int batchSize = 50,
        int maxConsecutiveFailures = DefaultMaxConsecutiveFailures,
        int pollIntervalMs = 1_000)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(processor);
        _gateway = gateway;
        _outbox = outbox;
        _processor = processor;
        _clock = clock ?? Clock.System;
        _log = log ?? NullAppLog.Instance;
        _batchSize = Math.Clamp(batchSize, 1, 500);
        _maxConsecutiveFailures = Math.Max(1, maxConsecutiveFailures);
        _pollIntervalMs = Math.Clamp(pollIntervalMs, 50, 60_000);
    }

    /// <summary>永久失败/异常的用户可见通知（UI 必须展示，禁止静默失败）。</summary>
    public event EventHandler<string>? Notice;

    /// <summary>
    /// 退避计算（毫秒）：2s 起步、按 attempts 翻倍（attempts=1 → 2s, 2 → 4s, …），5min 封顶。
    /// </summary>
    public static long ComputeBackoffMs(int attempts)
    {
        var clamped = Math.Clamp(attempts, 1, 30);
        var delay = 2_000L << Math.Min(clamped - 1, 9);
        return Math.Min(delay, 300_000L);
    }

    /// <summary>持续循环（可取消）。取消或进程退出时安全返回。</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.Error("发件箱循环异常（继续下一轮）。", ex);
                RaiseNotice($"平台同步队列异常：{ex.Message}");
            }

            try
            {
                await Task.Delay(_pollIntervalMs, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 处理一轮到期消息；返回实际处理条数。网关离线时直接返回 0（队列原样不动）。
    /// </summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        if (_gateway.State != ConnectionStateEx.Connected)
        {
            // 离线：原样不动（退避计时在本地，不消耗 attempts）。
            return 0;
        }

        var due = await _outbox.TakeDueAsync(_clock.UtcNowMs(), _batchSize, ct);
        foreach (var message in due)
        {
            await ProcessOneAsync(message, ct);
        }

        return due.Count;
    }

    private async Task ProcessOneAsync(OutboxMessage message, CancellationToken ct)
    {
        try
        {
            if (!_processor.CanExecute(message.Kind))
            {
                var reason = $"未知的平台操作类型（kind={message.Kind.ToString(System.Globalization.CultureInfo.InvariantCulture)}），已停止重试。";
                await _outbox.MarkFailedPermanentAsync(message.Id, reason, ct);
                RaiseNotice($"平台同步失败：{reason}");
                return;
            }

            await _processor.ExecuteAsync(message, _gateway, ct);
            await _outbox.MarkDoneAsync(message.Id, ct);
        }
        catch (PlatformOfflineException)
        {
            // 执行期间掉线：原样留在队列，等下一轮/重连后继续（不消耗 attempts）。
        }
        catch (Exception ex)
        {
            var attempts = message.Attempts + 1;
            if (attempts >= _maxConsecutiveFailures)
            {
                await _outbox.MarkFailedPermanentAsync(message.Id, ex.Message, ct);
                await SafeOnPermanentFailureAsync(message, ct);
                RaiseNotice($"平台同步连续失败 {attempts.ToString(System.Globalization.CultureInfo.InvariantCulture)} 次，已停止重试：{ex.Message}");
            }
            else
            {
                var nextAttemptAt = _clock.UtcNowMs() + ComputeBackoffMs(attempts);
                await _outbox.MarkRetryAsync(message.Id, nextAttemptAt, ex.Message, ct);
            }
        }
    }

    private async Task SafeOnPermanentFailureAsync(OutboxMessage message, CancellationToken ct)
    {
        try
        {
            await _processor.OnPermanentFailureAsync(message, ct);
        }
        catch (Exception ex)
        {
            _log.Warn("永久失败收尾处理异常（忽略，不影响状态落库）。", ex);
        }
    }

    private void RaiseNotice(string message)
    {
        var handler = Notice;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(this, message);
        }
        catch (Exception ex)
        {
            _log.Warn("Notice 订阅方异常（隔离）。", ex);
        }
    }
}
