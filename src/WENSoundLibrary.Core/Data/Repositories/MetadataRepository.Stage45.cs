using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// Stage 4+5 仓储扩展（施工单允许"仅在缺方法时扩展并报告"）：
/// 逐文件独立事务编辑（B 的语义：单文件失败不影响其他文件）、分类重名检查/重命名/删除解绑、
/// 重命名上下文批量读取。均为原仓储在 Stage 1 未提供的缺口方法。
/// </summary>
public sealed partial class MetadataRepository
{
    /// <summary>
    /// 单文件多字段编辑（一个事务 = 该文件全部字段原子；任一条失败整体回滚，不留部分写入）。
    /// <see cref="ApplyEditsAsync"/> 是整批单事务（任一失败整体回滚）——批量编辑需要的是
    /// "逐文件独立、失败收集"（施工单 B），故在服务层逐条调用本方法。
    /// </summary>
    public async Task ApplyEditAsync(AudioFileFieldEdit edit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(edit);

        await _database.InTransactionAsync(async (conn, tx) =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            if (edit.DisplayName is not null)
            {
                await SetTextCoreAsync(conn, tx, edit.AudioFileId, "display_name", edit.DisplayName, MetaSource.User, now, ct);
            }

            if (edit.CategoryId is not null)
            {
                await SetCategoryCoreAsync(conn, tx, edit.AudioFileId, edit.CategoryId, MetaSource.User, now, ct);
            }

            if (edit.Description is not null)
            {
                await SetTextCoreAsync(conn, tx, edit.AudioFileId, "description", edit.Description, MetaSource.User, now, ct);
            }

            if (edit.Notes is not null)
            {
                await SetTextCoreAsync(conn, tx, edit.AudioFileId, "notes", edit.Notes, MetaSource.User, now, ct);
            }

            if (edit.Favorite.HasValue)
            {
                await UpsertFavoriteCoreAsync(conn, tx, edit.AudioFileId, edit.Favorite.Value, now, ct);
            }

            if (edit.Tags is not null)
            {
                await SetTagsCoreAsync(conn, tx, edit.AudioFileId, edit.Tags, ct);
            }

            // 用户元数据变更必须触发 FTS 刷新（施工单 B；含标签/文本字段）。
            await FtsIndex.RefreshAsync(conn, tx, edit.AudioFileId, ct);
            return true;
        }, ct);
    }

    /// <summary>分类重名检查（忽略大小写）；<paramref name="excludeId"/> 非空时排除自身（重命名场景）。</summary>
    public async Task<bool> CategoryNameExistsAsync(string name, string? excludeId, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT 1 FROM categories WHERE name = $n COLLATE NOCASE AND ($ex IS NULL OR id <> $ex) LIMIT 1";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$ex", (object?)excludeId ?? DBNull.Value);
        var hit = await cmd.ExecuteScalarAsync(ct);
        return hit is not null;
    }

    /// <summary>重命名分类（唯一约束冲突时抛 SqliteException，由调用方转换为业务错误）。</summary>
    public async Task<bool> UpdateCategoryNameAsync(string id, string newName, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "UPDATE categories SET name = $n WHERE id = $id";
        cmd.Parameters.AddWithValue("$n", newName);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>
    /// 删除分类：先解除文件关联（category_id 置 NULL，不删文件），再删除分类行；
    /// 单事务保证不会出现悬空 category_id（FK 默认 NO ACTION）。
    /// </summary>
    public async Task<int> DeleteCategoryAsync(string id, long updatedAtMs, CancellationToken ct)
    {
        return await _database.InTransactionAsync(async (conn, tx) =>
        {
            await using var unlink = conn.CreateCommand();
            unlink.Transaction = tx;
            unlink.CommandText = "UPDATE file_user_meta SET category_id = NULL, updated_at_ms = $uat WHERE category_id = $id";
            unlink.Parameters.AddWithValue("$uat", updatedAtMs);
            unlink.Parameters.AddWithValue("$id", id);
            await unlink.ExecuteNonQueryAsync(ct);

            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM categories WHERE id = $id";
            del.Parameters.AddWithValue("$id", id);
            return await del.ExecuteNonQueryAsync(ct);
        }, ct);
    }

    /// <summary>
    /// 重命名上下文批量读取（预览/执行前的世界快照）：显示名优先、分类名、mtime、物理路径。
    /// IN 列表按 500 分块（AudioFileRepository.BatchSize 同规格），避免参数上限。
    /// </summary>
    public async Task<IReadOnlyList<RenameContextRow>> GetRenameContextsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var result = new List<RenameContextRow>(ids.Count);
        for (var offset = 0; offset < ids.Count; offset += AudioFileRepository.BatchSize)
        {
            var chunk = ids.Skip(offset).Take(AudioFileRepository.BatchSize).ToList();
            var placeholders = string.Join(',', chunk.Select((_, i) => "$p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            await using var cmd = _database.Connection.CreateCommand();
            cmd.CommandText =
                "SELECT f.id, f.path, f.file_name, f.extension, f.modified_time_ms, m.display_name, c.name " +
                "FROM audio_files f " +
                "LEFT JOIN file_user_meta m ON m.audio_file_id = f.id " +
                "LEFT JOIN categories c ON c.id = m.category_id " +
                "WHERE f.id IN (" + placeholders + ")";
            for (var i = 0; i < chunk.Count; i++)
            {
                cmd.Parameters.AddWithValue("$p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), chunk[i]);
            }

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new RenameContextRow(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6)));
            }
        }

        return result;
    }
}

/// <summary>重命名上下文行（RenameEngine 预览/执行使用的一次性投影）。</summary>
public sealed record RenameContextRow(
    string Id,
    string Path,
    string FileName,
    string Extension,
    long ModifiedTimeMs,
    string? DisplayName,
    string? CategoryName);

public sealed partial class MetadataRepository
{
    /// <summary>
    /// 事务内的显示名写入（RenameEngine/Undo 与 path、history、FTS 同事务提交）。
    /// </summary>
    public Task SetDisplayNameTxAsync(
        string audioFileId, string? displayName, MetaSource source, long updatedAtMs,
        SqliteTransaction tx, CancellationToken ct)
        => SetTextCoreAsync(tx.Connection!, tx, audioFileId, "display_name", displayName, source, updatedAtMs, ct);
}
