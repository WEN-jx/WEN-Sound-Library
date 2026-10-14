using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Rename;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Core.Search;
using WENSoundLibrary.Integration.Tests.Utilities;

namespace WENSoundLibrary.Integration.Tests.Rename;

/// <summary>
/// RenameEngine 测试夹具（SYNTHETIC DATA）：临时目录 + 合成 WAV + 扫描入库。
/// </summary>
internal sealed class RenameTestFixture : IAsyncDisposable
{
    private RenameTestFixture(string root, SqliteDatabase db, SoundLibrary library, IReadOnlyList<AudioFile> files)
    {
        Root = root;
        Db = db;
        LibraryId = library.Id;
        Files = files;
        Files2 = new AudioFileRepository(db);
        History = new HistoryRepository(db);
        Search = new AudioSearchService(db);
        Meta = new MetadataRepository(db);
        Engine = new RenameEngine(db);
    }

    public string Root { get; }

    public SqliteDatabase Db { get; }

    public string LibraryId { get; }

    public IReadOnlyList<AudioFile> Files { get; }

    public AudioFileRepository Files2 { get; }

    public HistoryRepository History { get; }

    public AudioSearchService Search { get; }

    public MetadataRepository Meta { get; }

    public RenameEngine Engine { get; }

    public static async Task<RenameTestFixture> CreateAsync(string tag)
    {
        var root = Path.Combine(Path.GetTempPath(), "wensl-rename-tests-" + tag + "-" + Guid.CreateVersion7().ToString("N"));
        var libraryRoot = Path.Combine(root, "library");
        Directory.CreateDirectory(libraryRoot);
        var db = await SqliteDatabase.OpenAsync(Path.Combine(root, "library.db"), null, CancellationToken.None);

        var service = new LibraryService(db);
        var addResult = await service.AddLibraryAsync(libraryRoot, "测试库", CancellationToken.None);
        if (!addResult.IsSuccess)
        {
            throw new InvalidOperationException(addResult.Error?.ToString() ?? "add library failed");
        }

        TestWavWriter.WriteSeries(libraryRoot, "src", 2, seconds: 0.05);
        var scanner = new LibraryScanner(db, _ => true);
        var report = await scanner.ScanAsync(
            new ScanOptions(addResult.Value!.Id), new NoopProgress(), CancellationToken.None);
        if (!report.Completed || report.Added != 2)
        {
            throw new InvalidOperationException($"fixture scan failed: added={report.Added}");
        }

        var files = new List<AudioFile>();
        var repo = new AudioFileRepository(db);
        foreach (var path in Directory.GetFiles(libraryRoot).OrderBy(p => p, StringComparer.Ordinal))
        {
            var file = await repo.GetByPathAsync(path, CancellationToken.None);
            if (file is not null)
            {
                files.Add(file);
            }
        }

        return new RenameTestFixture(root, db, addResult.Value!, files);
    }

    public RenamePlan Plan(RenamePreview preview, string batchId)
        => new(batchId, LibraryId, preview.Items.Any(i => i.IsPhysical), "{pattern}", preview.Items, "tester");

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
