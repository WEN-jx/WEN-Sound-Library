using WEN.Audio.SDK;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Integration.Tests.Platform;

/// <summary>PlatformGateway：连接状态机与降级（真实命名管道替身 Host）。</summary>
[Trait("Data", "Synthetic")]
public sealed class PlatformGatewayTests
{
    private static PlatformGateway CreateGateway(string pipeName, SettingsRepository settings) =>
        new(settings, clientFactory: o => new PlatformClient(o), options: new SdkOptions
        {
            ApplicationId = PlatformConstants.ApplicationId,
            DisplayName = PlatformConstants.DisplayName,
            Version = PlatformConstants.AppVersion,
            Kind = WEN.Audio.Contracts.ApplicationKind.SoundLibrary,
            Capabilities = PlatformConstants.Capabilities,
            ClientProtocolVersion = PlatformConstants.ClientProtocolVersion,
            PipeName = pipeName,
            ConnectTimeoutMs = 1500,
            AutoStartHost = false,
        });

    [Fact]
    public async Task StartAsync_WhenPlatformUnreachable_DoesNotThrowAndBecomesUnavailableWithNotice()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var gateway = CreateGateway("WEN.Test.Missing." + Guid.CreateVersion7().ToString("N")[..8], new SettingsRepository(db));

        var notices = new List<string>();
        var states = new List<ConnectionStateEx>();
        gateway.Notice += (_, text) => notices.Add(text);
        gateway.StateChanged += (_, state) => states.Add(state);

        await gateway.StartAsync(CancellationToken.None);

        Assert.Equal(ConnectionStateEx.Unavailable, gateway.State);
        Assert.Contains(notices, n => n.Contains("Platform 未运行"));
        Assert.Contains(ConnectionStateEx.Unavailable, states);
        Assert.Null(gateway.ApplicationToken);
    }

    [Fact]
    public async Task StartAsync_WhenUnavailable_ThenStopAsync_ReachesDisconnected()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var gateway = CreateGateway("WEN.Test.Missing." + Guid.CreateVersion7().ToString("N")[..8], new SettingsRepository(db));

        await gateway.StartAsync(CancellationToken.None);
        Assert.Equal(ConnectionStateEx.Unavailable, gateway.State);

        await gateway.StopAsync(CancellationToken.None);

        Assert.Equal(ConnectionStateEx.Disconnected, gateway.State);
    }

    [Fact]
    public async Task CallAsync_WhenNotConnected_ThrowsPlatformOfflineException()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var gateway = CreateGateway("WEN.Test.Missing." + Guid.CreateVersion7().ToString("N")[..8], new SettingsRepository(db));

        await Assert.ThrowsAsync<PlatformOfflineException>(() =>
            gateway.CallAsync<int>(_ => Task.FromResult(1), CancellationToken.None));
    }

    [Fact]
    public async Task StartAsync_WhenHostResponds_ConnectsSavesTokenAndReportsProtocolVersion()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await using var host = FakePlatformHost.Start();
        var settings = new SettingsRepository(db);
        var gateway = CreateGateway(GetPipeName(host), settings);

        try
        {
            await gateway.StartAsync(CancellationToken.None);

            Assert.Equal(ConnectionStateEx.Connected, gateway.State);
            Assert.Equal("test-token-1", gateway.ApplicationToken);
            Assert.Equal("1.0", gateway.ProtocolVersion);
            Assert.Contains("RegisterApplication", host.Calls);
            Assert.Contains("CheckCompatibility", host.Calls);

            // 令牌持久化（重连恢复用）。
            var saved = await settings.GetAsync(PlatformConstants.TokenSettingsKey, CancellationToken.None);
            Assert.Equal("test-token-1", saved);
        }
        finally
        {
            await gateway.StopAsync(CancellationToken.None);
            Assert.Equal(ConnectionStateEx.Disconnected, gateway.State);
        }
    }

    [Fact]
    public async Task StartAsync_WhenHostDies_AfterFailedCall_EntersReconnectingWithBackoff()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await using var host = FakePlatformHost.Start();
        var gateway = CreateGateway(GetPipeName(host), new SettingsRepository(db));

        try
        {
            await gateway.StartAsync(CancellationToken.None);
            Assert.Equal(ConnectionStateEx.Connected, gateway.State);

            await host.KillAsync();

            var states = new List<ConnectionStateEx>();
            var notices = new List<string>();
            gateway.StateChanged += (_, state) => states.Add(state);
            gateway.Notice += (_, text) => notices.Add(text);

            // 断线后的首次调用失败 → 转入重连状态机（指数退避 1s→2min，持续尝试）。
            await Assert.ThrowsAsync<IOException>(() =>
                gateway.CallAsync(client => client.GetPlatformInfoAsync(CancellationToken.None), CancellationToken.None));

            Assert.Equal(ConnectionStateEx.Reconnecting, gateway.State);
            Assert.Contains(notices, n => n.Contains("正在重连"));
            Assert.Equal(1_000, PlatformConstants.ComputeReconnectDelayMs(0));
            Assert.Equal(120_000, PlatformConstants.ComputeReconnectDelayMs(8));
        }
        finally
        {
            await gateway.StopAsync(CancellationToken.None);
        }
    }

    private static string GetPipeName(FakePlatformHost host) => host.PipeName;
}
