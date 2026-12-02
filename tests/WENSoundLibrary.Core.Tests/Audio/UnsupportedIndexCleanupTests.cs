using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Tests.Audio;

/// <summary>
/// 非音频索引清理（V8）：旧版扫描误入库的 .sfk/.txt/.url 等只应能被「统计 → 预览 → 删除」，
/// 且删除只动数据库（含 FTS），不影响受支持的音频记录。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class UnsupportedIndexCleanupTests : IDisposable
{
    private readonly TestDatabase _db;
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "wensl-unsupported-" + Guid.CreateVersion7().ToString("N"));

    public UnsupportedIndexCleanupTests()
    {
        Directory.CreateDirectory(_root);
        _db = TestDatabase.Create();
    }

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private async Task<(AudioFileRepository Repo, IDatabase Db)> OpenAsync()
    {
        var database = await _db.OpenAsync();
        await new LibraryRepository(database).InsertAsync(TestData.NewLibrary("lib-1", _root), CancellationToken.None);
        return (new AudioFileRepository(database), database);
    }

    [Fact]
    public async Task CountPreviewDelete_OnlyRemovesNonAudioIndexes()
    {
        var (repo, db) = await OpenAsync();
        var files = new[]
        {
            TestData.NewAudioFile("lib-1", "hit.wav") with { Path = Path.Combine(_root, "hit.wav") },
            TestData.NewAudioFile("lib-1", "door.sfk") with { Path = Path.Combine(_root, "door.sfk"), Extension = ".sfk" },
            TestData.NewAudioFile("lib-1", "notes.txt") with { Path = Path.Combine(_root, "notes.txt"), Extension = ".txt" },
            TestData.NewAudioFile("lib-1", "._fork.wav") with { Path = Path.Combine(_root, "._fork.wav") },
        };
        await repo.InsertBatchAsync(files, CancellationToken.None);

        var stats = await repo.CountUnsupportedAsync(null, CancellationToken.None);
        Assert.Equal(3, stats.Total); // .sfk + .txt + ._ 资源分叉；纯 .wav 不算
        Assert.Equal(1, stats.ResourceForks);
        Assert.Equal(2, stats.NonAudioCount);
        Assert.Contains(stats.NonAudioByExtension, x => x.Extension == ".sfk" && x.Count == 1);
        // 资源分叉不能被算进「.wav」分布，否则界面会显示"要删 xxx 条 wav"。
        Assert.DoesNotContain(stats.NonAudioByExtension, x => x.Extension == ".wav");

        var preview = await repo.PreviewUnsupportedAsync(null, 10, CancellationToken.None);
        Assert.Equal(3, preview.Count);
        Assert.DoesNotContain(preview, p => p.Path.EndsWith("hit.wav", StringComparison.OrdinalIgnoreCase));

        var deleted = await repo.DeleteUnsupportedAsync(null, CancellationToken.None);
        Assert.Equal(3, deleted);

        Assert.Equal(1, await repo.CountByLibraryAsync("lib-1", CancellationToken.None));
        Assert.NotNull(await repo.GetByIdAsync(files[0].Id, CancellationToken.None));

        // FTS 里也不应残留已删记录。
        await using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM files_fts";
        Assert.Equal(1L, Convert.ToInt64(await cmd.ExecuteScalarAsync(CancellationToken.None)));
    }

    [Fact]
    public async Task CountUnsupported_ScopedToLibrary()
    {
        var (repo, db) = await OpenAsync();
        await new LibraryRepository(db).InsertAsync(TestData.NewLibrary("lib-2", _root + "-2"), CancellationToken.None);
        await repo.InsertBatchAsync(
        [
            TestData.NewAudioFile("lib-1", "a.sfk") with { Path = Path.Combine(_root, "a.sfk"), Extension = ".sfk" },
            TestData.NewAudioFile("lib-2", "b.sqlite") with { Path = Path.Combine(_root, "b.sqlite"), Extension = ".sqlite" },
        ], CancellationToken.None);

        var inLib1 = await repo.CountUnsupportedAsync("lib-1", CancellationToken.None);
        var all = await repo.CountUnsupportedAsync(null, CancellationToken.None);

        Assert.Equal(1, inLib1.Total);
        Assert.Equal(2, all.Total);
    }

    [Fact]
    public async Task CountUnsupported_EmptyLibrary_ReturnsZero()
    {
        var (repo, _) = await OpenAsync();
        await repo.InsertBatchAsync(
            [TestData.NewAudioFile("lib-1", "ok.wav") with { Path = Path.Combine(_root, "ok.wav") }],
            CancellationToken.None);

        var stats = await repo.CountUnsupportedAsync(null, CancellationToken.None);

        Assert.Equal(0, stats.Total);
        Assert.Empty(stats.NonAudioByExtension);
    }
}
