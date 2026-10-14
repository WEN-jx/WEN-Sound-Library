namespace WENSoundLibrary.Core.Tests;

/// <summary>MetadataRepository：标签/分类/用户元数据、收藏反规范化、批量事务回滚。</summary>
[Trait("Data", "Synthetic")]
public sealed class MetadataRepositoryTests
{
    [Fact]
    public async Task SetTagsAsync_WhenCalledTwice_ReplacesSet()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var file = await SeedAsync(db);
        var repo = new MetadataRepository(db);

        await repo.SetTagsAsync(file.Id, [new TagInput("metal"), new TagInput("impact")], CancellationToken.None);
        var first = await repo.ListTagsByFileAsync(file.Id, CancellationToken.None);
        Assert.Equal(["impact", "metal"], first.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));

        await repo.SetTagsAsync(file.Id, [new TagInput("glass")], CancellationToken.None);
        var second = await repo.ListTagsByFileAsync(file.Id, CancellationToken.None);

        Assert.Single(second);
        Assert.Equal("glass", second[0].Name);
        // tags 字典共 3 个（metal/impact/glass，归一名唯一）。
        Assert.Equal(3, (await repo.ListTagsAsync(CancellationToken.None)).Count);
    }

    [Fact]
    public async Task SetFavoriteAsync_MaintainsDenormalizedCopy()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var file = await SeedAsync(db);
        var repo = new MetadataRepository(db);

        await repo.SetFavoriteAsync(file.Id, true, 5_000, CancellationToken.None);

        var details = await repo.GetDetailsAsync(file.Id, CancellationToken.None);
        Assert.True(details!.Favorite);
        Assert.Equal(5_000, details.FavoritedAtMs);

        var audio = new AudioFileRepository(db);
        var row = await audio.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.True(row!.Favorite); // 反规范化副本同事务维护

        await repo.SetFavoriteAsync(file.Id, false, 6_000, CancellationToken.None);
        details = await repo.GetDetailsAsync(file.Id, CancellationToken.None);
        Assert.False(details!.Favorite);
        Assert.Null(details.FavoritedAtMs);
        row = await audio.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.False(row!.Favorite);
    }

    [Fact]
    public async Task GetDetailsAsync_ReturnsFullProjection()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var file = await SeedAsync(db);
        var repo = new MetadataRepository(db);

        await repo.SetDisplayNameAsync(file.Id, "轰", MetaSource.User, 10, CancellationToken.None);
        await repo.SetCategoryAsync(file.Id, "cat-foley", MetaSource.User, 10, CancellationToken.None);
        await repo.SetDescriptionAsync(file.Id, "爆炸声", MetaSource.User, 10, CancellationToken.None);
        await repo.SetNotesAsync(file.Id, "摘自某电影", MetaSource.User, 10, CancellationToken.None);
        await repo.SetTagsAsync(file.Id, [new TagInput("boom")], CancellationToken.None);

        var details = await repo.GetDetailsAsync(file.Id, CancellationToken.None);

        Assert.NotNull(details);
        Assert.Equal(file.Id, details!.File.Id);
        Assert.Equal("轰", details.DisplayName);
        Assert.Equal("Foley", details.CategoryName);
        Assert.Equal("爆炸声", details.Description);
        Assert.Equal("摘自某电影", details.Notes);
        Assert.Single(details.Tags);
        Assert.Equal("boom", details.Tags[0].Name);
    }

    [Fact]
    public async Task GetDetailsAsync_WhenFileMissing_ReturnsNull()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new MetadataRepository(db);

        Assert.Null(await repo.GetDetailsAsync("no-such-file", CancellationToken.None));
    }

    [Fact]
    public async Task ApplyEditsAsync_WhenOneEditInvalid_RollsBackWholeBatch()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var f1 = await SeedAsync(db);
        var f2 = await SeedAsync(db);
        var repo = new MetadataRepository(db);
        var audio = new AudioFileRepository(db);

        var edits = new[]
        {
            new AudioFileFieldEdit(f1.Id, Description: "good"),
            new AudioFileFieldEdit(f2.Id, CategoryId: "no-such-category"), // FK 违约
        };

        await Assert.ThrowsAsync<SqliteException>(
            async () => await repo.ApplyEditsAsync(edits, CancellationToken.None));

        // 整体回滚：第一条编辑也不得残留。
        var details1 = await repo.GetDetailsAsync(f1.Id, CancellationToken.None);
        var details2 = await repo.GetDetailsAsync(f2.Id, CancellationToken.None);
        Assert.Null(details1!.Description);
        Assert.Null(details2!.CategoryId);
        Assert.Equal(2L, await audio.CountByLibraryAsync("lib-1", CancellationToken.None));
    }

    [Fact]
    public async Task ApplyEditsAsync_WhenAllValid_AppliesEveryField()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var f1 = await SeedAsync(db);
        var f2 = await SeedAsync(db);
        var repo = new MetadataRepository(db);

        var edits = new[]
        {
            new AudioFileFieldEdit(f1.Id, Description: "d1", Favorite: true),
            new AudioFileFieldEdit(f2.Id, Tags: [new TagInput("shared")]),
        };
        Assert.Equal(2, await repo.ApplyEditsAsync(edits, CancellationToken.None));

        var d1 = await repo.GetDetailsAsync(f1.Id, CancellationToken.None);
        var d2 = await repo.GetDetailsAsync(f2.Id, CancellationToken.None);
        Assert.Equal("d1", d1!.Description);
        Assert.True(d1.Favorite);
        Assert.Single(d2!.Tags);
        Assert.Equal("shared", d2.Tags[0].Name);
    }

    [Fact]
    public async Task InsertCategoryAsync_ThenList_ContainsCustomCategory()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new MetadataRepository(db);

        var custom = new CategoryRecord(
            Common.Ids.NewId(), "自制音效", null, null, true, 100, 1_700_004_000_000);
        await repo.InsertCategoryAsync(custom, CancellationToken.None);

        var loaded = await repo.GetCategoryAsync(custom.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal("自制音效", loaded!.Name);
        Assert.True(loaded.IsCustom);

        // 8 个种子 + 1 个自定义。
        Assert.Equal(9, (await repo.ListCategoriesAsync(CancellationToken.None)).Count);
    }

    private static async Task<AudioFile> SeedAsync(IDatabase db)
    {
        var libraries = new LibraryRepository(db);
        if (await libraries.GetByIdAsync("lib-1", CancellationToken.None) is null)
        {
            await libraries.InsertAsync(TestData.NewLibrary("lib-1", "D:\\SynthLibs\\Main"), CancellationToken.None);
        }

        var file = TestData.NewAudioFile("lib-1", $"seed-{Guid.CreateVersion7():N}.wav");
        await new AudioFileRepository(db).InsertBatchAsync([file], CancellationToken.None);
        return file;
    }
}
