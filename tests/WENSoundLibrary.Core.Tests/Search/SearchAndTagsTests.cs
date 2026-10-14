using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Search;
using WENSoundLibrary.Core.Tags;
using Xunit;

namespace WENSoundLibrary.Core.Tests.Search;

/// <summary>
/// AudioSearchService / MetadataService 回归（SYNTHETIC DATA）。
/// 覆盖 Stage 4+5 契约与两处性能修复的回归：
/// ① 空过滤条件浏览全库不得产生非法 SQL；
/// ② FTS JOIN 必须命中 fts_rowid 部分索引（连字符拆词 + 宽前缀不得退化为全表扫描）。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class SearchAndTagsTests
{
    [Fact]
    public async Task BrowseAll_NoFilters_ReturnsFirstPage()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 5);
        var search = new AudioSearchService(database);

        var page = await search.SearchAsync(new AudioSearchQuery(PageSize: 3), CancellationToken.None);

        Assert.Equal(3, page.Items.Count);
        Assert.Equal(5, page.ApproxTotal);
        Assert.NotNull(page.NextCursor);
    }

    [Fact]
    public async Task TextSearch_MatchesFileName_DisplayName_Description_Notes_AndTags()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 1);
        var files = new AudioFileRepository(database);
        var meta = new MetadataService(database);

        var target = (await files.QueryListItemsAsync(
            new AudioListItemQuery(library.Id, Limit: 1), CancellationToken.None))[0];

        await meta.SetDisplayNameAsync(target.Id, "冲击闸门", CancellationToken.None);
        await meta.SetDescriptionAsync(target.Id, "金属碰撞的瞬间", CancellationToken.None);
        await meta.SetNotesAsync(target.Id, "备选版本在 D 盘", CancellationToken.None);
        await meta.SetTagsAsync(target.Id, new[] { new TagInput("门轴"), new TagInput("metal") }, CancellationToken.None);

        var search = new AudioSearchService(database);
        foreach (var text in new[] { "冲击闸门", "金属碰撞的瞬间", "备选版本在", "门轴", "metal" })
        {
            var page = await search.SearchAsync(new AudioSearchQuery(Text: text), CancellationToken.None);
            Assert.Single(page.Items);
            Assert.Equal(target.Id, page.Items[0].Id);
        }
    }

    [Fact]
    public async Task TextSearch_HyphenSeparatedWords_AreTreatedAsAndTerms()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 3, namePrefix: "sfx-");
        var files = new AudioFileRepository(database);

        // 文件名为 sfx-0001.wav 形式：检索 "sfx-0001" 应命中该文件（拆词 AND）。
        var all = await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 10), CancellationToken.None);
        var expected = all.First(f => f.FileName.Contains("0001", StringComparison.Ordinal));

        var search = new AudioSearchService(database);
        var page = await search.SearchAsync(new AudioSearchQuery(Text: "sfx-0001"), CancellationToken.None);
        Assert.Single(page.Items);
        Assert.Equal(expected.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task TextSearch_Prefix_MatchesAllWithCommonPrefix()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 4, namePrefix: "door-");
        var search = new AudioSearchService(database);

        var page = await search.SearchAsync(new AudioSearchQuery(Text: "door*", PageSize: 10), CancellationToken.None);

        Assert.Equal(4, page.Items.Count);
        Assert.All(page.Items, i => Assert.StartsWith("door-", i.FileName, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Filters_Combination_FormatDurationSampleRateFavorite()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 4);
        var files = new AudioFileRepository(database);
        var meta = new MetadataService(database);
        var all = await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 10), CancellationToken.None);

        // a: 收藏 + 48000 + 长文件 + wav（应命中）；b: 非收藏长文件（收藏过滤剔除）。
        // 种子文件时长 = 1000 + i*1500 → 第 4 个（5500ms）满足 MinDurationMs=4000。
        var target = all.First(f => f.DurationMs >= 4000);
        await meta.SetFavoriteAsync(target.Id, true, CancellationToken.None);
        var search = new AudioSearchService(database);

        var page = await search.SearchAsync(new AudioSearchQuery(
            Formats: new[] { "wav" },
            MinDurationMs: 4000,
            SampleRates: new[] { 48000 },
            Favorite: true,
            PageSize: 10), CancellationToken.None);

        Assert.Single(page.Items);
        Assert.Equal(target.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task KeysetPaging_WithDuplicateSortKeys_NoDuplicatesOrGaps()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var lib1 = await SeedAsync(database, 3, libraryId: "lib-a", namePrefix: "dup-");
        var lib2 = await SeedAsync(database, 3, libraryId: "lib-b", namePrefix: "dup-");
        var search = new AudioSearchService(database);

        var seen = new List<string>();
        string? cursor = null;
        for (var pageIndex = 0; pageIndex < 10; pageIndex++)
        {
            var page = await search.SearchAsync(new AudioSearchQuery(PageSize: 2, Cursor: cursor), CancellationToken.None);
            seen.AddRange(page.Items.Select(i => i.Id));
            if (page.NextCursor is null)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        Assert.Equal(6, seen.Count);
        Assert.Equal(6, seen.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Facets_CountFormatsAndTagsWithinScope()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 2);
        var meta = new MetadataService(database);
        var files = new AudioFileRepository(database);
        var all = await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 10), CancellationToken.None);
        await meta.SetTagsAsync(all[0].Id, new[] { new TagInput("facet-tag") }, CancellationToken.None);

        var search = new AudioSearchService(database);
        var facets = await search.GetFacetsAsync(new AudioSearchQuery(), CancellationToken.None);

        Assert.True(facets.Formats.TryGetValue("wav", out var wavCount));
        Assert.Equal(2, wavCount);
        Assert.True(facets.Tags.TryGetValue("facet-tag", out var tagCount));
        Assert.Equal(1, tagCount);
    }

    /// <summary>
    /// V1 封板优化回归（迁移 0003 + 索引化分组）：无过滤时 Tags 走全局直连、
    /// Formats 按裸列分组后应用层归一化键——与优化前的口径必须逐项一致。
    /// ① 全局 tag 计数 == 经 audio_files 连接的计数（含大小写混合扩展名合并 "wav"）；
    /// ② 有过滤（库维度）时仍走原 JOIN 路径，口径不变。
    /// </summary>
    [Fact]
    public async Task Facets_TagGlobalAndRawExtensionGrouping_MatchLegacySemantics()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 4);
        var meta = new MetadataService(database);
        var files = new AudioFileRepository(database);
        var all = await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 10), CancellationToken.None);
        await meta.SetTagsAsync(all[0].Id, new[] { new TagInput("glob-a"), new TagInput("glob-b") }, CancellationToken.None);
        await meta.SetTagsAsync(all[1].Id, new[] { new TagInput("glob-b") }, CancellationToken.None);

        // 大小写混合扩展名：归一化必须跨大小写合并（.WAV 与 .wav 同为 "wav"）。
        await using (var cmd = database.Connection.CreateCommand())
        {
            cmd.CommandText = "UPDATE audio_files SET extension = '.WAV' WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", all[2].Id);
            await cmd.ExecuteNonQueryAsync(CancellationToken.None);
        }

        var search = new AudioSearchService(database);

        var facets = await search.GetFacetsAsync(new AudioSearchQuery(), CancellationToken.None);
        Assert.Equal(1, facets.Tags["glob-a"]);
        Assert.Equal(2, facets.Tags["glob-b"]);
        Assert.True(facets.Formats.TryGetValue("wav", out var wavCount));
        Assert.Equal(4, wavCount);

        // 有库过滤 → 离开全局直连条件，走原 JOIN 路径；口径与上面一致。
        var scoped = await search.GetFacetsAsync(
            new AudioSearchQuery(LibraryIds: new[] { library.Id }), CancellationToken.None);
        Assert.Equal(1, scoped.Tags["glob-a"]);
        Assert.Equal(2, scoped.Tags["glob-b"]);
        Assert.True(scoped.Formats.TryGetValue("wav", out var scopedWav));
        Assert.Equal(4, scopedWav);
    }

    /// <summary>
    /// V1 封板优化回归（密集 FTS 前缀自适应计划）：命中密度高时走"名索引顺序 + FTS 成员判定"，
    /// 低时走原 FTS 驱动。两种计划的过滤、排序、keyset 翻页输出必须逐行一致：
    /// 与全量浏览参考序列比对，无缺口、无重复、顺序一致；升/降序均验证。
    /// </summary>
    [Fact]
    public async Task IndexDrivenFtsPage_DensePrefix_KeysetWalkMatchesReferenceOrder()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        // 40 个密集前缀（索引驱动）+ 3 个稀疏前缀（FTS 驱动）共处一库。
        await SeedAsync(database, 40, libraryId: "lib-dense", namePrefix: "sfx-");
        await SeedAsync(database, 3, libraryId: "lib-sparse", namePrefix: "rare-");

        var search = new AudioSearchService(database);

        // 参考序列：全量按名称升序（无文本过滤），筛出 sfx- 子集。
        var reference = await search.SearchAsync(new AudioSearchQuery(PageSize: 1000), CancellationToken.None);
        var expected = reference.Items
            .Where(i => i.FileName.StartsWith("sfx-", StringComparison.OrdinalIgnoreCase))
            .Select(i => i.Id)
            .ToList();
        Assert.Equal(40, expected.Count);

        foreach (var descending in new[] { false, true })
        {
            var walked = new List<string>();
            string? cursor = null;
            for (var guard = 0; guard < 64; guard++)
            {
                var page = await search.SearchAsync(
                    new AudioSearchQuery(Text: "sfx*", PageSize: 7, Descending: descending, Cursor: cursor),
                    CancellationToken.None);
                Assert.Equal(40, page.ApproxTotal);
                walked.AddRange(page.Items.Select(i => i.Id));
                cursor = page.NextCursor;
                if (cursor is null)
                {
                    break;
                }
            }

            // 走完必须自然结束（否则游标未推进），且序列与参考严格一致。
            Assert.Null(cursor);
            var projected = descending ? expected.AsEnumerable().Reverse() : expected.AsEnumerable();
            Assert.Equal(projected, walked);
        }

        // 稀疏前缀维持 FTS 驱动：3 条全部命中，顺序同样与参考一致。
        var sparse = await search.SearchAsync(new AudioSearchQuery(Text: "rare*", PageSize: 10), CancellationToken.None);
        Assert.Equal(3, sparse.Items.Count);
        Assert.Equal(3, sparse.ApproxTotal);
    }

    [Fact]
    public async Task BatchEdit_PartialFailure_CollectsFailuresAndKeepsOthers()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 2);
        var files = new AudioFileRepository(database);
        var all = await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 10), CancellationToken.None);

        var meta = new MetadataService(database);
        var result = await meta.BatchEditAsync(new[]
        {
            new AudioFileFieldEdit(all[0].Id, Description: "批量-A"),
            new AudioFileFieldEdit("af-does-not-exist", Description: "批量-B"),
        }, CancellationToken.None);

        Assert.Equal(2, result.Requested);
        Assert.Equal(1, result.Succeeded);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("af-does-not-exist", failure.AudioFileId);

        var details = await meta.GetDetailsAsync(all[0].Id, CancellationToken.None);
        Assert.Equal("批量-A", details!.Description);
    }

    [Fact]
    public async Task SetFavorite_MaintainsDenormalizedCopy()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 1);
        var files = new AudioFileRepository(database);
        var meta = new MetadataService(database);
        var id = (await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 1), CancellationToken.None))[0].Id;

        await meta.SetFavoriteAsync(id, true, CancellationToken.None);
        var row = await files.GetByIdAsync(id, CancellationToken.None);
        Assert.True(row!.Favorite);
        var details = await meta.GetDetailsAsync(id, CancellationToken.None);
        Assert.True(details!.Favorite);

        await meta.SetFavoriteAsync(id, false, CancellationToken.None);
        row = await files.GetByIdAsync(id, CancellationToken.None);
        Assert.False(row!.Favorite);
    }

    [Fact]
    public async Task Category_DuplicateNameRejected_DeleteUnlinksFiles()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 1);
        var files = new AudioFileRepository(database);
        var meta = new MetadataService(database);
        var id = (await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 1), CancellationToken.None))[0].Id;

        var newId = await meta.CreateCategoryAsync("自定义分类-X", null, null, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            meta.CreateCategoryAsync("自定义分类-X", null, null, CancellationToken.None));

        await meta.SetCategoryAsync(id, newId, CancellationToken.None);
        var details = await meta.GetDetailsAsync(id, CancellationToken.None);
        Assert.Equal("自定义分类-X", details!.CategoryName);

        await meta.DeleteCategoryAsync(newId, CancellationToken.None);
        details = await meta.GetDetailsAsync(id, CancellationToken.None);
        Assert.Null(details!.CategoryId);
        Assert.NotNull(await files.GetByIdAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task Tags_MergeCaseInsensitive_AndKeepSource()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        var library = await SeedAsync(database, 1);
        var files = new AudioFileRepository(database);
        var meta = new MetadataService(database);
        var id = (await files.QueryListItemsAsync(new AudioListItemQuery(library.Id, Limit: 1), CancellationToken.None))[0].Id;

        await meta.SetTagsAsync(id, new[] { new TagInput("Wrench") }, CancellationToken.None);
        await meta.SetTagsAsync(id, new[] { new TagInput("wrench") }, CancellationToken.None);

        var details = await meta.GetDetailsAsync(id, CancellationToken.None);
        var tag = Assert.Single(details!.Tags);
        Assert.Equal("Wrench", tag.Name);

        await meta.SetTagsAsync(id, new[] { new TagInput("ai-guess", MetaSource.Ai) }, CancellationToken.None);
        details = await meta.GetDetailsAsync(id, CancellationToken.None);
        Assert.Equal(MetaSource.Ai, Assert.Single(details!.Tags).Source);
    }

    [Fact]
    public async Task CountSearch_UnfilteredAndBroadPrefix_UsesCorrectTotals()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        await SeedAsync(database, 7, namePrefix: "door-");
        var search = new AudioSearchService(database);

        Assert.Equal(7, await search.CountAsync(new AudioSearchQuery(), CancellationToken.None));
        Assert.Equal(7, await search.CountAsync(new AudioSearchQuery(Text: "door*"), CancellationToken.None));
        Assert.Equal(0, await search.CountAsync(new AudioSearchQuery(Text: "no-such-token"), CancellationToken.None));
    }

    [Fact]
    public async Task GlobalNameIndex_KeysetPagesAcrossLibrariesWithoutGaps()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        await SeedAsync(database, 4, libraryId: "lib-left", namePrefix: "shared-");
        await SeedAsync(database, 4, libraryId: "lib-right", namePrefix: "shared-");
        var search = new AudioSearchService(database);

        var all = new List<string>();
        string? cursor = null;
        do
        {
            var page = await search.SearchAsync(new AudioSearchQuery(PageSize: 3, Cursor: cursor), CancellationToken.None);
            all.AddRange(page.Items.Select(item => item.Id));
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal(8, all.Count);
        Assert.Equal(8, all.Distinct(StringComparer.Ordinal).Count());
        await using var cmd = database.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='ix_audio_files_global_name'";
        Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task CountSearch_WithTagFilters_MatchesExactIntersectionSemantics()
    {
        using var db = TestDatabase.Create();
        await using var database = db.Open();
        await SeedAsync(database, 3);
        var files = new AudioFileRepository(database);
        var meta = new MetadataService(database);
        var all = await files.QueryListItemsAsync(new AudioListItemQuery("lib-seed", Limit: 10), CancellationToken.None);

        await meta.SetTagsAsync(all[0].Id, new[] { new TagInput("alpha"), new TagInput("beta") }, CancellationToken.None);
        await meta.SetTagsAsync(all[1].Id, new[] { new TagInput("alpha") }, CancellationToken.None);
        await meta.SetFavoriteAsync(all[0].Id, true, CancellationToken.None);

        var search = new AudioSearchService(database);

        // 单标签交集 + 收藏过滤：只剩第一个文件。
        Assert.Equal(1, await search.CountAsync(
            new AudioSearchQuery(TagNames: new[] { "alpha" }, Favorite: true), CancellationToken.None));
        // 双标签 AND：只有第一个文件。
        Assert.Equal(1, await search.CountAsync(
            new AudioSearchQuery(TagNames: new[] { "alpha", "beta" }), CancellationToken.None));
        // 不存在于清单中的组合：0。
        Assert.Equal(0, await search.CountAsync(
            new AudioSearchQuery(TagNames: new[] { "alpha", "gamma" }), CancellationToken.None));
        // 用户维度（收藏）与计数口径一致。
        Assert.Equal(1, await search.CountAsync(new AudioSearchQuery(Favorite: true), CancellationToken.None));

        // 列表页与计数一致。
        var page = await search.SearchAsync(
            new AudioSearchQuery(TagNames: new[] { "alpha", "beta" }, PageSize: 10), CancellationToken.None);
        Assert.Single(page.Items);
        Assert.Equal(1, page.ApproxTotal);
    }

    // ---------------- 辅助 ----------------

    private static async Task<SoundLibrary> SeedAsync(
        SqliteDatabase database, int count, string libraryId = "lib-seed", string namePrefix = "sfx")
    {
        var libraries = new LibraryRepository(database);
        var library = TestData.NewLibrary(libraryId, $"D:\\SynthLibs\\{libraryId}");
        await libraries.InsertAsync(library, CancellationToken.None);

        var files = new List<AudioFile>(count);
        for (var i = 0; i < count; i++)
        {
            // subDirectory 用库 ID 区分，保证不同库的合成路径互不冲突（ux_audio_files_path）。
            files.Add(TestData.NewAudioFile(
                libraryId,
                $"{namePrefix}{i:0000}.wav",
                fileSize: 1000 + i,
                durationMs: 1000 + (i * 1500),
                subDirectory: libraryId));
        }

        await new AudioFileRepository(database).InsertBatchAsync(files, CancellationToken.None);
        return library;
    }
}
