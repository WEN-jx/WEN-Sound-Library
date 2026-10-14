using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Search;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// audio_files 列表查询（keyset 分页）与同内容提示查询。
/// 单独拆文件保持单个类文件的体积可控；与 <see cref="AudioFileRepository"/> 同属一个 partial 类。
/// </summary>
public sealed partial class AudioFileRepository
{
    /// <summary>
    /// 应用重命名后的物理路径更新（RenameEngine 物理改名，同事务内与 rename_history 一起提交）。
    /// 施工单允许仅在缺方法时扩展本文件；路径/文件名/扩展名三列一并更新。
    /// </summary>
    public async Task<bool> UpdatePathAsync(
        string id,
        string newPath,
        string newFileName,
        string newExtension,
        long updatedAtMs,
        CancellationToken ct)
        => await UpdatePathCoreAsync(id, newPath, newFileName, newExtension, updatedAtMs, transaction: null, ct);

    /// <summary>
    /// 在调用方事务内应用重命名后的物理路径更新（Stage 4+5 扩展：与 rename_history
    /// 同事务提交，File.Move 之后数据库要么整笔落库要么整笔回滚）。
    /// </summary>
    public Task UpdatePathAsync(
        string id,
        string newPath,
        string newFileName,
        string newExtension,
        long updatedAtMs,
        SqliteTransaction tx,
        CancellationToken ct)
        => UpdatePathCoreAsync(id, newPath, newFileName, newExtension, updatedAtMs, tx, ct);

    private async Task<bool> UpdatePathCoreAsync(
        string id,
        string newPath,
        string newFileName,
        string newExtension,
        long updatedAtMs,
        SqliteTransaction? transaction,
        CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        if (transaction is not null)
        {
            cmd.Transaction = transaction;
        }

        cmd.CommandText =
            "UPDATE audio_files SET path = $p, file_name = $fn, extension = $ext, updated_at_ms = $uat WHERE id = $id";
        cmd.Parameters.AddWithValue("$p", newPath);
        cmd.Parameters.AddWithValue("$fn", newFileName);
        cmd.Parameters.AddWithValue("$ext", newExtension);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }
    /// <summary>
    /// 列表投影查询：只取分页行（禁 OFFSET 深翻页，DATA_MODEL §4）。
    /// 排序键重复时以 id 决胜（<c>(k, id)</c> 双重游标），保证翻页不重不漏。
    /// 标签对分页行做一次 IN 批量查询填充，避免主 SQL 聚合全表。
    /// </summary>
    public async Task<IReadOnlyList<AudioListItem>> QueryListItemsAsync(AudioListItemQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        var limit = Math.Clamp(query.Limit, 1, 1000);
        var desc = query.Descending;
        var sortColumn = SortColumn(query.SortField);

        var where = new List<string> { "f.library_id = $lib" };
        if (query.CategoryId is not null)
        {
            where.Add("m.category_id = $cat");
        }

        if (query.Favorite.HasValue)
        {
            // 收藏筛选用反规范化副本 audio_files.favorite（DATA_MODEL §4）。
            where.Add("f.favorite = $fav");
        }

        if (query.TagNames is { Count: > 0 })
        {
            for (var i = 0; i < query.TagNames.Count; i++)
            {
                where.Add(
                    "EXISTS (SELECT 1 FROM file_tags ft JOIN tags t ON t.id = ft.tag_id " +
                    "WHERE ft.audio_file_id = f.id AND t.normalized_name = $tag" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
            }
        }

        // keyset 游标：排序键 + id 双重条件（逆序镜像处理）。
        // 数值排序的 NULL 键游标：调用方显式传 AfterSortValue=null 表示上一页末行排序键为 NULL。
        if (query.AfterId is not null)
        {
            if (query.SortField == AudioSortField.Name && query.AfterFileName is null)
            {
                throw new ArgumentException("Name 排序的 keyset 游标必须提供 AfterFileName。", nameof(query));
            }

            var op = desc ? "<" : ">";
            if (query.SortField == AudioSortField.Name)
            {
                where.Add(
                    $"(f.file_name COLLATE NOCASE {op} $k1 OR (f.file_name COLLATE NOCASE = $k1 AND f.id {op} $k2))");
            }
            else if (query.AfterSortValue.HasValue)
            {
                // 非 NULL 键游标。降序时 NULL 排在所有非 NULL 之后，必须追加 NULL 尾部队列。
                where.Add(desc
                    ? $"(({sortColumn} IS $v AND f.id {op} $k2) OR ({sortColumn} {op} $v) OR {sortColumn} IS NULL)"
                    : $"(({sortColumn} IS $v AND f.id {op} $k2) OR ({sortColumn} {op} $v))");
            }
            else
            {
                // 上一页末行排序键本身为 NULL：升序 NULL 组在最前，翻过它之后剩余行全是非 NULL；
                // 降序 NULL 组在最后，只可能剩余同组的更小 id。
                where.Add(desc
                    ? $"({sortColumn} IS NULL AND f.id {op} $k2)"
                    : $"(({sortColumn} IS NULL AND f.id {op} $k2) OR {sortColumn} IS NOT NULL)");
            }
        }

        var orderDirection = desc ? "DESC" : "ASC";
        var sql =
            "SELECT f.id, f.file_name, m.display_name, f.extension, f.path, f.file_size, " +
            "f.duration_ms, f.sample_rate, f.channels, f.state, f.favorite, m.category_id, c.name " +
            "FROM audio_files f " +
            "LEFT JOIN file_user_meta m ON m.audio_file_id = f.id " +
            "LEFT JOIN categories c ON c.id = m.category_id " +
            (where.Count > 0 ? "WHERE " + string.Join(" AND ", where) + " " : string.Empty) +
            $"ORDER BY {OrderByClause(query.SortField)} {orderDirection}, f.id {orderDirection} " +
            "LIMIT $n";

        var page = new List<AudioListItem>();
        await using (var cmd = _database.Connection.CreateCommand())
        {
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$lib", query.LibraryId);
            cmd.Parameters.AddWithValue("$cat", (object?)query.CategoryId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$fav", query.Favorite.HasValue ? (query.Favorite.Value ? 1 : 0) : DBNull.Value);
            if (query.TagNames is not null)
            {
                for (var i = 0; i < query.TagNames.Count; i++)
                {
                    cmd.Parameters.AddWithValue(
                        "$tag" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        query.TagNames[i].Trim().ToLowerInvariant());
                }
            }

            if (query.AfterId is not null)
            {
                if (query.SortField == AudioSortField.Name)
                {
                    cmd.Parameters.AddWithValue("$k1", query.AfterFileName!);
                }
                else
                {
                    cmd.Parameters.AddWithValue("$v", (object?)query.AfterSortValue ?? DBNull.Value);
                }

                cmd.Parameters.AddWithValue("$k2", query.AfterId);
            }

            cmd.Parameters.AddWithValue("$n", limit);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                page.Add(new AudioListItem(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt64(5),
                    reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    reader.IsDBNull(7) ? null : reader.GetInt32(7),
                    reader.IsDBNull(8) ? null : reader.GetInt32(8),
                    (AudioFileState)reader.GetInt32(9),
                    reader.GetInt64(10) != 0,
                    reader.IsDBNull(11) ? null : reader.GetString(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12),
                    Array.Empty<string>()));
            }
        }

        if (page.Count == 0)
        {
            return page;
        }

        // 分页行标签二次批量查询（一次 IN，避免逐行 N+1）。
        await FillTagsAsync(page, ct);
        return page;
    }

    /// <summary>
    /// 同内容提示查询（DATA_MODEL §4）：仅当 hash_status=Computed(2) 才提示，只提示不合并
    /// （ARCHITECTURE §6：不同物理副本绝不错误合并）。
    /// </summary>
    public async Task<IReadOnlyList<AudioFile>> FindSameContentAsync(
        string audioFileId,
        string contentHash,
        int limit = 20,
        CancellationToken ct = default)
    {
        var clamped = Math.Clamp(limit, 1, 200);
        var result = new List<AudioFile>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            $"SELECT {AudioFileColumns} FROM audio_files " +
            "WHERE content_hash = $h AND hash_status = 2 AND id <> $id " +
            "ORDER BY id LIMIT $n";
        cmd.Parameters.AddWithValue("$h", contentHash);
        cmd.Parameters.AddWithValue("$id", audioFileId);
        cmd.Parameters.AddWithValue("$n", clamped);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(RowMappers.MapAudioFile(reader));
        }

        return result;
    }

    private async Task FillTagsAsync(List<AudioListItem> page, CancellationToken ct)
    {
        var ids = page.Select(p => p.Id).ToList();
        var tagsByFile = ids.ToDictionary(_ => _, _ => new List<string>(), StringComparer.Ordinal);

        var inNames = new List<string>(ids.Count);
        for (var i = 0; i < ids.Count; i++)
        {
            inNames.Add("$p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT ft.audio_file_id, t.name FROM file_tags ft JOIN tags t ON t.id = ft.tag_id " +
            "WHERE ft.audio_file_id IN (" + string.Join(',', inNames) + ") " +
            "ORDER BY t.normalized_name";
        for (var i = 0; i < ids.Count; i++)
        {
            cmd.Parameters.AddWithValue("$p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), ids[i]);
        }

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var fileId = reader.GetString(0);
            var name = reader.GetString(1);
            if (tagsByFile.TryGetValue(fileId, out var list))
            {
                list.Add(name);
            }
        }

        for (var i = 0; i < page.Count; i++)
        {
            page[i] = page[i] with { Tags = tagsByFile[page[i].Id] };
        }
    }

    // --------------------------------------------------------------------
    // 统一检索（AudioSearchService 的 SQL 层）：FTS5 + 多维过滤 + keyset 游标 + 计数 + facets
    // 所有 SQL 均带参数化；文件夹前缀 LIKE 通配符转义；无 OFFSET 深翻页（DATA_MODEL §4）。
    // --------------------------------------------------------------------

    /// <summary>
    /// 检索分页查询：文本过滤走 files_fts MATCH（DATA_MODEL §4 的 JOIN 语义），
    /// 其余过滤走索引；游标非空 = keyset 续页（排序键 + id 双重条件）。
    /// </summary>
    public async Task<IReadOnlyList<AudioListItem>> QuerySearchItemsAsync(
        AudioSearchQuery query,
        SearchTextFilter? text,
        SearchCursor? cursor,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        var limit = Math.Clamp(query.PageSize, 1, 1000);
        var desc = query.Descending;
        var direction = desc ? "DESC" : "ASC";

        await using var cmd = _database.Connection.CreateCommand();
        var where = new List<string>();
        var from = AppendSearchFilters(query, text, cmd, where, dimension: null);
        // SQLite otherwise probes the per-library index repeatedly and sorts the entire
        // multi-library result. The global name index supplies rows in keyset order.
        if (text?.MatchExpression is null && query.SortField == AudioSortField.Name &&
            query.LibraryIds is { Count: > 1 })
        {
            from = from.Replace("FROM audio_files f ",
                "FROM audio_files f INDEXED BY ix_audio_files_global_name ", StringComparison.Ordinal);
        }
        AppendCursorClause(cursor, where);

        // 游标参数绑定：Name 排序绑 $k1(排序键)+$k2(id)；数值排序绑 $v(可空键)+$k2(id)。
        if (cursor is not null)
        {
            if (cursor.SortField == AudioSortField.Name)
            {
                cmd.Parameters.AddWithValue("$k1", cursor.AfterFileName ?? string.Empty);
            }
            else
            {
                cmd.Parameters.AddWithValue("$v", (object?)cursor.AfterSortValue ?? DBNull.Value);
            }

            cmd.Parameters.AddWithValue("$k2", cursor.AfterId);
        }

        var whereClause = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) + " " : string.Empty;
        cmd.CommandText =
            "SELECT f.id, f.file_name, m.display_name, f.extension, f.path, f.file_size, " +
            "f.duration_ms, f.sample_rate, f.channels, f.state, f.favorite, m.category_id, c.name " +
            from +
            whereClause +
            $"ORDER BY {OrderByClause(query.SortField)} {direction}, f.id {direction} " +
            "LIMIT $n";
        cmd.Parameters.AddWithValue("$n", limit);

        var page = new List<AudioListItem>();
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                page.Add(new AudioListItem(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt64(5),
                    reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    reader.IsDBNull(7) ? null : reader.GetInt32(7),
                    reader.IsDBNull(8) ? null : reader.GetInt32(8),
                    (AudioFileState)reader.GetInt32(9),
                    reader.GetInt64(10) != 0,
                    reader.IsDBNull(11) ? null : reader.GetString(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12),
                    Array.Empty<string>()));
            }
        }

        if (page.Count == 0)
        {
            return page;
        }

        await FillTagsAsync(page, ct);
        return page;
    }

    /// <summary>
    /// 检索计数（ApproxTotal 的精确实现）。COUNT 走同一过滤条件；
    /// 大库上额外做三类查询计划守卫，避免对每条资产重复探测：
    /// ① 全库无过滤 → 直接 COUNT(audio_files)；
    /// ② 仅 FTS 文本 → 直接 COUNT(files_fts MATCH)；
    /// ③ 含标签过滤 → 从标签侧驱动交集计数，而非逐行 EXISTS 探测。
    /// </summary>
    public async Task<long> CountSearchAsync(
        AudioSearchQuery query,
        SearchTextFilter? text,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var cmd = _database.Connection.CreateCommand();
        if (text?.MatchExpression is null && text?.LikePattern is null &&
            query.LibraryIds is not { Count: > 0 } && query.FolderPathPrefix is null &&
            query.TagNames is not { Count: > 0 } && query.CategoryId is null &&
            query.Favorite is null && query.Formats is not { Count: > 0 } &&
            query.MinDurationMs is null && query.MaxDurationMs is null &&
            query.SampleRates is not { Count: > 0 } && query.BitDepths is not { Count: > 0 } &&
            query.States is not { Count: > 0 })
        {
            cmd.CommandText = "SELECT COUNT(*) FROM audio_files";
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }

        if (text?.MatchExpression is not null && text?.LikePattern is null &&
            query.LibraryIds is not { Count: > 0 } && query.FolderPathPrefix is null &&
            query.TagNames is not { Count: > 0 } && query.CategoryId is null &&
            query.Favorite is null && query.Formats is not { Count: > 0 } &&
            query.MinDurationMs is null && query.MaxDurationMs is null &&
            query.SampleRates is not { Count: > 0 } && query.BitDepths is not { Count: > 0 } &&
            query.States is not { Count: > 0 })
        {
            cmd.CommandText = "SELECT COUNT(*) FROM files_fts WHERE files_fts MATCH $m";
            cmd.Parameters.AddWithValue("$m", text!.MatchExpression);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }

        // 标签过滤：标签侧做一次交集（GROUP BY + HAVING），再与 audio_files 内连接套用其余过滤。
        // 直接 SELECT COUNT(*) + 逐行 EXISTS 会在 30 万级库上对每条资产做次查询，代价不可控。
        if (text?.MatchExpression is null && text?.LikePattern is null && query.TagNames is { Count: > 0 })
        {
            var names = new List<string>(query.TagNames.Count);
            var distinctTags = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < query.TagNames.Count; i++)
            {
                var normalized = query.TagNames[i].Trim().ToLowerInvariant();
                distinctTags.Add(normalized);
                names.Add("$tn" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue(
                    "$tn" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), normalized);
            }

            var tagWhere = new List<string>();
            var tagFrom = AppendSearchFilters(query with { TagNames = null }, text, cmd, tagWhere, dimension: null);
            if (query.CategoryId is null)
            {
                tagFrom = StripMetaJoins(tagFrom);
            }

            var whereClause = tagWhere.Count > 0 ? "WHERE " + string.Join(" AND ", tagWhere) : string.Empty;
            var tagDriven =
                $"(SELECT ft.audio_file_id FROM file_tags ft JOIN tags t ON t.id = ft.tag_id " +
                $"WHERE t.normalized_name IN ({string.Join(',', names)}) GROUP BY ft.audio_file_id " +
                $"HAVING COUNT(DISTINCT t.normalized_name) = $tagcount) s ";

            cmd.CommandText =
                "SELECT COUNT(*) FROM " + tagDriven +
                tagFrom.Replace("FROM audio_files f ", "JOIN audio_files f ON f.id = s.audio_file_id ", StringComparison.Ordinal) +
                (whereClause.Length == 0 ? string.Empty : " " + whereClause);
            cmd.Parameters.AddWithValue("$tagcount", distinctTags.Count);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }

        var where = new List<string>();
        // A count never needs category display joins. For unfiltered browse and broad
        // FTS queries these joins otherwise cost one lookup per matching asset.
        var from = AppendSearchFilters(query, text, cmd, where, dimension: null);
        if (query.CategoryId is null)
        {
            from = StripMetaJoins(from);
        }

        cmd.CommandText = "SELECT COUNT(*) " + from + (where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 去掉只为取分类名的两个 LEFT JOIN。分类过滤未启用时它们对计数/facets 无贡献，
    /// 却会让优化器按 (audio_files × file_user_meta) 行数做索引探测（30 万级实测 4× 差距）。
    /// </summary>
    private static string StripMetaJoins(string from) => from
        .Replace("LEFT JOIN categories c ON c.id = m.category_id ", string.Empty, StringComparison.Ordinal)
        .Replace("LEFT JOIN file_user_meta m ON m.audio_file_id = f.id ", string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// 筛选器计数（facets）：在 scope 内按格式/采样率/位深/标签分组统计。
    /// 每个维度统计时剔除该维度自身的过滤条件（标准 faceted search 语义，避免自过滤为 0）；
    /// 全部为 SQL 内部分组（GROUP BY），不全表物化。
    /// </summary>
    public async Task<FacetSummary> QueryFacetsAsync(
        AudioSearchQuery scope,
        SearchTextFilter? text,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // Formats facet 键去掉前导点（与 AudioSearchQuery.Formats 的输入形式一致，如 "wav"）。
        var formats = await CountGroupAsync(scope, text, "substr(lower(f.extension), 2)", "substr(lower(f.extension), 2)", "Formats", "f.extension <> ''", null, 100, ct);
        var sampleRates = await CountGroupAsync(scope, text, "f.sample_rate", "f.sample_rate", "SampleRates", "f.sample_rate IS NOT NULL", null, 100, ct);
        var bitDepths = await CountGroupAsync(scope, text, "f.bit_depth", "f.bit_depth", "BitDepths", "f.bit_depth IS NOT NULL", null, 100, ct);
        var tags = await CountGroupAsync(scope, text, "t.name", "t.name", "Tags", null,
            "JOIN file_tags ft ON ft.audio_file_id = f.id JOIN tags t ON t.id = ft.tag_id", 200, ct);

        return new FacetSummary(
            formats,
            sampleRates.ToDictionary(kv => int.Parse(kv.Key, System.Globalization.CultureInfo.InvariantCulture), kv => kv.Value),
            bitDepths.ToDictionary(kv => int.Parse(kv.Key, System.Globalization.CultureInfo.InvariantCulture), kv => kv.Value),
            tags);
    }

    private async Task<IReadOnlyDictionary<string, long>> CountGroupAsync(
        AudioSearchQuery scope,
        SearchTextFilter? text,
        string selectExpr,
        string groupExpr,
        string dimension,
        string? extraWhere,
        string? extraJoins,
        int limit,
        CancellationToken ct)
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var cmd = _database.Connection.CreateCommand();
        var where = new List<string>();
        if (extraWhere is not null)
        {
            where.Add(extraWhere);
        }

        var from = AppendSearchFilters(scope, text, cmd, where, dimension);
        if (scope.CategoryId is null)
        {
            from = StripMetaJoins(from);
        }

        cmd.CommandText =
            $"SELECT {selectExpr} AS k, COUNT(*) {from}{(extraJoins is null ? string.Empty : extraJoins + " ")}" +
            (where.Count > 0 ? "WHERE " + string.Join(" AND ", where) + " " : string.Empty) +
            $"GROUP BY {groupExpr} ORDER BY 2 DESC, 1 LIMIT $lim";
        cmd.Parameters.AddWithValue("$lim", limit);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!reader.IsDBNull(0))
            {
                result[reader.GetString(0)] = reader.GetInt64(1);
            }
        }

        return result;
    }

    /// <summary>
    /// 组装检索过滤条件（keyset 游标条件除外）。返回 FROM 子句（按是否走 FTS 选择 JOIN 形态），
    /// 参数追加到 <paramref name="cmd"/>。<paramref name="dimension"/> 非空 = facets 统计时剔除该维度自身过滤。
    /// </summary>
    private static string AppendSearchFilters(
        AudioSearchQuery query,
        SearchTextFilter? text,
        SqliteCommand cmd,
        List<string> where,
        string? dimension)
    {
        if (text?.MatchExpression is not null)
        {
            // DATA_MODEL §4：files_fts MATCH → JOIN audio_files ON fts_rowid = rowid。
            where.Add("files_fts MATCH $m");
            cmd.Parameters.AddWithValue("$m", text.MatchExpression);
        }
        else if (text?.LikePattern is not null)
        {
            // FTS 解析失败降级：文件名 LIKE（通配符已由服务层转义，ESCAPE '\'）。
            where.Add("f.file_name LIKE $like ESCAPE '\\'");
            cmd.Parameters.AddWithValue("$like", text.LikePattern);
        }

        var from = text?.MatchExpression is not null
            ? "FROM files_fts fts JOIN audio_files f ON f.fts_rowid = fts.rowid AND f.fts_rowid <> 0 " +
              "LEFT JOIN file_user_meta m ON m.audio_file_id = f.id " +
              "LEFT JOIN categories c ON c.id = m.category_id "
            : "FROM audio_files f " +
              "LEFT JOIN file_user_meta m ON m.audio_file_id = f.id " +
              "LEFT JOIN categories c ON c.id = m.category_id ";

        if (query.LibraryIds is { Count: > 0 })
        {
            var names = new List<string>(query.LibraryIds.Count);
            for (var i = 0; i < query.LibraryIds.Count; i++)
            {
                names.Add("$l" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$l" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), query.LibraryIds[i]);
            }

            where.Add($"f.library_id IN ({string.Join(',', names)})");
        }

        if (!string.IsNullOrEmpty(query.FolderPathPrefix))
        {
            // 文件夹前缀：LIKE 'prefix%'，转义 \ % _ 三类通配符；不以分隔符结尾时补一个（避免 D:\Lib 误配 D:\Lib2）。
            var prefix = query.FolderPathPrefix!;
            var escaped = new System.Text.StringBuilder(prefix.Length + 2);
            foreach (var ch in prefix)
            {
                if (ch is '\\' or '%' or '_')
                {
                    escaped.Append('\\');
                }

                escaped.Append(ch);
            }

            if (!prefix.EndsWith('\\') && !prefix.EndsWith('/'))
            {
                escaped.Append('\\');
            }

            where.Add("f.path LIKE $pfx ESCAPE '\\'");
            cmd.Parameters.AddWithValue("$pfx", escaped.Append('%').ToString());
        }

        if (dimension != "Tags" && query.TagNames is { Count: > 0 })
        {
            // 标签 AND 语义：全部命中（每个标签一个 EXISTS）。
            for (var i = 0; i < query.TagNames.Count; i++)
            {
                where.Add(
                    "EXISTS (SELECT 1 FROM file_tags ft JOIN tags t ON t.id = ft.tag_id " +
                    "WHERE ft.audio_file_id = f.id AND t.normalized_name = $tag" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
                cmd.Parameters.AddWithValue(
                    "$tag" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    query.TagNames[i].Trim().ToLowerInvariant());
            }
        }

        if (query.CategoryId is not null)
        {
            where.Add("m.category_id = $cat");
            cmd.Parameters.AddWithValue("$cat", query.CategoryId);
        }

        if (query.Favorite.HasValue)
        {
            // 反规范化副本 audio_files.favorite（DATA_MODEL §4）。
            where.Add("f.favorite = $fav");
            cmd.Parameters.AddWithValue("$fav", query.Favorite.Value ? 1 : 0);
        }

        if (dimension != "Formats" && query.Formats is { Count: > 0 })
        {
            // 格式大小写归一（统一补前导点后小写比较）。
            var names = new List<string>(query.Formats.Count);
            for (var i = 0; i < query.Formats.Count; i++)
            {
                var ext = query.Formats[i].Trim().ToLowerInvariant();
                if (ext.Length > 0 && ext[0] != '.')
                {
                    ext = "." + ext;
                }

                names.Add("$e" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$e" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), ext);
            }

            where.Add($"lower(f.extension) IN ({string.Join(',', names)})");
        }

        if (query.MinDurationMs.HasValue)
        {
            where.Add("f.duration_ms >= $dmin");
            cmd.Parameters.AddWithValue("$dmin", (long)query.MinDurationMs.Value);
        }

        if (query.MaxDurationMs.HasValue)
        {
            where.Add("f.duration_ms <= $dmax");
            cmd.Parameters.AddWithValue("$dmax", (long)query.MaxDurationMs.Value);
        }

        if (dimension != "SampleRates" && query.SampleRates is { Count: > 0 })
        {
            where.Add(BuildInClause("f.sample_rate", "sr", query.SampleRates, cmd));
        }

        if (dimension != "BitDepths" && query.BitDepths is { Count: > 0 })
        {
            where.Add(BuildInClause("f.bit_depth", "bd", query.BitDepths, cmd));
        }

        if (query.States is { Count: > 0 })
        {
            var names = new List<string>(query.States.Count);
            for (var i = 0; i < query.States.Count; i++)
            {
                names.Add("$s" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$s" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), (int)query.States[i]);
            }

            where.Add($"f.state IN ({string.Join(',', names)})");
        }

        return from;
    }

    private static string BuildInClause(string column, string prefix, IReadOnlyList<int> values, SqliteCommand cmd)
    {
        var names = new List<string>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            names.Add("$" + prefix + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue(names[^1], values[i]);
        }

        return $"{column} IN ({string.Join(',', names)})";
    }

    /// <summary>keyset 游标条件（与 QueryListItemsAsync 同一套双重游标语义；游标值已由服务层校验）。</summary>
    private static void AppendCursorClause(SearchCursor? cursor, List<string> where)
    {
        if (cursor is null)
        {
            return;
        }

        var op = cursor.Descending ? "<" : ">";
        var sortColumn = SortColumn(cursor.SortField);
        if (cursor.SortField == AudioSortField.Name)
        {
            where.Add(
                $"(f.file_name COLLATE NOCASE {op} $k1 OR (f.file_name COLLATE NOCASE = $k1 AND f.id {op} $k2))");
        }
        else if (cursor.AfterSortValue.HasValue)
        {
            where.Add(cursor.Descending
                ? $"(({sortColumn} IS $v AND f.id {op} $k2) OR ({sortColumn} {op} $v) OR {sortColumn} IS NULL)"
                : $"(({sortColumn} IS $v AND f.id {op} $k2) OR ({sortColumn} {op} $v))");
        }
        else
        {
            where.Add(cursor.Descending
                ? $"({sortColumn} IS NULL AND f.id {op} $k2)"
                : $"(({sortColumn} IS NULL AND f.id {op} $k2) OR {sortColumn} IS NOT NULL)");
        }
    }

    private static string SortColumn(AudioSortField field) => field switch
    {
        AudioSortField.Name => "f.file_name",
        AudioSortField.DurationMs => "f.duration_ms",
        AudioSortField.FileSize => "f.file_size",
        AudioSortField.ModifiedTimeMs => "f.modified_time_ms",
        AudioSortField.CreatedAtMs => "f.first_seen_at_ms",
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "未知的排序字段。"),
    };

    private static string OrderByClause(AudioSortField field) => field switch
    {
        // Name 排序显式声明 COLLATE NOCASE，与游标谓词保持一致（命中 ix_audio_files_sort）。
        AudioSortField.Name => "f.file_name COLLATE NOCASE",
        _ => SortColumn(field),
    };
}
