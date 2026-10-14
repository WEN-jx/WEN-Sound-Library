using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>PlatformSyncService：注册入队 / 用户元数据投影 / 幂等（合成数据）。</summary>
[Trait("Data", "Synthetic")]
public sealed class PlatformSyncServiceTests
{
    [Fact]
    public async Task EnqueueRegistrationsAsync_WhenFileNotRegistered_QueuesWithStableIdempotencyKey()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var files = new AudioFileRepository(db);
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var file = TestData.NewAudioFile(library.Id, "synth-001.wav");
        await files.InsertBatchAsync([file], CancellationToken.None);
        var service = CreateService(db);

        var enqueued = await service.EnqueueRegistrationsAsync(ct: CancellationToken.None);

        Assert.Equal(1, enqueued);
        var due = await new PlatformRepository(db).TakeDueAsync(long.MaxValue, 10, CancellationToken.None);
        var message = Assert.Single(due);
        Assert.Equal(PlatformConstants.OutboxKindRegisterAsset, message.Kind);
        Assert.Equal($"lib-reg-{file.Id}-{file.FirstSeenAtMs}", message.IdempotencyKey);
        var reloaded = await files.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(PlatformSyncState.Queued, reloaded!.PlatformSyncState);
    }

    [Fact]
    public async Task EnqueueRegistrationsAsync_WhenSameKeyQueued_IgnoresDuplicate()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var files = new AudioFileRepository(db);
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var file = TestData.NewAudioFile(library.Id, "synth-002.wav");
        await files.InsertBatchAsync([file], CancellationToken.None);
        var service = CreateService(db);

        Assert.Equal(1, await service.EnqueueRegistrationsAsync(ct: CancellationToken.None));
        Assert.Equal(0, await service.EnqueueRegistrationsAsync(ct: CancellationToken.None));
        Assert.Equal(1L, await new PlatformRepository(db).CountPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task EnqueueRegistrationsAsync_WhenFileAlreadyRegistered_Skips()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var files = new AudioFileRepository(db);
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var registered = TestData.NewAudioFile(library.Id, "synth-003.wav");
        await files.InsertBatchAsync([registered], CancellationToken.None);
        await files.UpdatePlatformAsync(registered.Id, "asset-1", PlatformSyncState.Registered, 1, CancellationToken.None);
        var service = CreateService(db);

        Assert.Equal(0, await service.EnqueueRegistrationsAsync(ct: CancellationToken.None));
        Assert.Equal(0L, await new PlatformRepository(db).CountPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ProjectUserMetadataAsync_WhenUserMetaChanged_QueuesUpdateWithCursorKey()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var files = new AudioFileRepository(db);
        var metadata = new MetadataRepository(db);
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var file = TestData.NewAudioFile(library.Id, "synth-004.wav");
        await files.InsertBatchAsync([file], CancellationToken.None);
        const string assetId = "019520b0-0000-7000-8000-000000000001";
        await files.UpdatePlatformAsync(file.Id, assetId, PlatformSyncState.Registered, 1, CancellationToken.None);
        await metadata.SetDisplayNameAsync(file.Id, "合成音效", MetaSource.User, 1_700_000_900_000, CancellationToken.None);
        var service = CreateService(db);

        var enqueued = await service.ProjectUserMetadataAsync(ct: CancellationToken.None);

        Assert.Equal(1, enqueued);
        var due = await new PlatformRepository(db).TakeDueAsync(long.MaxValue, 10, CancellationToken.None);
        var message = Assert.Single(due);
        Assert.Equal(PlatformConstants.OutboxKindUpdateMetadata, message.Kind);
        Assert.Equal($"lib-user-{assetId}-1700000900000", message.IdempotencyKey);
        var payload = PlatformPayloadCodec.Deserialize<UpdateMetadataPayload>(message.PayloadJson);
        Assert.NotNull(payload);
        Assert.Equal(file.Id, payload!.AudioFileId);
        Assert.Equal(assetId, payload.PlatformAssetId);
        Assert.Equal("合成音效", payload.User.DisplayName);
        Assert.Equal(1_700_000_900_000, await service.ReadCursorAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ProjectUserMetadataAsync_WhenNoNewChanges_QueuesNothingAndKeepsCursor()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var files = new AudioFileRepository(db);
        var metadata = new MetadataRepository(db);
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var file = TestData.NewAudioFile(library.Id, "synth-005.wav");
        await files.InsertBatchAsync([file], CancellationToken.None);
        const string assetId = "019520b0-0000-7000-8000-000000000002";
        await files.UpdatePlatformAsync(file.Id, assetId, PlatformSyncState.Registered, 1, CancellationToken.None);
        await metadata.SetDisplayNameAsync(file.Id, "旧值", MetaSource.User, 1_700_000_900_000, CancellationToken.None);
        var service = CreateService(db);

        Assert.Equal(1, await service.ProjectUserMetadataAsync(ct: CancellationToken.None));
        Assert.Equal(0, await service.ProjectUserMetadataAsync(ct: CancellationToken.None));
        Assert.Equal(1_700_000_900_000, await service.ReadCursorAsync(CancellationToken.None));

        // 新变更超过游标才会再次入队。
        await metadata.SetDisplayNameAsync(file.Id, "新值", MetaSource.User, 1_700_000_950_000, CancellationToken.None);
        Assert.Equal(1, await service.ProjectUserMetadataAsync(ct: CancellationToken.None));
    }

    [Fact]
    public async Task ProjectUserMetadataAsync_WhenFileNotRegistered_Skips()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var files = new AudioFileRepository(db);
        var metadata = new MetadataRepository(db);
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var file = TestData.NewAudioFile(library.Id, "synth-006.wav");
        await files.InsertBatchAsync([file], CancellationToken.None);
        await metadata.SetDisplayNameAsync(file.Id, "未注册", MetaSource.User, 1_700_000_900_000, CancellationToken.None);
        var service = CreateService(db);

        Assert.Equal(0, await service.ProjectUserMetadataAsync(ct: CancellationToken.None));
    }

    private static PlatformSyncService CreateService(IDatabase db) => new(
        new PlatformRepository(db),
        new PlatformLocalStore(db),
        new SettingsRepository(db),
        new MetadataRepository(db),
        new LibraryRepository(db),
        new AudioFileRepository(db));
}
