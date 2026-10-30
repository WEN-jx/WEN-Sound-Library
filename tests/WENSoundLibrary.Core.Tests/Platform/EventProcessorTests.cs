using System.Text.Json;
using System.Text.Json.Nodes;
using WEN.Audio.Contracts;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>EventProcessor：Step5 §4 R1-R7 事件消费规则（合成 EventEnvelope）。</summary>
[Trait("Data", "Synthetic")]
public sealed class EventProcessorTests
{
    private const string SourceApp = "wen.sound-cleaner";

    private static async Task<(SqliteDatabase Db, AudioFile File)> SeedFileAsync(
        SqliteDatabase db,
        string path,
        string? assetId = null,
        PlatformSyncState syncState = PlatformSyncState.Registered)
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
        if (assetId is not null)
        {
            await files.UpdatePlatformAsync(withPath.Id, assetId, syncState, 1, CancellationToken.None);
            return (db, withPath with { PlatformAssetId = assetId, PlatformSyncState = syncState });
        }

        return (db, withPath);
    }

    private static EventEnvelope Envelope(
        EventType type,
        long sequence,
        string idempotencyKey,
        object payload,
        string? assetId = null,
        string? taskId = null,
        string? causationId = null)
    {
        var payloadJson = JsonSerializer.SerializeToNode(payload, JsonDefaults.Wire)!.AsObject();
        return new EventEnvelope
        {
            EventId = Guid.CreateVersion7().ToString("D"),
            EventType = type,
            SourceApplicationId = SourceApp,
            AssetId = assetId is null ? null : AssetId.Parse(assetId),
            TaskId = taskId,
            Sequence = sequence,
            Payload = payloadJson,
            IdempotencyKey = idempotencyKey,
            CausationId = causationId,
        };
    }

    [Fact]
    public async Task ProcessAsync_WhenSequenceBelowCursor_SkipsDuplicate()
    {
        // R2：重复补投（sequence ≤ 游标）跳过。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r2.wav");
        var platform = new PlatformRepository(db);
        var processor = CreateProcessor(db);
        var assetId = Guid.CreateVersion7().ToString("D");

        await platform.SetCursorAsync(PlatformConstants.EventConsumerId, 5, CancellationToken.None);
        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetMoved, 3, "r2-key", new AssetMovedPayload
            {
                AssetId = AssetId.Parse(assetId),
                OldPath = file.Path,
                NewPath = "D:\\SynthLibs\\Main\\r2-moved.wav",
            }), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.SkippedDuplicateSequence, outcome);
        Assert.Equal(file.Path, (await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None))!.Path);
    }

    [Fact]
    public async Task ProcessAsync_WhenSameIdempotencyKey_DoesNotApplyTwice()
    {
        // R3：同键不重复执行破坏性动作。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r3.wav", assetId: AssetId.New().Value);
        var platform = new PlatformRepository(db);
        var processor = CreateProcessor(db);
        var payload = new AssetMovedPayload
        {
            AssetId = AssetId.Parse(file.PlatformAssetId!),
            OldPath = file.Path,
            NewPath = "D:\\SynthLibs\\Main\\r3-moved.wav",
        };

        var first = await processor.ProcessAsync(Envelope(EventType.AssetMoved, 1, "r3-key", payload), CancellationToken.None);
        var second = await processor.ProcessAsync(Envelope(EventType.AssetMoved, 2, "r3-key", payload), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, first);
        Assert.Equal(EventProcessOutcome.SkippedIdempotent, second);
        Assert.Equal(1L, await CountRowsAsync(db, "processed_events"));
        Assert.Equal("D:\\SynthLibs\\Main\\r3-moved.wav",
            (await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None))!.Path);
    }

    [Fact]
    public async Task ProcessAsync_WhenAssetMovedPathMismatch_DoesNotUpdateLocal()
    {
        // R4：本地路径与 OldPath 不一致 → 不误改。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r4-local.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetMoved, 1, "r4-key", new AssetMovedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                OldPath = "D:\\SynthLibs\\Main\\stale-other.wav",
                NewPath = "D:\\SynthLibs\\Main\\r4-moved.wav",
            }), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.SkippedPathMismatch, outcome);
        Assert.Equal(file.Path, (await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None))!.Path);
    }

    [Fact]
    public async Task ProcessAsync_WhenAssetMovedPathMatches_UpdatesPathAndAdvancesCursor()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r4-ok.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetMoved, 1, "r4-ok-key", new AssetMovedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                OldPath = file.Path,
                NewPath = "D:\\SynthLibs\\Main\\r4-ok-moved.wav",
            }), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, outcome);
        var updated = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal("D:\\SynthLibs\\Main\\r4-ok-moved.wav", updated!.Path);
        Assert.Equal("r4-ok-moved.wav", updated.FileName);
        Assert.Equal(1L, await new PlatformRepository(db).GetCursorAsync(PlatformConstants.EventConsumerId, CancellationToken.None));
    }

    /// <summary>
    /// Platform v1.2 的 MoveAssetFile 发出的是「文件形状」载荷：
    /// fileId / locationId / previousLocationId / previousPath / newPath，**没有 assetId**，
    /// 资产身份只在信封上。这条形状曾让同一个事件静默变成"无需动作"——事件到了、
    /// 游标推进了、本地什么都没改，日志里看不出异常。
    /// </summary>
    [Fact]
    public async Task ProcessAsync_WhenMovedPayloadUsesFileIdentityShape_AppliesAndFollowsPath()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var assetId = AssetId.New().Value;
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\v12-move.wav", assetId: assetId);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(
                EventType.AssetMoved,
                1,
                "v12-move-key",
                new JsonObject
                {
                    ["fileId"] = FileId.New().Value,
                    ["locationId"] = LocationId.New().Value,
                    ["previousLocationId"] = LocationId.New().Value,
                    ["previousPath"] = file.Path,
                    ["newPath"] = "D:\\SynthLibs\\Weather\\v12-move.wav",
                    ["isRename"] = false,
                    ["operationId"] = (string?)null,
                },
                assetId: assetId),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, outcome);
        var updated = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal("D:\\SynthLibs\\Weather\\v12-move.wav", updated!.Path);
        Assert.Equal(assetId, updated.PlatformAssetId);   // 身份不变
    }

    [Fact]
    public async Task ProcessAsync_WhenRenamedPayloadUsesFileIdentityShape_AppliesAndFollowsPath()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var assetId = AssetId.New().Value;
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\v12-rename.wav", assetId: assetId);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(
                EventType.AssetRenamed,
                1,
                "v12-rename-key",
                new JsonObject
                {
                    ["fileId"] = FileId.New().Value,
                    ["locationId"] = LocationId.New().Value,
                    ["previousLocationId"] = LocationId.New().Value,
                    ["previousPath"] = file.Path,
                    ["newPath"] = "D:\\SynthLibs\\Main\\v12-renamed.wav",
                    ["isRename"] = true,
                },
                assetId: assetId),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, outcome);
        var updated = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal("v12-renamed.wav", updated!.FileName);
    }

    /// <summary>
    /// 边界：文件形状载荷 + 信封也没有资产身份 → 无法定位本地文件。
    /// 此时明确"无需动作"（不是假装成功），不要把游标推进当成处理成功。
    /// </summary>
    [Fact]
    public async Task ProcessAsync_WhenMovedPayloadHasNoAssetIdentityAnywhere_DoesNotTouchLocal()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\anon.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(
                EventType.AssetMoved,
                1,
                "anon-key",
                new JsonObject
                {
                    ["previousPath"] = file.Path,
                    ["newPath"] = "D:\\SynthLibs\\Main\\anon-moved.wav",
                }),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.NoActionRequired, outcome);
        Assert.Equal(file.Path, (await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None))!.Path);
    }

    [Fact]
    public async Task ProcessAsync_WhenAssetMovedAlreadyCurrentPath_SkipsSelfReplay()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r4-replay.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetMoved, 1, "r4-replay-key", new AssetMovedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                OldPath = "D:\\SynthLibs\\Main\\somewhere-else.wav",
                NewPath = file.Path,
            }), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.SkippedAlreadyCurrentPath, outcome);
        Assert.Equal(file.Path, (await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None))!.Path);
    }

    [Fact]
    public async Task ProcessAsync_WhenHashStatusPending_DoesNotUpdateLocalHash()
    {
        // R5：Computed 之前的指纹不得落到本地。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r5.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetHashUpdated, 1, "r5-key", new AssetHashUpdatedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                ContentId = "sha256:" + new string('a', 64),
                Status = WEN.Audio.Contracts.HashStatus.Pending,
            }), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.HashNotComputed, outcome);
        var reloaded = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Null(reloaded!.ContentHash);
        Assert.Equal(WENSoundLibrary.Core.Models.HashStatus.Pending, reloaded.HashStatus);
    }

    [Fact]
    public async Task ProcessAsync_WhenHashStatusComputed_UpdatesLocalHash()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r5-ok.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);
        var hash = new string('b', 64);

        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetHashUpdated, 1, "r5-ok-key", new AssetHashUpdatedPayload
            {
                AssetId = AssetId.Parse(file.PlatformAssetId!),
                ContentId = "sha256:" + hash,
                Status = WEN.Audio.Contracts.HashStatus.Computed,
            }), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, outcome);
        var reloaded = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(hash, reloaded!.ContentHash);
        Assert.Equal(WENSoundLibrary.Core.Models.HashStatus.Computed, reloaded.HashStatus);
    }

    [Fact]
    public async Task ProcessAsync_WhenAssetPendingVerification_FlagsFileAndPersists()
    {
        // R6：待确认集合 + settings 持久化。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r6.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);
        var assetId = AssetId.Parse(file.PlatformAssetId!);

        var payload = new AssetCreatedPayload
        {
            AssetId = assetId,
            Asset = new Asset { AssetId = assetId, State = AssetState.PendingVerification },
        };
        var outcome = await processor.ProcessAsync(
            Envelope(EventType.AssetCreated, 1, "r6-key", payload), CancellationToken.None);

        Assert.Equal(EventProcessOutcome.FlaggedPendingVerification, outcome);
        Assert.Contains(file.Id, processor.PendingVerificationFileIds);
        var persisted = await new SettingsRepository(db)
            .GetAsync(PlatformConstants.PendingVerificationSettingsKey, CancellationToken.None);
        Assert.Contains(file.Id, persisted!);
    }

    [Fact]
    public async Task ProcessAsync_WhenSequenceGap_DefersUntilMissingEventArrives()
    {
        // R1：缺口期内禁止破坏性动作；补齐后按序消费。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\r1.wav", assetId: AssetId.New().Value);
        var processor = CreateProcessor(db);
        var assetId = AssetId.Parse(file.PlatformAssetId!);
        var moved = new AssetMovedPayload
        {
            AssetId = assetId,
            OldPath = file.Path,
            NewPath = "D:\\SynthLibs\\Main\\r1-moved.wav",
        };

        // seq=1 缺失，直接收到 seq=2 → 缓冲。
        var gap = await processor.ProcessAsync(Envelope(EventType.AssetMoved, 2, "r1-gap", moved), CancellationToken.None);
        Assert.Equal(EventProcessOutcome.DeferredGap, gap);
        Assert.Equal(1, processor.PendingGapCount);
        Assert.Equal(file.Path, (await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None))!.Path);

        // 补齐 seq=1（无副作用的占位事件）后，seq=2 自动按序应用。
        var first = await processor.ProcessAsync(
            Envelope(EventType.AssetMetadataChanged, 1, "r1-first", new AssetMetadataChangedPayload
            {
                AssetId = assetId,
                SourceApplicationId = SourceApp,
                ChangedFields = ["fileName"],
            }), CancellationToken.None);
        Assert.Equal(EventProcessOutcome.NoActionRequired, first);
        Assert.Equal(0, processor.PendingGapCount);

        var updated = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal("D:\\SynthLibs\\Main\\r1-moved.wav", updated!.Path);
        Assert.Equal(2L, await new PlatformRepository(db).GetCursorAsync(PlatformConstants.EventConsumerId, CancellationToken.None));
    }

    [Fact]
    public async Task ProcessAsync_WhenDrivenByWireJson_AppliesTaskCompletedPartialResult()
    {
        // 合成 EventEnvelope JSON（TaskCompleted with partial result）驱动的完整路径。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = await SeedFileAsync(db, "D:\\SynthLibs\\Main\\e2e.wav", assetId: AssetId.New().Value);
        var files = new AudioFileRepository(db);
        var platform = new PlatformRepository(db);
        var taskId = Guid.CreateVersion7().ToString("D");
        await platform.UpsertTaskAsync(TestData.NewTask(taskId) with { Status = TaskProjectionStatus.Running }, CancellationToken.None);
        var processor = CreateProcessor(db);
        var assetId = AssetId.Parse(file.PlatformAssetId!);

        var taskCompleted = new TaskCompletedPayload
        {
            TaskId = taskId,
            Result = new TaskResult
            {
                SuccessCount = 1,
                FailureCount = 0,
                SkippedCount = 1,
                Changes =
                [
                    new WEN.Audio.Contracts.TaskAssetChange
                    {
                        AssetId = assetId,
                        OldLocation = file.Path,
                        NewLocation = "D:\\SynthLibs\\Main\\e2e-organized.wav",
                    },
                ],
            },
        };

        var wireJson = JsonSerializer.Serialize(
            Envelope(EventType.TaskCompleted, 1, "e2e-key", taskCompleted, taskId: taskId),
            JsonDefaults.Wire);
        var envelope = JsonSerializer.Deserialize<EventEnvelope>(wireJson, JsonDefaults.Wire)!;

        var outcome = await processor.ProcessAsync(envelope, CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, outcome);
        var task = await platform.GetTaskAsync(taskId, CancellationToken.None);
        Assert.Equal(TaskProjectionStatus.PartialSuccess, task!.Status);
        Assert.Equal(1, task.SuccessCount);
        Assert.Equal(1, task.SkippedCount);
        var updated = await files.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal("D:\\SynthLibs\\Main\\e2e-organized.wav", updated!.Path);
        Assert.Empty(await platform.ListPendingChangesAsync(taskId, CancellationToken.None));
    }

    [Fact]
    public async Task ShouldSuppressSecondaryResponseAsync_WhenCausationChainSeen_ReturnsTrue()
    {
        // R7：同一因果链不二次自动响应。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var processor = CreateProcessor(db);
        var envelope = Envelope(EventType.TaskFailed, 1, "r7-key", new TaskFailedPayload
        {
            TaskId = Guid.CreateVersion7().ToString("D"),
            Error = new TaskError { Code = "ORGANIZE_FAILED", Message = "模拟失败" },
        }, taskId: Guid.CreateVersion7().ToString("D"), causationId: "corr-1");

        Assert.False(await processor.ShouldSuppressSecondaryResponseAsync(envelope, CancellationToken.None));
        Assert.True(await processor.ShouldSuppressSecondaryResponseAsync(envelope, CancellationToken.None));
    }

    [Fact]
    public async Task ProcessAsync_WhenTaskFailed_DoesNotAutoRetryOrEnqueue()
    {
        // R7：失败任务不做二次自动响应（不重建任务、不入发件箱）。
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var platform = new PlatformRepository(db);
        var taskId = Guid.CreateVersion7().ToString("D");
        await platform.UpsertTaskAsync(TestData.NewTask(taskId) with { Status = TaskProjectionStatus.Running }, CancellationToken.None);
        var processor = CreateProcessor(db);

        var outcome = await processor.ProcessAsync(
            Envelope(EventType.TaskFailed, 1, "r7-fail-key", new TaskFailedPayload
            {
                TaskId = taskId,
                Error = new TaskError { Code = "ORGANIZE_FAILED", Message = "模拟失败" },
            }, taskId: taskId, causationId: "corr-fail"),
            CancellationToken.None);

        Assert.Equal(EventProcessOutcome.Applied, outcome);
        var task = await platform.GetTaskAsync(taskId, CancellationToken.None);
        Assert.Equal(TaskProjectionStatus.Failed, task!.Status);
        Assert.Equal(0L, await platform.CountPendingAsync(CancellationToken.None));
    }

    private static EventProcessor CreateProcessor(SqliteDatabase db)
    {
        var gateway = new FakePlatformGateway();
        var taskClient = new OrganizeTaskClient(
            gateway, new PlatformRepository(db), new PlatformLocalStore(db), new AudioFileRepository(db), db);
        return new EventProcessor(
            new PlatformRepository(db),
            new PlatformLocalStore(db),
            new SettingsRepository(db),
            taskClient,
            new AudioFileRepository(db),
            gateway);
    }

    private static async Task<long> CountRowsAsync(SqliteDatabase db, string table)
    {
        await using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(CancellationToken.None), System.Globalization.CultureInfo.InvariantCulture);
    }
}
