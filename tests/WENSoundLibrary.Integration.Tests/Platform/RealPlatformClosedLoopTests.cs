using System.Diagnostics;
using System.Text;
using WEN.Audio.Contracts;
using WEN.Audio.SDK;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Integration.Tests.Platform;

/// <summary>
/// 真实 Platform Host 联调（不是替身）。
///
/// 与 <see cref="FakePlatformHost"/> 的区别：这里跑的是 Platform 仓库编译出来的
/// <c>WEN.Audio.Platform</c> 宿主，走真实的注册表、鉴权表、事件派发器与 SQLite 存储。
/// 替身不校验令牌/会话，因此"在主管道注册、拿主管道令牌去事件管道订阅"这类缺陷
/// 它永远看不见；只有真宿主能判定。
///
/// 运行方式：设置环境变量 <c>WEN_PLATFORM_HOST</c> 指向宿主可执行文件（如
/// <c>...\platform\src\WEN.Audio.Platform\bin\Release\net10.0-windows\WEN.Audio.Platform.exe</c>）。
/// 未设置时整组跳过并显示原因——不静默通过。
/// </summary>
public sealed class RealPlatformFactAttribute : FactAttribute
{
    public RealPlatformFactAttribute()
    {
        if (RealPlatformHost.Locate() is null)
        {
            Skip = "未找到真实 Platform Host：请设置环境变量 WEN_PLATFORM_HOST 指向宿主可执行文件。";
        }
    }
}

/// <summary>真实宿主进程生命周期（每个测试一个独立数据目录，互不干扰）。</summary>
internal sealed class RealPlatformHost : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private readonly object _outputGate = new();

    private RealPlatformHost(Process process)
    {
        _process = process;
    }

    public static string? Locate()
    {
        var path = Environment.GetEnvironmentVariable("WEN_PLATFORM_HOST");
        return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;
    }

    public static async Task<RealPlatformHost> StartAsync(string dataDirectory, CancellationToken ct)
    {
        var executable = Locate() ?? throw new InvalidOperationException("未配置真实 Platform Host。");
        Directory.CreateDirectory(dataDirectory);

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("--data-dir=" + dataDirectory);
        startInfo.ArgumentList.Add("--idle-minutes=60");
        startInfo.ArgumentList.Add("--verbose");

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 Platform Host。");

        var host = new RealPlatformHost(process);
        process.OutputDataReceived += (_, e) => host.Append(e.Data);
        process.ErrorDataReceived += (_, e) => host.Append(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        // 就绪判据只有一个：能连上并注册成功。固定等待时长在慢机器上会假失败。
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(40);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited)
            {
                throw new InvalidOperationException(
                    $"Platform Host 提前退出（code={process.ExitCode}）。{host.Log()}");
            }

            try
            {
                await using var probe = new PlatformClient(new SdkOptions
                {
                    ApplicationId = "wen.probe." + Guid.CreateVersion7().ToString("N")[..8],
                    DisplayName = "Probe",
                    Version = "0.0.0",
                    Kind = ApplicationKind.ThirdParty,
                    Capabilities = [Capability.Search],
                    ConnectTimeoutMs = 1000,
                });
                await probe.ConnectAsync(ct);
                return host;
            }
            catch (Exception)
            {
                await Task.Delay(200, ct);
            }
        }

        await host.DisposeAsync();
        throw new TimeoutException("Platform Host 未在 40 秒内就绪。");
    }

    private void Append(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_outputGate)
        {
            _output.AppendLine(line);
        }
    }

    public string Log()
    {
        lock (_outputGate)
        {
            return _output.ToString();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        catch (Exception)
        {
            // 进程已退出 / 已回收：清理失败不影响测试结论。
        }
        finally
        {
            _process.Dispose();
        }
    }
}

/// <summary>
/// Library × Platform 最小真实闭环：
/// 本地一条素材 → 注册到真宿主 → 身份落在本地 → 另一个应用改写它的位置 →
/// Library 收到事件、更新本地路径，而资产身份自始至终没变。
/// </summary>
[Trait("Data", "Synthetic")]
[Trait("Host", "Real")]
public sealed class RealPlatformClosedLoopTests
{
    private const string CleanerApplicationId = "wen.sound-cleaner";

    [RealPlatformFact]
    public async Task ClosedLoop_RenameInSameFolder_KeepsAssetIdAndFollowsPath()
        => await RunClosedLoopAsync(
            originalName: "rain-001.wav",
            newName: "HeavyRain.wav",
            subFolder: null);

    [RealPlatformFact]
    public async Task ClosedLoop_MoveToAnotherFolder_KeepsAssetIdAndFollowsPath()
        => await RunClosedLoopAsync(
            originalName: "rain-002.wav",
            newName: "rain-002.wav",
            subFolder: "Weather");

    private static async Task RunClosedLoopAsync(string originalName, string newName, string? subFolder)
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();

        // 独立的只读侧连接：WAL 下读不挡写。
        // 为什么不用同一个连接轮询：事件处理器在 SDK 的后台线程上写库，主线程如果
        // 同时用那条共享连接读，会撞上「同一连接上一个未读完的 Reader」。
        // 主连接只有一个，这个隐患属于数据层的既有限制（另见交付说明），
        // 不该让它伪装成"事件没送到"。
        await using var reader = await SqliteDatabase.OpenAsync(test.DatabasePath);
        var readFiles = new AudioFileRepository(reader);

        // ---------- 0. 一份真实存在的素材文件（事件里的路径要经得起核对） ----------
        var libraryRoot = Path.Combine(test.Root, "lib");
        Directory.CreateDirectory(libraryRoot);
        var originalPath = Path.Combine(libraryRoot, originalName);
        await File.WriteAllBytesAsync(originalPath, new byte[2048]);

        var targetDirectory = subFolder is null ? libraryRoot : Path.Combine(libraryRoot, subFolder);
        Directory.CreateDirectory(targetDirectory);
        var movedPath = Path.Combine(targetDirectory, newName);

        var libraries = new LibraryRepository(db);
        var library = TestData.NewLibrary() with { RootPath = libraryRoot };
        await libraries.InsertAsync(library, CancellationToken.None);

        var files = new AudioFileRepository(db);
        var file = TestData.NewAudioFile(library.Id, originalName) with { Path = originalPath };
        await files.InsertBatchAsync([file], CancellationToken.None);

        // ---------- 1. 真宿主起来 ----------
        await using var host = await RealPlatformHost.StartAsync(
            Path.Combine(test.Root, "platform"), CancellationToken.None);

        // ---------- 2. Library 连接 + 订阅事件（真实连接、真实令牌） ----------
        var settings = new SettingsRepository(db);
        var local = new PlatformLocalStore(db);
        var platforms = new PlatformRepository(db);
        await using var gateway = new PlatformGateway(settings);
        await gateway.StartAsync(CancellationToken.None);
        Assert.True(
            gateway.State == ConnectionStateEx.Connected,
            $"应连上真实宿主，实际 {gateway.State}。{host.Log()}");

        var events = new EventProcessor(
            platforms, local, settings,
            new OrganizeTaskClient(gateway, platforms, local, files, db),
            files, gateway);
        var notices = new List<string>();
        events.Notice += (_, message) => notices.Add(message);
        await events.SubscribeAsync(CancellationToken.None);

        // 独立观察者：用另一个应用身份订阅同一条事件流，把原始信封记下来。
        // 它与 EventProcessor 各自一份游标，互不干扰；失败时用来区分
        // 「事件没送到」和「送到了没处理」——这两件事的修法完全不同。
        var observed = new List<EventEnvelope>();
        await using var observer = new PlatformClient(new SdkOptions
        {
            ApplicationId = "wen.sound-observer",
            DisplayName = "Observer",
            Version = "1.0.0",
            Kind = ApplicationKind.ThirdParty,
            Capabilities = [Capability.Search],
            ConnectTimeoutMs = 3000,
        });
        await observer.ConnectAsync(CancellationToken.None);
        await observer.SubscribeEventsAsync(
            envelope =>
            {
                lock (observed)
                {
                    observed.Add(envelope);
                }

                return Task.CompletedTask;
            },
            CancellationToken.None);

        // ---------- 3. 注册：本地发件箱 → 真宿主 CreateAsset ----------
        var sync = new PlatformSyncService(
            platforms, local, settings, new MetadataRepository(db), libraries, files);
        Assert.Equal(1, await sync.EnqueueRegistrationsAsync(ct: CancellationToken.None));

        var worker = new OutboxWorker(gateway, platforms, new PlatformOutboxProcessor(files));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        var registered = await files.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.NotNull(registered);
        Assert.False(string.IsNullOrEmpty(registered!.PlatformAssetId), "注册后必须落 platform_asset_id。");
        Assert.True(AssetId.TryParse(registered.PlatformAssetId, out var assetId), "platform_asset_id 必须是合法资产 ID。");
        Assert.True(
            registered.PlatformSyncState == PlatformSyncState.Registered,
            $"注册后状态应为 Registered，实际 {registered.PlatformSyncState}。");

        // ---------- 4. 平台侧核对：资产真的在，位置就是本地那条路径 ----------
        await using var cleaner = await NewClientAsync(CleanerApplicationId, [Capability.AssetManagement]);

        var asset = await cleaner.GetAssetAsync(assetId, CancellationToken.None);
        Assert.Contains(
            asset.Locations,
            location => string.Equals(location.Path, originalPath, StringComparison.OrdinalIgnoreCase));

        var before = await cleaner.ListAssetFilesAsync(assetId, includeHistory: true, CancellationToken.None);
        var active = Assert.Single(before, record => record.State == AssetFileState.Active);
        var fileId = active.FileId;
        var locationId = active.LocationId;

        // ---------- 5. 另一个应用（Cleaner 身份）改写位置 ----------
        var after = await cleaner.MoveAssetFileAsync(
            fileId, movedPath, isRename: null, operationId: null, ct: CancellationToken.None);

        Assert.Equal(fileId, after.FileId);              // 文件身份不变
        Assert.NotEqual(locationId, after.LocationId);   // 位置身份换新
        Assert.Equal(movedPath, after.Path);

        // ---------- 6. Library 收到事件并跟随路径 ----------
        await WaitUntilAsync(
            async () =>
            {
                var current = await readFiles.GetByIdAsync(file.Id, CancellationToken.None);
                return current is not null
                    && string.Equals(current.Path, movedPath, StringComparison.OrdinalIgnoreCase);
            },
            TimeSpan.FromSeconds(20),
            () =>
            {
                string seen;
                lock (observed)
                {
                    seen = string.Join(", ", observed.Select(e => $"{e.EventType}#{e.Sequence}"));
                }

                return $"本地路径应跟随到 {movedPath}。观察者收到：[{seen}]；"
                    + $"提示：{string.Join(" | ", notices)}；宿主：{host.Log()}";
            });

        var final = await files.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.NotNull(final);
        Assert.Equal(movedPath, final!.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(newName, final.FileName);
        Assert.Equal(registered.PlatformAssetId, final.PlatformAssetId);   // 身份始终不变

        // 事件确实被消费完（游标前进 = 至少一条事件走完 R1-R7）。
        var cursor = await platforms.GetCursorAsync(PlatformConstants.EventConsumerId, CancellationToken.None);
        Assert.True(cursor > 0, $"事件游标应已推进，实际 {cursor}。");

        // R4 不得因路径核对失败而跳过：跳过会让上面的路径断言以"超时"的形式出现，这里提前说清楚。
        Assert.DoesNotContain(notices, message => message.Contains("路径不匹配", StringComparison.Ordinal));
    }

    /// <summary>以指定应用身份连接真宿主（用于扮演 Cleaner 制造变化）。</summary>
    private static async Task<PlatformClient> NewClientAsync(
        string applicationId,
        IReadOnlyList<Capability> capabilities)
    {
        var client = new PlatformClient(new SdkOptions
        {
            ApplicationId = applicationId,
            DisplayName = applicationId,
            Version = "1.0.0",
            Kind = ApplicationKind.SoundCleaner,
            Capabilities = capabilities,
            ConnectTimeoutMs = 3000,
        });
        await client.ConnectAsync(CancellationToken.None);
        return client;
    }

    private static async Task WaitUntilAsync(
        Func<Task<bool>> condition,
        TimeSpan timeout,
        Func<string>? describeFailure = null)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException(describeFailure?.Invoke() ?? "条件未在超时内满足。");
    }
}
