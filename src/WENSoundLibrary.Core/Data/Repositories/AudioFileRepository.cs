using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// audio_files 主表仓储：
/// 批量写入（500 行/批，单事务 + FTS 索引同步建立）、增量扫描签名流（IAsyncEnumerable，不全表落内存）、
/// keyset 列表查询（排序键重复值时以 id 决胜，正确翻页）、FTS5 刷新（公开，供 Search/Tags 服务复用）、
/// 状态更新（state/probe/hash/platform）、同内容提示查询（只提示不合并）。
/// </summary>
public sealed partial class AudioFileRepository
{
    /// <summary>批量写批次大小（ARCHITECTURE §9：500-1000 行/事务）。</summary>
    public const int BatchSize = 500;

    private const string AudioFileColumns =
        "id, library_id, path, file_name, extension, file_size, modified_time_ms, duration_ms, " +
        "sample_rate, channels, bit_depth, bitrate, codec, embedded_meta_json, probe_status, " +
        "probe_error, content_hash, hash_status, hashed_at_ms, platform_asset_id, " +
        "platform_sync_state, favorite, state, fts_rowid, first_seen_at_ms, updated_at_ms, last_seen_scan_id";

    private readonly IDatabase _database;

    public AudioFileRepository(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    // --------------------------------------------------------------------
    // 批量写入（扫描主路径）：单事务、每 500 行一批；同步建立 FTS 索引。
    // 注意：ux_audio_files_path 唯一约束冲突会使整个事务回滚，调用方（Scan）
    // 必须先经 GetByPathAsync 判存决定 insert/update。
    // --------------------------------------------------------------------

    public Task<int> InsertBatchAsync(IReadOnlyList<AudioFile> files, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(files);
        return _database.InTransactionAsync(async (conn, tx) =>
        {
            await InsertCoreAsync(conn, tx, files, ct);
            return files.Count;
        }, ct);
    }

    /// <summary>在调用方已有事务内批量写入（供 Scan 服务组合更大的工作单元）。</summary>
    public Task InsertBatchAsync(IReadOnlyList<AudioFile> files, SqliteTransaction tx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(files);
        return InsertCoreAsync(_database.Connection, tx, files, ct);
    }

    private static async Task InsertCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        IReadOnlyList<AudioFile> files,
        CancellationToken ct)
    {
        // fts_rowid 分配：每批查询一次当前 MAX，批内顺序递增（单共享连接 + 事务内可见，无并发分配）。
        var nextRowid = await FtsIndex.AllocateRowidAsync(conn, tx, ct);

        for (var offset = 0; offset < files.Count; offset += BatchSize)
        {
            var chunk = files.Skip(offset).Take(BatchSize).ToList();
            await InsertAudioFilesChunkAsync(conn, tx, chunk, nextRowid, ct);
            nextRowid += chunk.Count;
        }
    }

    private static async Task InsertAudioFilesChunkAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        List<AudioFile> chunk,
        long chunkStart,
        CancellationToken ct)
    {
        // 批量写入路径（Stage 2 性能修复）：单行 INSERT + 批内复用同一条命令。
        // 曾采用 500 行 × 27 命名参数的多行 INSERT（13,500 个命名参数）——Microsoft.Data.Sqlite
        // 的命名参数解析在该规模下实测退化至 ~1.4ms/行（10 万文件首扫仅写库就要 140s，
        // 违背 ARCHITECTURE §9 吞吐目标）。改为复用预编译命令后实测 ~0.02ms/行（63 倍）。
        // 事务边界不变：仍为 500 行/批、每批一个事务（由调用方 InsertCoreAsync 保证）。
        var columnsSql = string.Join(',', AudioFileColumns.Split(',').Select(c => c.Trim()));
        var names = Enumerable.Range(0, 27).Select(i => $"$c{i}").ToArray();

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"INSERT INTO audio_files ({columnsSql}) VALUES ({string.Join(',', names)})";
        for (var i = 0; i < names.Length; i++)
        {
            cmd.Parameters.AddWithValue(names[i], DBNull.Value);
        }

        for (var r = 0; r < chunk.Count; r++)
        {
            var f = chunk[r];
            // 新行 FTS rowid：批内顺序分配。
            var assigned = chunkStart + r;
            var values = new object?[]
            {
                f.Id, f.LibraryId, f.Path, f.FileName, f.Extension, f.FileSize, f.ModifiedTimeMs,
                f.DurationMs, f.SampleRate, f.Channels, f.BitDepth, f.Bitrate, f.Codec,
                f.EmbeddedMetaJson, (int)f.ProbeStatus, f.ProbeError, f.ContentHash,
                (int)f.HashStatus, f.HashedAtMs, f.PlatformAssetId, (int)f.PlatformSyncState,
                f.Favorite ? 1 : 0, (int)f.State, assigned, f.FirstSeenAtMs, f.UpdatedAtMs,
                f.LastSeenScanId,
            };
            for (var i = 0; i < values.Length; i++)
            {
                cmd.Parameters[i].Value = values[i] ?? DBNull.Value;
            }

            await cmd.ExecuteNonQueryAsync(ct);
        }

        // FTS 同步插入：新文件尚无用户元数据/标签，content 暂为 file_name（后续由 RefreshFts 维护）。
        await using var ftsCmd = conn.CreateCommand();
        ftsCmd.Transaction = tx;
        ftsCmd.CommandText = "INSERT INTO files_fts(rowid, file_id, content) VALUES ($r, $i, $c)";
        ftsCmd.Parameters.AddWithValue("$r", 0L);
        ftsCmd.Parameters.AddWithValue("$i", string.Empty);
        ftsCmd.Parameters.AddWithValue("$c", string.Empty);
        for (var r = 0; r < chunk.Count; r++)
        {
            var f = chunk[r];
            ftsCmd.Parameters[0].Value = chunkStart + r;
            ftsCmd.Parameters[1].Value = f.Id;
            ftsCmd.Parameters[2].Value = f.FileName;
            await ftsCmd.ExecuteNonQueryAsync(ct);
        }
    }

    // --------------------------------------------------------------------
    // 单行/计数读取
    // --------------------------------------------------------------------

    public async Task<AudioFile?> GetByIdAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"SELECT {AudioFileColumns} FROM audio_files WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? RowMappers.MapAudioFile(reader) : null;
    }

    public async Task<AudioFile?> GetByPathAsync(string path, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"SELECT {AudioFileColumns} FROM audio_files WHERE path = $p";
        cmd.Parameters.AddWithValue("$p", path);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? RowMappers.MapAudioFile(reader) : null;
    }

    /// <summary>
    /// 批量查询这些路径中已被任意音效库收录的部分（audio_files.path 为全局唯一索引）。
    /// 用于扫描时跳过重叠库/父子目录造成的重复文件，避免整批 INSERT 触发 UNIQUE 约束失败。
    /// </summary>
    public async Task<HashSet<string>> FindExistingPathsAsync(
        IReadOnlyList<string> paths, CancellationToken ct)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0)
        {
            return result;
        }

        await using var cmd = _database.Connection.CreateCommand();
        var names = new string[paths.Count];
        for (var i = 0; i < paths.Count; i++)
        {
            names[i] = $"$p{i}";
            cmd.Parameters.AddWithValue(names[i], paths[i]);
        }

        cmd.CommandText = $"SELECT path FROM audio_files WHERE path IN ({string.Join(',', names)})";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    public async Task<long> CountByLibraryAsync(string libraryId, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM audio_files WHERE library_id = $l";
        cmd.Parameters.AddWithValue("$l", libraryId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
    }

    // --------------------------------------------------------------------
    // 增量扫描签名流：按 rowid 键集分批（500）流式产出，绝不整表载入内存
    // （ARCHITECTURE §9 / DATA_MODEL §4：大库扫描装签名流逐批比对）。
    // --------------------------------------------------------------------

    public async IAsyncEnumerable<AudioFileSignature> StreamSignaturesAsync(
        string libraryId,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var lastRowid = 0L;
        while (true)
        {
            var batch = new List<AudioFileSignature>(BatchSize);
            await using var cmd = _database.Connection.CreateCommand();
            cmd.CommandText =
                "SELECT rowid, id, path, file_size, modified_time_ms, " +
                "CASE WHEN probe_status <> 0 OR duration_ms IS NULL THEN 1 ELSE 0 END " +
                "FROM audio_files WHERE library_id = $l AND rowid > $r ORDER BY rowid LIMIT $n";
            cmd.Parameters.AddWithValue("$l", libraryId);
            cmd.Parameters.AddWithValue("$r", lastRowid);
            cmd.Parameters.AddWithValue("$n", BatchSize);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                batch.Add(new AudioFileSignature(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    reader.GetInt64(4),
                    reader.GetInt64(5) != 0));
            }

            if (batch.Count == 0)
            {
                yield break;
            }

            foreach (var signature in batch)
            {
                yield return signature;
            }

            if (batch.Count < BatchSize)
            {
                yield break;
            }

            lastRowid = batch[^1].RowId;
        }
    }

    /// <summary>
    /// 按 id 批量取签名（分块 IN，避免 SQLite 单语句参数上限）。
    /// 返回不保证顺序；调用方用 Id 建字典索引。用于「计算信息」全选几十万条的场景，
    /// 替代逐条 <see cref="GetByIdAsync"/> 的 N 次往返。
    /// </summary>
    public async Task<IReadOnlyList<AudioFileSignature>> GetSignaturesByIdsAsync(
        IReadOnlyList<string> ids,
        CancellationToken ct,
        int chunkSize = 500)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return [];
        }

        var result = new List<AudioFileSignature>(ids.Count);
        for (var offset = 0; offset < ids.Count; offset += chunkSize)
        {
            ct.ThrowIfCancellationRequested();
            var take = Math.Min(chunkSize, ids.Count - offset);
            var placeholders = string.Join(',', Enumerable.Range(0, take).Select(i => $"$id{i}"));
            await using var cmd = _database.Connection.CreateCommand();
            cmd.CommandText =
                "SELECT rowid, id, path, file_size, modified_time_ms, " +
                "CASE WHEN probe_status <> 0 OR duration_ms IS NULL THEN 1 ELSE 0 END " +
                $"FROM audio_files WHERE id IN ({placeholders})";
            for (var i = 0; i < take; i++)
            {
                cmd.Parameters.AddWithValue($"$id{i}", ids[offset + i]);
            }

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new AudioFileSignature(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    reader.GetInt64(4),
                    reader.GetInt64(5) != 0));
            }
        }

        return result;
    }
}
