using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 用户元数据仓储（MetadataRepository）：file_user_meta + tags + file_tags + categories。
/// 所有写操作都在单事务内完成，并同步刷新 FTS 与反规范化副本 audio_files.favorite
/// （DATA_MODEL §2/§4）。批量编辑 <see cref="ApplyEditsAsync"/> 全程一个事务，任一条失败整体回滚。
/// </summary>
public sealed partial class MetadataRepository
{
    private readonly IDatabase _database;

    public MetadataRepository(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>读取文件详情投影（技术字段 + 用户元数据 + 标签 + 分类名）。</summary>
    public async Task<AudioFileDetails?> GetDetailsAsync(string audioFileId, CancellationToken ct)
    {
        AudioFile? file = null;
        await using (var cmd = _database.Connection.CreateCommand())
        {
            cmd.CommandText =
                "SELECT id, library_id, path, file_name, extension, file_size, modified_time_ms, duration_ms, " +
                "sample_rate, channels, bit_depth, bitrate, codec, embedded_meta_json, probe_status, " +
                "probe_error, content_hash, hash_status, hashed_at_ms, platform_asset_id, " +
                "platform_sync_state, favorite, state, fts_rowid, first_seen_at_ms, updated_at_ms, last_seen_scan_id " +
                "FROM audio_files WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", audioFileId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                file = RowMappers.MapAudioFile(reader);
            }
        }

        if (file is null)
        {
            return null;
        }

        string? displayName = null;
        string? categoryId = null;
        string? categoryName = null;
        string? description = null;
        string? notes = null;
        var favorite = false;
        long? favoritedAtMs = null;
        var source = MetaSource.User;
        var metaUpdatedAtMs = 0L;

        await using (var cmd = _database.Connection.CreateCommand())
        {
            cmd.CommandText =
                "SELECT m.display_name, m.category_id, c.name, m.description, m.notes, m.favorite, " +
                "m.favorited_at_ms, m.source, m.updated_at_ms " +
                "FROM file_user_meta m LEFT JOIN categories c ON c.id = m.category_id " +
                "WHERE m.audio_file_id = $id";
            cmd.Parameters.AddWithValue("$id", audioFileId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                displayName = reader.IsDBNull(0) ? null : reader.GetString(0);
                categoryId = reader.IsDBNull(1) ? null : reader.GetString(1);
                categoryName = reader.IsDBNull(2) ? null : reader.GetString(2);
                description = reader.IsDBNull(3) ? null : reader.GetString(3);
                notes = reader.IsDBNull(4) ? null : reader.GetString(4);
                favorite = reader.GetInt64(5) != 0;
                favoritedAtMs = reader.IsDBNull(6) ? null : reader.GetInt64(6);
                source = (MetaSource)reader.GetInt32(7);
                metaUpdatedAtMs = reader.GetInt64(8);
            }
        }

        var tags = await ListTagsByFileAsync(audioFileId, ct);
        return new AudioFileDetails(
            file, displayName, categoryId, categoryName, description, notes,
            favorite, favoritedAtMs, source, metaUpdatedAtMs, tags);
    }

    // --------------------------------------------------------------------
    // 单字段设置（各自单事务；变更文本字段时同步刷新 FTS）
    // --------------------------------------------------------------------

    public Task SetDisplayNameAsync(string audioFileId, string? displayName, MetaSource source, long updatedAtMs, CancellationToken ct)
        => RunWithFtsAsync(audioFileId, (conn, tx) => SetTextCoreAsync(conn, tx, audioFileId, "display_name", displayName, source, updatedAtMs, ct), ct);

    public Task SetDescriptionAsync(string audioFileId, string? description, MetaSource source, long updatedAtMs, CancellationToken ct)
        => RunWithFtsAsync(audioFileId, (conn, tx) => SetTextCoreAsync(conn, tx, audioFileId, "description", description, source, updatedAtMs, ct), ct);

    public Task SetNotesAsync(string audioFileId, string? notes, MetaSource source, long updatedAtMs, CancellationToken ct)
        => RunWithFtsAsync(audioFileId, (conn, tx) => SetTextCoreAsync(conn, tx, audioFileId, "notes", notes, source, updatedAtMs, ct), ct);

    public Task SetCategoryAsync(string audioFileId, string? categoryId, MetaSource source, long updatedAtMs, CancellationToken ct)
        => RunWithFtsAsync(audioFileId, (conn, tx) => SetCategoryCoreAsync(conn, tx, audioFileId, categoryId, source, updatedAtMs, ct), ct);

    /// <summary>
    /// 设置收藏：file_user_meta 为权威（含 favorited_at_ms），
    /// 同事务维护反规范化副本 audio_files.favorite（DATA_MODEL §2）。
    /// </summary>
    public async Task SetFavoriteAsync(string audioFileId, bool favorite, long updatedAtMs, CancellationToken ct)
    {
        await _database.InTransactionAsync(async (conn, tx) =>
        {
            await UpsertFavoriteCoreAsync(conn, tx, audioFileId, favorite, updatedAtMs, ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// 全量替换文件标签：按归一名建/复用 tags，删旧挂接、插新挂接，单事务后刷新 FTS。
    /// </summary>
    public async Task SetTagsAsync(string audioFileId, IReadOnlyList<TagInput> tags, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tags);
        await _database.InTransactionAsync(async (conn, tx) =>
        {
            await SetTagsCoreAsync(conn, tx, audioFileId, tags, ct);
            await FtsIndex.RefreshAsync(conn, tx, audioFileId, ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// 批量编辑：一组 <see cref="AudioFileFieldEdit"/> 在同一个事务内应用
    /// （任一条失败整体回滚），受影响的文件每件只刷新一次 FTS。
    /// </summary>
    public async Task<int> ApplyEditsAsync(IReadOnlyList<AudioFileFieldEdit> edits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (edits.Count == 0)
        {
            return 0;
        }

        return await _database.InTransactionAsync(async (conn, tx) =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var touched = new HashSet<string>(StringComparer.Ordinal);

            foreach (var edit in edits)
            {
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

                touched.Add(edit.AudioFileId);
            }

            foreach (var id in touched)
            {
                await FtsIndex.RefreshAsync(conn, tx, id, ct);
            }

            return edits.Count;
        }, ct);
    }
}
