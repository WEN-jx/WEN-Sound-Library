using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Backup;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

var root = Path.Combine(Path.GetTempPath(), "wensl-repro-" + Guid.CreateVersion7().ToString("N"));
Directory.CreateDirectory(root);
var dbPath = Path.Combine(root, "library.db");
var backupPath = Path.Combine(root, "chain.db");

// 1. 建库 + 数据 + 备份（模拟测试 step1）
await using (var db = await SqliteDatabase.OpenAsync(dbPath))
{
    var library = TestDataShim.NewLibrary();
    await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
    await new AudioFileRepository(db).InsertBatchAsync(
        [TestDataShim.NewAudioFile(library.Id, "chain-001.wav")], CancellationToken.None);
    await new BackupService(db).CreateBackupAsync(backupPath, CancellationToken.None);
}

// 2. 变更数据（模拟测试 step2）
await using (var db = await SqliteDatabase.OpenAsync(dbPath))
{
    var files = new AudioFileRepository(db);
    var seeded = await files.GetByPathAsync("D:\\SynthLibs\\Main\\chain-001.wav", CancellationToken.None);
    await files.UpdateStateAsync(seeded!.Id, AudioFileState.Missing, 9, ct: CancellationToken.None);
}

// 3. 校验 + 恢复（模拟测试 step3），逐步探测文件锁
await using (var db = await SqliteDatabase.OpenAsync(dbPath))
{
    var service = new BackupService(db);
    var verify = await service.VerifyBackupAsync(backupPath, CancellationToken.None);
    Console.WriteLine($"verify valid={verify.Valid} err={verify.Error}");

    // 探测 A：恢复前能否 Move 一个临时文件覆盖主库？
    var probe = dbPath + ".probe";
    File.Copy(backupPath, probe, overwrite: true);
    try
    {
        File.Move(probe, dbPath, overwrite: true);
        Console.WriteLine("PROBE-A(before-close): Move OK");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"PROBE-A(before-close): {ex.GetType().Name}: {ex.Message}");
        File.Delete(probe);
    }

    try
    {
        await service.RestoreBackupAsync(backupPath, CancellationToken.None);
        Console.WriteLine("RESTORE: OK");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"RESTORE: {ex.GetType().Name}: {ex.Message}");
    }
}

// 4. 重开库核对
await using (var reopened = await SqliteDatabase.OpenAsync(dbPath))
{
    var files = new AudioFileRepository(reopened);
    var restored = await files.GetByPathAsync("D:\\SynthLibs\\Main\\chain-001.wav", CancellationToken.None);
    Console.WriteLine($"reopened: restored={(restored is null ? "null" : restored.State.ToString())}");
}

Directory.Delete(root, true);

// 测试数据助手（与 TestData 等价的最小复刻）
static class TestDataShim
{
    public static SoundLibrary NewLibrary() => new(
        Id: "lib-repro",
        Name: "复现库",
        RootPath: "D:\\SynthLibs\\Repro",
        VolumeId: null,
        IsRemoved: false,
        CreatedAtMs: 1,
        UpdatedAtMs: 1,
        LastScanAtMs: null);

    public static AudioFile NewAudioFile(string libraryId, string fileName) => new(
        Id: "af-" + Guid.CreateVersion7().ToString("N")[..8],
        LibraryId: libraryId,
        Path: "D:\\SynthLibs\\Main\\" + fileName,
        FileName: fileName,
        Extension: ".wav",
        FileSize: 1024,
        ModifiedTimeMs: 1_700_000_100_000,
        DurationMs: 5000,
        SampleRate: 48000,
        Channels: 2,
        BitDepth: 16,
        Bitrate: 1536000,
        Codec: "pcm",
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
        FirstSeenAtMs: 1,
        UpdatedAtMs: 1,
        LastSeenScanId: null);
}
