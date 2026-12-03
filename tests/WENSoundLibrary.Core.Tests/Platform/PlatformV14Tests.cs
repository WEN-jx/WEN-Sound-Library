using System.Text.Json;
using System.Text.Json.Nodes;
using WEN.Audio.Contracts;
using WEN.Audio.SDK;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>
/// Platform 1.4 接入的回归测试（闭环 3）。
///
/// 覆盖四件事：内置 SDK 是否真的升到了 1.4、断线重连后是否还会继续收事件、
/// 版本事件能否把哈希回填到本地、以及不认识的事件类型会不会把整条同步卡死。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class PlatformV14Tests
{
    // ---------------- 1. 内置 SDK 版本与能力说明书 ----------------

    [Fact]
    public void Vendored_Sdk_Is_Protocol_1_4()
    {
        // 这条看似平凡，却是最容易被忽略的：vendor 目录是拷贝进来的源码，
        // 升级平台后不同步它，编译照样通过，运行时却永远拿不到 1.3/1.4 的方法。
        Assert.Equal("1.4", ProtocolVersions.Current);
        Assert.Equal("1.4", ProtocolVersions.Contract);
    }

    [Fact]
    public void CapabilityCatalog_Document_Is_Readable_From_14_Contract()
    {
        // 1.3 起 PlatformClient 才有 GetToolCatalogAsync；能编译即证明 vendor 里确有该方法。
        var method = typeof(PlatformClient).GetMethod("GetToolCatalogAsync");
        Assert.NotNull(method);

        // 再用真实的线格式解析一份说明书，确认 ToolModel 被带进了 vendor。
        const string json = """
        {
          "schemaVersion": "1.0",
          "generatedAt": "2026-12-03T00:00:00+00:00",
          "hostVersion": "1.4.0",
          "protocolVersion": "1.4",
          "machineName": "TEST",
          "toolCount": 1,
          "tools": [
            {
              "toolId": "vst3-test",
              "name": "Test Plugin",
              "kind": "Vst3Plugin",
              "level": "Identified",
              "risk": "ReadOnly",
              "state": "Active",
              "capabilities": [
                { "capabilityId": "host-load", "name": "宿主加载", "category": "operation",
                  "invocation": "PluginHost", "level": "Discovered", "risk": "Normal",
                  "supports": [], "doesNotSupport": [], "externalDependencies": [], "stability": "Unknown" }
              ]
            }
          ],
          "statistics": { "kind:Vst3Plugin": 1 },
          "caveats": []
        }
        """;

        var document = JsonSerializer.Deserialize<ToolCatalogDocument>(json, JsonDefaults.Wire);

        Assert.NotNull(document);
        Assert.Equal(1, document!.ToolCount);
        Assert.Equal(ToolKind.Vst3Plugin, document.Tools[0].Kind);
        Assert.Equal("host-load", document.Tools[0].Capabilities[0].CapabilityId);
    }

    // ---------------- 2. 断线重连后恢复订阅 ----------------

    [Fact]
    public async Task Subscribe_Resubscribes_WhenGatewayReconnects()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();

        var gateway = new RecordingGateway();
        var processor = CreateProcessor(db, gateway);

        await processor.SubscribeAsync(CancellationToken.None);
        Assert.Equal(1, gateway.SubscribeCalls);

        // 模拟：连接断开后再回到 Connected（网关在这中间重建了 PlatformClient）
        gateway.Raise(ConnectionStateEx.Reconnecting);
        gateway.Raise(ConnectionStateEx.Connected);

        Assert.True(await WaitUntilAsync(() => gateway.SubscribeCalls >= 2, TimeSpan.FromSeconds(3)),
            "重连回 Connected 后没有重新订阅——事件流会永久失聪（S1-1）。");
    }

    [Fact]
    public async Task Subscribe_DoesNotResubscribe_OnInitialConnect()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();

        var gateway = new RecordingGateway();
        var processor = CreateProcessor(db, gateway);

        // 首次订阅之前，网关自己会先报一次 Connected；那一次不该触发第二次订阅。
        gateway.Raise(ConnectionStateEx.Connected);

        await processor.SubscribeAsync(CancellationToken.None);
        await Task.Delay(120);

        Assert.Equal(1, gateway.SubscribeCalls);
    }

    // ---------------- 3. 版本事件回填哈希 ----------------

    [Fact]
    public async Task AssetVersionCreated_WithComputedHash_BackfillsLocalFile()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\v14-hash.wav", AssetId.New().Value);
        var processor = CreateProcessor(db);

        var hash = new string('c', 64);
        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetVersionCreated, 1, "v14-hash-key", new AssetVersionCreatedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                Version = new AssetVersion
                {
                    VersionId = Guid.CreateVersion7().ToString("D"),
                    AssetId = AssetId.Parse(file.PlatformAssetId!),
                    VersionNumber = 2,
                    ContentSnapshot = new ContentIdentity
                    {
                        Hash = hash,
                        Status = WEN.Audio.Contracts.HashStatus.Computed,
                    },
                },
            }),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, outcome);

        var reloaded = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(hash, reloaded!.ContentHash);
        Assert.Equal(WENSoundLibrary.Core.Models.HashStatus.Computed, reloaded.HashStatus);
    }

    [Fact]
    public async Task AssetVersionCreated_WithPendingHash_DoesNotTouchLocalHash()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\v14-nohash.wav", AssetId.New().Value);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetVersionCreated, 1, "v14-nohash-key", new AssetVersionCreatedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                Version = new AssetVersion
                {
                    VersionId = Guid.CreateVersion7().ToString("D"),
                    AssetId = AssetId.Parse(file.PlatformAssetId!),
                    ContentSnapshot = new ContentIdentity { Status = WEN.Audio.Contracts.HashStatus.Pending },
                },
            }),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.HashNotComputed, outcome);
        var reloaded = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Null(reloaded!.ContentHash);
    }

    // ---------------- 4. 不认识的事件不能把同步卡死 ----------------

    [Fact]
    public async Task UnknownEventType_IsReported_AndDoesNotStallTheStream()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\v14-unknown.wav", AssetId.New().Value);
        var platform = new PlatformRepository(db);
        var processor = CreateProcessor(db);

        var notices = new List<string>();
        processor.Notice += (_, text) => notices.Add(text);

        // 1) 一个本版本不认识的类型
        var unknown = await processor.ProcessAsync(
            Envelope(EventType.FolderChanged, 1, "v14-unknown-key", new JsonObject { ["folder"] = "x" }),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.UnsupportedEventType, unknown);
        Assert.Equal(1, processor.UnsupportedEventCount);
        Assert.Equal(nameof(EventType.FolderChanged), processor.LastUnsupportedEventType);
        Assert.Contains(notices, n => n.Contains("FolderChanged"));

        // 2) 关键：游标必须已经推进。否则下一事件会被当成"缺口"塞进缓冲，
        //    从此整条事件流停摆——那比漏掉一条事件严重得多。
        Assert.Equal(1, await platform.GetCursorAsync(PlatformConstants.EventConsumerId, CancellationToken.None));

        // 3) 后续正常事件仍能被处理（证明没有卡死）
        var hash = new string('d', 64);
        var next = await processor.ProcessAsync(
            Envelope(EventType.AssetHashUpdated, 2, "v14-after-key", new AssetHashUpdatedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                ContentId = "sha256:" + hash,
                Status = WEN.Audio.Contracts.HashStatus.Computed,
            }),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, next);
        Assert.Equal(2, await platform.GetCursorAsync(PlatformConstants.EventConsumerId, CancellationToken.None));
        Assert.Equal(0, processor.PendingGapCount);
    }

    [Fact]
    public async Task KnownButIgnored_EventTypes_StillAdvanceWithoutNoise()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var processor = CreateProcessor(db);

        // 刻意不消费的类型（元数据变更、操作事件等）走显式分支，
        // 既不该被算成"不认识"，也不该留下噪音计数。
        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetMetadataChanged, 1, "v14-ignored-key", new JsonObject { ["k"] = "v" }),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.NoActionRequired, outcome);
        Assert.Equal(0, processor.UnsupportedEventCount);
    }

    // ---------------- 脚手架 ----------------

    /// <summary>
    /// 只记录"订阅被调用了几次"的网关。不真的走 SDK——重订阅是重连路径上的逻辑，
    /// 用真 client 反而只能测到 SDK。
    /// </summary>
    private sealed class RecordingGateway : IPlatformGateway
    {
        private int _subscribeCalls;

        public ConnectionStateEx State { get; set; } = ConnectionStateEx.Connected;

        public string? ApplicationToken => "fake-token";

        public string? ProtocolVersion => ProtocolVersions.Current;

        public int SubscribeCalls => Volatile.Read(ref _subscribeCalls);

        public event EventHandler<ConnectionStateEx>? StateChanged;

        public event EventHandler<string>? Notice;

        public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

        public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

        public Task<T> CallAsync<T>(Func<PlatformClient, Task<T>> action, CancellationToken ct)
        {
            Interlocked.Increment(ref _subscribeCalls);
            return Task.FromResult(default(T)!);
        }

        public void Raise(ConnectionStateEx state)
        {
            State = state;
            StateChanged?.Invoke(this, state);
        }

        public void EmitNotice(string text) => Notice?.Invoke(this, text);
    }

    private static EventProcessor CreateProcessor(SqliteDatabase db, IPlatformGateway? gateway = null)
    {
        var effective = gateway ?? new RecordingGateway();
        var taskClient = new OrganizeTaskClient(
            effective, new PlatformRepository(db), new PlatformLocalStore(db), new AudioFileRepository(db), db);
        return new EventProcessor(
            new PlatformRepository(db),
            new PlatformLocalStore(db),
            new SettingsRepository(db),
            taskClient,
            new AudioFileRepository(db),
            effective);
    }

    private static async Task<(SqliteDatabase Db, WENSoundLibrary.Core.Models.AudioFile File)> SeedFileAsync(
        SqliteDatabase db, string path, string assetId)
    {
        var files = new AudioFileRepository(db);
        var libraries = new LibraryRepository(db);
        var library = await libraries.GetByRootPathAsync("D:\\SynthLibs\\Main", CancellationToken.None)
            ?? TestData.NewLibrary();
        if (await libraries.GetByRootPathAsync("D:\\SynthLibs\\Main", CancellationToken.None) is null)
        {
            await libraries.InsertAsync(library, CancellationToken.None);
        }

        var file = TestData.NewAudioFile(library.Id, System.IO.Path.GetFileName(path));
        var withPath = file with { Path = path };
        await files.InsertBatchAsync([withPath], CancellationToken.None);
        await files.UpdatePlatformAsync(withPath.Id, assetId, PlatformSyncState.Registered, 1, CancellationToken.None);

        return (db, withPath with { PlatformAssetId = assetId, PlatformSyncState = PlatformSyncState.Registered });
    }

    private static EventEnvelope Envelope(
        EventType type, long sequence, string idempotencyKey, object payload, string? assetId = null)
    {
        var payloadJson = JsonSerializer.SerializeToNode(payload, JsonDefaults.Wire)!.AsObject();
        return new EventEnvelope
        {
            EventId = Guid.CreateVersion7().ToString("D"),
            EventType = type,
            SourceApplicationId = "wen.sound-cleaner",
            AssetId = assetId is null ? null : AssetId.Parse(assetId),
            Sequence = sequence,
            Payload = payloadJson,
            IdempotencyKey = idempotencyKey,
        };
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(25);
        }

        return condition();
    }
}
