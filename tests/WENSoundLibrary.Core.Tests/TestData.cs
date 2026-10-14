namespace WENSoundLibrary.Core.Tests;

/// <summary>合成数据工厂（所有测试数据均为合成，不触碰真实文件系统）。</summary>
internal static class TestData
{
    public static SoundLibrary NewLibrary(string? id = null, string? rootPath = null)
        => new(
            Id: id ?? Common.Ids.NewId(),
            Name: "主库",
            RootPath: rootPath ?? "D:\\SynthLibs\\Main",
            VolumeId: "vol-1",
            IsRemoved: false,
            CreatedAtMs: 1_700_000_000_000,
            UpdatedAtMs: 1_700_000_000_000,
            LastScanAtMs: null);

    public static AudioFile NewAudioFile(
        string libraryId,
        string fileName,
        string? contentHash = null,
        HashStatus hashStatus = HashStatus.Pending,
        long fileSize = 1024,
        long modifiedTimeMs = 1_700_000_100_000,
        long? durationMs = 5000,
        string? subDirectory = null)
        => new(
            Id: Common.Ids.NewId(),
            LibraryId: libraryId,
            Path: subDirectory is null
                ? $"D:\\SynthLibs\\Main\\{fileName}"
                : $"D:\\SynthLibs\\Main\\{subDirectory}\\{fileName}",
            FileName: fileName,
            Extension: ".wav",
            FileSize: fileSize,
            ModifiedTimeMs: modifiedTimeMs,
            DurationMs: durationMs,
            SampleRate: 48000,
            Channels: 2,
            BitDepth: 16,
            Bitrate: 1536000,
            Codec: "pcm",
            EmbeddedMetaJson: null,
            ProbeStatus: ProbeStatus.Ok,
            ProbeError: null,
            ContentHash: contentHash,
            HashStatus: hashStatus,
            HashedAtMs: null,
            PlatformAssetId: null,
            PlatformSyncState: PlatformSyncState.NotRegistered,
            Favorite: false,
            State: AudioFileState.Known,
            FtsRowid: 0,
            FirstSeenAtMs: 1_700_000_200_000,
            UpdatedAtMs: 1_700_000_200_000,
            LastSeenScanId: null);

    public static ScanSession NewSession(string libraryId, string? id = null)
        => new(
            Id: id ?? Common.Ids.NewId(),
            LibraryId: libraryId,
            Mode: ScanMode.Full,
            StartedAtMs: 1_700_000_300_000,
            FinishedAtMs: null,
            Status: ScanSessionStatus.Running,
            CursorPath: null,
            FilesSeen: 0,
            Added: 0,
            Updated: 0,
            Missing: 0,
            Errors: 0,
            ErrorJson: null);

    public static RenameHistoryEntry NewRename(string audioFileId, string batchId, string? id = null)
        => new(
            Id: id ?? Common.Ids.NewId(),
            AudioFileId: audioFileId,
            BatchId: batchId,
            RuleJson: "{\"pattern\":\"{name}\"}",
            OldPath: $"D:\\SynthLibs\\Main\\{Common.Ids.NewId():N}.wav",
            NewPath: $"D:\\SynthLibs\\Main\\renamed_{Common.Ids.NewId():N}.wav",
            OldFileName: "old.wav",
            NewFileName: "new.wav",
            Status: RenameStatus.Applied,
            Error: null,
            CreatedAtMs: 1_700_000_400_000,
            UndoneAtMs: null);

    public static OutboxMessage NewOutbox(string idempotencyKey, long nextAttemptAtMs = 0, string? id = null)
        => new(
            Id: id ?? Common.Ids.NewId(),
            Kind: 1,
            PayloadJson: "{\"op\":\"sync\"}",
            IdempotencyKey: idempotencyKey,
            CreatedAtMs: 1_700_000_500_000,
            Attempts: 0,
            NextAttemptAtMs: nextAttemptAtMs,
            LastError: null,
            Status: OutboxStatus.Pending);

    public static TaskProjection NewTask(string? id = null)
        => new(
            Id: id ?? Common.Ids.NewId(),
            Type: 1,
            Status: TaskProjectionStatus.WaitingSubmit,
            TargetApplicationId: "wen.sound-cleaner",
            CorrelationId: null,
            IdempotencyKey: "task-1",
            InputCount: 3,
            SuccessCount: 0,
            FailureCount: 0,
            SkippedCount: 0,
            WaitingReason: null,
            ErrorJson: null,
            ResultJson: null,
            CreatedAtMs: 1_700_000_600_000,
            UpdatedAtMs: 1_700_000_600_000,
            CompletedAtMs: null);

    public static TaskAssetChange NewChange(string taskId, string assetId, string? newPath = "D:\\SynthLibs\\Main\\moved.wav")
        => new(
            TaskId: taskId,
            AssetId: assetId,
            OldPath: "D:\\SynthLibs\\Main\\origin.wav",
            NewPath: newPath,
            NewState: null,
            OperationId: null,
            Applied: false,
            AppliedAtMs: null);

    public static FolderRecord NewFolder(string libraryId, string path, string parentPath, int depth, string? id = null)
        => new(
            Id: id ?? Common.Ids.NewId(),
            LibraryId: libraryId,
            Path: path,
            ParentPath: parentPath,
            Name: Path.GetFileName(path.TrimEnd('\\')),
            Depth: depth,
            FileCount: 2,
            MissingFileCount: 0,
            UpdatedAtMs: 1_700_000_700_000);
}
