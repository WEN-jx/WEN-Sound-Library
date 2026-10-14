namespace WENSoundLibrary.Core.Tests;

/// <summary>AudioFileRepository：批量写入、CRUD、状态更新、签名流、同内容提示。</summary>
[Trait("Data", "Synthetic")]
public sealed class AudioFileRepositoryTests
{
    [Fact]
    public async Task InsertBatchAsync_ThenGetById_RoundTripsAllColumns()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);

        var file = TestData.NewAudioFile("lib-1", "explosion.wav", contentHash: "abc123", hashStatus: HashStatus.Computed);
        Assert.Equal(1, await repo.InsertBatchAsync([file], CancellationToken.None));

        var loaded = await repo.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        // fts_rowid 由仓储自动分配（MAX+1），其余列与输入一致。
        Assert.True(loaded!.FtsRowid > 0);
        Assert.Equal(file with { FtsRowid = loaded.FtsRowid }, loaded);
    }

    [Fact]
    public async Task InsertBatchAsync_WhenPathDuplicated_RollsBackEntireBatch()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);

        var first = TestData.NewAudioFile("lib-1", "a.wav");
        Assert.Equal(1, await repo.InsertBatchAsync([first], CancellationToken.None));

        // 第二批包含与第一批相同的 path（ux_audio_files_path 唯一约束）→ 整批回滚。
        var conflicting = TestData.NewAudioFile("lib-1", "b.wav") with { Path = first.Path };
        await Assert.ThrowsAsync<SqliteException>(
            async () => await repo.InsertBatchAsync([conflicting], CancellationToken.None));

        Assert.Equal(1L, await repo.CountByLibraryAsync("lib-1", CancellationToken.None));
    }

    [Fact]
    public async Task GetByPathAsync_WhenPathExists_ReturnsFile()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);
        var file = TestData.NewAudioFile("lib-1", "whoosh.wav");
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var loaded = await repo.GetByPathAsync(file.Path, CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.Equal(file.Id, loaded!.Id);
    }

    [Fact]
    public async Task FindSameContentAsync_OnlyComputedOtherIdsReturned()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);

        var f1 = TestData.NewAudioFile("lib-1", "a.wav", "hash-1", HashStatus.Computed);
        var f2 = TestData.NewAudioFile("lib-1", "b.wav", "hash-1", HashStatus.Computed);
        var f3 = TestData.NewAudioFile("lib-1", "c.wav", "hash-1", HashStatus.Pending);
        var f4 = TestData.NewAudioFile("lib-1", "d.wav", "hash-2", HashStatus.Computed);
        await repo.InsertBatchAsync([f1, f2, f3, f4], CancellationToken.None);

        var same = await repo.FindSameContentAsync(f1.Id, "hash-1", 20, CancellationToken.None);

        Assert.Single(same);
        Assert.Equal(f2.Id, same[0].Id);
    }

    [Fact]
    public async Task StreamSignaturesAsync_StreamsEveryRow()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);

        var files = Enumerable.Range(1, 6)
            .Select(i => TestData.NewAudioFile("lib-1", $"s{i}.wav", fileSize: 100 + i, modifiedTimeMs: 2_000 + i))
            .ToList();
        await repo.InsertBatchAsync(files, CancellationToken.None);

        var streamed = new List<AudioFileSignature>();
        await foreach (var signature in repo.StreamSignaturesAsync("lib-1", CancellationToken.None))
        {
            streamed.Add(signature);
        }

        Assert.Equal(6, streamed.Count);
        Assert.Equal(files.Select(f => f.Id).ToHashSet(), streamed.Select(s => s.Id).ToHashSet());
        Assert.All(streamed, s => Assert.True(s.FileSize > 100));
    }

    [Fact]
    public async Task UpdateProbeHashPlatform_ThenGet_ReflectsNewState()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);
        var file = TestData.NewAudioFile("lib-1", "p.wav");
        await repo.InsertBatchAsync([file], CancellationToken.None);

        Assert.True(await repo.UpdateProbeAsync(
            file.Id, ProbeStatus.Ok, null, 4321, 44100, 1, 24, 705600, "mp3", 1_700_002_000_000, CancellationToken.None));
        Assert.True(await repo.UpdateHashAsync(
            file.Id, "deadbeef", HashStatus.Computed, 1_700_002_000_100, 1_700_002_000_100, CancellationToken.None));
        Assert.True(await repo.UpdatePlatformAsync(
            file.Id, "asset-9", PlatformSyncState.Registered, 1_700_002_000_200, CancellationToken.None));

        var loaded = await repo.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(ProbeStatus.Ok, loaded!.ProbeStatus);
        Assert.Equal(4321, loaded.DurationMs);
        Assert.Equal(44100, loaded.SampleRate);
        Assert.Equal("mp3", loaded.Codec);
        Assert.Equal("deadbeef", loaded.ContentHash);
        Assert.Equal(HashStatus.Computed, loaded.HashStatus);
        Assert.Equal("asset-9", loaded.PlatformAssetId);
        Assert.Equal(PlatformSyncState.Registered, loaded.PlatformSyncState);
    }

    [Fact]
    public async Task MarkMissingAsync_OnlyUnseenKnownFilesBecomeMissing()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);

        var seen = TestData.NewAudioFile("lib-1", "seen.wav");
        var gone1 = TestData.NewAudioFile("lib-1", "gone1.wav");
        var gone2 = TestData.NewAudioFile("lib-1", "gone2.wav");
        await repo.InsertBatchAsync([seen, gone1, gone2], CancellationToken.None);

        // 扫描器逐行 UpdateStateAsync 标记"本次见过"。
        Assert.True(await repo.UpdateStateAsync(
            seen.Id, AudioFileState.Known, 1_700_003_000_000, lastSeenScanId: "scan-1", ct: CancellationToken.None));

        var missing = await repo.MarkMissingAsync("lib-1", "scan-1", 1_700_003_000_100, CancellationToken.None);

        Assert.Equal(2, missing);
        Assert.Equal(AudioFileState.Known, (await repo.GetByIdAsync(seen.Id, CancellationToken.None))!.State);
        Assert.Equal(AudioFileState.Missing, (await repo.GetByIdAsync(gone1.Id, CancellationToken.None))!.State);
        Assert.Equal(AudioFileState.Missing, (await repo.GetByIdAsync(gone2.Id, CancellationToken.None))!.State);
    }

    [Fact]
    public async Task UpdateStateAsync_WhenIdMissing_ReturnsFalse()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new AudioFileRepository(db);

        Assert.False(await repo.UpdateStateAsync("no-such-id", AudioFileState.Missing, 1, ct: CancellationToken.None));
    }

    private static async Task SeedLibraryAsync(IDatabase db)
    {
        var libraries = new LibraryRepository(db);
        await libraries.InsertAsync(TestData.NewLibrary("lib-1", "D:\\SynthLibs\\Main"), CancellationToken.None);
    }
}
