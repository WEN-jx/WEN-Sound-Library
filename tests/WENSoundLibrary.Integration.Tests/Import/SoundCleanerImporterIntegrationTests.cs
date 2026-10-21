using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Import;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Integration.Tests.Scan;
using Xunit;

namespace WENSoundLibrary.Integration.Tests.Import;

/// <summary>
/// Sound Cleaner 导入集成测试（SYNTHETIC DATA）：
/// 真实临时 SQLite 源库 + 真实迁移后的 WEN 目标库，验证只读、跳过已存在、状态/元数据映射和 folders 投影。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class SoundCleanerImporterIntegrationTests
{
    [Fact]
    public async Task PreviewAndImport_ReadOnly_CopiesMetadataSkipsDuplicatesAndRebuildsFolders()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var targetLibrary = await AddTargetLibraryAsync(db, harness.LibraryRoot);

        var existingPath = Path.Combine(harness.LibraryRoot, "existing.wav");
        await InsertExistingAsync(db, targetLibrary.Id, existingPath);

        var otherRoot = Path.Combine(harness.Root, "other");
        var newPath = Path.Combine(harness.LibraryRoot, "new.wav");
        var missingPath = Path.Combine(harness.LibraryRoot, "missing.wav");
        var deletedPath = Path.Combine(harness.LibraryRoot, "deleted.wav");
        var otherPath = Path.Combine(otherRoot, "sub", "other.wav");
        var sourcePath = Path.Combine(harness.Root, "wensoundcleaner.db");
        await CreateSourceAsync(
            sourcePath, harness.LibraryRoot, otherRoot,
            existingPath, newPath, missingPath, deletedPath, otherPath);

        var sourceHashBefore = SHA256.HashData(await File.ReadAllBytesAsync(sourcePath));
        var importer = new SoundCleanerImporter(db);

        var preview = await importer.PreviewAsync(sourcePath, CancellationToken.None);
        Assert.Equal(2, preview.Libraries.Count);
        Assert.Equal(5, preview.TotalFiles);
        Assert.Equal(targetLibrary.Id, preview.Libraries[0].TargetLibraryId);
        Assert.Null(preview.Libraries[1].TargetLibraryId);

        var progress = new CollectingProgress();
        var report = await importer.ImportAsync(sourcePath, progress, CancellationToken.None);

        Assert.Equal(1, report.LibrariesCreated);
        Assert.Equal(1, report.LibrariesReused);
        Assert.Equal(3, report.FilesImported);
        Assert.Equal(2, report.FilesSkipped);
        Assert.Equal(0, report.FilesFailed);
        Assert.Empty(report.Errors);
        Assert.NotEmpty(progress.Values);

        // 源库主文件必须保持不变（只读打开，不写 Sound Cleaner）。
        var sourceHashAfter = SHA256.HashData(await File.ReadAllBytesAsync(sourcePath));
        Assert.Equal(sourceHashBefore, sourceHashAfter);

        var files = new AudioFileRepository(db);
        var existing = await files.GetByPathAsync(existingPath, CancellationToken.None);
        Assert.NotNull(existing);
        Assert.Equal(ProbeStatus.Ok, existing!.ProbeStatus); // 原记录未被导入覆盖

        var imported = await files.GetByPathAsync(newPath, CancellationToken.None);
        Assert.NotNull(imported);
        Assert.Equal(targetLibrary.Id, imported!.LibraryId);
        Assert.Equal(AudioFileState.Known, imported.State);
        Assert.Equal(ProbeStatus.Ok, imported.ProbeStatus);
        Assert.Equal(1500, imported.DurationMs);
        Assert.Equal(44100, imported.SampleRate);
        Assert.Equal(16, imported.BitDepth);
        Assert.Equal(2, imported.Channels);
        Assert.Equal(1411, imported.Bitrate);
        Assert.Equal("WAV", imported.Codec);
        Assert.Equal(new string('a', 64), imported.ContentHash);
        Assert.Equal(HashStatus.Computed, imported.HashStatus);

        var missing = await files.GetByPathAsync(missingPath, CancellationToken.None);
        Assert.NotNull(missing);
        Assert.Equal(AudioFileState.Missing, missing!.State);
        Assert.Equal(ProbeStatus.Failed, missing.ProbeStatus);
        Assert.Equal(2000, missing.DurationMs);

        Assert.Null(await files.GetByPathAsync(deletedPath, CancellationToken.None));

        var otherLibrary = await new LibraryRepository(db)
            .GetByRootPathAsync(Path.TrimEndingDirectorySeparator(Path.GetFullPath(otherRoot)), CancellationToken.None);
        Assert.NotNull(otherLibrary);
        Assert.Equal(1, await files.CountByLibraryAsync(otherLibrary!.Id, CancellationToken.None));

        // folders 投影：根目录 3 个文件（已有 + 新 + 缺失），缺失 1 个。
        var folders = new FolderRepository(db);
        var rootFolders = await folders.GetChildrenAsync(targetLibrary.Id, null, CancellationToken.None);
        var root = Assert.Single(rootFolders);
        Assert.Equal(harness.LibraryRoot, root.Path);
        Assert.Equal(3, root.FileCount);
        Assert.Equal(1, root.MissingFileCount);

        var otherRootFolders = await folders.GetChildrenAsync(otherLibrary.Id, null, CancellationToken.None);
        var otherRootFolder = Assert.Single(otherRootFolders);
        Assert.Equal(otherRoot, otherRootFolder.Path);
        var otherSubFolders = await folders.GetChildrenAsync(otherLibrary.Id, otherRoot, CancellationToken.None);
        var sub = Assert.Single(otherSubFolders);
        Assert.Equal("sub", sub.Name);
        Assert.Equal(1, sub.FileCount);
    }

    // ---------- 辅助 ----------

    private static async Task<SoundLibrary> AddTargetLibraryAsync(SqliteDatabase db, string root)
    {
        var result = await new LibraryService(db).AddLibraryAsync(root, "目标库", CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return result.Value!;
    }

    private static async Task InsertExistingAsync(SqliteDatabase db, string libraryId, string path)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var file = new AudioFile(
            Id: Ids.NewId(),
            LibraryId: libraryId,
            Path: path,
            FileName: Path.GetFileName(path),
            Extension: ".wav",
            FileSize: 100,
            ModifiedTimeMs: now,
            DurationMs: 1000,
            SampleRate: 48000,
            Channels: 1,
            BitDepth: 24,
            Bitrate: 1152,
            Codec: "PCM",
            EmbeddedMetaJson: null,
            ProbeStatus: ProbeStatus.Ok,
            ProbeError: null,
            ContentHash: null,
            HashStatus: HashStatus.Pending,
            HashedAtMs: null,
            PlatformAssetId: null,
            PlatformSyncState: PlatformSyncState.NotRegistered,
            Favorite: false,
            State: AudioFileState.Known,
            FtsRowid: 0,
            FirstSeenAtMs: now,
            UpdatedAtMs: now,
            LastSeenScanId: null);
        await new AudioFileRepository(db).InsertBatchAsync([file], CancellationToken.None);
    }

    private static async Task CreateSourceAsync(
        string path,
        string libraryRoot,
        string otherRoot,
        string existingPath,
        string newPath,
        string missingPath,
        string deletedPath,
        string otherPath)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
        await using var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync();

        await using (var schema = connection.CreateCommand())
        {
            schema.CommandText = """
                CREATE TABLE Libraries (
                    Id         INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name       TEXT NOT NULL,
                    RootPath   TEXT NOT NULL,
                    CreatedTime TEXT NOT NULL,
                    UpdatedTime TEXT NOT NULL
                );
                CREATE TABLE Files (
                    Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                    LibraryId    INTEGER NOT NULL,
                    FullPath     TEXT NOT NULL COLLATE NOCASE,
                    Filename     TEXT NOT NULL,
                    Extension    TEXT NOT NULL,
                    FileSize     INTEGER NOT NULL,
                    ModifiedTime TEXT NOT NULL,
                    Duration     REAL NULL,
                    SampleRate   INTEGER NULL,
                    BitDepth     INTEGER NULL,
                    Channels     INTEGER NULL,
                    Format       TEXT NULL,
                    FileHash     TEXT NULL,
                    Status       TEXT NOT NULL DEFAULT 'ACTIVE',
                    CreatedTime  TEXT NOT NULL,
                    UpdatedTime  TEXT NOT NULL,
                    Bitrate      INTEGER NULL
                );
                """;
            await schema.ExecuteNonQueryAsync();
        }

        long lib1;
        long lib2;
        await using (var insertLibrary = connection.CreateCommand())
        {
            insertLibrary.CommandText =
                "INSERT INTO Libraries (Name, RootPath, CreatedTime, UpdatedTime) " +
                "VALUES ($n, $r, $c, $u); SELECT last_insert_rowid();";
            insertLibrary.Parameters.AddWithValue("$n", "测试库");
            insertLibrary.Parameters.AddWithValue("$r", libraryRoot);
            insertLibrary.Parameters.AddWithValue("$c", "2026-10-21 00:00:00.000");
            insertLibrary.Parameters.AddWithValue("$u", "2026-10-21 00:00:00.000");
            lib1 = (long)(await insertLibrary.ExecuteScalarAsync())!;

            insertLibrary.Parameters["$n"].Value = "另一个库";
            insertLibrary.Parameters["$r"].Value = otherRoot;
            lib2 = (long)(await insertLibrary.ExecuteScalarAsync())!;
        }

        await InsertFileAsync(connection, lib1, existingPath, "ACTIVE", 1.5, 44100, 16, 2, "WAV", new string('b', 64), 1411);
        await InsertFileAsync(connection, lib1, newPath, "ACTIVE", 1.5, 44100, 16, 2, "WAV", new string('a', 64), 1411);
        await InsertFileAsync(connection, lib1, missingPath, "MISSING", 2.0, null, null, null, null, null, null);
        await InsertFileAsync(connection, lib1, deletedPath, "DELETED", null, null, null, null, null, null, null);
        await InsertFileAsync(connection, lib1, newPath, "ACTIVE", 1.5, 44100, 16, 2, "WAV", new string('c', 64), 1411);
        await InsertFileAsync(connection, lib2, otherPath, "ACTIVE", 0.5, 48000, 24, 1, "WAV", null, 1152);
    }

    private static async Task InsertFileAsync(
        SqliteConnection connection,
        long libraryId,
        string path,
        string status,
        double? duration,
        int? sampleRate,
        int? bitDepth,
        int? channels,
        string? format,
        string? hash,
        int? bitrate)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Files
                (LibraryId, FullPath, Filename, Extension, FileSize, ModifiedTime,
                 Duration, SampleRate, BitDepth, Channels, Format, FileHash, Status,
                 CreatedTime, UpdatedTime, Bitrate)
            VALUES
                ($l, $p, $f, $e, $s, $m, $d, $sr, $bd, $ch, $fmt, $h, $st,
                 $c, $u, $br)
            """;
        cmd.Parameters.AddWithValue("$l", libraryId);
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$f", Path.GetFileName(path));
        cmd.Parameters.AddWithValue("$e", Path.GetExtension(path));
        cmd.Parameters.AddWithValue("$s", 1234L);
        cmd.Parameters.AddWithValue("$m", "2026-10-21 01:02:03.000");
        cmd.Parameters.AddWithValue("$d", (object?)duration ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sr", (object?)sampleRate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bd", (object?)bitDepth ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ch", (object?)channels ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fmt", (object?)format ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$h", (object?)hash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$st", status);
        cmd.Parameters.AddWithValue("$c", "2026-10-21 00:00:00.000");
        cmd.Parameters.AddWithValue("$u", "2026-10-21 00:00:00.000");
        cmd.Parameters.AddWithValue("$br", (object?)bitrate ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class CollectingProgress : IProgress<SoundCleanerImportProgress>
    {
        public List<SoundCleanerImportProgress> Values { get; } = [];

        public void Report(SoundCleanerImportProgress value) => Values.Add(value);
    }
}
