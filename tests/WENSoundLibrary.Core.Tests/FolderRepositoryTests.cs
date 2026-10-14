namespace WENSoundLibrary.Core.Tests;

/// <summary>FolderRepository：整库重建、导航子级、计数更新、流式列举。</summary>
[Trait("Data", "Synthetic")]
public sealed class FolderRepositoryTests
{
    [Fact]
    public async Task ReplaceFoldersAsync_ThenGetChildren_ReturnsTree()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new FolderRepository(db);

        var root = TestData.NewFolder("lib-1", "D:\\SynthLibs\\Main", string.Empty, 0);
        var a = TestData.NewFolder("lib-1", "D:\\SynthLibs\\Main\\a", "D:\\SynthLibs\\Main", 1);
        var b = TestData.NewFolder("lib-1", "D:\\SynthLibs\\Main\\b", "D:\\SynthLibs\\Main", 1);
        var deep = TestData.NewFolder("lib-1", "D:\\SynthLibs\\Main\\a\\deep", "D:\\SynthLibs\\Main\\a", 2);

        Assert.Equal(4, await repo.ReplaceFoldersAsync("lib-1", [root, a, b, deep], CancellationToken.None));

        var roots = await repo.GetChildrenAsync("lib-1", null, CancellationToken.None);
        Assert.Single(roots);
        Assert.Equal("D:\\SynthLibs\\Main", roots[0].Path);

        var children = await repo.GetChildrenAsync("lib-1", "D:\\SynthLibs\\Main", CancellationToken.None);
        Assert.Equal(2, children.Count);

        var deepChildren = await repo.GetChildrenAsync("lib-1", "D:\\SynthLibs\\Main\\a", CancellationToken.None);
        Assert.Single(deepChildren);
        Assert.Equal("deep", deepChildren[0].Name);
    }

    [Fact]
    public async Task ReplaceFoldersAsync_WhenReplaced_DropsOldRows()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new FolderRepository(db);

        await repo.ReplaceFoldersAsync(
            "lib-1",
            [TestData.NewFolder("lib-1", "D:\\SynthLibs\\Main", string.Empty, 0)],
            CancellationToken.None);
        await repo.ReplaceFoldersAsync(
            "lib-1",
            [TestData.NewFolder("lib-1", "D:\\SynthLibs\\Other", string.Empty, 0)],
            CancellationToken.None);

        var streamed = new List<FolderRecord>();
        await foreach (var folder in repo.StreamFoldersAsync("lib-1", CancellationToken.None))
        {
            streamed.Add(folder);
        }

        Assert.Single(streamed);
        Assert.Equal("D:\\SynthLibs\\Other", streamed[0].Path);
    }

    [Fact]
    public async Task UpdateCountsAsync_ThenGet_ReflectsCounts()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new FolderRepository(db);

        var folder = TestData.NewFolder("lib-1", "D:\\SynthLibs\\Main", string.Empty, 0);
        await repo.ReplaceFoldersAsync("lib-1", [folder], CancellationToken.None);

        Assert.True(await repo.UpdateCountsAsync(folder.Path, 42, 3, 1_700_005_000_000, CancellationToken.None));

        var loaded = await repo.GetChildrenAsync("lib-1", null, CancellationToken.None);
        Assert.Equal(42, loaded[0].FileCount);
        Assert.Equal(3, loaded[0].MissingFileCount);
        Assert.Equal(1_700_005_000_000, loaded[0].UpdatedAtMs);
    }

    [Fact]
    public async Task StreamFoldersAsync_StreamsAllRows()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        await SeedLibraryAsync(db);
        var repo = new FolderRepository(db);

        var folders = Enumerable.Range(1, 3)
            .Select(i => TestData.NewFolder("lib-1", $"D:\\SynthLibs\\Main\\f{i}", "D:\\SynthLibs\\Main", 1))
            .ToList();
        await repo.ReplaceFoldersAsync("lib-1", folders, CancellationToken.None);

        var streamed = new List<FolderRecord>();
        await foreach (var folder in repo.StreamFoldersAsync("lib-1", CancellationToken.None))
        {
            streamed.Add(folder);
        }

        Assert.Equal(3, streamed.Count);
        Assert.Equal(["f1", "f2", "f3"], streamed.Select(f => f.Name));
    }

    private static async Task SeedLibraryAsync(IDatabase db)
    {
        var libraries = new LibraryRepository(db);
        await libraries.InsertAsync(TestData.NewLibrary("lib-1", "D:\\SynthLibs\\Main"), CancellationToken.None);
    }
}
