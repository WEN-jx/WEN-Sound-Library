namespace WENSoundLibrary.Core.Platform;

/// <summary>对外暴露的平台连接状态（UI 状态规范：Step5 §5，禁止静默失败）。</summary>
public enum ConnectionStateEx
{
    Disconnected = 0,
    Connecting = 1,
    Connected = 2,
    Reconnecting = 3,
    Unavailable = 4,
}

/// <summary>
/// Platform 网关：封装官方 SDK（WEN.Audio.SDK.PlatformClient）。
/// 铁律：StartAsync 失败绝不抛异常——置 Unavailable 并让本地功能继续（Step5 §7 降级验证）。
/// </summary>
public interface IPlatformGateway
{
    ConnectionStateEx State { get; }
    string? ApplicationToken { get; }
    string? ProtocolVersion { get; }
    event EventHandler<ConnectionStateEx>? StateChanged;
    event EventHandler<string>? Notice;   // 人类可读状态变更说明（UI 状态区展示）

    Task StartAsync(CancellationToken ct);
    Task StopAsync(CancellationToken ct);

    /// <summary>受控调用：未连接时抛出 PlatformOfflineException；调用方决定入队或报错。</summary>
    Task<T> CallAsync<T>(Func<WEN.Audio.SDK.PlatformClient, Task<T>> action, CancellationToken ct);
}

/// <summary>平台离线（本地功能不受影响；依赖平台的操作需让用户看到原因）。</summary>
public sealed class PlatformOfflineException : Exception
{
    public PlatformOfflineException(string message) : base(message) { }
}
