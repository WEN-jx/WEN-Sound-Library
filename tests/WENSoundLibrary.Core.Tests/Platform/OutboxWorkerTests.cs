using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>OutboxWorker：离线不动、退避、FailedPermanent 阈值与 Notice（合成数据）。</summary>
[Trait("Data", "Synthetic")]
public sealed class OutboxWorkerTests
{
    [Fact]
    public async Task RunOnceAsync_WhenGatewayOffline_LeavesQueueUntouched()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var gateway = new FakePlatformGateway { State = ConnectionStateEx.Unavailable };
        var processor = new FakeOutboxProcessor();
        await repo.EnqueueAsync(TestData.NewOutbox("idem-offline"), CancellationToken.None);

        var worker = new OutboxWorker(gateway, repo, processor);
        var processed = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, processed);
        // 离线原样不动：已入队消息仍在队列（不退避、不消耗 attempts）。
        Assert.Equal(1L, await repo.CountPendingAsync(CancellationToken.None));
        Assert.Empty(processor.Processed);
    }

    [Fact]
    public async Task RunOnceAsync_WhenProcessorSucceeds_MarksDone()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var gateway = new FakePlatformGateway();
        var processor = new FakeOutboxProcessor();
        await repo.EnqueueAsync(TestData.NewOutbox("idem-ok"), CancellationToken.None);

        var worker = new OutboxWorker(gateway, repo, processor);
        var processed = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, processed);
        Assert.Single(processor.Processed);
        Assert.Equal(0L, await repo.CountPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RunOnceAsync_WhenProcessorFails_SchedulesRetryWithBackoff()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var gateway = new FakePlatformGateway();
        var processor = new FakeOutboxProcessor(failuresBeforeSuccess: 1);
        var message = TestData.NewOutbox("idem-retry");
        await repo.EnqueueAsync(message, CancellationToken.None);

        var worker = new OutboxWorker(gateway, repo, processor);
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        // 退避未到期：不再取；消息仍在队列且 attempts+1。
        Assert.Empty(await repo.TakeDueAsync(1_700_000_500_001, 10, CancellationToken.None));
        Assert.Equal(1L, await repo.CountPendingAsync(CancellationToken.None));

        // 测试直接推进到期时间（跳过真实等待）后重试成功。
        await repo.MarkRetryAsync(message.Id, 0, null, CancellationToken.None);
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0L, await repo.CountPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RunOnceAsync_WhenFailureThresholdReached_MarksFailedPermanentAndNotices()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var gateway = new FakePlatformGateway();
        var processor = new FakeOutboxProcessor(failuresBeforeSuccess: int.MaxValue);
        var message = TestData.NewOutbox("idem-perm");
        await repo.EnqueueAsync(message, CancellationToken.None);

        var worker = new OutboxWorker(gateway, repo, processor, maxConsecutiveFailures: 8);
        var notices = new List<string>();
        worker.Notice += (_, text) => notices.Add(text);

        for (var i = 0; i < 8; i++)
        {
            await worker.RunOnceAsync(CancellationToken.None);
            // 已熔断（不再 pending）就停止推进，避免把 FailedPermanent 行复活回队列。
            if (await repo.CountPendingAsync(CancellationToken.None) == 0)
            {
                break;
            }

            // 推进到期时间让下一轮可取（退避真实存在，测试直接改 next_attempt）。
            await repo.MarkRetryAsync(message.Id, 0, null, CancellationToken.None);
        }

        Assert.Equal(0L, await repo.CountPendingAsync(CancellationToken.None));
        Assert.Single(processor.PermanentlyFailed);
        Assert.Contains(notices, n => n.Contains("连续失败"));
    }

    [Fact]
    public async Task RunOnceAsync_WhenKindUnknown_MarksFailedPermanentAndNotices()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var gateway = new FakePlatformGateway();
        var processor = new FakeOutboxProcessor();
        await repo.EnqueueAsync(TestData.NewOutbox("idem-unknown") with { Kind = 999 }, CancellationToken.None);

        var worker = new OutboxWorker(gateway, repo, processor);
        var notices = new List<string>();
        worker.Notice += (_, text) => notices.Add(text);

        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        Assert.Equal(0L, await repo.CountPendingAsync(CancellationToken.None));
        Assert.Contains(notices, n => n.Contains("未知的平台操作类型"));
    }

    [Fact]
    public void ComputeBackoffMs_FollowsExponentialScheduleWithFiveMinuteCap()
    {
        Assert.Equal(2_000, OutboxWorker.ComputeBackoffMs(1));
        Assert.Equal(4_000, OutboxWorker.ComputeBackoffMs(2));
        Assert.Equal(8_000, OutboxWorker.ComputeBackoffMs(3));
        Assert.Equal(16_000, OutboxWorker.ComputeBackoffMs(4));
        Assert.Equal(256_000, OutboxWorker.ComputeBackoffMs(8));
        Assert.Equal(300_000, OutboxWorker.ComputeBackoffMs(9));
        Assert.Equal(300_000, OutboxWorker.ComputeBackoffMs(30));
    }

    [Fact]
    public async Task RunAsync_WhenCancelled_StopsWithoutProcessing()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new PlatformRepository(db);
        var gateway = new FakePlatformGateway { State = ConnectionStateEx.Disconnected };
        var processor = new FakeOutboxProcessor();
        var worker = new OutboxWorker(gateway, repo, processor, pollIntervalMs: 10);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await worker.RunAsync(cts.Token);

        Assert.Empty(processor.Processed);
    }
}
