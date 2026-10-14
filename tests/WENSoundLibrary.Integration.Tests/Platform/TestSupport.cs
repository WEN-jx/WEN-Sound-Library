using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Integration.Tests.Platform;

/// <summary>测试用临时数据库（每个测试独立临时目录；合成数据）。</summary>
public sealed class TestDatabase : IDisposable
{
    private bool _disposed;

    private TestDatabase(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
        DatabasePath = Path.Combine(root, "library.db");
    }

    public string Root { get; }

    public string DatabasePath { get; }

    public static TestDatabase Create()
        => new(Path.Combine(Path.GetTempPath(), "wensl-it-" + Guid.CreateVersion7().ToString("N")));

    public WENSoundLibrary.Core.Data.SqliteDatabase Open()
        => WENSoundLibrary.Core.Data.SqliteDatabase.OpenAsync(DatabasePath).GetAwaiter().GetResult();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结果。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }
}

/// <summary>合成数据工厂（Integration.Tests.Platform 私有副本）。</summary>
internal static class TestData
{
    public static SoundLibrary NewLibrary(string? id = null)
        => new(
            Id: id ?? Ids.NewId(),
            Name: "主库",
            RootPath: "D:\\SynthLibs\\Main",
            VolumeId: "vol-1",
            IsRemoved: false,
            CreatedAtMs: 1_700_000_000_000,
            UpdatedAtMs: 1_700_000_000_000,
            LastScanAtMs: null);

    public static AudioFile NewAudioFile(string libraryId, string fileName)
        => new(
            Id: Ids.NewId(),
            LibraryId: libraryId,
            Path: $"D:\\SynthLibs\\Main\\{fileName}",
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
            HashStatus: WENSoundLibrary.Core.Models.HashStatus.Pending,
            HashedAtMs: null,
            PlatformAssetId: null,
            PlatformSyncState: PlatformSyncState.NotRegistered,
            Favorite: false,
            State: AudioFileState.Known,
            FtsRowid: 0,
            FirstSeenAtMs: 1_700_000_200_000,
            UpdatedAtMs: 1_700_000_200_000,
            LastSeenScanId: null);
}
