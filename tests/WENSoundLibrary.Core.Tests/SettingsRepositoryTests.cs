namespace WENSoundLibrary.Core.Tests;

/// <summary>SettingsRepository CRUD 测试。</summary>
[Trait("Data", "Synthetic")]
public sealed class SettingsRepositoryTests
{
    [Fact]
    public async Task SetAsync_WhenKeyExists_OverwritesValue()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new SettingsRepository(db);

        await repo.SetAsync("theme", "dark", CancellationToken.None);
        Assert.Equal("dark", await repo.GetAsync("theme", CancellationToken.None));

        await repo.SetAsync("theme", "light", CancellationToken.None);
        Assert.Equal("light", await repo.GetAsync("theme", CancellationToken.None));
    }

    [Fact]
    public async Task GetAsync_WhenKeyMissing_ReturnsNull()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new SettingsRepository(db);

        Assert.Null(await repo.GetAsync("missing-key", CancellationToken.None));
    }

    [Fact]
    public async Task DeleteAsync_WhenKeyExists_RemovesIt()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new SettingsRepository(db);
        await repo.SetAsync("k", "v", CancellationToken.None);

        Assert.True(await repo.DeleteAsync("k", CancellationToken.None));
        Assert.Null(await repo.GetAsync("k", CancellationToken.None));
        Assert.False(await repo.DeleteAsync("k", CancellationToken.None));
    }

    [Fact]
    public async Task SetManyAsync_ThenGetAll_ReturnsAll()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new SettingsRepository(db);

        await repo.SetManyAsync(
            new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" },
            CancellationToken.None);

        var all = await repo.GetAllAsync(CancellationToken.None);
        Assert.Equal("1", all["a"]);
        Assert.Equal("2", all["b"]);
    }
}
