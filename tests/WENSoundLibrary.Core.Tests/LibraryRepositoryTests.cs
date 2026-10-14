namespace WENSoundLibrary.Core.Tests;

/// <summary>LibraryRepository CRUD 测试。</summary>
[Trait("Data", "Synthetic")]
public sealed class LibraryRepositoryTests
{
    [Fact]
    public async Task InsertAsync_ThenGetById_ReturnsSameRecord()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new LibraryRepository(db);
        var library = TestData.NewLibrary();

        await repo.InsertAsync(library, CancellationToken.None);
        var loaded = await repo.GetByIdAsync(library.Id, CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.Equal(library, loaded);
    }

    [Fact]
    public async Task GetByRootPathAsync_WhenRootMatches_ReturnsLibrary()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new LibraryRepository(db);
        var library = TestData.NewLibrary(rootPath: "D:\\SynthLibs\\Root");
        await repo.InsertAsync(library, CancellationToken.None);

        var loaded = await repo.GetByRootPathAsync("D:\\SynthLibs\\Root", CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.Equal(library.Id, loaded!.Id);
    }

    [Fact]
    public async Task MarkRemovedAsync_WhenRemoved_ExcludedFromActiveList()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new LibraryRepository(db);
        var library = TestData.NewLibrary();
        await repo.InsertAsync(library, CancellationToken.None);

        Assert.Single(await repo.ListActiveAsync(CancellationToken.None));

        Assert.True(await repo.MarkRemovedAsync(library.Id, 1_700_000_900_000, CancellationToken.None));

        Assert.Empty(await repo.ListActiveAsync(CancellationToken.None));
        var loaded = await repo.GetByIdAsync(library.Id, CancellationToken.None);
        Assert.True(loaded!.IsRemoved);
        Assert.Equal(1_700_000_900_000, loaded.UpdatedAtMs);
    }

    [Fact]
    public async Task TouchScannedAsync_ThenGet_UpdatesLastScanAt()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new LibraryRepository(db);
        var library = TestData.NewLibrary();
        await repo.InsertAsync(library, CancellationToken.None);

        Assert.True(await repo.TouchScannedAsync(library.Id, 1_700_001_000_000, 1_700_001_000_100, CancellationToken.None));

        var loaded = await repo.GetByIdAsync(library.Id, CancellationToken.None);
        Assert.Equal(1_700_001_000_000, loaded!.LastScanAtMs);
        Assert.Equal(1_700_001_000_100, loaded.UpdatedAtMs);
    }

    [Fact]
    public async Task UpdateAsync_WhenRecordChanged_PersistsNewValues()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new LibraryRepository(db);
        var library = TestData.NewLibrary();
        await repo.InsertAsync(library, CancellationToken.None);

        var renamed = library with { Name = "更名后的库", VolumeId = "vol-2" };
        Assert.True(await repo.UpdateAsync(renamed, CancellationToken.None));

        var loaded = await repo.GetByIdAsync(library.Id, CancellationToken.None);
        Assert.Equal("更名后的库", loaded!.Name);
        Assert.Equal("vol-2", loaded.VolumeId);
    }
}
