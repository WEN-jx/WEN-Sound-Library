namespace WENSoundLibrary.Core.Tests;

/// <summary>PlatformRepository：发件箱幂等/退避、任务投影与资产变更、事件游标与幂等。</summary>
[Trait("Data", "Synthetic")]
public sealed class PlatformRepositoryTests
{
    [Fact]
    public async Task EnqueueAsync_WhenIdempotencyKeyExists_ReturnsFalse()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);

        Assert.True(await repo.EnqueueAsync(TestData.NewOutbox("idem-1"), CancellationToken.None));
        Assert.False(await repo.EnqueueAsync(TestData.NewOutbox("idem-1"), CancellationToken.None));
        Assert.Equal(1L, await repo.CountPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Outbox_TakeDoneRetry_FollowsLifecycle()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var message = TestData.NewOutbox("idem-2", nextAttemptAtMs: 0);
        await repo.EnqueueAsync(message, CancellationToken.None);

        // 到期可取。
        var due = await repo.TakeDueAsync(1_000, 10, CancellationToken.None);
        Assert.Single(due);
        Assert.Equal(message.Id, due[0].Id);

        // 退避后未到期不可取；到期后恢复。
        Assert.True(await repo.MarkRetryAsync(message.Id, 5_000, "timeout", CancellationToken.None));
        Assert.Empty(await repo.TakeDueAsync(4_999, 10, CancellationToken.None));
        due = await repo.TakeDueAsync(5_000, 10, CancellationToken.None);
        Assert.Single(due);
        Assert.Equal(1, due[0].Attempts);
        Assert.Equal("timeout", due[0].LastError);

        // 完成。
        Assert.True(await repo.MarkDoneAsync(message.Id, CancellationToken.None));
        Assert.Empty(await repo.TakeDueAsync(1_000_000, 10, CancellationToken.None));
        Assert.Equal(0L, await repo.CountPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task MarkFailedPermanentAsync_RemovesFromPending()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var message = TestData.NewOutbox("idem-3");
        await repo.EnqueueAsync(message, CancellationToken.None);

        Assert.True(await repo.MarkFailedPermanentAsync(message.Id, "permanent failure", CancellationToken.None));

        Assert.Equal(0L, await repo.CountPendingAsync(CancellationToken.None));
        Assert.Empty(await repo.TakeDueAsync(1_000_000, 10, CancellationToken.None));
    }

    [Fact]
    public async Task TaskProjection_UpsertApplyChanges_TracksStatus()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var task = TestData.NewTask();

        Assert.True(await repo.UpsertTaskAsync(task, CancellationToken.None));

        var asset1 = Common.Ids.NewId();
        var asset2 = Common.Ids.NewId();
        Assert.Equal(2, await repo.ApplyAssetChangesAsync(
            task.Id,
            [TestData.NewChange(task.Id, asset1), TestData.NewChange(task.Id, asset2)],
            CancellationToken.None));

        var pending = await repo.ListPendingChangesAsync(task.Id, CancellationToken.None);
        Assert.Equal(2, pending.Count);

        Assert.True(await repo.MarkChangeAppliedAsync(task.Id, asset1, "D:\\SynthLibs\\Main\\moved.wav", 1_700_006_000_000, CancellationToken.None));
        pending = await repo.ListPendingChangesAsync(task.Id, CancellationToken.None);
        Assert.Single(pending);
        Assert.Equal(asset2, pending[0].AssetId);

        Assert.True(await repo.UpdateTaskStatusAsync(
            task.Id, TaskProjectionStatus.Running, 1_700_006_000_100, ct: CancellationToken.None));
        var loaded = await repo.GetTaskAsync(task.Id, CancellationToken.None);
        Assert.Equal(TaskProjectionStatus.Running, loaded!.Status);

        // 重复上报同一变更：INSERT OR REPLACE 覆盖同键旧行（不产生第二行，applied 重置为 0）。
        await repo.ApplyAssetChangesAsync(task.Id, [TestData.NewChange(task.Id, asset1)], CancellationToken.None);
        var rePending = await repo.ListPendingChangesAsync(task.Id, CancellationToken.None);
        Assert.Equal(2, rePending.Count);
        Assert.Single(rePending, c => c.AssetId == asset1);
    }

    [Fact]
    public async Task EventCursor_AndProcessedEvents_AreIdempotent()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);

        Assert.Equal(0L, await repo.GetCursorAsync("consumer-1", CancellationToken.None));
        await repo.SetCursorAsync("consumer-1", 42, CancellationToken.None);
        Assert.Equal(42L, await repo.GetCursorAsync("consumer-1", CancellationToken.None));
        await repo.SetCursorAsync("consumer-1", 43, CancellationToken.None);
        Assert.Equal(43L, await repo.GetCursorAsync("consumer-1", CancellationToken.None));

        Assert.True(await repo.MarkEventProcessedAsync("evt-1", 1_700_006_100_000, CancellationToken.None));
        Assert.False(await repo.MarkEventProcessedAsync("evt-1", 1_700_006_100_000, CancellationToken.None));
        Assert.True(await repo.IsEventProcessedAsync("evt-1", CancellationToken.None));
        Assert.False(await repo.IsEventProcessedAsync("evt-2", CancellationToken.None));
    }

    [Fact]
    public async Task ListUnfinishedTasksAsync_ExcludesCompletedAndCancelled()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);

        var running = TestData.NewTask();
        var done = TestData.NewTask() with { Status = TaskProjectionStatus.Completed };
        await repo.UpsertTaskAsync(running, CancellationToken.None);
        await repo.UpsertTaskAsync(done, CancellationToken.None);

        var unfinished = await repo.ListUnfinishedTasksAsync(10, CancellationToken.None);

        Assert.Single(unfinished);
        Assert.Equal(running.Id, unfinished[0].Id);
    }
}
