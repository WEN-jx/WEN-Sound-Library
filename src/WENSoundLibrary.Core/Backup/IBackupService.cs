namespace WENSoundLibrary.Core.Backup;

/// <summary>备份清单（随备份文件或旁车 JSON 存放，恢复前校验）。</summary>
public sealed record BackupManifest(
    string AppVersion,
    string SchemaVersion,
    string CreatedAtUtc,
    long AudioFileCount,
    long LibraryCount,
    string DatabaseFileHash,
    string LibraryVersion);

public sealed record BackupVerifyResult(bool Valid, string? Error, BackupManifest? Manifest);

/// <summary>数据保护（开发单 §十）：VACUUM INTO 生成一致性快照；恢复走"备份→校验→替换"。</summary>
public interface IBackupService
{
    Task<BackupManifest> CreateBackupAsync(string targetPath, CancellationToken ct);
    Task<BackupVerifyResult> VerifyBackupAsync(string path, CancellationToken ct);
    Task RestoreBackupAsync(string path, CancellationToken ct);
}
