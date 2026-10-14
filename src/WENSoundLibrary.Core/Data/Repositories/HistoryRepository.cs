using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 历史仓储（HistoryRepository）：scan_sessions（扫描会话）、operation_log（重要操作登记）、
/// rename_history（重命名历史含回退）。三张表共同支撑"随时可回答发生了什么、是否可恢复"
/// （ARCHITECTURE §10）。
/// </summary>
public sealed class HistoryRepository
{
    private readonly IDatabase _database;

    public HistoryRepository(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    // --------------------------------------------------------------------
    // scan_sessions
    // --------------------------------------------------------------------

    public async Task InsertSessionAsync(ScanSession session, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO scan_sessions (id, library_id, mode, started_at_ms, finished_at_ms, status, cursor_path, " +
            "files_seen, added, updated, missing, errors, error_json) " +
            "VALUES ($id, $lib, $mode, $start, $fin, $st, $cur, $seen, $add, $upd, $miss, $err, $ej)";
        BindSession(cmd, session);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>刷新扫描进度（崩溃恢复游标 cursor_path 随进度推进）。</summary>
    public async Task<bool> UpdateSessionProgressAsync(
        string id,
        string? cursorPath,
        int filesSeen,
        int added,
        int updated,
        int missing,
        int errors,
        CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE scan_sessions SET cursor_path = $cur, files_seen = $seen, added = $add, updated = $upd, " +
            "missing = $miss, errors = $err WHERE id = $id";
        cmd.Parameters.AddWithValue("$cur", (object?)cursorPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$seen", filesSeen);
        cmd.Parameters.AddWithValue("$add", added);
        cmd.Parameters.AddWithValue("$upd", updated);
        cmd.Parameters.AddWithValue("$miss", missing);
        cmd.Parameters.AddWithValue("$err", errors);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<bool> FinishSessionAsync(
        string id,
        ScanSessionStatus status,
        string? errorJson,
        long finishedAtMs,
        CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE scan_sessions SET status = $st, error_json = $ej, finished_at_ms = $fin WHERE id = $id";
        cmd.Parameters.AddWithValue("$st", (int)status);
        cmd.Parameters.AddWithValue("$ej", (object?)errorJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fin", finishedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<ScanSession?> GetSessionAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"{SessionSelect} WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapSession(reader) : null;
    }

    public async Task<IReadOnlyList<ScanSession>> ListSessionsAsync(string libraryId, int limit, CancellationToken ct)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var result = new List<ScanSession>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"{SessionSelect} WHERE library_id = $l ORDER BY started_at_ms DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$l", libraryId);
        cmd.Parameters.AddWithValue("$n", clamped);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapSession(reader));
        }

        return result;
    }

    // --------------------------------------------------------------------
    // operation_log
    // --------------------------------------------------------------------

    public async Task InsertOperationAsync(OperationLogRecord entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO operation_log (id, kind, status, scope_json, started_at_ms, finished_at_ms, detail_json) " +
            "VALUES ($id, $kind, $st, $scope, $start, $fin, $detail)";
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$kind", entry.Kind);
        cmd.Parameters.AddWithValue("$st", entry.Status);
        cmd.Parameters.AddWithValue("$scope", (object?)entry.ScopeJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$start", entry.StartedAtMs);
        cmd.Parameters.AddWithValue("$fin", (object?)entry.FinishedAtMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$detail", (object?)entry.DetailJson ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> FinishOperationAsync(string id, int status, string? detailJson, long finishedAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE operation_log SET status = $st, detail_json = $detail, finished_at_ms = $fin WHERE id = $id";
        cmd.Parameters.AddWithValue("$st", status);
        cmd.Parameters.AddWithValue("$detail", (object?)detailJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fin", finishedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<OperationLogRecord?> GetOperationAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT id, kind, status, scope_json, started_at_ms, finished_at_ms, detail_json " +
            "FROM operation_log WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new OperationLogRecord(
                reader.GetString(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetString(6))
            : null;
    }

    // --------------------------------------------------------------------
    // rename_history
    // --------------------------------------------------------------------

    public async Task InsertRenameAsync(RenameHistoryEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO rename_history (id, audio_file_id, batch_id, rule_json, old_path, new_path, " +
            "old_file_name, new_file_name, status, error, created_at_ms, undone_at_ms) " +
            "VALUES ($id, $fid, $batch, $rule, $old, $new, $oldn, $newn, $st, $err, $cat, $und)";
        BindRename(cmd, entry);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// 在调用方事务内写入重命名历史（Stage 4+5 扩展：与 audio_files 路径更新同事务提交，
    /// 保证 "文件已移动" 与 "历史=Applied" 原子一致）。
    /// </summary>
    public static async Task InsertRenameAsync(RenameHistoryEntry entry, SqliteTransaction tx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(tx);
        await using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO rename_history (id, audio_file_id, batch_id, rule_json, old_path, new_path, " +
            "old_file_name, new_file_name, status, error, created_at_ms, undone_at_ms) " +
            "VALUES ($id, $fid, $batch, $rule, $old, $new, $oldn, $newn, $st, $err, $cat, $und)";
        BindRename(cmd, entry);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>批量写入重命名历史（单事务，500 行/批）。</summary>
    public async Task<int> InsertRenameBatchAsync(IReadOnlyList<RenameHistoryEntry> entries, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return 0;
        }

        return await _database.InTransactionAsync(async (conn, tx) =>
        {
            var inserted = 0;
            foreach (var entry in entries)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    "INSERT INTO rename_history (id, audio_file_id, batch_id, rule_json, old_path, new_path, " +
                    "old_file_name, new_file_name, status, error, created_at_ms, undone_at_ms) " +
                    "VALUES ($id, $fid, $batch, $rule, $old, $new, $oldn, $newn, $st, $err, $cat, $und)";
                BindRename(cmd, entry);
                await cmd.ExecuteNonQueryAsync(ct);
                inserted++;
            }

            return inserted;
        }, ct);
    }

    public async Task<bool> MarkRenameUndoneAsync(string id, long undoneAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE rename_history SET status = 1, undone_at_ms = $und WHERE id = $id AND status = 0";
        cmd.Parameters.AddWithValue("$und", undoneAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>在调用方事务内标记已回退（Stage 4+5 扩展：与路径还原同事务提交）。</summary>
    public static async Task MarkRenameUndoneAsync(string id, long undoneAtMs, SqliteTransaction tx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        await using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "UPDATE rename_history SET status = 1, undone_at_ms = $und WHERE id = $id AND status = 0";
        cmd.Parameters.AddWithValue("$und", undoneAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>整批回退（undo 一个 batch_id 下所有 Applied 条目）。</summary>
    public async Task<int> MarkBatchUndoneAsync(string batchId, long undoneAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE rename_history SET status = 1, undone_at_ms = $und WHERE batch_id = $b AND status = 0";
        cmd.Parameters.AddWithValue("$und", undoneAtMs);
        cmd.Parameters.AddWithValue("$b", batchId);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<RenameHistoryEntry?> GetRenameAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"{RenameSelect} WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapRename(reader) : null;
    }

    /// <summary>批次内尚未回退的条目（UndoAsync 的执行对象）。</summary>
    public async Task<IReadOnlyList<RenameHistoryEntry>> ListAppliedByBatchAsync(string batchId, CancellationToken ct)
    {
        var result = new List<RenameHistoryEntry>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"{RenameSelect} WHERE batch_id = $b AND status = 0 ORDER BY created_at_ms, id";
        cmd.Parameters.AddWithValue("$b", batchId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapRename(reader));
        }

        return result;
    }

    public async Task<IReadOnlyList<RenameHistoryEntry>> ListRenamesByFileAsync(string audioFileId, int limit, CancellationToken ct)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var result = new List<RenameHistoryEntry>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            $"{RenameSelect} WHERE audio_file_id = $f ORDER BY created_at_ms DESC, id DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$f", audioFileId);
        cmd.Parameters.AddWithValue("$n", clamped);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapRename(reader));
        }

        return result;
    }

    private const string SessionSelect =
        "SELECT id, library_id, mode, started_at_ms, finished_at_ms, status, cursor_path, " +
        "files_seen, added, updated, missing, errors, error_json FROM scan_sessions";

    private const string RenameSelect =
        "SELECT id, audio_file_id, batch_id, rule_json, old_path, new_path, old_file_name, new_file_name, " +
        "status, error, created_at_ms, undone_at_ms FROM rename_history";

    private static void BindSession(SqliteCommand cmd, ScanSession s)
    {
        cmd.Parameters.AddWithValue("$id", s.Id);
        cmd.Parameters.AddWithValue("$lib", s.LibraryId);
        cmd.Parameters.AddWithValue("$mode", (int)s.Mode);
        cmd.Parameters.AddWithValue("$start", s.StartedAtMs);
        cmd.Parameters.AddWithValue("$fin", (object?)s.FinishedAtMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$st", (int)s.Status);
        cmd.Parameters.AddWithValue("$cur", (object?)s.CursorPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$seen", s.FilesSeen);
        cmd.Parameters.AddWithValue("$add", s.Added);
        cmd.Parameters.AddWithValue("$upd", s.Updated);
        cmd.Parameters.AddWithValue("$miss", s.Missing);
        cmd.Parameters.AddWithValue("$err", s.Errors);
        cmd.Parameters.AddWithValue("$ej", (object?)s.ErrorJson ?? DBNull.Value);
    }

    private static ScanSession MapSession(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        LibraryId: reader.GetString(1),
        Mode: (ScanMode)reader.GetInt32(2),
        StartedAtMs: reader.GetInt64(3),
        FinishedAtMs: reader.IsDBNull(4) ? null : reader.GetInt64(4),
        Status: (ScanSessionStatus)reader.GetInt32(5),
        CursorPath: reader.IsDBNull(6) ? null : reader.GetString(6),
        FilesSeen: reader.GetInt32(7),
        Added: reader.GetInt32(8),
        Updated: reader.GetInt32(9),
        Missing: reader.GetInt32(10),
        Errors: reader.GetInt32(11),
        ErrorJson: reader.IsDBNull(12) ? null : reader.GetString(12));

    private static void BindRename(SqliteCommand cmd, RenameHistoryEntry r)
    {
        cmd.Parameters.AddWithValue("$id", r.Id);
        cmd.Parameters.AddWithValue("$fid", r.AudioFileId);
        cmd.Parameters.AddWithValue("$batch", r.BatchId);
        cmd.Parameters.AddWithValue("$rule", (object?)r.RuleJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$old", r.OldPath);
        cmd.Parameters.AddWithValue("$new", r.NewPath);
        cmd.Parameters.AddWithValue("$oldn", r.OldFileName);
        cmd.Parameters.AddWithValue("$newn", r.NewFileName);
        cmd.Parameters.AddWithValue("$st", (int)r.Status);
        cmd.Parameters.AddWithValue("$err", (object?)r.Error ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cat", r.CreatedAtMs);
        cmd.Parameters.AddWithValue("$und", (object?)r.UndoneAtMs ?? DBNull.Value);
    }

    private static RenameHistoryEntry MapRename(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        AudioFileId: reader.GetString(1),
        BatchId: reader.GetString(2),
        RuleJson: reader.IsDBNull(3) ? null : reader.GetString(3),
        OldPath: reader.GetString(4),
        NewPath: reader.GetString(5),
        OldFileName: reader.GetString(6),
        NewFileName: reader.GetString(7),
        Status: (RenameStatus)reader.GetInt32(8),
        Error: reader.IsDBNull(9) ? null : reader.GetString(9),
        CreatedAtMs: reader.GetInt64(10),
        UndoneAtMs: reader.IsDBNull(11) ? null : reader.GetInt64(11));
}
