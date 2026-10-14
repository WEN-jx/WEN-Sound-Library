namespace WENSoundLibrary.Core.Tests;

/// <summary>
/// keyset 分页专项测试（施工单重点）：排序键存在重复值时以 id 决胜，翻页不重不漏；
/// 逆序镜像；数值排序 NULL 键边界。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class AudioFileRepositoryKeysetTests
{
    [Fact]
    public async Task QueryListItems_WhenSortKeysDuplicated_PagesAllRowsWithoutGaps()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);

        // 7 个文件，file_name 故意大量重复（NOCASE 下 "DUP"/"dup" 等价）；
        // path 唯一（ux_audio_files_path），同名文件分布在不同子目录。
        var names = new[] { "dup", "DUP", "alpha", "dup", "zeta", "beta", "Dup" };
        var files = names.Select((n, i) => TestData.NewAudioFile("lib-1", n + ".wav", subDirectory: $"sub{i}")).ToList();
        await repo.InsertBatchAsync(files, CancellationToken.None);

        // 全量期望顺序：名称升序（NOCASE），同名称按 id 升序。
        var expected = files
            .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Id, StringComparer.Ordinal)
            .Select(f => f.Id)
            .ToList();

        // 每页 2 行 keyset 翻页。
        var paged = new List<string>();
        string? afterFileName = null;
        string? afterId = null;
        while (true)
        {
            var page = await repo.QueryListItemsAsync(
                new AudioListItemQuery("lib-1", SortField: AudioSortField.Name, AfterFileName: afterFileName, AfterId: afterId, Limit: 2),
                CancellationToken.None);
            if (page.Count == 0)
            {
                break;
            }

            paged.AddRange(page.Select(p => p.Id));
            var last = page[^1];
            afterFileName = last.FileName;
            afterId = last.Id;
        }

        Assert.Equal(expected, paged);
    }

    [Fact]
    public async Task QueryListItems_WhenDescendingWithDuplicates_MirrorsKeyset()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);

        var names = new[] { "dup", "alpha", "dup", "zeta", "dup", "beta" };
        var files = names.Select((n, i) => TestData.NewAudioFile("lib-1", n + ".wav", subDirectory: $"sub{i}")).ToList();
        await repo.InsertBatchAsync(files, CancellationToken.None);

        var expected = files
            .OrderByDescending(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(f => f.Id, StringComparer.Ordinal)
            .Select(f => f.Id)
            .ToList();

        var paged = new List<string>();
        string? afterFileName = null;
        string? afterId = null;
        while (true)
        {
            var page = await repo.QueryListItemsAsync(
                new AudioListItemQuery("lib-1", SortField: AudioSortField.Name, Descending: true, AfterFileName: afterFileName, AfterId: afterId, Limit: 3),
                CancellationToken.None);
            if (page.Count == 0)
            {
                break;
            }

            paged.AddRange(page.Select(p => p.Id));
            afterFileName = page[^1].FileName;
            afterId = page[^1].Id;
        }

        Assert.Equal(expected, paged);
    }

    [Fact]
    public async Task QueryListItems_WhenSortKeyIsNull_HandlesNullCursorBoundary()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);

        // 时长两行为 NULL（升序时排最前），另两行有值。
        var nullA = TestData.NewAudioFile("lib-1", "null-a.wav", durationMs: null);
        var nullB = TestData.NewAudioFile("lib-1", "null-b.wav", durationMs: null);
        var short_ = TestData.NewAudioFile("lib-1", "short.wav", durationMs: 100);
        var long_ = TestData.NewAudioFile("lib-1", "long.wav", durationMs: 900);
        var files = new List<AudioFile> { long_, nullA, short_, nullB }; // 乱序插入
        await repo.InsertBatchAsync(files, CancellationToken.None);

        var paged = new List<string>();
        string? afterId = null;
        long? afterSortValue = null;
        var useCursor = false;
        while (true)
        {
            var page = await repo.QueryListItemsAsync(
                new AudioListItemQuery(
                    "lib-1",
                    SortField: AudioSortField.DurationMs,
                    AfterId: useCursor ? afterId : null,
                    AfterSortValue: useCursor ? afterSortValue : null,
                    Limit: 1),
                CancellationToken.None);
            if (page.Count == 0)
            {
                break;
            }

            paged.AddRange(page.Select(p => p.Id));
            afterId = page[^1].Id;
            afterSortValue = page[^1].DurationMs;   // NULL 键也如实回传（触发 NULL 游标分支）
            useCursor = true;
        }

        // 期望：NULL 键两行在前（同键按 id），随后 100、900。
        var expected = files
            .OrderBy(f => f.DurationMs.HasValue ? 1 : 0)
            .ThenBy(f => f.DurationMs ?? 0)
            .ThenBy(f => f.Id, StringComparer.Ordinal)
            .Select(f => f.Id)
            .ToList();
        Assert.Equal(expected, paged);
    }

    [Fact]
    public async Task QueryListItems_WhenFavoriteFilter_ReturnsOnlyFavorites()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);

        var fav = TestData.NewAudioFile("lib-1", "fav.wav");
        var plain = TestData.NewAudioFile("lib-1", "plain.wav");
        await repo.InsertBatchAsync([fav, plain], CancellationToken.None);
        await new MetadataRepository(db).SetFavoriteAsync(fav.Id, true, 1, CancellationToken.None);

        var page = await repo.QueryListItemsAsync(
            new AudioListItemQuery("lib-1", Favorite: true, Limit: 10),
            CancellationToken.None);

        Assert.Single(page);
        Assert.Equal(fav.Id, page[0].Id);
    }

    [Fact]
    public async Task QueryListItems_WhenTagFilter_UsesAndSemantics()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);

        var both = TestData.NewAudioFile("lib-1", "both.wav");
        var onlyMetal = TestData.NewAudioFile("lib-1", "only-metal.wav");
        await repo.InsertBatchAsync([both, onlyMetal], CancellationToken.None);

        var metadata = new MetadataRepository(db);
        await metadata.SetTagsAsync(both.Id, [new TagInput("metal"), new TagInput("impact")], CancellationToken.None);
        await metadata.SetTagsAsync(onlyMetal.Id, [new TagInput("Metal")], CancellationToken.None);

        var page = await repo.QueryListItemsAsync(
            new AudioListItemQuery("lib-1", TagNames: ["metal", "impact"], Limit: 10),
            CancellationToken.None);

        Assert.Single(page);
        Assert.Equal(both.Id, page[0].Id);
        // 标签名大小写归一匹配。
        Assert.Contains("metal", page[0].Tags);
    }

    [Fact]
    public async Task QueryListItems_WhenCategoryFilter_ReturnsOnlyThatCategory()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);

        var inFoley = TestData.NewAudioFile("lib-1", "foley.wav");
        var unset = TestData.NewAudioFile("lib-1", "unset.wav");
        await repo.InsertBatchAsync([inFoley, unset], CancellationToken.None);

        var metadata = new MetadataRepository(db);
        await metadata.SetCategoryAsync(inFoley.Id, "cat-foley", MetaSource.User, 1, CancellationToken.None);

        var page = await repo.QueryListItemsAsync(
            new AudioListItemQuery("lib-1", CategoryId: "cat-foley", Limit: 10),
            CancellationToken.None);

        Assert.Single(page);
        Assert.Equal(inFoley.Id, page[0].Id);
        Assert.Equal("Foley", page[0].CategoryName);
    }

    private static async Task SeedLibraryAsync(IDatabase db)
    {
        var libraries = new LibraryRepository(db);
        await libraries.InsertAsync(TestData.NewLibrary("lib-1", "D:\\SynthLibs\\Main"), CancellationToken.None);
    }
}
