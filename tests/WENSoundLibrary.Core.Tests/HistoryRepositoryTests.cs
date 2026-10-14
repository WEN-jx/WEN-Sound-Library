namespace WENSoundLibrary.Core.Tests;

/// <summary>HistoryRepository：scan_sessions 生命周期、operation_log、rename_history 含整批回退。</summary>
[Trait("Data", "Synthetic")]
public sealed class HistoryRepositoryTests
{
    [Fact]
    public async Task SessionAsync_FromInsertToFinish_TracksLifecycle()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new HistoryRepository(db);
        var session = TestData.NewSession("lib-1");

        await repo.InsertSessionAsync(session, CancellationToken.None);
        Assert.True(await repo.UpdateSessionProgressAsync(
            session.Id, "D:\\SynthLibs\\Main\\a.wav", 10, 7, 2, 1, 0, CancellationToken.None));
        Assert.True(await repo.FinishSessionAsync(
            session.Id, ScanSessionStatus.Completed, null, 1_700_005_100_000, CancellationToken.None));

        var loaded = await repo.GetSessionAsync(session.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal(ScanSessionStatus.Completed, loaded!.Status);
        Assert.Equal(10, loaded.FilesSeen);
        Assert.Equal(7, loaded.Added);
        Assert.Equal(1_700_005_100_000, loaded.FinishedAtMs);
        Assert.Equal("D:\\SynthLibs\\Main\\a.wav", loaded.CursorPath);

        var recent = await repo.ListSessionsAsync("lib-1", 10, CancellationToken.None);
        Assert.Single(recent);
    }

    [Fact]
    public async Task OperationLogAsync_InsertThenFinish_ReturnsRecord()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new HistoryRepository(db);
        var entry = new OperationLogRecord(
            Common.Ids.NewId(), 1, 0, "{\"scope\":\"lib-1\"}", 1_700_005_200_000, null, null);

        await repo.InsertOperationAsync(entry, CancellationToken.None);
        Assert.True(await repo.FinishOperationAsync(
            entry.Id, 1, "{\"done\":true}", 1_700_005_200_500, CancellationToken.None));

        var loaded = await repo.GetOperationAsync(entry.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal(1, loaded!.Status);
        Assert.Equal("{\"done\":true}", loaded.DetailJson);
        Assert.Equal(1_700_005_200_500, loaded.FinishedAtMs);
    }

    [Fact]
    public async Task RenameHistoryAsync_InsertBatchThenUndoBatch_AllEntriesUndone()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new HistoryRepository(db);
        var audioFileId = Common.Ids.NewId();
        var batchId = Common.Ids.NewId();

        var entries = new[]
        {
            TestData.NewRename(audioFileId, batchId),
            TestData.NewRename(audioFileId, batchId),
        };
        Assert.Equal(2, await repo.InsertRenameBatchAsync(entries, CancellationToken.None));

        var applied = await repo.ListAppliedByBatchAsync(batchId, CancellationToken.None);
        Assert.Equal(2, applied.Count);

        var undone = await repo.MarkBatchUndoneAsync(batchId, 1_700_005_300_000, CancellationToken.None);

        Assert.Equal(2, undone);
        Assert.Empty(await repo.ListAppliedByBatchAsync(batchId, CancellationToken.None));

        var loaded = await repo.GetRenameAsync(entries[0].Id, CancellationToken.None);
        Assert.Equal(RenameStatus.Undone, loaded!.Status);
        Assert.Equal(1_700_005_300_000, loaded.UndoneAtMs);

        // 已回退条目再次回退返回 false（幂等保护）。
        Assert.False(await repo.MarkRenameUndoneAsync(entries[0].Id, 1_700_005_400_000, CancellationToken.None));
    }

    [Fact]
    public async Task ListRenamesByFileAsync_ReturnsNewestFirstWithinLimit()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new HistoryRepository(db);
        var audioFileId = Common.Ids.NewId();
        var batchId = Common.Ids.NewId();

        var older = TestData.NewRename(audioFileId, batchId) with { CreatedAtMs = 1_700_005_500_000 };
        var newer = TestData.NewRename(audioFileId, batchId) with { CreatedAtMs = 1_700_005_500_100 };
        await repo.InsertRenameBatchAsync([older, newer], CancellationToken.None);

        var page = await repo.ListRenamesByFileAsync(audioFileId, 1, CancellationToken.None);

        Assert.Single(page);
        Assert.Equal(newer.Id, page[0].Id);
    }

    private static async Task SeedLibraryAsync(IDatabase db)
    {
        var libraries = new LibraryRepository(db);
        await libraries.InsertAsync(TestData.NewLibrary("lib-1", "D:\\SynthLibs\\Main"), CancellationToken.None);
    }
}
