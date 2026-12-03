using System.Globalization;
using WEN.Audio.Contracts;
using WEN.Audio.SDK;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// Platform 网关（开发单 Stage 6 A / Step5 §2/§5）：
/// 离线优先封装官方 SDK（WEN.Audio.SDK.PlatformClient）。
/// <list type="bullet">
/// <item>StartAsync 失败/超时/管道不存在 → <see cref="ConnectionStateEx.Unavailable"/> + Notice，绝不抛出。</item>
/// <item>断线（IO/管道异常）→ Reconnecting + 指数退避重连（1s→2min 封顶，持续尝试，可取消）。</item>
/// <item>CallAsync 未连接抛 <see cref="PlatformOfflineException"/>；SDK 异常（PlatformCallException）原样透传。</item>
/// <item>StateChanged/Notice 可能在后台线程抛出，调用方负责封送（UI 线程纪律）。</item>
/// </list>
/// </summary>
public sealed class PlatformGateway : IPlatformGateway, IAsyncDisposable
{
    private readonly SdkOptions _options;
    private readonly SettingsRepository _settings;
    private readonly Clock _clock;
    private readonly IAppLog _log;
    private readonly Func<SdkOptions, PlatformClient> _clientFactory;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private ConnectionStateEx _state = ConnectionStateEx.Disconnected;
    private PlatformClient? _client;
    private string? _token;
    private string? _protocolVersion;
    private Task? _reconnectTask;
    private int _reconnectAttempts;
    private CancellationTokenSource _lifetimeCts = new();

    public PlatformGateway(
        SettingsRepository settings,
        Clock? clock = null,
        IAppLog? log = null,
        Func<SdkOptions, PlatformClient>? clientFactory = null,
        SdkOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _clock = clock ?? Clock.System;
        _log = log ?? NullAppLog.Instance;
        _clientFactory = clientFactory ?? (static o => new PlatformClient(o));
        _options = options ?? CreateDefaultOptions();
    }

    /// <summary>V1 应用身份（Step5 §2 + 开发单 A：硬编码一次，离开本方法即视为漂移）。</summary>
    public static SdkOptions CreateDefaultOptions() => new()
    {
        ApplicationId = PlatformConstants.ApplicationId,
        DisplayName = PlatformConstants.DisplayName,
        Version = PlatformConstants.AppVersion,
        Kind = ApplicationKind.SoundLibrary,
        Capabilities = PlatformConstants.Capabilities,
        CapabilityDeclarations = PlatformConstants.CapabilityDeclarations,
        ClientProtocolVersion = PlatformConstants.ClientProtocolVersion,
        ConnectTimeoutMs = 3000,
        AutoStartHost = false,   // V1 不代拉 Host：未运行即降级，本地功能不受影响
    };

    public ConnectionStateEx State => _state;

    public string? ApplicationToken => _token;

    public string? ProtocolVersion => _protocolVersion;

    public event EventHandler<ConnectionStateEx>? StateChanged;

    public event EventHandler<string>? Notice;

    // --------------------------------------------------------------------
    // 生命周期
    // --------------------------------------------------------------------

    public async Task StartAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            switch (_state)
            {
                case ConnectionStateEx.Connected:
                    RaiseNotice("平台已连接。");
                    return;
                case ConnectionStateEx.Connecting:
                case ConnectionStateEx.Reconnecting:
                    return; // 进行中：调用方订阅 StateChanged 即可
            }

            SetState(ConnectionStateEx.Connecting);
            ResetLifetimeToken();
            try
            {
                await ConnectCoreAsync(ct);
                SetState(ConnectionStateEx.Connected);
                _reconnectAttempts = 0;
                RaiseNotice("平台已连接，资产身份与同步功能可用。");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 铁律：失败绝不抛出。置 Unavailable 并让本地功能继续（Step5 §7 降级验证）。
                SetState(ConnectionStateEx.Unavailable);
                RaiseNotice($"Platform 未运行或连接失败（{ex.Message}）：资产身份与同步功能暂不可用，本地功能不受影响。");
                _log.Warn("Platform StartAsync 失败（降级为 Unavailable）。", ex);
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            await CancelLifetimeTokenAsync();
            _reconnectTask = null;
            await DisposeClientAsync();
            _token = null;
            _protocolVersion = null;
            SetState(ConnectionStateEx.Disconnected);
            RaiseNotice("平台连接已断开。");
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// 重建生命周期取消源（StopAsync 之后可再次 StartAsync）。
    /// 旧源仅取消不释放：重连锁可能仍在其 token 上等待，提前 Dispose 有竞态；
    /// 未创建 WaitHandle 的 CTS 不占内核资源，统一在 <see cref="DisposeAsync"/> 释放。
    /// </summary>
    private void ResetLifetimeToken()
    {
        var old = _lifetimeCts;
        _lifetimeCts = new CancellationTokenSource();
        old.Cancel();
    }

    private async Task CancelLifetimeTokenAsync()
    {
        try
        {
            await _lifetimeCts.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // 已释放：视为已取消。
        }
    }

    // --------------------------------------------------------------------
    // 受控调用
    // --------------------------------------------------------------------

    public async Task<T> CallAsync<T>(Func<PlatformClient, Task<T>> action, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(action);
        var client = _client;
        if (_state != ConnectionStateEx.Connected || client is null)
        {
            throw new PlatformOfflineException(
                "Platform 未连接，依赖平台的操作暂不可用（本地功能不受影响）。");
        }

        try
        {
            return await action(client);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // 断线：不吞异常（调用方需要知道本次调用失败），同时转入重连状态机。
            await EnterReconnectingAsync(ex);
            throw;
        }
    }

    /// <summary>IO/管道类异常判定（PlatformCallException 等协议异常透传，不触发重连状态机）。</summary>
    private static bool IsTransportFailure(Exception ex) =>
        ex is IOException or ObjectDisposedException or TimeoutException;

    private async Task EnterReconnectingAsync(Exception cause)
    {
        if (_state is not (ConnectionStateEx.Connected or ConnectionStateEx.Reconnecting))
        {
            return;
        }

        await DisposeClientAsync();
        SetState(ConnectionStateEx.Reconnecting);
        RaiseNotice($"平台连接中断（{cause.Message}）：正在重连，部分功能暂不可用。");
        _reconnectAttempts = 0;
        EnsureReconnectLoop();
    }

    private void EnsureReconnectLoop()
    {
        if (_reconnectTask is { IsCompleted: false })
        {
            return;
        }

        _reconnectTask = Task.Run(() => ReconnectLoopAsync(_lifetimeCts.Token), _lifetimeCts.Token);
    }

    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var delayMs = PlatformConstants.ComputeReconnectDelayMs(_reconnectAttempts);
            _reconnectAttempts++;
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await ConnectCoreAsync(ct);
                SetState(ConnectionStateEx.Connected);
                _reconnectAttempts = 0;
                RaiseNotice("平台重连成功，同步功能恢复。");
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.Warn($"Platform 重连失败（第 {_reconnectAttempts.ToString(CultureInfo.InvariantCulture)} 次）。", ex);
                RaiseNotice($"平台重连失败（第 {_reconnectAttempts.ToString(CultureInfo.InvariantCulture)} 次）：{ex.Message}");
            }
        }
    }

    /// <summary>连接 + 注册 + 令牌持久化。失败抛异常由调用方转换状态。</summary>
    private async Task ConnectCoreAsync(CancellationToken ct)
    {
        var client = _clientFactory(_options);
        await client.ConnectAsync(ct);

        _client = client;
        _token = client.Token;
        _protocolVersion = client.Platform?.ProtocolVersion;
        if (!string.IsNullOrEmpty(_token))
        {
            await _settings.SetAsync(PlatformConstants.TokenSettingsKey, _token!, ct);
        }
    }

    private async Task DisposeClientAsync()
    {
        var client = _client;
        _client = null;
        if (client is null)
        {
            return;
        }

        try
        {
            await client.DisposeAsync();
        }
        catch (Exception ex)
        {
            _log.Warn("PlatformClient 释放异常（忽略）。", ex);
        }
    }

    // --------------------------------------------------------------------
    // 事件（线程安全：均在后台线程触发，UI 调用方自行封送）
    // --------------------------------------------------------------------

    private void SetState(ConnectionStateEx state)
    {
        if (_state == state)
        {
            return;
        }

        _state = state;
        var handler = StateChanged;
        if (handler is not null)
        {
            try
            {
                handler(this, state);
            }
            catch (Exception ex)
            {
                _log.Warn("StateChanged 订阅方异常（隔离，不影响状态机）。", ex);
            }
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

    public async ValueTask DisposeAsync()
    {
        await CancelLifetimeTokenAsync();
        await DisposeClientAsync();
        _lifecycleGate.Dispose();
        _lifetimeCts.Dispose();
    }
}
