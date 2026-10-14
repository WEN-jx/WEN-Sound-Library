using Microsoft.Data.Sqlite;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// FTS5 索引维护（DATA_MODEL.md §4）：
/// fts_rowid 通过 <c>SELECT COALESCE(MAX(fts_rowid),0)+1 FROM audio_files</c> 分配；
/// 文本变更后按 rowid 删旧行再插新行（files_fts 为普通 FTS5 表——官方 'delete' 命令仅支持
/// external-content/contentless 表，故普通表用 DELETE FROM ... WHERE rowid 精确维护）；
/// content = file_name + display_name + description + notes + 标签名（空格分隔）。
/// 由 AudioFileRepository 的公开 Refresh 方法包装，供 Search/Tags 服务复用。
/// </summary>
internal static class FtsIndex
{
    internal static async Task<long> AllocateRowidAsync(SqliteConnection conn, SqliteTransaction tx, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(MAX(fts_rowid), 0) + 1 FROM audio_files";
        var value = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>刷新单文件 FTS：读当前文本 → 删旧行 → 插新行 → 回写 audio_files.fts_rowid。</summary>
    internal static async Task RefreshAsync(SqliteConnection conn, SqliteTransaction tx, string audioFileId, CancellationToken ct)
    {
        // 1. 读取当前 audio_files 行（rowid / fts_rowid / file_name）。
        long rowId;
        long ftsRowid;
        string fileName;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT rowid, fts_rowid, file_name FROM audio_files WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", audioFileId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return; // 文件记录已不存在，无需维护
            }

            rowId = reader.GetInt64(0);
            ftsRowid = reader.GetInt64(1);
            fileName = reader.GetString(2);
        }

        // 2. 读取用户元数据文本（display_name / description / notes）。
        var meta = await ReadMetaAsync(conn, tx, audioFileId, ct);

        // 3. 读取标签名（按归一名排序，保证 content 稳定）。
        var tagNames = new List<string>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText =
                "SELECT t.name FROM file_tags ft JOIN tags t ON t.id = ft.tag_id " +
                "WHERE ft.audio_file_id = $id ORDER BY t.normalized_name";
            cmd.Parameters.AddWithValue("$id", audioFileId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                tagNames.Add(reader.GetString(0));
            }
        }

        // 4. 组装 content：file_name + display_name + description + notes + 标签名（空格分隔）。
        var parts = new List<string> { fileName };
        if (!string.IsNullOrWhiteSpace(meta.DisplayName))
        {
            parts.Add(meta.DisplayName!);
        }

        if (!string.IsNullOrWhiteSpace(meta.Description))
        {
            parts.Add(meta.Description!);
        }

        if (!string.IsNullOrWhiteSpace(meta.Notes))
        {
            parts.Add(meta.Notes!);
        }

        parts.AddRange(tagNames);
        var content = string.Join(' ', parts);

        // 5. 已建立索引的行：按 rowid 删除旧行，再插入新行。
        //    说明：FTS5 官方的 INSERT ... VALUES('delete', ...) 命令仅适用于 external-content /
        //    contentless 表；files_fts 是普通表（DATA_MODEL §3 原样 DDL，不得改为外部内容表），
        //    普通 DELETE FROM files_fts WHERE rowid=? 即"按 rowid 精确维护"的官方路径。
        if (ftsRowid != 0)
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM files_fts WHERE rowid = $rid";
                cmd.Parameters.AddWithValue("$rid", ftsRowid);
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        // 6. 分配/复用 rowid，插入新行，并回写 audio_files.fts_rowid。
        //    新行必须按规范 MAX(fts_rowid)+1 分配（与 ux_audio_files_ftsrow 唯一约束配合，禁止复用 rowid）。
        var newRowid = ftsRowid != 0 ? ftsRowid : await AllocateRowidAsync(conn, tx, ct);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO files_fts(rowid, file_id, content) VALUES ($rid, $fid, $content)";
            cmd.Parameters.AddWithValue("$rid", newRowid);
            cmd.Parameters.AddWithValue("$fid", audioFileId);
            cmd.Parameters.AddWithValue("$content", content);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE audio_files SET fts_rowid = $rid WHERE id = $id";
            cmd.Parameters.AddWithValue("$rid", newRowid);
            cmd.Parameters.AddWithValue("$id", audioFileId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task<(string? DisplayName, string? Description, string? Notes)> ReadMetaAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string audioFileId,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "SELECT display_name, description, notes FROM file_user_meta WHERE audio_file_id = $id";
        cmd.Parameters.AddWithValue("$id", audioFileId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return (null, null, null);
        }

        return (
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2));
    }
}
