using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// Platform 模块所需的本地 SQL 补充（只读投影 + 少量仓储未覆盖的写操作）。
/// 存在原因：audio_files / task_projection 的现有仓储（Stage 1-5 冻结模块，只读）
/// 未提供"按 platform_asset_id 反查 / NotRegistered 流 / user_meta 增量 / 任务改键"能力，
/// 而施工单禁止改动其他模块，故在本模块内以共享连接补齐，语义与现有仓储一致。
/// </summary>
public sealed class PlatformLocalStore
{
    private const string AudioFileColumns =
        "id, library_id, path, file_name, extension, file_size, modified_time_ms, duration_ms, " +
        "sample_rate, channels, bit_depth, bitrate, codec, embedded_meta_json, probe_status, " +
        "probe_error, content_hash, hash_status, hashed_at_ms, platform_asset_id, " +
        "platform_sync_state, favorite, state, fts_rowid, first_seen_at_ms, updated_at_ms, last_seen_scan_id";

    private readonly IDatabase _database;

    public PlatformLocalStore(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>按 Platform Asset ID 反查本地文件（身份纪律：Asset ID 与本地 ID 不互相顶替）。</summary>
    public async Task<AudioFile?> GetByPlatformAssetIdAsync(string platformAssetId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(platformAssetId))
        {
            return null;
        }

        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"SELECT {AudioFileColumns} FROM audio_files WHERE platform_asset_id = $a";
        cmd.Parameters.AddWithValue("$a", platformAssetId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? RowMappers.MapAudioFile(reader) : null;
    }

    /// <summary>尚未注册到平台的本地文件（platform_sync_state=NotRegistered，按创建序，限量流式）。</summary>
    public async Task<IReadOnlyList<AudioFile>> ListNotRegisteredAsync(int limit, CancellationToken ct)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var result = new List<AudioFile>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            $"SELECT {AudioFileColumns} FROM audio_files WHERE platform_sync_state = 0 " +
            "ORDER BY first_seen_at_ms, id LIMIT $n";
        cmd.Parameters.AddWithValue("$n", clamped);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(RowMappers.MapAudioFile(reader));
        }

        return result;
    }

    /// <summary>
    /// 用户元数据投影增量（Step5 §3.2）：file_user_meta.updated_at_ms 大于游标、
    /// 且已注册到平台（platform_asset_id 非空）的文件，按更新时间升序。
    /// </summary>
    public async Task<IReadOnlyList<UserMetaDelta>> ListUserMetaDeltasAsync(
        long afterUpdatedAtMs,
        int limit,
        CancellationToken ct)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var result = new List<UserMetaDelta>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT m.audio_file_id, f.platform_asset_id, m.updated_at_ms " +
            "FROM file_user_meta m JOIN audio_files f ON f.id = m.audio_file_id " +
            "WHERE m.updated_at_ms > $c AND f.platform_asset_id IS NOT NULL " +
            "ORDER BY m.updated_at_ms, m.audio_file_id LIMIT $n";
        cmd.Parameters.AddWithValue("$c", afterUpdatedAtMs);
        cmd.Parameters.AddWithValue("$n", clamped);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new UserMetaDelta(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2)));
        }

        return result;
    }

    /// <summary>删除任务投影行（WaitingSubmit 占位改键为平台 Task ID 时使用）。</summary>
    public async Task<bool> DeleteTaskAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "DELETE FROM task_projection WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>按幂等键查找 WaitingSubmit 占位（重复发起同一批次整理时复用/替换）。</summary>
    public async Task<TaskProjection?> FindWaitingSubmitByKeyAsync(string idempotencyKey, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT id, type, status, target_application_id, correlation_id, idempotency_key, " +
            "input_count, success_count, failure_count, skipped_count, waiting_reason, error_json, " +
            "result_json, created_at_ms, updated_at_ms, completed_at_ms " +
            "FROM task_projection WHERE idempotency_key = $k AND status = 0";
        cmd.Parameters.AddWithValue("$k", idempotencyKey);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapTask(reader) : null;
    }

    /// <summary>整库文件计数（备份 manifest 用；调用方在一致性快照前后等价读取）。</summary>
    public async Task<long> CountAudioFilesAsync(CancellationToken ct)
        => await ScalarAsync("SELECT COUNT(*) FROM audio_files", ct);

    /// <summary>库计数（备份 manifest 用）。</summary>
    public async Task<long> CountLibrariesAsync(CancellationToken ct)
        => await ScalarAsync("SELECT COUNT(*) FROM libraries", ct);

    /// <summary>当前 schema 版本（schema_migrations 的最大版本号，如 0001）。</summary>
    public async Task<long> CurrentSchemaVersionAsync(CancellationToken ct)
        => await ScalarAsync("SELECT COALESCE(MAX(version), 0) FROM schema_migrations", ct);

    private async Task<long> ScalarAsync(string sql, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = sql;
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is null or DBNull
            ? 0L
            : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static TaskProjection MapTask(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        Type: reader.GetInt32(1),
        Status: (TaskProjectionStatus)reader.GetInt32(2),
        TargetApplicationId: reader.GetString(3),
        CorrelationId: reader.IsDBNull(4) ? null : reader.GetString(4),
        IdempotencyKey: reader.IsDBNull(5) ? null : reader.GetString(5),
        InputCount: reader.GetInt32(6),
        SuccessCount: reader.GetInt32(7),
        FailureCount: reader.GetInt32(8),
        SkippedCount: reader.GetInt32(9),
        WaitingReason: reader.IsDBNull(10) ? null : reader.GetString(10),
        ErrorJson: reader.IsDBNull(11) ? null : reader.GetString(11),
        ResultJson: reader.IsDBNull(12) ? null : reader.GetString(12),
        CreatedAtMs: reader.GetInt64(13),
        UpdatedAtMs: reader.GetInt64(14),
        CompletedAtMs: reader.IsDBNull(15) ? null : reader.GetInt64(15));
}

/// <summary>用户元数据投影增量行（asset id + 本地更新时间戳作幂等游标）。</summary>
public sealed record UserMetaDelta(string AudioFileId, string PlatformAssetId, long UpdatedAtMs);
