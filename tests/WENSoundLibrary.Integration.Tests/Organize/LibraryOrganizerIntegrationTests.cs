using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Organize;
using WENSoundLibrary.Core.Rename;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Core.Tags;
using WENSoundLibrary.Integration.Tests.Scan;
using WENSoundLibrary.Integration.Tests.Utilities;
using Xunit;

namespace WENSoundLibrary.Integration.Tests.Organize;

/// <summary>
/// 库整理端到端测试：真实临时目录 + 合成 WAV + 真实 SQLite。
/// 覆盖：相似文件夹聚类、UCS 命名预览、分类写入、显示名/物理重命名边界。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class LibraryOrganizerIntegrationTests
{
    [Fact]
    public async Task Analyze_FindsDuplicateFoldersAndBuildsUcsPreview()
    {
        await using var fixture = await OrganizerFixture.CreateAsync("analyze");

        var analysis = await fixture.Organizer.AnalyzeAsync(fixture.LibraryId, CancellationToken.None);

        Assert.True(analysis.SimilarFolderGroups >= 2, analysis.Summary);
        var magic = analysis.FolderGroups.First(g => g.SuggestedName.Contains("Magic Cartoon", StringComparison.OrdinalIgnoreCase));
        Assert.True(magic.IsSimilar);
        Assert.Equal(2, magic.FolderCount);
        Assert.Equal("MAG", magic.Category.CatId);

        var file = analysis.Files.First(f => f.FileName.Contains("Bell", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("MAG", file.Category.CatId);
        Assert.StartsWith("MAG_Magic_", file.NewFileName);
        Assert.Contains("_Cartoon_", file.NewFileName);
        Assert.EndsWith("_03.wav", file.NewFileName);
        Assert.True(file.CanSelect);
    }

    [Fact]
    public async Task Apply_DisplayNamesAndCategories_DoesNotTouchOriginalPaths()
    {
        await using var fixture = await OrganizerFixture.CreateAsync("apply-display");
        var analysis = await fixture.Organizer.AnalyzeAsync(fixture.LibraryId, CancellationToken.None);
        var target = analysis.Files.First(f => f.FileName.Contains("Bell", StringComparison.OrdinalIgnoreCase));

        var result = await fixture.Organizer.ApplyAsync(
            analysis,
            new OrganizeApplyOptions(
                ApplyNaming: true,
                ChangePhysicalFile: false,
                ApplyCategories: true,
                ApplyLibraryName: false,
                NewLibraryName: null),
            selectedAudioFileIds: new HashSet<string>(StringComparer.Ordinal) { target.AudioFileId },
            CancellationToken.None);

        Assert.True(result.Renamed >= 1, result.Summary + " " + string.Join(" | ", result.Errors));
        Assert.True(result.Categorized >= 1, result.Summary);
        Assert.True(File.Exists(target.Path), "显示名重命名不应移动磁盘文件");

        var details = await fixture.Metadata.GetDetailsAsync(target.AudioFileId, CancellationToken.None);
        Assert.NotNull(details);
        Assert.StartsWith("MAG_Magic_", details!.DisplayName);
        Assert.Equal("Magic", details.CategoryName);

        var categories = await fixture.Metadata.ListCategoriesAsync(CancellationToken.None);
        Assert.Contains(categories, c => c.Name == "Magic" && c.UcsCatId == "MAG");
    }

    [Fact]
    public async Task Apply_PhysicalRename_MovesFileButKeepsFolder()
    {
        await using var fixture = await OrganizerFixture.CreateAsync("apply-physical");
        var analysis = await fixture.Organizer.AnalyzeAsync(fixture.LibraryId, CancellationToken.None);
        var target = analysis.Files.First(f => f.FileName.Contains("Liquid", StringComparison.OrdinalIgnoreCase));
        var oldPath = target.Path;
        var folder = Path.GetDirectoryName(oldPath)!;

        var result = await fixture.Organizer.ApplyAsync(
            analysis,
            new OrganizeApplyOptions(
                ApplyNaming: true,
                ChangePhysicalFile: true,
                ApplyCategories: false,
                ApplyLibraryName: false,
                NewLibraryName: null),
            selectedAudioFileIds: new HashSet<string>(StringComparer.Ordinal) { target.AudioFileId },
            CancellationToken.None);

        Assert.True(result.Renamed >= 1, result.Summary + " " + string.Join(" | ", result.Errors));
        Assert.False(File.Exists(oldPath));
        var moved = await fixture.AudioFiles.GetByIdAsync(target.AudioFileId, CancellationToken.None);
        Assert.NotNull(moved);
        Assert.NotEqual(oldPath, moved!.Path);
        Assert.True(File.Exists(moved.Path));
        Assert.True(Directory.Exists(folder), "只重命名文件，不应删除或移动文件夹");
    }

    [Fact]
    public async Task RenameLibrary_OnlyChangesDisplayName()
    {
        await using var fixture = await OrganizerFixture.CreateAsync("library-name");
        var before = await fixture.Libraries.GetByIdAsync(fixture.LibraryId, CancellationToken.None);

        var result = await fixture.LibraryService.RenameLibraryAsync(
            fixture.LibraryId, "魔法元素 第二卷", CancellationToken.None);

        Assert.True(result.IsSuccess);
        var after = await fixture.Libraries.GetByIdAsync(fixture.LibraryId, CancellationToken.None);
        Assert.Equal("魔法元素 第二卷", after!.Name);
        Assert.Equal(before!.RootPath, after.RootPath);
        Assert.True(Directory.Exists(after.RootPath));
    }

    private sealed class OrganizerFixture : IAsyncDisposable
    {
        private OrganizerFixture(
            string root,
            SqliteDatabase db,
            string libraryId,
            LibraryOrganizer organizer,
            MetadataService metadata,
            LibraryService libraryService,
            LibraryRepository libraries,
            AudioFileRepository audioFiles)
        {
            Root = root;
            Db = db;
            LibraryId = libraryId;
            Organizer = organizer;
            Metadata = metadata;
            LibraryService = libraryService;
            Libraries = libraries;
            AudioFiles = audioFiles;
        }

        public string Root { get; }
        public SqliteDatabase Db { get; }
        public string LibraryId { get; }
        public LibraryOrganizer Organizer { get; }
        public MetadataService Metadata { get; }
        public LibraryService LibraryService { get; }
        public LibraryRepository Libraries { get; }
        public AudioFileRepository AudioFiles { get; }

        public static async Task<OrganizerFixture> CreateAsync(string tag)
        {
            var harness = ScanTestHarness.Create();
            var db = await harness.OpenDatabaseAsync();
            var root = harness.LibraryRoot;

            var magicA = Path.Combine(root, "Glued Designed", "MAGIC CARTOON");
            var magicB = Path.Combine(root, "Separated Designed", "MAGIC CARTOON");
            var liquidA = Path.Combine(root, "Glued Source", "Liquid");
            var liquidB = Path.Combine(root, "Separated Source", "Liquid");
            var others = Path.Combine(root, "Separated Source", "Others");

            TestWavWriter.Write(Path.Combine(magicA, "MAGIC CARTOON Bell, Small, Arpeggio x3.wav"), seconds: 0.02);
            TestWavWriter.Write(Path.Combine(magicA, "MAGIC CARTOON Buff, Activation, High.wav"), seconds: 0.02);
            TestWavWriter.Write(Path.Combine(magicB, "MAGIC CARTOON Spell, Explosion, Long.wav"), seconds: 0.02);
            TestWavWriter.Write(Path.Combine(liquidA, "Liquid Drip 07.wav"), seconds: 0.02);
            TestWavWriter.Write(Path.Combine(liquidB, "Liquid Splash, Small.wav"), seconds: 0.02);
            TestWavWriter.Write(Path.Combine(others, "Designed Whoosh, Soft.wav"), seconds: 0.02);

            var libraryService = new LibraryService(db, _ => true);
            var added = await libraryService.AddLibraryAsync(root, "Magic Elements Volume 2", CancellationToken.None);
            if (!added.IsSuccess)
            {
                throw new InvalidOperationException(added.Error?.Message ?? "add library failed");
            }

            var scanner = new LibraryScanner(db, _ => true);
            var report = await scanner.ScanAsync(new ScanOptions(added.Value!.Id), new NoopProgress(), CancellationToken.None);
            if (!report.Completed || report.Added != 6)
            {
                throw new InvalidOperationException($"fixture scan failed: added={report.Added}, errors={report.Errors}");
            }

            var metadata = new MetadataService(db);
            var organizer = new LibraryOrganizer(db, metadata, libraryService, new RenameEngine(db));
            return new OrganizerFixture(
                harness.Root,
                db,
                added.Value.Id,
                organizer,
                metadata,
                libraryService,
                new LibraryRepository(db),
                new AudioFileRepository(db));
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private sealed class NoopProgress : IProgress<ScanProgress>
        {
            public void Report(ScanProgress value)
            {
            }
        }
    }
}
