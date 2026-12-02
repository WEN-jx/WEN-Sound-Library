using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// audio_files 的 FTS5 刷新与状态更新（批量写入/查询见同 partial 类的其他文件）。
/// </summary>
public sealed partial class AudioFileRepository
{
    // --------------------------------------------------------------------
    // FTS5 索引刷新（公开，供 Search/Tags 服务在文本变更后复用）
    // --------------------------------------------------------------------

    public Task RefreshFtsAsync(string audioFileId, CancellationToken ct)
        => RefreshCoreAsync(audioFileId, transaction: null, ct);

    public Task RefreshFtsAsync(IReadOnlyList<string> audioFileIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(audioFileIds);
        if (audioFileIds.Count == 0)
        {
            return Task.CompletedTask;
        }

        return _database.InTransactionAsync(async (conn, tx) =>
        {
            foreach (var id in audioFileIds)
            {
                await FtsIndex.RefreshAsync(conn, tx, id, ct);
            }

            return true;
        }, ct);
    }

    /// <summary>在调用方事务内刷新（供元数据/重命名等组合写操作保持索引同步）。</summary>
    public Task RefreshFtsAsync(string audioFileId, SqliteTransaction tx, CancellationToken ct)
        => RefreshCoreAsync(audioFileId, tx, ct);

    private Task RefreshCoreAsync(string audioFileId, SqliteTransaction? transaction, CancellationToken ct)
        => transaction is null
            ? _database.InTransactionAsync(async (conn, tx) =>
            {
                await FtsIndex.RefreshAsync(conn, tx, audioFileId, ct);
                return true;
            }, ct)
            : FtsIndex.RefreshAsync(_database.Connection, transaction, audioFileId, ct);

    // --------------------------------------------------------------------
    // 状态更新（扫描收尾、探测结果、哈希、平台镜像）
    // --------------------------------------------------------------------

    /// <summary>更新文件状态；lastSeenScanId 非空时一并回写（扫描"本次见过"标记）。</summary>
    public async Task<bool> UpdateStateAsync(
        string id,
        AudioFileState state,
        long updatedAtMs,
        string? lastSeenScanId = null,
        CancellationToken ct = default)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE audio_files SET state = $s, updated_at_ms = $uat " +
            (lastSeenScanId is null ? string.Empty : ", last_seen_scan_id = $scan ") +
            "WHERE id = $id";
        cmd.Parameters.AddWithValue("$s", (int)state);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        if (lastSeenScanId is not null)
        {
            cmd.Parameters.AddWithValue("$scan", lastSeenScanId);
        }

        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>扫描收尾：本库中本次会话未见过（last_seen_scan_id 非本次）且状态为 Known 的行 → Missing。</summary>
    public async Task<int> MarkMissingAsync(string libraryId, string currentScanId, long updatedAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE audio_files SET state = 1, updated_at_ms = $uat " +
            "WHERE library_id = $l AND state = 0 AND (last_seen_scan_id IS NULL OR last_seen_scan_id <> $scan)";
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$l", libraryId);
        cmd.Parameters.AddWithValue("$scan", currentScanId);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>写入技术信息探测结果（时长/采样率/声道/位深/码率/编码）。</summary>
    public async Task<bool> UpdateProbeAsync(
        string id,
        ProbeStatus probeStatus,
        string? probeError,
        long? durationMs,
        int? sampleRate,
        int? channels,
        int? bitDepth,
        int? bitrate,
        string? codec,
        long updatedAtMs,
        CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE audio_files SET probe_status = $ps, probe_error = $pe, duration_ms = $dur, " +
            "sample_rate = $sr, channels = $ch, bit_depth = $bd, bitrate = $br, codec = $co, " +
            "updated_at_ms = $uat WHERE id = $id";
        cmd.Parameters.AddWithValue("$ps", (int)probeStatus);
        cmd.Parameters.AddWithValue("$pe", (object?)probeError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dur", (object?)durationMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sr", (object?)sampleRate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ch", (object?)channels ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bd", (object?)bitDepth ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$br", (object?)bitrate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$co", (object?)codec ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>
    /// 批量写回探测结果：单事务内逐条 UPDATE，返回每条是否命中（false = 记录已被删除/并库替换）。
    /// 全选几十万条时，逐条自动提交的 WAL fsync 代价不可接受，必须走批量事务。
    /// </summary>
    public Task<IReadOnlyList<bool>> UpdateProbesAsync(
        IReadOnlyList<ProbeUpdate> updates,
        long updatedAtMs,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(updates);
        if (updates.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<bool>>([]);
        }

        return _database.InTransactionAsync(async (conn, tx) =>
        {
            var hits = new List<bool>(updates.Count);
            foreach (var update in updates)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    "UPDATE audio_files SET probe_status = $ps, probe_error = $pe, duration_ms = $dur, " +
                    "sample_rate = $sr, channels = $ch, bit_depth = $bd, bitrate = $br, codec = $co, " +
                    "updated_at_ms = $uat WHERE id = $id";
                cmd.Parameters.AddWithValue("$ps", (int)update.Status);
                cmd.Parameters.AddWithValue("$pe", (object?)update.Error ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$dur", (object?)update.DurationMs ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$sr", (object?)update.SampleRate ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ch", (object?)update.Channels ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$bd", (object?)update.BitDepth ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$br", (object?)update.Bitrate ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$co", (object?)update.Codec ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$uat", updatedAtMs);
                cmd.Parameters.AddWithValue("$id", update.Id);
                hits.Add(await cmd.ExecuteNonQueryAsync(ct) > 0);
            }

            return (IReadOnlyList<bool>)hits;
        }, ct);
    }

    /// <summary>
    /// 统计「非音频索引」，拆成两类以便界面把话说清楚：
    /// <list type="bullet">
    /// <item>资源分叉（<c>._xxx.wav</c>）：macOS 往非 HFS 卷拷文件时生成的元数据，数量往往极大，
    /// 直接报「20 万条 .wav」会让人误以为要删音频。</item>
    /// <item>非音频扩展名（.sfk/.txt/.url/.hdp…）：旧版扫描误入库的记录。</item>
    /// </list>
    /// 两者都只影响索引，不是磁盘上缺文件。
    /// </summary>
    public async Task<UnsupportedIndexStats> CountUnsupportedAsync(string? libraryId, CancellationToken ct)
    {
        var (where, parameters) = UnsupportedPredicate(libraryId);

        int total;
        int forks;
        await using (var cmd = _database.Connection.CreateCommand())
        {
            cmd.CommandText =
                $"SELECT COUNT(*), SUM(CASE WHEN file_name LIKE '._%' THEN 1 ELSE 0 END) FROM audio_files WHERE {where}";
            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value);
            }

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            total = (int)reader.GetInt64(0);
            forks = reader.IsDBNull(1) ? 0 : (int)reader.GetInt64(1);
        }

        // 扩展名分布排除资源分叉：它们本身都是 .wav/.mp3，混进去只会制造"要删音频"的错觉。
        var byExtension = new List<(string Extension, int Count)>();
        await using (var cmd = _database.Connection.CreateCommand())
        {
            cmd.CommandText =
                $"SELECT LOWER(COALESCE(extension, '')) AS ext, COUNT(*) FROM audio_files WHERE {where} " +
                "AND file_name NOT LIKE '._%' GROUP BY ext ORDER BY 2 DESC";
            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value);
            }

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                byExtension.Add((reader.GetString(0), (int)reader.GetInt64(1)));
            }
        }

        return new UnsupportedIndexStats(total, forks, byExtension);
    }

    /// <summary>取若干条非音频索引样例（用于确认框里让用户看清要删什么）。</summary>
    public async Task<IReadOnlyList<(string Path, string Extension)>> PreviewUnsupportedAsync(
        string? libraryId,
        int limit,
        CancellationToken ct)
    {
        var (where, parameters) = UnsupportedPredicate(libraryId);
        var preview = new List<(string, string)>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            $"SELECT path, LOWER(COALESCE(extension, '')) FROM audio_files WHERE {where} ORDER BY path LIMIT $n";
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        cmd.Parameters.AddWithValue("$n", Math.Max(1, limit));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            preview.Add((reader.GetString(0), reader.GetString(1)));
        }

        return preview;
    }

    /// <summary>
    /// 删除非音频索引：先删 FTS 行，再删 audio_files（meta/tags 由外键级联）。
    /// 只动数据库索引，绝不触碰磁盘文件。
    /// </summary>
    public Task<int> DeleteUnsupportedAsync(string? libraryId, CancellationToken ct)
    {
        var (where, parameters) = UnsupportedPredicate(libraryId);
        return _database.InTransactionAsync(async (conn, tx) =>
        {
            await using (var fts = conn.CreateCommand())
            {
                fts.Transaction = tx;
                fts.CommandText =
                    $"DELETE FROM files_fts WHERE rowid IN " +
                    $"(SELECT fts_rowid FROM audio_files WHERE {where} AND fts_rowid <> 0)";
                foreach (var (name, value) in parameters)
                {
                    fts.Parameters.AddWithValue(name, value);
                }

                await fts.ExecuteNonQueryAsync(ct);
            }

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM audio_files WHERE {where}";
            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value);
            }

            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);
    }

    /// <summary>非音频索引的 WHERE 片段 + 参数（库范围可选）。</summary>
    private static (string Where, List<(string Name, object Value)> Parameters) UnsupportedPredicate(string? libraryId)
    {
        var parameters = new List<(string, object)>();
        var supported = Audio.ProbeDispatcher.SupportedExtensions.OrderBy(e => e, StringComparer.Ordinal).ToList();
        var placeholders = new List<string>(supported.Count);
        for (var i = 0; i < supported.Count; i++)
        {
            var name = $"$ext{i}";
            placeholders.Add(name);
            parameters.Add((name, supported[i]));
        }

        var where =
            $"(LOWER(COALESCE(extension, '')) NOT IN ({string.Join(',', placeholders)}) " +
            "OR file_name LIKE '._%')";
        if (!string.IsNullOrWhiteSpace(libraryId))
        {
            where += " AND library_id = $lib";
            parameters.Add(("$lib", libraryId));
        }

        return (where, parameters);
    }

    /// <summary>写入内容哈希结果（仅 Computed 状态进入同内容提示索引 ix_audio_files_hash）。</summary>
    public async Task<bool> UpdateHashAsync(
        string id,
        string? contentHash,
        HashStatus hashStatus,
        long? hashedAtMs,
        long updatedAtMs,
        CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE audio_files SET content_hash = $h, hash_status = $hs, hashed_at_ms = $hat, " +
            "updated_at_ms = $uat WHERE id = $id";
        cmd.Parameters.AddWithValue("$h", (object?)contentHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$hs", (int)hashStatus);
        cmd.Parameters.AddWithValue("$hat", (object?)hashedAtMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>写入平台镜像信息（platform_asset_id / platform_sync_state）。</summary>
    public async Task<bool> UpdatePlatformAsync(
        string id,
        string? platformAssetId,
        PlatformSyncState platformSyncState,
        long updatedAtMs,
        CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE audio_files SET platform_asset_id = $pa, platform_sync_state = $pss, " +
            "updated_at_ms = $uat WHERE id = $id";
        cmd.Parameters.AddWithValue("$pa", (object?)platformAssetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pss", (int)platformSyncState);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    // --------------------------------------------------------------------
    // Stage 2 扫描补齐（仅在缺方法时扩展；残留缺口的说明见 Stage 2 施工报告）
    // --------------------------------------------------------------------

    /// <summary>
    /// 卷离线：本库中状态为 Known/Missing 的行整体置 OfflineVolume（绝不清数据、绝不自动 Missing；
    /// Conflict 行不覆盖，等待用户/平台消解）。返回受影响行数。
    /// </summary>
    public async Task<int> MarkVolumeOfflineAsync(string libraryId, long updatedAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE audio_files SET state = 2, updated_at_ms = $uat " +
            "WHERE library_id = $l AND state IN (0, 1)";
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$l", libraryId);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// 批量重探测更新（扫描"文件已变"路径）：在调用方事务内逐行更新
    /// file_size/modified_time_ms + 探测技术信息 + 哈希 + state=Known + last_seen_scan_id。
    /// 探测失败的行由调用方以 probe_status=Failed + probe_error 写入（记录原因，不静默忽略）。
    /// </summary>
    public async Task<int> UpdateRescannedAsync(
        IReadOnlyList<AudioFile> files,
        string lastSeenScanId,
        long updatedAtMs,
        SqliteTransaction tx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(tx);
        var updated = 0;
        foreach (var f in files)
        {
            await using var cmd = _database.Connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                "UPDATE audio_files SET file_size = $fs, modified_time_ms = $mt, duration_ms = $dur, " +
                "sample_rate = $sr, channels = $ch, bit_depth = $bd, bitrate = $br, codec = $co, " +
                "embedded_meta_json = $emj, probe_status = $ps, probe_error = $pe, content_hash = $h, " +
                "hash_status = $hs, hashed_at_ms = $hat, state = 0, " +
                "updated_at_ms = $uat, last_seen_scan_id = $scan WHERE id = $id";
            object?[] values =
            [
                f.FileSize, f.ModifiedTimeMs, f.DurationMs, f.SampleRate, f.Channels, f.BitDepth, f.Bitrate,
                f.Codec, f.EmbeddedMetaJson, (int)f.ProbeStatus, f.ProbeError, f.ContentHash,
                (int)f.HashStatus, f.HashedAtMs, updatedAtMs, lastSeenScanId, f.Id,
            ];
            string[] names =
            [
                "$fs", "$mt", "$dur", "$sr", "$ch", "$bd", "$br", "$co", "$emj", "$ps", "$pe", "$h",
                "$hs", "$hat", "$uat", "$scan", "$id",
            ];
            for (var i = 0; i < values.Length; i++)
            {
                cmd.Parameters.AddWithValue(names[i], values[i] ?? DBNull.Value);
            }

            updated += await cmd.ExecuteNonQueryAsync(ct);
        }

        return updated;
    }

    /// <summary>本库缺失（state=Missing）文件计数（GetVolumeStatusAsync / 报告用，只读语义）。</summary>
    public async Task<long> CountMissingAsync(string libraryId, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM audio_files WHERE library_id = $l AND state = 1";
        cmd.Parameters.AddWithValue("$l", libraryId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Stage 2 扫描补齐：按 ID 列表批量标记缺失（卷在线且签名未匹配 → state=Missing）。
    /// 在调用方事务内执行；Conflict(3) 行不覆盖；Known 行不变（返回值为实际翻转行数）。
    /// 之所以不使用 <see cref="MarkMissingAsync"/>（last_seen_scan_id 收尾法）：增量零变更扫描
    /// 需要回写全部 10 万行 last_seen_scan_id，违背 ARCHITECTURE §9 吞吐目标；改为精确 ID 列表。
    /// </summary>
    public async Task<int> MarkMissingByIdsAsync(
        IReadOnlyList<string> ids,
        long updatedAtMs,
        SqliteTransaction tx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(tx);
        if (ids.Count == 0)
        {
            return 0;
        }

        var affected = 0;
        const int chunkSize = 500;
        for (var offset = 0; offset < ids.Count; offset += chunkSize)
        {
            var chunk = ids.Skip(offset).Take(chunkSize).ToList();
            var names = Enumerable.Range(0, chunk.Count).Select(i => $"$i{i}").ToArray();
            await using var cmd = _database.Connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                $"UPDATE audio_files SET state = 1, updated_at_ms = $uat WHERE state IN (0, 2) AND id IN ({string.Join(',', names)})";
            cmd.Parameters.AddWithValue("$uat", updatedAtMs);
            for (var i = 0; i < chunk.Count; i++)
            {
                cmd.Parameters.AddWithValue(names[i], chunk[i]);
            }

            affected += await cmd.ExecuteNonQueryAsync(ct);
        }

        return affected;
    }

    /// <summary>
    /// Stage 2 扫描补齐：本次扫描见过的行统一复位为 Known（Missing/OfflineVolume → Known，
    /// 即"文件重新出现"路径；Conflict 不覆盖）。在调用方事务内执行，chunk 500。
    /// </summary>
    public async Task<int> RestoreSeenAsync(
        string libraryId,
        IReadOnlyList<string> seenIds,
        long updatedAtMs,
        SqliteTransaction tx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(seenIds);
        ArgumentNullException.ThrowIfNull(tx);
        if (seenIds.Count == 0)
        {
            return 0;
        }

        var affected = 0;
        const int chunkSize = 500;
        for (var offset = 0; offset < seenIds.Count; offset += chunkSize)
        {
            var chunk = seenIds.Skip(offset).Take(chunkSize).ToList();
            var names = Enumerable.Range(0, chunk.Count).Select(i => $"$s{i}").ToArray();
            await using var cmd = _database.Connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                $"UPDATE audio_files SET state = 0, updated_at_ms = $uat " +
                $"WHERE library_id = $l AND state IN (1, 2) AND id IN ({string.Join(',', names)})";
            cmd.Parameters.AddWithValue("$uat", updatedAtMs);
            cmd.Parameters.AddWithValue("$l", libraryId);
            for (var i = 0; i < chunk.Count; i++)
            {
                cmd.Parameters.AddWithValue(names[i], chunk[i]);
            }

            affected += await cmd.ExecuteNonQueryAsync(ct);
        }

        return affected;
    }
}
