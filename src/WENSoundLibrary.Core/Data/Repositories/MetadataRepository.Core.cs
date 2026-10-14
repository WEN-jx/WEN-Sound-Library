using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>MetadataRepository 的事务内核与分类/标签查询（partial 同文件拆分）。</summary>
public sealed partial class MetadataRepository
{
    private Task RunWithFtsAsync(
        string audioFileId,
        Func<SqliteConnection, SqliteTransaction, Task> body,
        CancellationToken ct)
        => _database.InTransactionAsync(async (conn, tx) =>
        {
            await body(conn, tx);
            // 文本类字段变更后必须刷新 FTS（content 含 display_name/description/notes/标签）。
            await FtsIndex.RefreshAsync(conn, tx, audioFileId, ct);
            return true;
        }, ct);

    /// <summary>写 text 字段（display_name/description/notes）：UPSERT + source 归属 + 刷新 FTS。</summary>
    private static async Task SetTextCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string audioFileId,
        string column,
        string? value,
        MetaSource source,
        long updatedAtMs,
        CancellationToken ct)
    {
        // 注意：INSERT 与 UPDATE 两个分支都必须携带目标列的值（新行走 INSERT 分支）。
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            $"INSERT INTO file_user_meta (audio_file_id, {column}, updated_at_ms, source) " +
            $"VALUES ($id, $val, $uat, $src) " +
            $"ON CONFLICT(audio_file_id) DO UPDATE SET {column} = $val, updated_at_ms = $uat, source = $src";
        cmd.Parameters.AddWithValue("$id", audioFileId);
        cmd.Parameters.AddWithValue("$val", (object?)value ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$src", (int)source);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task SetCategoryCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string audioFileId,
        string? categoryId,
        MetaSource source,
        long updatedAtMs,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO file_user_meta (audio_file_id, display_name, category_id, description, notes, favorite, favorited_at_ms, updated_at_ms, source) " +
            "VALUES ($id, NULL, $cat, NULL, NULL, 0, NULL, $uat, $src) " +
            "ON CONFLICT(audio_file_id) DO UPDATE SET category_id = $cat, updated_at_ms = $uat, source = $src";
        cmd.Parameters.AddWithValue("$id", audioFileId);
        cmd.Parameters.AddWithValue("$cat", (object?)categoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$src", (int)source);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpsertFavoriteCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string audioFileId,
        bool favorite,
        long updatedAtMs,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO file_user_meta (audio_file_id, display_name, category_id, description, notes, favorite, favorited_at_ms, updated_at_ms, source) " +
            "VALUES ($id, NULL, NULL, NULL, NULL, $fav, $favAt, $uat, 2) " +
            "ON CONFLICT(audio_file_id) DO UPDATE SET favorite = $fav, favorited_at_ms = $favAt, updated_at_ms = $uat";
        cmd.Parameters.AddWithValue("$id", audioFileId);
        cmd.Parameters.AddWithValue("$fav", favorite ? 1 : 0);
        cmd.Parameters.AddWithValue("$favAt", favorite ? updatedAtMs : DBNull.Value);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        await cmd.ExecuteNonQueryAsync(ct);

        // 反规范化副本：与 file_user_meta.favorite 同事务维护（DATA_MODEL §2）。
        await using var mirrorCmd = conn.CreateCommand();
        mirrorCmd.Transaction = tx;
        mirrorCmd.CommandText = "UPDATE audio_files SET favorite = $fav WHERE id = $id";
        mirrorCmd.Parameters.AddWithValue("$fav", favorite ? 1 : 0);
        mirrorCmd.Parameters.AddWithValue("$id", audioFileId);
        await mirrorCmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task SetTagsCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string audioFileId,
        IReadOnlyList<TagInput> tags,
        CancellationToken ct)
    {
        // 1. 归一化去重（显示名可重复但挂接唯一）。
        var normalized = new List<(string Name, string Normalized, MetaSource Source)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            if (string.IsNullOrWhiteSpace(tag.Name))
            {
                continue;
            }

            var normalizedName = tag.Name.Trim().ToLowerInvariant();
            if (seen.Add(normalizedName))
            {
                normalized.Add((tag.Name.Trim(), normalizedName, tag.Source));
            }
        }

        // 2. 建/复用 tags 行（ux_tags_normalized 唯一；已存在则保留原展示名）。
        var tagIds = new List<string>(normalized.Count);
        foreach (var (name, normalizedName, _) in normalized)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                "INSERT INTO tags (id, name, normalized_name, created_at_ms) " +
                "VALUES ($id, $name, $norm, $cat) ON CONFLICT(normalized_name) DO NOTHING";
            cmd.Parameters.AddWithValue("$id", Common.Ids.NewId());
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$norm", normalizedName);
            cmd.Parameters.AddWithValue("$cat", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await cmd.ExecuteNonQueryAsync(ct);

            await using var idCmd = conn.CreateCommand();
            idCmd.Transaction = tx;
            idCmd.CommandText = "SELECT id FROM tags WHERE normalized_name = $norm";
            idCmd.Parameters.AddWithValue("$norm", normalizedName);
            var id = await idCmd.ExecuteScalarAsync(ct);
            tagIds.Add(Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
        }

        // 3. 删除不在新集合中的旧挂接，再插入新挂接（全量替换语义）。
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            if (tagIds.Count == 0)
            {
                cmd.CommandText = "DELETE FROM file_tags WHERE audio_file_id = $id";
            }
            else
            {
                var placeholders = string.Join(',', tagIds.Select((_, i) => "$t" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                cmd.CommandText = $"DELETE FROM file_tags WHERE audio_file_id = $id AND tag_id NOT IN ({placeholders})";
                for (var i = 0; i < tagIds.Count; i++)
                {
                    cmd.Parameters.AddWithValue("$t" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), tagIds[i]);
                }
            }

            cmd.Parameters.AddWithValue("$id", audioFileId);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        foreach (var (tagId, index) in tagIds.Select((t, i) => (t, i)))
        {
            var source = normalized[index].Source;
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                "INSERT INTO file_tags (audio_file_id, tag_id, source, created_at_ms) " +
                "VALUES ($id, $tag, $src, $cat) ON CONFLICT(audio_file_id, tag_id) DO UPDATE SET source = excluded.source";
            cmd.Parameters.AddWithValue("$id", audioFileId);
            cmd.Parameters.AddWithValue("$tag", tagId);
            cmd.Parameters.AddWithValue("$src", (int)source);
            cmd.Parameters.AddWithValue("$cat", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // --------------------------------------------------------------------
    // 分类 / 标签查询
    // --------------------------------------------------------------------

    public async Task<CategoryRecord?> GetCategoryAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT id, name, ucs_cat_id, parent_id, is_custom, sort_order, created_at_ms " +
            "FROM categories WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapCategory(reader) : null;
    }

    /// <summary>全部分类（筛选面板/设置页用；categories 规模有界，非音频文件量级）。</summary>
    public async Task<IReadOnlyList<CategoryRecord>> ListCategoriesAsync(CancellationToken ct)
    {
        var result = new List<CategoryRecord>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT id, name, ucs_cat_id, parent_id, is_custom, sort_order, created_at_ms " +
            "FROM categories ORDER BY sort_order, name COLLATE NOCASE";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapCategory(reader));
        }

        return result;
    }

    public async Task InsertCategoryAsync(CategoryRecord category, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(category);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO categories (id, name, ucs_cat_id, parent_id, is_custom, sort_order, created_at_ms) " +
            "VALUES ($id, $name, $ucs, $parent, $custom, $sort, $cat)";
        cmd.Parameters.AddWithValue("$id", category.Id);
        cmd.Parameters.AddWithValue("$name", category.Name);
        cmd.Parameters.AddWithValue("$ucs", (object?)category.UcsCatId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$parent", (object?)category.ParentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$custom", category.IsCustom ? 1 : 0);
        cmd.Parameters.AddWithValue("$sort", category.SortOrder);
        cmd.Parameters.AddWithValue("$cat", category.CreatedAtMs);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>文件的标签列表（按归一名排序；Source 来自 file_tags.source）。</summary>
    public async Task<IReadOnlyList<TagRecord>> ListTagsByFileAsync(string audioFileId, CancellationToken ct)
    {
        var result = new List<TagRecord>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT t.id, t.name, t.normalized_name, ft.source, t.created_at_ms " +
            "FROM file_tags ft JOIN tags t ON t.id = ft.tag_id " +
            "WHERE ft.audio_file_id = $id ORDER BY t.normalized_name";
        cmd.Parameters.AddWithValue("$id", audioFileId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new TagRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                (MetaSource)reader.GetInt32(3),
                reader.GetInt64(4)));
        }

        return result;
    }

    /// <summary>标签字典（筛选 chips 用；tags 规模有界，非音频文件量级）。</summary>
    public async Task<IReadOnlyList<TagRecord>> ListTagsAsync(CancellationToken ct)
    {
        var result = new List<TagRecord>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT id, name, normalized_name, 2, created_at_ms FROM tags ORDER BY normalized_name";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new TagRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                (MetaSource)reader.GetInt32(3),
                reader.GetInt64(4)));
        }

        return result;
    }

    private static CategoryRecord MapCategory(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        Name: reader.GetString(1),
        UcsCatId: reader.IsDBNull(2) ? null : reader.GetString(2),
        ParentId: reader.IsDBNull(3) ? null : reader.GetString(3),
        IsCustom: reader.GetInt64(4) != 0,
        SortOrder: reader.GetInt32(5),
        CreatedAtMs: reader.GetInt64(6));
}
