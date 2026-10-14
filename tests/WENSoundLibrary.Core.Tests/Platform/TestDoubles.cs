using WEN.Audio.SDK;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>进程内网关替身：状态可切换、记录受控调用（不触达真实平台）。</summary>
internal sealed class FakePlatformGateway : IPlatformGateway
{
    public ConnectionStateEx State { get; set; } = ConnectionStateEx.Connected;

    public string? ApplicationToken { get; set; }

    public string? ProtocolVersion { get; set; }

    public int CallCount { get; private set; }

    public event EventHandler<ConnectionStateEx>? StateChanged;

    public event EventHandler<string>? Notice;

    public Task StartAsync(CancellationToken ct)
    {
        Notice?.Invoke(this, "FakePlatformGateway.StartAsync");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<T> CallAsync<T>(Func<PlatformClient, Task<T>> action, CancellationToken ct)
    {
        CallCount++;
        StateChanged?.Invoke(this, State);
        return action(null!);
    }
}

/// <summary>进程内发件箱处理器替身：记录处理消息，可配置失败次数。</summary>
internal sealed class FakeOutboxProcessor : IOutboxMessageProcessor
{
    private readonly int _failuresBeforeSuccess;
    private int _calls;

    public FakeOutboxProcessor(int failuresBeforeSuccess = 0)
    {
        _failuresBeforeSuccess = failuresBeforeSuccess;
    }

    public List<OutboxMessage> Processed { get; } = [];

    public List<OutboxMessage> PermanentlyFailed { get; } = [];

    public bool CanExecute(int kind) => kind != 999;

    public Task ExecuteAsync(OutboxMessage message, IPlatformGateway gateway, CancellationToken ct)
    {
        // 按调用次数计数（失败也计入），确保第 N+1 次调用成功。
        if (_calls++ < _failuresBeforeSuccess)
        {
            throw new InvalidOperationException("模拟平台调用失败");
        }

        Processed.Add(message);
        return Task.CompletedTask;
    }

    public Task OnPermanentFailureAsync(OutboxMessage message, CancellationToken ct)
    {
        PermanentlyFailed.Add(message);
        return Task.CompletedTask;
    }
}
