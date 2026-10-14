using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using WEN.Audio.Contracts;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// 整理任务客户端（Step5 §3.4/§6）：经 Platform 向 Cleaner 发起任务，禁止直连 Cleaner。
/// <list type="bullet">
/// <item>CreateOrganizeTaskAsync → CreateTask(Type=OrganizeLibrary, TargetApplicationId="wen.sound-cleaner")；
/// ⚠️ Cleaner V1.0.0 按设计拒绝 OrganizeLibrary（TASK_TYPE_UNSUPPORTED），此路径仅为
/// Platform 契约前向兼容保留，参数无契约（见 docs/CLEANER_TASK_CONTRACT.md 与 ADR-0001）。</item>
/// <item>CreateHashTaskAsync → CreateTask(Type=HashAsset, 无参数)：V1 唯一真实可用的
/// Library→Cleaner 自动协作（非破坏性，Cleaner 默认自动执行，结果经 AssetHashUpdated 事件回流）。</item>
/// <item>状态/结果应用：TaskAssetChange 逐条比对本地路径，Cleaner 返回是物理事实来源；
/// 不匹配 → applied=0 + Notice + 必要时本地 state=Conflict。</item>
/// </list>
/// </summary>
public sealed class OrganizeTaskClient
{
    private readonly IPlatformGateway _gateway;
    private readonly PlatformRepository _tasks;
    private readonly PlatformLocalStore _store;
    private readonly AudioFileRepository _files;
    private readonly IDatabase _database;
    private readonly Clock _clock;

    public OrganizeTaskClient(
        IPlatformGateway gateway,
        PlatformRepository tasks,
        PlatformLocalStore store,
        AudioFileRepository files,
        IDatabase database,
        Clock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(database);
        _gateway = gateway;
        _tasks = tasks;
        _store = store;
        _files = files;
        _database = database;
        _clock = clock ?? Clock.System;
    }

    /// <summary>结果应用时的用户可见提示（路径不匹配等冲突原因，禁止静默）。</summary>
    public event EventHandler<string>? Notice;

    /// <summary>
    /// 发起整理任务（Step5 §3.4）。离线或资产未注册 → Result.Fail（原因对用户可见），
    /// 本地保留 WaitingSubmit 占位，可稍后以同一 idempotencyKey 重试。
    /// <para>
    /// ⚠️ <paramref name="ruleParameters"/> 无正式契约：Cleaner V1.0.0 拒绝 OrganizeLibrary
    /// （TASK_TYPE_UNSUPPORTED），参数结构从未被任何实现读取。保留入口只为 Platform 契约
    /// 前向兼容；UI 不提供该入口，参数传 null（不发明示例字段）。
    /// </para>
    /// </summary>
    public Task<Result<TaskProjection>> CreateOrganizeTaskAsync(
        string libraryId,
        IReadOnlyList<string> audioFileIds,
        JsonObject? ruleParameters,
        string correlationId,
        string idempotencyKey,
        CancellationToken ct = default)
        => CreateTaskCoreAsync(
            TaskType.OrganizeLibrary, ruleParameters, libraryId, audioFileIds, correlationId, idempotencyKey, ct);

    /// <summary>
    /// 发起哈希校验任务（V1 唯一真实可用的 Library→Cleaner 自动协作；契约见
    /// docs/CLEANER_TASK_CONTRACT.md）：
    /// CreateTask(Type=HashAsset, TargetApplicationId="wen.sound-cleaner", Parameters=null)。
    /// Cleaner 的 HashAssetTaskHandler 对每个输入资产重算 sha256（读文件、写它自己库内的
    /// FileHash、发布 AssetHashUpdated 事件），**无任何参数**——空契约即完整契约。
    /// </summary>
    public Task<Result<TaskProjection>> CreateHashTaskAsync(
        string libraryId,
        IReadOnlyList<string> audioFileIds,
        string correlationId,
        string idempotencyKey,
        CancellationToken ct = default)
        => CreateTaskCoreAsync(
            TaskType.HashAsset, parameters: null, libraryId, audioFileIds, correlationId, idempotencyKey, ct);

    /// <summary>
    /// 任务提交内核（类型无关）：资产解析 → 离线占位 → 经 Platform 提交 → 改键投影。
    /// 任务先落 task_projection（WaitingSubmit 占位），提交成功后改键为平台 Task ID 并置 Submitted。
    /// </summary>
    public async Task<Result<TaskProjection>> CreateTaskCoreAsync(
        TaskType type,
        JsonObject? parameters,
        string libraryId,
        IReadOnlyList<string> audioFileIds,
        string correlationId,
        string idempotencyKey,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);
        ArgumentNullException.ThrowIfNull(audioFileIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        if (audioFileIds.Count == 0)
        {
            return Result<TaskProjection>.Fail("TASK_NO_INPUT", "未选择任何资产，无法发起任务。");
        }

        var now = _clock.UtcNowMs();

        // 1. 解析本地文件 → 平台资产（未注册的文件不得混入任务，原因对用户可见）。
        var assetIds = new List<AssetId>(audioFileIds.Count);
        foreach (var fileId in audioFileIds)
        {
            var file = await _files.GetByIdAsync(fileId, ct);
            if (file is null)
            {
                return Result<TaskProjection>.Fail("TASK_FILE_NOT_FOUND", $"本地文件不存在：{fileId}");
            }

            if (string.IsNullOrEmpty(file.PlatformAssetId) || !AssetId.TryParse(file.PlatformAssetId, out var assetId))
            {
                return Result<TaskProjection>.Fail(
                    "TASK_ASSET_NOT_REGISTERED",
                    $"文件尚未注册到平台，无法发起任务：{file.FileName}（{file.Path}）");
            }

            assetIds.Add(assetId);
        }

        // 2. 离线：保留 WaitingSubmit 占位（可恢复、可见），不抛异常。
        if (_gateway.State != ConnectionStateEx.Connected)
        {
            await UpsertWaitingSubmitAsync(type, assetIds.Count, correlationId, idempotencyKey, now, ct);
            return Result<TaskProjection>.Fail(
                "PLATFORM_OFFLINE",
                "Platform 未连接：任务已记录为“待整理”，恢复连接后可重新发起。");
        }

        // 3. 提交（幂等键保证重复提交返回同一任务）。
        var request = new TaskCreateRequest
        {
            Type = type,
            TargetApplicationId = PlatformConstants.CleanerApplicationId,
            InputAssets = assetIds,
            Parameters = parameters,
            CorrelationId = correlationId,
            IdempotencyKey = idempotencyKey,
        };

        TaskRecord record;
        try
        {
            record = await _gateway.CallAsync(client => client.CreateTaskAsync(request, ct), ct);
        }
        catch (Exception ex)
        {
            // 提交失败：占位置 WaitingSubmit（可重试）。SDK/网关异常不吞，转 Result.Fail。
            await UpsertWaitingSubmitAsync(type, assetIds.Count, correlationId, idempotencyKey, now, ct);
            return Result<TaskProjection>.Fail("PLATFORM_CALL_FAILED", $"任务提交失败：{ex.Message}");
        }

        // 4. 改键：占位行（本地 id）→ 平台 Task ID 行，状态 Submitted。
        var platformId = record.TaskId;
        var placeholder = await _store.FindWaitingSubmitByKeyAsync(idempotencyKey, ct);
        var completedAt = record.CompletedAt is null
            ? (long?)null
            : new DateTimeOffset(record.CompletedAt.Value.UtcDateTime, TimeSpan.Zero).ToUnixTimeMilliseconds();

        var projection = new TaskProjection(
            Id: platformId,
            Type: (int)type,
            Status: TaskProjectionStatus.Submitted,
            TargetApplicationId: record.TargetApplicationId,
            CorrelationId: record.CorrelationId ?? correlationId,
            IdempotencyKey: idempotencyKey,
            InputCount: record.InputAssets.Count,
            SuccessCount: 0,
            FailureCount: 0,
            SkippedCount: 0,
            WaitingReason: record.WaitingReason,
            ErrorJson: null,
            ResultJson: null,
            CreatedAtMs: now,
            UpdatedAtMs: now,
            CompletedAtMs: completedAt);

        if (placeholder is not null && !string.Equals(placeholder.Id, platformId, StringComparison.Ordinal))
        {
            // 同一事务内完成“插新行 + 删占位”，避免出现两行。
            await _database.InTransactionAsync(async (conn, tx) =>
            {
                await UpsertTaskInTransactionAsync(conn, tx, projection, ct);
                await DeleteTaskInTransactionAsync(conn, tx, placeholder.Id, ct);
                return true;
            }, ct);
        }
        else
        {
            await _tasks.UpsertTaskAsync(projection, ct);
        }

        return Result<TaskProjection>.Ok(projection);
    }

    /// <summary>
    /// 应用任务结果（Step5 §3.4：本地按 changes[] 更新路径显示；Cleaner 结果是物理事实来源）。
    /// 返回应用的条数；不匹配的条目保持 applied=0 并提示用户（必要时置本地 Conflict）。
    /// </summary>
    public async Task<int> ApplyTaskChangesAsync(
        TaskProjection task,
        TaskResult result,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(result);

        var changes = result.Changes
            .Select(c => new Models.TaskAssetChange(
                TaskId: task.Id,
                AssetId: c.AssetId.Value,
                OldPath: c.OldLocation,
                NewPath: c.NewLocation,
                NewState: c.State.HasValue ? (int?)c.State.Value : null,
                OperationId: c.OperationId,
                Applied: false,
                AppliedAtMs: null))
            .ToList();
        if (changes.Count == 0)
        {
            return 0;
        }

        await _tasks.ApplyAssetChangesAsync(task.Id, changes, ct);

        var now = _clock.UtcNowMs();
        var applied = 0;
        foreach (var change in changes)
        {
            var file = await _store.GetByPlatformAssetIdAsync(change.AssetId, ct);
            if (file is null)
            {
                RaiseNotice($"资产 {change.AssetId} 本地不存在（可能未注册或已删除），跳过路径更新。");
                continue;
            }

            if (!string.IsNullOrEmpty(change.NewPath)
                && string.Equals(file.Path, change.NewPath, StringComparison.OrdinalIgnoreCase))
            {
                // 已是最新路径（重复投递/此前已应用）：直接标记已应用。
                await _tasks.MarkChangeAppliedAsync(task.Id, change.AssetId, change.NewPath, now, ct);
                continue;
            }

            if (string.IsNullOrEmpty(change.NewPath)
                || !string.Equals(file.Path, change.OldPath, StringComparison.OrdinalIgnoreCase))
            {
                // 路径不匹配：本地与平台事实来源冲突，禁止误改；标记 Conflict 等用户/平台消解。
                RaiseNotice(
                    $"资产路径与整理结果不一致，已标记冲突：本地 {file.Path}，平台 {change.OldPath} → {change.NewPath}");
                await _files.UpdateStateAsync(file.Id, AudioFileState.Conflict, now, ct: ct);
                continue;
            }

            var newFileName = Path.GetFileName(change.NewPath);
            var newExtension = Path.GetExtension(change.NewPath);
            await _files.UpdatePathAsync(file.Id, change.NewPath, newFileName, newExtension, now, ct);
            var nextState = MapAssetState(change.NewState);
            await _files.UpdateStateAsync(file.Id, nextState, now, ct: ct);
            await _tasks.MarkChangeAppliedAsync(task.Id, change.AssetId, change.NewPath, now, ct);
            applied++;
        }

        return applied;
    }

    /// <summary>平台资产状态 → 本地文件状态（缺省 Known；平台缺失/卷离线/冲突原样映射）。</summary>
    public static AudioFileState MapAssetState(int? newState) => newState switch
    {
        (int)AssetState.Missing => AudioFileState.Missing,
        (int)AssetState.OfflineVolume => AudioFileState.OfflineVolume,
        (int)AssetState.Conflict => AudioFileState.Conflict,
        (int)AssetState.Deleted => AudioFileState.Missing,
        _ => AudioFileState.Known,
    };

    private async Task UpsertWaitingSubmitAsync(
        TaskType type,
        int inputCount,
        string correlationId,
        string idempotencyKey,
        long now,
        CancellationToken ct)
    {
        var existing = await _store.FindWaitingSubmitByKeyAsync(idempotencyKey, ct);
        var placeholder = new TaskProjection(
            Id: existing?.Id ?? Ids.NewId(),
            Type: (int)type,
            Status: TaskProjectionStatus.WaitingSubmit,
            TargetApplicationId: PlatformConstants.CleanerApplicationId,
            CorrelationId: correlationId,
            IdempotencyKey: idempotencyKey,
            InputCount: inputCount,
            SuccessCount: 0,
            FailureCount: 0,
            SkippedCount: 0,
            WaitingReason: "等待提交到 Platform",
            ErrorJson: null,
            ResultJson: null,
            CreatedAtMs: existing?.CreatedAtMs ?? now,
            UpdatedAtMs: now,
            CompletedAtMs: null);
        await _tasks.UpsertTaskAsync(placeholder, ct);
    }

    /// <summary>事务内 UPSERT task_projection（列集合与 PlatformRepository.BindTask 一致）。</summary>
    private static async Task UpsertTaskInTransactionAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        TaskProjection task,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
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
        cmd.Parameters.AddWithValue("$id", task.Id);
        cmd.Parameters.AddWithValue("$type", task.Type);
        cmd.Parameters.AddWithValue("$st", (int)task.Status);
        cmd.Parameters.AddWithValue("$target", task.TargetApplicationId);
        cmd.Parameters.AddWithValue("$corr", (object?)task.CorrelationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$idem", (object?)task.IdempotencyKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ic", task.InputCount);
        cmd.Parameters.AddWithValue("$sc", task.SuccessCount);
        cmd.Parameters.AddWithValue("$fc", task.FailureCount);
        cmd.Parameters.AddWithValue("$kc", task.SkippedCount);
        cmd.Parameters.AddWithValue("$wait", (object?)task.WaitingReason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ej", (object?)task.ErrorJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rj", (object?)task.ResultJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cat", task.CreatedAtMs);
        cmd.Parameters.AddWithValue("$uat", task.UpdatedAtMs);
        cmd.Parameters.AddWithValue("$done", (object?)task.CompletedAtMs ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task DeleteTaskInTransactionAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string id,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM task_projection WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private void RaiseNotice(string message)
    {
        var handler = Notice;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(this, message);
        }
        catch
        {
            // 订阅方异常不影响结果应用（隔离）。
        }
    }
}
