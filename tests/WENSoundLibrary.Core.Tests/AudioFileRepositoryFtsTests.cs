namespace WENSoundLibrary.Core.Tests;

/// <summary>
/// FTS5 索引维护测试：插入后可按文件名命中；文本变更（描述/显示名/标签）后
/// "delete 旧行 + 插新行"正确生效——旧词不再命中、新词命中。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class AudioFileRepositoryFtsTests
{
    [Fact]
    public async Task Fts_AfterInsert_MatchesFileName()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);

        var file = TestData.NewAudioFile("lib-1", "explosion.wav");
        await repo.InsertBatchAsync([file], CancellationToken.None);

        Assert.Equal(1L, await MatchCountAsync(db.Connection, "explosion"));
        Assert.Equal(0L, await MatchCountAsync(db.Connection, "whoosh"));
    }

    [Fact]
    public async Task Fts_AfterDescriptionSet_MatchesNewTerm()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);
        var file = TestData.NewAudioFile("lib-1", "impact.wav");
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var metadata = new MetadataRepository(db);
        await metadata.SetDescriptionAsync(file.Id, "big metal boom", MetaSource.User, 1, CancellationToken.None);

        Assert.Equal(1L, await MatchCountAsync(db.Connection, "boom"));
        Assert.Equal(1L, await MatchCountAsync(db.Connection, "metal"));
        Assert.Equal(1L, await MatchCountAsync(db.Connection, "impact")); // 原文件名词仍在
    }

    [Fact]
    public async Task Fts_AfterDisplayNameSet_MatchesNewTerm()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);
        var file = TestData.NewAudioFile("lib-1", "a001.wav");
        await repo.InsertBatchAsync([file], CancellationToken.None);

        await new MetadataRepository(db).SetDisplayNameAsync(file.Id, "Distant Thunder", MetaSource.User, 1, CancellationToken.None);

        Assert.Equal(1L, await MatchCountAsync(db.Connection, "thunder"));
        Assert.Equal(1L, await MatchCountAsync(db.Connection, "distant"));
    }

    [Fact]
    public async Task Fts_AfterTagsRemoved_OldTermsNoLongerMatch()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);
        var file = TestData.NewAudioFile("lib-1", "b002.wav");
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var metadata = new MetadataRepository(db);
        await metadata.SetTagsAsync(file.Id, [new TagInput("metal"), new TagInput("impact")], CancellationToken.None);
        Assert.Equal(1L, await MatchCountAsync(db.Connection, "impact"));

        // 全量替换标签：'impact' 应从 FTS 中消失（验证 'delete' 命令按 rowid 删除旧行）。
        await metadata.SetTagsAsync(file.Id, [new TagInput("glass")], CancellationToken.None);

        Assert.Equal(0L, await MatchCountAsync(db.Connection, "impact"));
        Assert.Equal(1L, await MatchCountAsync(db.Connection, "glass"));
    }

    [Fact]
    public async Task Fts_AfterBatchRefresh_UpdatesAllIds()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var repo = new AudioFileRepository(db);
        await SeedLibraryAsync(db);
        var metadata = new MetadataRepository(db);

        var f1 = TestData.NewAudioFile("lib-1", "c001.wav");
        var f2 = TestData.NewAudioFile("lib-1", "c002.wav");
        await repo.InsertBatchAsync([f1, f2], CancellationToken.None);
        await metadata.SetNotesAsync(f1.Id, "water", MetaSource.User, 1, CancellationToken.None);
        await metadata.SetNotesAsync(f2.Id, "fire", MetaSource.User, 1, CancellationToken.None);

        await repo.RefreshFtsAsync([f1.Id, f2.Id], CancellationToken.None);

        Assert.Equal(1L, await MatchCountAsync(db.Connection, "water"));
        Assert.Equal(1L, await MatchCountAsync(db.Connection, "fire"));
    }

    private static async Task<long> MatchCountAsync(SqliteConnection connection, string term)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM files_fts WHERE files_fts MATCH $t";
        cmd.Parameters.AddWithValue("$t", term);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task SeedLibraryAsync(IDatabase db)
    {
        var libraries = new LibraryRepository(db);
        await libraries.InsertAsync(TestData.NewLibrary("lib-1", "D:\\SynthLibs\\Main"), CancellationToken.None);
    }
}
