using System.Text.Json;
using System.Text.Json.Nodes;
using WEN.Audio.Contracts;
using WEN.Audio.SDK;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Integration.Tests.Platform;

/// <summary>
/// Platform 端到端（管道替身 Host）：注册反查/创建、用户元数据投影、
/// OrganizeLibrary 任务提交与 TaskCompleted 部分成功结果应用（合成数据）。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class PlatformEndToEndTests
{
    private static SdkOptions Options(string pipeName) => new()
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
    };

    private static PlatformGateway CreateGateway(string pipeName, SettingsRepository settings) =>
        new(settings, clientFactory: o => new PlatformClient(o), options: Options(pipeName));

    private static async Task<(SqliteDatabase Db, SoundLibrary Library, AudioFile File)> SeedFileAsync(
        SqliteDatabase db, string fileName, bool withHash = false)
    {
        var libraries = new LibraryRepository(db);
        var library = TestData.NewLibrary();
        await libraries.InsertAsync(library, CancellationToken.None);
        var file = TestData.NewAudioFile(library.Id, fileName);
        if (withHash)
        {
            file = file with { ContentHash = new string('d', 64), HashStatus = WENSoundLibrary.Core.Models.HashStatus.Computed };
        }

        await new AudioFileRepository(db).InsertBatchAsync([file], CancellationToken.None);
        return (db, library, file);
    }

    private static JsonObject AssetJson(string assetId, string path) => new()
    {
        ["assetId"] = assetId,
        ["state"] = "Available",
        ["locations"] = new JsonArray(new JsonObject
        {
            ["path"] = path,
            ["isPrimary"] = true,
            ["state"] = "Active",
        }),
        ["createdAt"] = "2026-10-13T00:00:00.000Z",
        ["updatedAt"] = "2026-10-13T00:00:00.000Z",
    };

    [Fact]
    public async Task RegisterFlow_WhenSearchFindsAdoptedAsset_SkipsCreateAndPersistsAssetId()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, library, file) = await SeedFileAsync(db, "adopt-001.wav");
        var assetId = Guid.CreateVersion7().ToString("D");

        await using var host = FakePlatformHost.Start((method, _) => method switch
        {
            "SearchAssets" => new JsonObject
            {
                ["items"] = new JsonArray(AssetJson(assetId, file.Path)),
                ["totalCount"] = 1,
                ["page"] = 1,
                ["pageSize"] = 50,
            },
            _ => null,
        });
        await using var gateway = CreateGateway(host.PipeName, new SettingsRepository(db));
        await gateway.StartAsync(CancellationToken.None);

        var service = new PlatformSyncService(
            new PlatformRepository(db), new PlatformLocalStore(db), new SettingsRepository(db),
            new MetadataRepository(db), new LibraryRepository(db), new AudioFileRepository(db));
        Assert.Equal(1, await service.EnqueueRegistrationsAsync(ct: CancellationToken.None));

        var worker = new OutboxWorker(gateway, new PlatformRepository(db), new PlatformOutboxProcessor(new AudioFileRepository(db)));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        await host.WaitForCallAsync("SearchAssets");
        Assert.DoesNotContain("CreateAsset", host.Calls);
        var updated = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(assetId, updated!.PlatformAssetId);
        Assert.Equal(PlatformSyncState.Registered, updated.PlatformSyncState);
    }

    [Fact]
    public async Task RegisterFlow_WhenSearchMisses_CreatesAssetWithDraft()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, _, file) = await SeedFileAsync(db, "create-001.wav", withHash: true);
        await new MetadataRepository(db).SetDisplayNameAsync(file.Id, "合成展示名", MetaSource.User, 1_700_001_000_000, CancellationToken.None);
        var newAssetId = Guid.CreateVersion7().ToString("D");

        await using var host = FakePlatformHost.Start((method, _) => method switch
        {
            "SearchAssets" => new JsonObject
            {
                ["items"] = new JsonArray(),
                ["totalCount"] = 0,
                ["page"] = 1,
                ["pageSize"] = 50,
            },
            "CreateAsset" => AssetJson(newAssetId, file.Path),
            _ => null,
        });
        await using var gateway = CreateGateway(host.PipeName, new SettingsRepository(db));
        await gateway.StartAsync(CancellationToken.None);

        var service = new PlatformSyncService(
            new PlatformRepository(db), new PlatformLocalStore(db), new SettingsRepository(db),
            new MetadataRepository(db), new LibraryRepository(db), new AudioFileRepository(db));
        Assert.Equal(1, await service.EnqueueRegistrationsAsync(ct: CancellationToken.None));
        var worker = new OutboxWorker(gateway, new PlatformRepository(db), new PlatformOutboxProcessor(new AudioFileRepository(db)));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        await host.WaitForCallAsync("CreateAsset");
        var draft = host.LastParams("CreateAsset")!;
        Assert.Equal(file.Path, draft["locations"]![0]!["path"]!.GetValue<string>());
        Assert.Equal(new string('d', 64), draft["contentHash"]!.GetValue<string>());
        Assert.Equal("合成展示名", draft["user"]!["displayName"]!.GetValue<string>());
        Assert.Equal(PlatformConstants.ApplicationId, draft["libraries"]![0]!["sourceApplicationId"]!.GetValue<string>());

        var updated = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(newAssetId, updated!.PlatformAssetId);
        Assert.Equal(PlatformSyncState.Registered, updated.PlatformSyncState);
    }

    [Fact]
    public async Task UpdateMetadataFlow_WhenUserMetaChanged_ProjectsThroughPlatform()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, _, file) = await SeedFileAsync(db, "meta-001.wav");
        var assetId = Guid.CreateVersion7().ToString("D");
        var files = new AudioFileRepository(db);
        await files.UpdatePlatformAsync(file.Id, assetId, PlatformSyncState.Registered, 1, CancellationToken.None);
        await new MetadataRepository(db).SetDisplayNameAsync(file.Id, "投影展示名", MetaSource.User, 1_700_001_100_000, CancellationToken.None);

        await using var host = FakePlatformHost.Start((method, _) => method == "UpdateMetadata"
            ? AssetJson(assetId, file.Path)
            : null);
        await using var gateway = CreateGateway(host.PipeName, new SettingsRepository(db));
        await gateway.StartAsync(CancellationToken.None);

        var service = new PlatformSyncService(
            new PlatformRepository(db), new PlatformLocalStore(db), new SettingsRepository(db),
            new MetadataRepository(db), new LibraryRepository(db), files);
        Assert.Equal(1, await service.ProjectUserMetadataAsync(ct: CancellationToken.None));
        var worker = new OutboxWorker(gateway, new PlatformRepository(db), new PlatformOutboxProcessor(files));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        await host.WaitForCallAsync("UpdateMetadata");
        var updateParams = host.LastParams("UpdateMetadata")!;
        Assert.Equal(assetId, updateParams["assetId"]!.GetValue<string>());
        Assert.Equal("投影展示名", updateParams["user"]!["displayName"]!.GetValue<string>());
        Assert.Equal($"lib-user-{assetId}-1700001100000", updateParams["idempotencyKey"]!.GetValue<string>());

        var updated = await files.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(PlatformSyncState.Projected, updated!.PlatformSyncState);
    }

    [Fact]
    public async Task OrganizeTaskFlow_WhenTaskCompletedWithPartialResult_AppliesChangesAndSetsPartialSuccess()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, _, file) = await SeedFileAsync(db, "organize-001.wav");
        var assetId = Guid.CreateVersion7().ToString("D");
        var files = new AudioFileRepository(db);
        await files.UpdatePlatformAsync(file.Id, assetId, PlatformSyncState.Registered, 1, CancellationToken.None);
        var taskId = Guid.CreateVersion7().ToString("D");
        var settings = new SettingsRepository(db);

        await using var host = FakePlatformHost.Start((method, _) => method switch
        {
            "CreateTask" => new JsonObject
            {
                ["taskId"] = taskId,
                ["type"] = "OrganizeLibrary",
                ["sourceApplicationId"] = PlatformConstants.ApplicationId,
                ["targetApplicationId"] = PlatformConstants.CleanerApplicationId,
                ["status"] = "Created",
                ["inputAssets"] = new JsonArray(JsonValue.Create(assetId)),
                ["createdAt"] = "2026-10-13T00:00:00.000Z",
                ["updatedAt"] = "2026-10-13T00:00:00.000Z",
            },
            _ => null,
        });
        await using var gateway = CreateGateway(host.PipeName, settings);
        await gateway.StartAsync(CancellationToken.None);

        var taskClient = new OrganizeTaskClient(
            gateway, new PlatformRepository(db), new PlatformLocalStore(db), files, db);
        var eventProcessor = new EventProcessor(
            new PlatformRepository(db), new PlatformLocalStore(db), settings, taskClient, files, gateway);

        // 1. 发起整理任务（经 Platform，目标 wen.sound-cleaner）。
        var createResult = await taskClient.CreateOrganizeTaskAsync(
            "lib-1", [file.Id], new JsonObject { ["rule"] = "byCategory" }, "corr-e2e", "lib-organize-e2e",
            CancellationToken.None);
        Assert.True(createResult.IsSuccess, createResult.Error?.ToString());
        await host.WaitForCallAsync("CreateTask");
        var createParams = host.LastParams("CreateTask")!;
        Assert.Equal("OrganizeLibrary", createParams["type"]!.GetValue<string>());
        Assert.Equal("wen.sound-cleaner", createParams["targetApplicationId"]!.GetValue<string>());
        var projection = await new PlatformRepository(db).GetTaskAsync(taskId, CancellationToken.None);
        Assert.Equal(TaskProjectionStatus.Submitted, projection!.Status);

        // 2. 订阅事件流并推送 TaskCompleted（部分成功结果）。
        await eventProcessor.SubscribeAsync(CancellationToken.None);
        await host.WaitForCallAsync("SubscribeEvents");

        var envelope = new EventEnvelope
        {
            EventId = Guid.CreateVersion7().ToString("D"),
            EventType = EventType.TaskCompleted,
            SchemaVersion = "1.0",
            SourceApplicationId = PlatformConstants.CleanerApplicationId,
            TaskId = taskId,
            Sequence = 1,
            Payload = new JsonObject
            {
                ["taskId"] = taskId,
                ["result"] = new JsonObject
                {
                    ["successCount"] = 1,
                    ["failureCount"] = 0,
                    ["skippedCount"] = 1,
                    ["changes"] = new JsonArray(new JsonObject
                    {
                        ["assetId"] = assetId,
                        ["oldLocation"] = file.Path,
                        ["newLocation"] = "D:\\SynthLibs\\Main\\organize-001-moved.wav",
                    }),
                },
            },
            IdempotencyKey = "e2e-task-completed-1",
            CorrelationId = "corr-e2e",
        };
        await host.PushEventAsync(JsonSerializer.SerializeToNode(envelope, JsonDefaults.Wire)!.AsObject());

        // 3. SDK 处理完成后 ACK；本地投影与路径被应用。
        await host.WaitForCallAsync("AcknowledgeEvent", TimeSpan.FromSeconds(10));

        var reloadedTask = await new PlatformRepository(db).GetTaskAsync(taskId, CancellationToken.None);
        Assert.Equal(TaskProjectionStatus.PartialSuccess, reloadedTask!.Status);
        Assert.Equal(1, reloadedTask.SuccessCount);
        Assert.Equal(1, reloadedTask.SkippedCount);
        var moved = await files.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal("D:\\SynthLibs\\Main\\organize-001-moved.wav", moved!.Path);
        Assert.Empty(await new PlatformRepository(db).ListPendingChangesAsync(taskId, CancellationToken.None));
    }

    /// <summary>
    /// 哈希校验任务（V1 唯一真实可用的 Library→Cleaner 协作）：经 Platform 提交
    /// HashAsset 任务——无参数（空契约），目标 wen.sound-cleaner。
    /// 契约依据：Cleaner V1.0.0 PlatformTaskHandlers.HashAssetTaskHandler（非破坏性、
    /// 默认自动执行、不读任何参数）；整理任务按设计被拒绝（见 docs/CLEANER_TASK_CONTRACT.md）。
    /// </summary>
    [Fact]
    public async Task HashTaskFlow_SubmitsHashAssetWithoutParameters_AndProjectsSubmitted()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, _, file) = await SeedFileAsync(db, "hash-001.wav");
        var assetId = Guid.CreateVersion7().ToString("D");
        var files = new AudioFileRepository(db);
        await files.UpdatePlatformAsync(file.Id, assetId, PlatformSyncState.Registered, 1, CancellationToken.None);
        var taskId = Guid.CreateVersion7().ToString("D");
        var settings = new SettingsRepository(db);

        await using var host = FakePlatformHost.Start((method, _) => method switch
        {
            "CreateTask" => new JsonObject
            {
                ["taskId"] = taskId,
                ["type"] = "HashAsset",
                ["sourceApplicationId"] = PlatformConstants.ApplicationId,
                ["targetApplicationId"] = PlatformConstants.CleanerApplicationId,
                ["status"] = "Created",
                ["inputAssets"] = new JsonArray(JsonValue.Create(assetId)),
                ["createdAt"] = "2026-10-13T00:00:00.000Z",
                ["updatedAt"] = "2026-10-13T00:00:00.000Z",
            },
            _ => null,
        });
        await using var gateway = CreateGateway(host.PipeName, settings);
        await gateway.StartAsync(CancellationToken.None);

        var taskClient = new OrganizeTaskClient(
            gateway, new PlatformRepository(db), new PlatformLocalStore(db), files, db);

        var createResult = await taskClient.CreateHashTaskAsync(
            "lib-1", [file.Id], "corr-hash-e2e", PlatformConstants.HashIdempotencyKey(file.Id, 1),
            CancellationToken.None);
        Assert.True(createResult.IsSuccess, createResult.Error?.ToString());
        await host.WaitForCallAsync("CreateTask");
        var createParams = host.LastParams("CreateTask")!;
        Assert.Equal("HashAsset", createParams["type"]!.GetValue<string>());
        Assert.Equal("wen.sound-cleaner", createParams["targetApplicationId"]!.GetValue<string>());

        // 空契约：parameters 不得出现在请求里（Cleaner 的 HashAsset 处理器不读任何参数）。
        var parameters = createParams["parameters"];
        Assert.True(
            parameters is null || (parameters is JsonObject { Count: 0 }),
            "HashAsset 任务不得携带参数。");

        var projection = await new PlatformRepository(db).GetTaskAsync(taskId, CancellationToken.None);
        Assert.Equal(TaskProjectionStatus.Submitted, projection!.Status);
        Assert.Equal(3, projection.Type);   // HashAsset
    }
}
