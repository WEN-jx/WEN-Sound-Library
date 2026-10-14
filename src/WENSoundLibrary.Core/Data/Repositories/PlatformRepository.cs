using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// Platform 本地跟踪仓储（PlatformRepository）：
/// outbox_messages（离线操作队列，幂等）、task_projection / task_asset_change（Cleaner 任务跟踪）、
/// event_cursor / processed_events（事件消费游标 + 幂等）。
/// </summary>
public sealed class PlatformRepository
{
    private readonly IDatabase _database;

    public PlatformRepository(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    // --------------------------------------------------------------------
    // outbox_messages：上线操作队列（ARCHITECTURE §7：本地先行，队列幂等重放）
    // --------------------------------------------------------------------

    /// <summary>入队；幂等键已存在时返回 false（不重复入队）。</summary>
    public async Task<bool> EnqueueAsync(OutboxMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO outbox_messages (id, kind, payload_json, idempotency_key, created_at_ms, " +
            "attempts, next_attempt_at_ms, last_error, status) " +
            "VALUES ($id, $kind, $payload, $idem, $cat, 0, $next, $err, 0) " +
            "ON CONFLICT(idempotency_key) DO NOTHING";
        cmd.Parameters.AddWithValue("$id", message.Id);
        cmd.Parameters.AddWithValue("$kind", message.Kind);
        cmd.Parameters.AddWithValue("$payload", message.PayloadJson);
        cmd.Parameters.AddWithValue("$idem", message.IdempotencyKey);
        cmd.Parameters.AddWithValue("$cat", message.CreatedAtMs);
        cmd.Parameters.AddWithValue("$next", message.NextAttemptAtMs);
        cmd.Parameters.AddWithValue("$err", (object?)message.LastError ?? DBNull.Value);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>取到期待发消息（status=Pending 且 next_attempt_at_ms &lt;= nowMs，按到期时间排序）。</summary>
    public async Task<IReadOnlyList<OutboxMessage>> TakeDueAsync(long nowMs, int limit, CancellationToken ct)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var result = new List<OutboxMessage>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT id, kind, payload_json, idempotency_key, created_at_ms, attempts, " +
            "next_attempt_at_ms, last_error, status " +
            "FROM outbox_messages WHERE status = 0 AND next_attempt_at_ms <= $now " +
            "ORDER BY next_attempt_at_ms, id LIMIT $n";
        cmd.Parameters.AddWithValue("$now", nowMs);
        cmd.Parameters.AddWithValue("$n", clamped);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapOutbox(reader));
        }

        return result;
    }

    public async Task<bool> MarkDoneAsync(string id, CancellationToken ct)
        => await SetOutboxStatusAsync(id, OutboxStatus.Done, null, 0, ct);

    /// <summary>重试：attempts+1、推进 next_attempt_at_ms（调用方实现退避策略）。</summary>
    public async Task<bool> MarkRetryAsync(string id, long nextAttemptAtMs, string? lastError, CancellationToken ct)
        => await SetOutboxStatusAsync(id, OutboxStatus.Pending, lastError, 1, ct, nextAttemptAtMs);

    public async Task<bool> MarkFailedPermanentAsync(string id, string? lastError, CancellationToken ct)
        => await SetOutboxStatusAsync(id, OutboxStatus.FailedPermanent, lastError, 0, ct);

    public async Task<long> CountPendingAsync(CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM outbox_messages WHERE status = 0";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<bool> SetOutboxStatusAsync(
        string id,
        OutboxStatus status,
        string? lastError,
        int attemptDelta,
        CancellationToken ct,
        long? nextAttemptAtMs = null)
    {
        var sql =
            "UPDATE outbox_messages SET status = $st, last_error = $err, attempts = attempts + $ad";
        if (nextAttemptAtMs.HasValue)
        {
            sql += ", next_attempt_at_ms = $next";
        }

        sql += " WHERE id = $id";

        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$st", (int)status);
        cmd.Parameters.AddWithValue("$err", (object?)lastError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ad", attemptDelta);
        if (nextAttemptAtMs.HasValue)
        {
            cmd.Parameters.AddWithValue("$next", nextAttemptAtMs.Value);
        }

        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    // --------------------------------------------------------------------
    // task_projection / task_asset_change
    // --------------------------------------------------------------------

    public async Task<bool> UpsertTaskAsync(TaskProjection task, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(task);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO task_projection (id, type, status, target_application_id, correlation_id, idempotency_key, " +
            "input_count, success_count, failure_count, skipped_count, waiting_reason, error_json, result_json, " +
            "created_at_ms, updated_at_ms, completed_at_ms) " +
            "VALUES ($id, $type, $st, $target, $corr, $idem, $ic, $sc, $fc, $kc, $wait, $ej, $rj, $cat, $uat, $done) " +
            "ON CONFLICT(id) DO UPDATE SET status = excluded.status, correlation_id = excluded.correlation_id, " +
            "idempotency_key = excluded.idempotency_key, input_count = excluded.input_count, " +
            "success_count = excluded.success_count, failure_count = excluded.failure_count, " +
            "skipped_count = excluded.skipped_count, waiting_reason = excluded.waiting_reason, " +
            "error_json = excluded.error_json, result_json = excluded.result_json, " +
            "updated_at_ms = excluded.updated_at_ms, completed_at_ms = excluded.completed_at_ms";
        BindTask(cmd, task);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<bool> UpdateTaskStatusAsync(
        string id,
        TaskProjectionStatus status,
        long updatedAtMs,
        long? completedAtMs = null,
        string? errorJson = null,
        string? resultJson = null,
        CancellationToken ct = default)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE task_projection SET status = $st, updated_at_ms = $uat, " +
            "completed_at_ms = COALESCE($done, completed_at_ms), " +
            "error_json = COALESCE($ej, error_json), result_json = COALESCE($rj, result_json) " +
            "WHERE id = $id";
        cmd.Parameters.AddWithValue("$st", (int)status);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$done", (object?)completedAtMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ej", (object?)errorJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rj", (object?)resultJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<TaskProjection?> GetTaskAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"{TaskSelect} WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapTask(reader) : null;
    }

    /// <summary>未完结任务（WaitingSubmit 之后、Completed 之前的全部状态，供 UI 跟踪/恢复）。</summary>
    public async Task<IReadOnlyList<TaskProjection>> ListUnfinishedTasksAsync(int limit, CancellationToken ct)
    {
        var clamped = Math.Clamp(limit, 1, 500);
        var result = new List<TaskProjection>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            $"{TaskSelect} WHERE status NOT IN (5, 8) ORDER BY updated_at_ms DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$n", clamped);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapTask(reader));
        }

        return result;
    }

    /// <summary>记录任务资产变更（INSERT OR REPLACE 覆盖同键旧行，applied 重置为 0）。</summary>
    public async Task<int> ApplyAssetChangesAsync(string taskId, IReadOnlyList<TaskAssetChange> changes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0)
        {
            return 0;
        }

        return await _database.InTransactionAsync(async (conn, tx) =>
        {
            var inserted = 0;
            foreach (var change in changes)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    "INSERT OR REPLACE INTO task_asset_change (task_id, asset_id, old_path, new_path, new_state, " +
                    "operation_id, applied, applied_at_ms) " +
                    "VALUES ($t, $a, $old, $new, $ns, $op, $ap, $aat)";
                cmd.Parameters.AddWithValue("$t", change.TaskId);
                cmd.Parameters.AddWithValue("$a", change.AssetId);
                cmd.Parameters.AddWithValue("$old", (object?)change.OldPath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$new", (object?)change.NewPath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ns", (object?)change.NewState ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$op", (object?)change.OperationId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ap", change.Applied ? 1 : 0);
                cmd.Parameters.AddWithValue("$aat", (object?)change.AppliedAtMs ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync(ct);
                inserted++;
            }

            return inserted;
        }, ct);
    }

    /// <summary>任务下尚未应用到本地的变更（applied=0）。</summary>
    public async Task<IReadOnlyList<TaskAssetChange>> ListPendingChangesAsync(string taskId, CancellationToken ct)
    {
        var result = new List<TaskAssetChange>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT task_id, asset_id, old_path, new_path, new_state, operation_id, applied, applied_at_ms " +
            "FROM task_asset_change WHERE task_id = $t AND applied = 0 " +
            "ORDER BY asset_id, IFNULL(new_path, '')";
        cmd.Parameters.AddWithValue("$t", taskId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapChange(reader));
        }

        return result;
    }

    /// <summary>标记变更已应用（按 task_id + asset_id + IFNULL(new_path,'') 精确定位）。</summary>
    public async Task<bool> MarkChangeAppliedAsync(
        string taskId,
        string assetId,
        string? newPath,
        long appliedAtMs,
        CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE task_asset_change SET applied = 1, applied_at_ms = $aat " +
            "WHERE task_id = $t AND asset_id = $a AND IFNULL(new_path, '') = IFNULL($p, '')";
        cmd.Parameters.AddWithValue("$aat", appliedAtMs);
        cmd.Parameters.AddWithValue("$t", taskId);
        cmd.Parameters.AddWithValue("$a", assetId);
        cmd.Parameters.AddWithValue("$p", (object?)newPath ?? DBNull.Value);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    // --------------------------------------------------------------------
    // event_cursor / processed_events
    // --------------------------------------------------------------------

    /// <summary>读取消费游标；从未消费过返回 0。</summary>
    public async Task<long> GetCursorAsync(string consumerId, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "SELECT sequence FROM event_cursor WHERE consumer_id = $c";
        cmd.Parameters.AddWithValue("$c", consumerId);
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is null or DBNull
            ? 0
            : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task SetCursorAsync(string consumerId, long sequence, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO event_cursor (consumer_id, sequence) VALUES ($c, $s) " +
            "ON CONFLICT(consumer_id) DO UPDATE SET sequence = excluded.sequence";
        cmd.Parameters.AddWithValue("$c", consumerId);
        cmd.Parameters.AddWithValue("$s", sequence);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> IsEventProcessedAsync(string idempotencyKey, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM processed_events WHERE idempotency_key = $k";
        cmd.Parameters.AddWithValue("$k", idempotencyKey);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>登记已处理事件；重复键返回 false（幂等去重）。</summary>
    public async Task<bool> MarkEventProcessedAsync(string idempotencyKey, long processedAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO processed_events (idempotency_key, processed_at_ms) VALUES ($k, $t) " +
            "ON CONFLICT(idempotency_key) DO NOTHING";
        cmd.Parameters.AddWithValue("$k", idempotencyKey);
        cmd.Parameters.AddWithValue("$t", processedAtMs);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private const string TaskSelect =
        "SELECT id, type, status, target_application_id, correlation_id, idempotency_key, " +
        "input_count, success_count, failure_count, skipped_count, waiting_reason, error_json, " +
        "result_json, created_at_ms, updated_at_ms, completed_at_ms FROM task_projection";

    private static void BindTask(SqliteCommand cmd, TaskProjection t)
    {
        cmd.Parameters.AddWithValue("$id", t.Id);
        cmd.Parameters.AddWithValue("$type", t.Type);
        cmd.Parameters.AddWithValue("$st", (int)t.Status);
        cmd.Parameters.AddWithValue("$target", t.TargetApplicationId);
        cmd.Parameters.AddWithValue("$corr", (object?)t.CorrelationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$idem", (object?)t.IdempotencyKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ic", t.InputCount);
        cmd.Parameters.AddWithValue("$sc", t.SuccessCount);
        cmd.Parameters.AddWithValue("$fc", t.FailureCount);
        cmd.Parameters.AddWithValue("$kc", t.SkippedCount);
        cmd.Parameters.AddWithValue("$wait", (object?)t.WaitingReason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ej", (object?)t.ErrorJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rj", (object?)t.ResultJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cat", t.CreatedAtMs);
        cmd.Parameters.AddWithValue("$uat", t.UpdatedAtMs);
        cmd.Parameters.AddWithValue("$done", (object?)t.CompletedAtMs ?? DBNull.Value);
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

    private static OutboxMessage MapOutbox(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        Kind: reader.GetInt32(1),
        PayloadJson: reader.GetString(2),
        IdempotencyKey: reader.GetString(3),
        CreatedAtMs: reader.GetInt64(4),
        Attempts: reader.GetInt32(5),
        NextAttemptAtMs: reader.GetInt64(6),
        LastError: reader.IsDBNull(7) ? null : reader.GetString(7),
        Status: (OutboxStatus)reader.GetInt32(8));

    private static TaskAssetChange MapChange(SqliteDataReader reader) => new(
        TaskId: reader.GetString(0),
        AssetId: reader.GetString(1),
        OldPath: reader.IsDBNull(2) ? null : reader.GetString(2),
        NewPath: reader.IsDBNull(3) ? null : reader.GetString(3),
        NewState: reader.IsDBNull(4) ? null : reader.GetInt32(4),
        OperationId: reader.IsDBNull(5) ? null : reader.GetString(5),
        Applied: reader.GetInt64(6) != 0,
        AppliedAtMs: reader.IsDBNull(7) ? null : reader.GetInt64(7));
}
