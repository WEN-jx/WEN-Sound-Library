using System.Text.Json.Nodes;
using WEN.Audio.Contracts;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>OrganizeTaskClient：离线占位、结果应用与冲突保留（合成数据）。</summary>
[Trait("Data", "Synthetic")]
public sealed class OrganizeTaskClientTests
{
    private static (SqliteDatabase Db, AudioFile File) SeedRegisteredFile(SqliteDatabase db, string fileName)
    {
        var files = new AudioFileRepository(db);
        var library = TestData.NewLibrary();
        new LibraryRepository(db).InsertAsync(library, CancellationToken.None).GetAwaiter().GetResult();
        var file = TestData.NewAudioFile(library.Id, fileName);
        files.InsertBatchAsync([file], CancellationToken.None).GetAwaiter().GetResult();
        var assetId = AssetId.New().Value;
        files.UpdatePlatformAsync(file.Id, assetId, PlatformSyncState.Registered, 1, CancellationToken.None).GetAwaiter().GetResult();
        return (db, file with { PlatformAssetId = assetId, PlatformSyncState = PlatformSyncState.Registered });
    }

    private static OrganizeTaskClient CreateClient(SqliteDatabase db, IPlatformGateway gateway) => new(
        gateway, new PlatformRepository(db), new PlatformLocalStore(db), new AudioFileRepository(db), db);

    [Fact]
    public async Task CreateOrganizeTaskAsync_WhenGatewayOffline_LeavesWaitingSubmitPlaceholder()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = SeedRegisteredFile(db, "synth-organize.wav");
        var gateway = new FakePlatformGateway { State = ConnectionStateEx.Unavailable };
        var client = CreateClient(db, gateway);

        var result = await client.CreateOrganizeTaskAsync(
            "lib-1", [file.Id], new JsonObject { ["rule"] = "byCategory" }, "corr-1", "lib-organize-batch-1",
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("PLATFORM_OFFLINE", result.Error!.Code);
        var placeholder = await new PlatformRepository(db)
            .GetTaskAsync(await FindPlaceholderIdAsync(db), CancellationToken.None);
        Assert.NotNull(placeholder);
        Assert.Equal(TaskProjectionStatus.WaitingSubmit, placeholder!.Status);
        Assert.Equal("lib-organize-batch-1", placeholder.IdempotencyKey);
    }

    [Fact]
    public async Task CreateOrganizeTaskAsync_WhenFileNotRegistered_FailsWithReason()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var files = new AudioFileRepository(db);
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var file = TestData.NewAudioFile(library.Id, "unregistered.wav");
        await files.InsertBatchAsync([file], CancellationToken.None);
        var client = CreateClient(db, new FakePlatformGateway { State = ConnectionStateEx.Connected });

        var result = await client.CreateOrganizeTaskAsync(
            "lib-1", [file.Id], new JsonObject(), "corr-1", "lib-organize-batch-2", CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("TASK_ASSET_NOT_REGISTERED", result.Error!.Code);
    }

    [Fact]
    public async Task CreateHashTaskAsync_WhenGatewayOffline_LeavesWaitingSubmitPlaceholder()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = SeedRegisteredFile(db, "synth-hash.wav");
        var gateway = new FakePlatformGateway { State = ConnectionStateEx.Unavailable };
        var client = CreateClient(db, gateway);

        var result = await client.CreateHashTaskAsync(
            "lib-1", [file.Id], "corr-hash-1", PlatformConstants.HashIdempotencyKey(file.Id, 1),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("PLATFORM_OFFLINE", result.Error!.Code);
        var placeholder = await new PlatformRepository(db)
            .GetTaskAsync(await FindPlaceholderIdAsync(db), CancellationToken.None);
        Assert.NotNull(placeholder);
        Assert.Equal(TaskProjectionStatus.WaitingSubmit, placeholder!.Status);
        // HashAsset = TaskType 枚举值 3：占位投影必须记录真实任务类型（供 UI 与未来筛选）。
        Assert.Equal(3, placeholder.Type);
    }

    [Fact]
    public async Task CreateHashTaskAsync_WhenNoInput_FailsWithReason()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var client = CreateClient(db, new FakePlatformGateway { State = ConnectionStateEx.Connected });

        var result = await client.CreateHashTaskAsync(
            "lib-1", [], "corr-hash-empty", "lib-hash-empty", CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("TASK_NO_INPUT", result.Error!.Code);
    }

    [Fact]
    public async Task ApplyTaskChangesAsync_WhenPathMatches_UpdatesPathAndMarksApplied()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = SeedRegisteredFile(db, "apply-ok.wav");
        var platform = new PlatformRepository(db);
        var task = TestData.NewTask() with { Id = Guid.CreateVersion7().ToString("D"), Status = TaskProjectionStatus.Running };
        await platform.UpsertTaskAsync(task, CancellationToken.None);
        var client = CreateClient(db, new FakePlatformGateway());

        var result = new WEN.Audio.Contracts.TaskResult
        {
            SuccessCount = 1,
            FailureCount = 0,
            SkippedCount = 0,
            Changes =
            [
                new WEN.Audio.Contracts.TaskAssetChange
                {
                    AssetId = AssetId.Parse(file.PlatformAssetId!),
                    OldLocation = file.Path,
                    NewLocation = "D:\\SynthLibs\\Main\\apply-ok-moved.wav",
                },
            ],
        };
        var applied = await client.ApplyTaskChangesAsync(task, result, CancellationToken.None);

        Assert.Equal(1, applied);
        var updated = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal("D:\\SynthLibs\\Main\\apply-ok-moved.wav", updated!.Path);
        Assert.Equal("apply-ok-moved.wav", updated.FileName);
        Assert.Equal(AudioFileState.Known, updated.State);
        Assert.Empty(await platform.ListPendingChangesAsync(task.Id, CancellationToken.None));
    }

    [Fact]
    public async Task ApplyTaskChangesAsync_WhenPathMismatch_KeepsLocalAndMarksConflict()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var (_, file) = SeedRegisteredFile(db, "apply-conflict.wav");
        var platform = new PlatformRepository(db);
        var task = TestData.NewTask() with { Id = Guid.CreateVersion7().ToString("D"), Status = TaskProjectionStatus.Running };
        await platform.UpsertTaskAsync(task, CancellationToken.None);
        var client = CreateClient(db, new FakePlatformGateway());
        var notices = new List<string>();
        client.Notice += (_, text) => notices.Add(text);

        var result = new WEN.Audio.Contracts.TaskResult
        {
            SuccessCount = 0,
            FailureCount = 1,
            SkippedCount = 0,
            Changes =
            [
                new WEN.Audio.Contracts.TaskAssetChange
                {
                    AssetId = AssetId.Parse(file.PlatformAssetId!),
                    OldLocation = "D:\\SynthLibs\\Main\\someone-else.wav",
                    NewLocation = "D:\\SynthLibs\\Main\\apply-conflict-moved.wav",
                },
            ],
        };
        var applied = await client.ApplyTaskChangesAsync(task, result, CancellationToken.None);

        Assert.Equal(0, applied);
        var unchanged = await new AudioFileRepository(db).GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(file.Path, unchanged!.Path);
        Assert.Equal(AudioFileState.Conflict, unchanged.State);
        Assert.Single(await platform.ListPendingChangesAsync(task.Id, CancellationToken.None));
        Assert.Contains(notices, n => n.Contains("不一致"));
    }

    [Fact]
    public void MapAssetState_CoversPhysicalStates()
    {
        Assert.Equal(AudioFileState.Known, OrganizeTaskClient.MapAssetState(null));
        Assert.Equal(AudioFileState.Known, OrganizeTaskClient.MapAssetState((int)AssetState.Available));
        Assert.Equal(AudioFileState.Missing, OrganizeTaskClient.MapAssetState((int)AssetState.Missing));
        Assert.Equal(AudioFileState.OfflineVolume, OrganizeTaskClient.MapAssetState((int)AssetState.OfflineVolume));
        Assert.Equal(AudioFileState.Conflict, OrganizeTaskClient.MapAssetState((int)AssetState.Conflict));
    }

    private static async Task<string> FindPlaceholderIdAsync(SqliteDatabase db)
    {
        await using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "SELECT id FROM task_projection WHERE status = 0";
        return (string)(await cmd.ExecuteScalarAsync(CancellationToken.None))!;
    }
}
