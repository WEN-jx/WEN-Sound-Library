using Microsoft.Data.Sqlite;

namespace WENSoundLibrary.Core.Data;

/// <summary>跨仓储复用的行读取映射（避免在多个 partial/仓储中重复同一份列序映射）。</summary>
internal static class RowMappers
{
    public static Models.AudioFile MapAudioFile(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        LibraryId: reader.GetString(1),
        Path: reader.GetString(2),
        FileName: reader.GetString(3),
        Extension: reader.GetString(4),
        FileSize: reader.GetInt64(5),
        ModifiedTimeMs: reader.GetInt64(6),
        DurationMs: reader.IsDBNull(7) ? null : reader.GetInt64(7),
        SampleRate: reader.IsDBNull(8) ? null : reader.GetInt32(8),
        Channels: reader.IsDBNull(9) ? null : reader.GetInt32(9),
        BitDepth: reader.IsDBNull(10) ? null : reader.GetInt32(10),
        Bitrate: reader.IsDBNull(11) ? null : reader.GetInt32(11),
        Codec: reader.IsDBNull(12) ? null : reader.GetString(12),
        EmbeddedMetaJson: reader.IsDBNull(13) ? null : reader.GetString(13),
        ProbeStatus: (Models.ProbeStatus)reader.GetInt32(14),
        ProbeError: reader.IsDBNull(15) ? null : reader.GetString(15),
        ContentHash: reader.IsDBNull(16) ? null : reader.GetString(16),
        HashStatus: (Models.HashStatus)reader.GetInt32(17),
        HashedAtMs: reader.IsDBNull(18) ? null : reader.GetInt64(18),
        PlatformAssetId: reader.IsDBNull(19) ? null : reader.GetString(19),
        PlatformSyncState: (Models.PlatformSyncState)reader.GetInt32(20),
        Favorite: reader.GetInt64(21) != 0,
        State: (Models.AudioFileState)reader.GetInt32(22),
        FtsRowid: reader.GetInt64(23),
        FirstSeenAtMs: reader.GetInt64(24),
        UpdatedAtMs: reader.GetInt64(25),
        LastSeenScanId: reader.IsDBNull(26) ? null : reader.GetString(26));
}
