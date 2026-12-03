using System.Security.Cryptography;
using System.Text.Json;
using WENSoundLibrary.Core.Backup;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>
/// BackupService：create → verify → restore 全链路（临时目录）。
/// 说明：备份服务属于 Backup 模块，按施工单测试路径约束与 Platform 阶段测试同置 Platform 目录。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class BackupServiceTests
{
    [Fact]
    public async Task CreateBackupAsync_ProducesDatabaseAndManifest()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        await new AudioFileRepository(db).InsertBatchAsync(
            [TestData.NewAudioFile(library.Id, "backup-001.wav")], CancellationToken.None);
        var service = new BackupService(db);
        var target = Path.Combine(test.Root, "out", "backup.db");

        var manifest = await service.CreateBackupAsync(target, CancellationToken.None);

        Assert.True(File.Exists(target));
        Assert.True(File.Exists(target + BackupService.ManifestSuffix));
        Assert.Equal(1L, manifest.AudioFileCount);
        Assert.Equal(1L, manifest.LibraryCount);
        // 断言"备份清单记录的是当前应用版本"，而不是写死某个号：
        // 写死会让每次发版都必须改测试，而改测试是发版时最不该分心的事。
        Assert.Equal(PlatformConstants.AppVersion, manifest.AppVersion);
        Assert.Equal("0003", manifest.SchemaVersion);

        // manifest 中的 db SHA256 与实际文件一致。
        await using var stream = File.OpenRead(target);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        Assert.Equal(hash, manifest.DatabaseFileHash);

        var sidecar = JsonSerializer.Deserialize<BackupManifest>(
            await File.ReadAllTextAsync(target + BackupService.ManifestSuffix, CancellationToken.None),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(sidecar);
        Assert.Equal(manifest.DatabaseFileHash, sidecar!.DatabaseFileHash);
    }

    [Fact]
    public async Task VerifyBackupAsync_WhenBackupIntact_ReturnsValid()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        await new AudioFileRepository(db).InsertBatchAsync(
            [TestData.NewAudioFile(library.Id, "verify-001.wav")], CancellationToken.None);
        var service = new BackupService(db);
        var target = Path.Combine(test.Root, "verify.db");
        await service.CreateBackupAsync(target, CancellationToken.None);

        var result = await service.VerifyBackupAsync(target, CancellationToken.None);

        Assert.True(result.Valid, result.Error);
        Assert.NotNull(result.Manifest);
    }

    [Fact]
    public async Task VerifyBackupAsync_WhenDatabaseTampered_ReturnsErrorWithHashMismatch()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var service = new BackupService(db);
        var target = Path.Combine(test.Root, "tampered.db");
        await service.CreateBackupAsync(target, CancellationToken.None);

        // 篡改 db 文件一个字节（避开文件头，保留可打开性由 hash 校验先拦截）。
        await using (var stream = new FileStream(target, FileMode.Open, FileAccess.Write))
        {
            stream.Seek(4096, SeekOrigin.Begin);
            stream.WriteByte(0xFF);
        }

        var result = await service.VerifyBackupAsync(target, CancellationToken.None);

        Assert.False(result.Valid);
        Assert.Contains("哈希", result.Error);
    }

    [Fact]
    public async Task VerifyBackupAsync_WhenManifestCorrupted_ReturnsError()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var service = new BackupService(db);
        var target = Path.Combine(test.Root, "bad-manifest.db");
        await service.CreateBackupAsync(target, CancellationToken.None);

        await File.WriteAllTextAsync(target + BackupService.ManifestSuffix, "{ this is not json", CancellationToken.None);

        var result = await service.VerifyBackupAsync(target, CancellationToken.None);

        Assert.False(result.Valid);
        Assert.Contains("清单", result.Error);
    }

    [Fact]
    public async Task RestoreBackupAsync_WhenManifestInvalid_RefusesToRestore()
    {
        using var test = TestDatabase.Create();
        await using var db = test.Open();
        var library = TestData.NewLibrary();
        await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
        var files = new AudioFileRepository(db);
        await files.InsertBatchAsync([TestData.NewAudioFile(library.Id, "restore-001.wav")], CancellationToken.None);
        var service = new BackupService(db);
        var target = Path.Combine(test.Root, "refuse.db");
        await service.CreateBackupAsync(target, CancellationToken.None);

        // 在恢复前删掉本地数据，再故意损坏 manifest：恢复必须被拒绝，本地保持现状。
        var seeded = await files.GetByPathAsync("D:\\SynthLibs\\Main\\restore-001.wav", CancellationToken.None);
        await files.UpdateStateAsync(seeded!.Id, AudioFileState.Missing, 2, ct: CancellationToken.None);
        await File.WriteAllTextAsync(target + BackupService.ManifestSuffix, "{ broken", CancellationToken.None);

        var error = await Assert.ThrowsAsync<AppError>(() => service.RestoreBackupAsync(target, CancellationToken.None));

        Assert.Equal("BACKUP_VERIFY_FAILED", error.Code);
        var current = await files.GetByPathAsync("D:\\SynthLibs\\Main\\restore-001.wav", CancellationToken.None);
        Assert.Equal(AudioFileState.Missing, current!.State);
    }

    [Fact]
    public async Task CreateVerifyRestore_FullChain_RestoresPreviousState()
    {
        using var test = TestDatabase.Create();
        var library = TestData.NewLibrary();
        var target = Path.Combine(test.Root, "chain.db");
        string fileId;

        // 1. 建库 + 写入初始数据 + 备份。
        await using (var db = test.Open())
        {
            await new LibraryRepository(db).InsertAsync(library, CancellationToken.None);
            var files = new AudioFileRepository(db);
            var seeded = TestData.NewAudioFile(library.Id, "chain-001.wav");
            await files.InsertBatchAsync([seeded], CancellationToken.None);
            fileId = seeded.Id;
            await new BackupService(db).CreateBackupAsync(target, CancellationToken.None);
        }

        // 2. 模拟数据变更（删除 + 新增）。
        await using (var db = test.Open())
        {
            var files = new AudioFileRepository(db);
            await files.UpdateStateAsync(fileId, AudioFileState.Missing, 9, ct: CancellationToken.None);
            await new LibraryRepository(db).MarkRemovedAsync(library.Id, 9, CancellationToken.None);
        }

        // 3. 校验备份有效 → 恢复（内部先做安全快照）→ 重开库核对。
        await using (var db = test.Open())
        {
            var service = new BackupService(db);
            var verify = await service.VerifyBackupAsync(target, CancellationToken.None);
            Assert.True(verify.Valid, verify.Error);

            await service.RestoreBackupAsync(target, CancellationToken.None);
        }

        await using (var reopened = test.Open())
        {
            var files = new AudioFileRepository(reopened);
            var restored = await files.GetByIdAsync(fileId, CancellationToken.None);
            Assert.NotNull(restored);
            Assert.Equal(AudioFileState.Known, restored!.State);
            var libraryRestored = await new LibraryRepository(reopened).GetByIdAsync(library.Id, CancellationToken.None);
            Assert.False(libraryRestored!.IsRemoved);
            Assert.True(File.Exists(test.DatabasePath + BackupService.PreRestoreSuffix));
        }
    }
}
