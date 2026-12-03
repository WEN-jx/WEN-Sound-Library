using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PlatformTaskStatus = WEN.Audio.Contracts.TaskStatus;
using WEN.Audio.Contracts;
using ContractsHashStatus = WEN.Audio.Contracts.HashStatus;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Platform;

/// <summary>事件处理结果（Step5 §4 消费规则的执行语义，供调用方/测试观测）。</summary>
public enum EventProcessOutcome
{
    /// <summary>已应用（含本地无副作用但已正常消费的"无需动作"）。</summary>
    Applied = 0,

    /// <summary>R1：发现序号缺口，事件已缓冲等待补拉，未执行任何动作。</summary>
    DeferredGap,

    /// <summary>R2：sequence ≤ 已 ACK 游标，重复补投跳过。</summary>
    SkippedDuplicateSequence,

    /// <summary>R3：IdempotencyKey 已处理，不重复执行破坏性动作。</summary>
    SkippedIdempotent,

    /// <summary>R4：AssetMoved 本地路径与 OldPath 不一致，跳过（防误改/自重放）。</summary>
    SkippedPathMismatch,

    /// <summary>R4：本地路径已是 NewPath（自重放），无需动作。</summary>
    SkippedAlreadyCurrentPath,

    /// <summary>事件资产本地不存在，跳过并记录原因。</summary>
    SkippedUnknownAsset,

    /// <summary>R5：AssetHashUpdated 非 Computed，不动本地指纹。</summary>
    HashNotComputed,

    /// <summary>R6：资产标记为待确认。</summary>
    FlaggedPendingVerification,

    /// <summary>R7：因果链已处理过，不做二次自动响应。</summary>
    LoopGuardSuppressed,

    /// <summary>无需本地动作（已正常消费，游标推进）。</summary>
    NoActionRequired,

    /// <summary>
    /// 平台发来一个本版本不认识的事件类型。
    /// 调用方据此可以观测到"有事件被跳过"；游标**仍然推进**（见 ProcessAsync 注释：
    /// 不推进会把后续事件全部卡在缺口缓冲里，整条同步停摆，代价远大于漏掉一条）。
    /// </summary>
    UnsupportedEventType,
}

/// <summary>
/// 平台事件处理器（Step5 §4 R1-R7 逐条实现）：
/// R1 按 Sequence 升序、缺口缓冲；R2 重复 sequence 跳过；R3 IdempotencyKey 幂等；
/// R4 AssetMoved 核对本地路径；R5 hash 仅 Computed 才更新；R6 PendingVerification 标记；
/// R7 LoopGuard 因果链不做二次自动响应。
/// <para>
/// 订阅封装选择：订阅入口（<see cref="OnPlatformEvent"/> + <see cref="SubscribeAsync"/>）放在本类而非
/// PlatformGateway——网关只负责连接/调用/状态机这一横切面，事件消费策略（R1-R7、游标、幂等表）
/// 全部归属消费者自身，避免网关反过来依赖领域规则。
/// </para>
/// </summary>
public sealed class EventProcessor
{
    private readonly PlatformRepository _store;
    private readonly PlatformLocalStore _local;
    private readonly SettingsRepository _settings;
    private readonly OrganizeTaskClient _taskClient;
    private readonly AudioFileRepository _files;
    private readonly IPlatformGateway? _gateway;
    private readonly Clock _clock;
    private readonly IAppLog _log;

    /// <summary>R1 缺口缓冲（Sequence → 事件），按序补齐后立即消费。</summary>
    private readonly SortedList<long, EventEnvelope> _gapBuffer = new();

    /// <summary>是否已挂上 StateChanged（只挂一次；断线重连后自动恢复订阅）。</summary>
    private int _stateHandlerAttached;

    /// <summary>首次订阅成功后置 1：之后网关回到 Connected 才需要重订阅。</summary>
    private volatile bool _resubscribeEnabled;

    /// <summary>重订阅互斥（避免一次重连触发多路并发订阅）。</summary>
    private int _resubscribing;

    private long _unsupportedEventCount;

    /// <summary>不认识的事件类型累计条数（诊断用；配合 LastUnsupportedEventType）。</summary>
    public long UnsupportedEventCount => Interlocked.Read(ref _unsupportedEventCount);

    /// <summary>最近一次被跳过的事件类型名（没有则为 null）。</summary>
    public string? LastUnsupportedEventType { get; private set; }

    /// <summary>R6 待确认资产（本地文件 ID 集合；幂等，持久化在 settings）。</summary>
    private readonly HashSet<string> _pendingVerification = new(StringComparer.Ordinal);

    public EventProcessor(
        PlatformRepository store,
        PlatformLocalStore local,
        SettingsRepository settings,
        OrganizeTaskClient taskClient,
        AudioFileRepository files,
        IPlatformGateway? gateway = null,
        Clock? clock = null,
        IAppLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(taskClient);
        ArgumentNullException.ThrowIfNull(files);
        _store = store;
        _local = local;
        _settings = settings;
        _taskClient = taskClient;
        _files = files;
        _gateway = gateway;
        _clock = clock ?? Clock.System;
        _log = log ?? NullAppLog.Instance;
    }

    /// <summary>跳过/冲突/重连等人类可读提示（UI 状态区展示，禁止静默失败）。</summary>
    public event EventHandler<string>? Notice;

    /// <summary>R6：待确认资产对应的本地文件 ID 只读集合（UI 标“待确认”，禁止自动合并）。</summary>
    public IReadOnlyCollection<string> PendingVerificationFileIds => _pendingVerification;

    /// <summary>当前等待补拉的缺口数（R1；&gt;0 期间禁止破坏性动作）。</summary>
    public int PendingGapCount => _gapBuffer.Count;

    /// <summary>从 settings 恢复待确认集合（应用启动时调用）。</summary>
    public async Task LoadStateAsync(CancellationToken ct)
    {
        var raw = await _settings.GetAsync(PlatformConstants.PendingVerificationSettingsKey, ct);
        if (string.IsNullOrEmpty(raw))
        {
            return;
        }

        try
        {
            var ids = JsonSerializer.Deserialize<string[]>(raw) ?? [];
            _pendingVerification.Clear();
            foreach (var id in ids)
            {
                if (!string.IsNullOrEmpty(id))
                {
                    _pendingVerification.Add(id);
                }
            }
        }
        catch (JsonException ex)
        {
            _log.Warn("PendingVerification 集合反序列化失败（忽略，重建为空）。", ex);
        }
    }

    /// <summary>
    /// 挂到网关的事件订阅（消费入口之一）。断线补投由 SDK 内部处理；
    /// 处理失败不 ACK（SDK 语义），重连后按游标重投，本地幂等表兜底。
    /// </summary>
    public async Task SubscribeAsync(CancellationToken ct = default)
    {
        if (_gateway is null)
        {
            throw new InvalidOperationException("EventProcessor 未注入网关，无法订阅事件流。");
        }

        if (Interlocked.Exchange(ref _stateHandlerAttached, 1) == 0)
        {
            _gateway.StateChanged += OnGatewayStateChanged;
        }

        await SubscribeCoreAsync(ct);
        _resubscribeEnabled = true;
    }

    /// <summary>
    /// 真正的订阅动作。首次启动与断线重连走同一条路径，避免两份实现漂移。
    /// </summary>
    private Task SubscribeCoreAsync(CancellationToken ct) =>
        _gateway!.CallAsync<bool>(
            async client =>
            {
                // handler 正常返回 → SDK 发 AcknowledgeEvent；抛异常 → SDK 不 ACK，
                // 重连后按服务端游标重投（见 PlatformClient.SubscribeEventsAsync）。
                await client.SubscribeEventsAsync(
                    envelope => ProcessAsync(envelope, CancellationToken.None),
                    ct);
                return true;
            },
            ct);

    /// <summary>
    /// 断线重连后恢复订阅。
    /// </summary>
    /// <remarks>
    /// 修复的缺陷：重连时网关会销毁并重建 PlatformClient，而订阅只挂在旧 client 上，
    /// 于是"连上了、但再也收不到事件"——UI 仍显示已连接，实际已失聪，只能重启应用。
    /// 订阅必须跟着新 client 重建，所以这里监听 StateChanged 而不是只依赖启动时那一次。
    /// </remarks>
    private void OnGatewayStateChanged(object? sender, ConnectionStateEx state)
    {
        if (!_resubscribeEnabled || state != ConnectionStateEx.Connected)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _resubscribing, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await SubscribeCoreAsync(CancellationToken.None);
                RaiseNotice("平台重连成功：已恢复事件订阅，断线期间的事件将按游标补投。");
            }
            catch (Exception ex)
            {
                _log.Warn("平台重连后恢复事件订阅失败。", ex);
                RaiseNotice($"平台重连后恢复事件订阅失败：{ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _resubscribing, 0);
            }
        });
    }

    /// <summary>SDK 订阅处理器入口（封装在 EventProcessor；内部走同一套 R1-R7 规则）。</summary>
    public Task OnPlatformEvent(EventEnvelope envelope, CancellationToken ct) => ProcessAsync(envelope, ct);

    // --------------------------------------------------------------------
    // 消费主路径（R1-R7）
    // --------------------------------------------------------------------

    public async Task<EventProcessOutcome> ProcessAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var cursor = await _store.GetCursorAsync(PlatformConstants.EventConsumerId, ct);

        // R2：sequence ≤ 已 ACK 游标 → 跳过（重复补投）。
        if (envelope.Sequence <= cursor)
        {
            return EventProcessOutcome.SkippedDuplicateSequence;
        }

        // R3：同 IdempotencyKey 不重复执行破坏性动作（本地登记已处理的 key）。
        if (await _store.IsEventProcessedAsync(envelope.IdempotencyKey, ct))
        {
            await _store.SetCursorAsync(PlatformConstants.EventConsumerId, envelope.Sequence, ct);
            return EventProcessOutcome.SkippedIdempotent;
        }

        // R1：发现缺口 → 缓冲等待补拉；缺口期内禁止破坏性动作。
        if (envelope.Sequence > cursor + 1)
        {
            _gapBuffer[envelope.Sequence] = envelope;
            RaiseNotice($"事件序号缺口（期望 {cursor + 1}，收到 {envelope.Sequence}）：已缓冲等待补拉，期间不执行破坏性动作。");
            return EventProcessOutcome.DeferredGap;
        }

        var outcome = await ApplyAsync(envelope, ct);
        if (outcome == EventProcessOutcome.UnsupportedEventType)
        {
            ReportUnsupported(envelope);
        }

        await CommitProcessedAsync(envelope, ct);
        await DrainGapBufferAsync(ct);
        return outcome;
    }

    /// <summary>R1：缺口补齐后按 Sequence 升序消费缓冲。</summary>
    private async Task DrainGapBufferAsync(CancellationToken ct)
    {
        while (true)
        {
            var cursor = await _store.GetCursorAsync(PlatformConstants.EventConsumerId, ct);
            if (!_gapBuffer.TryGetValue(cursor + 1, out var next))
            {
                return;
            }

            _gapBuffer.Remove(cursor + 1);
            var outcome = await ApplyAsync(next, ct);
            if (outcome == EventProcessOutcome.UnsupportedEventType)
            {
                ReportUnsupported(next);
            }

            await CommitProcessedAsync(next, ct);
            if (outcome == EventProcessOutcome.DeferredGap)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 记录一次"不认识的事件类型"。刻意不静默：计数 + 最近类型 + 日志 + 状态区提示，
    /// 四条都能查到，用户和开发者都不必靠猜。
    /// </summary>
    private void ReportUnsupported(EventEnvelope envelope)
    {
        Interlocked.Increment(ref _unsupportedEventCount);
        LastUnsupportedEventType = envelope.EventType.ToString();

        _log.Warn(
            $"收到本版本未处理的平台事件类型 {envelope.EventType}（seq={envelope.Sequence}）：" +
            "已跳过并推进游标，避免卡住后续事件。",
            null);

        RaiseNotice(
            $"收到未处理的平台事件 {envelope.EventType}（seq={envelope.Sequence}）：已跳过。" +
            "这通常意味着平台新增了事件类型，需要升级本应用才能消费。");
    }

    /// <summary>登记已处理（幂等表 + 推进游标）。</summary>
    private async Task CommitProcessedAsync(EventEnvelope envelope, CancellationToken ct)
    {
        await _store.MarkEventProcessedAsync(
            envelope.IdempotencyKey, _clock.UtcNowMs(), ct);
        await _store.SetCursorAsync(PlatformConstants.EventConsumerId, envelope.Sequence, ct);
    }

    // --------------------------------------------------------------------
    // R4/R5/R6/R7 + 任务投影
    // --------------------------------------------------------------------

    private async Task<EventProcessOutcome> ApplyAsync(EventEnvelope envelope, CancellationToken ct)
    {
        switch (envelope.EventType)
        {
            case EventType.AssetCreated:
                return await HandleAssetCreatedAsync(envelope, ct);
            case EventType.AssetMoved:
            case EventType.AssetRenamed:
                return await HandleAssetMovedAsync(envelope, ct);
            case EventType.AssetHashUpdated:
                return await HandleAssetHashUpdatedAsync(envelope, ct);
            case EventType.AssetVersionCreated:
                return await HandleAssetVersionCreatedAsync(envelope, ct);
            case EventType.AssetDeleted:
                return await HandleAssetDeletedAsync(envelope, ct);
            case EventType.TaskCreated:
            case EventType.TaskAccepted:
                return await HandleTaskProgressAsync(envelope, ct);
            case EventType.TaskCompleted:
                return await HandleTaskCompletedAsync(envelope, ct);
            case EventType.TaskFailed:
            case EventType.TaskCancelled:
                return await HandleTaskFailedOrCancelledAsync(envelope, ct);
            // 以下类型是本版本**刻意不消费**的，而不是遗漏。写成显式分支是为了让
            // default 只代表"真的不认识"，否则新增类型和刻意忽略混在一起，看不出来。
            case EventType.AssetMetadataChanged:
            case EventType.AssetRelationshipCreated:
            case EventType.OperationStarted:
            case EventType.OperationCompleted:
            case EventType.OperationFailed:
            case EventType.DomainEvent:
                return EventProcessOutcome.NoActionRequired;

            default:
                return EventProcessOutcome.UnsupportedEventType;
        }
    }

    private async Task<EventProcessOutcome> HandleAssetCreatedAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (Deserialize<AssetCreatedPayload>(envelope.Payload) is not { } payload)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        // R6：PendingVerification 资产 → 待确认集合（禁止自动合并，宪法 4.1）。
        if (payload.Asset.State != AssetState.PendingVerification)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var file = await _local.GetByPlatformAssetIdAsync(payload.Asset.AssetId.Value, ct);
        if (file is null)
        {
            return EventProcessOutcome.SkippedUnknownAsset;
        }

        if (_pendingVerification.Add(file.Id))
        {
            await PersistPendingVerificationAsync(ct);
            RaiseNotice($"资产“{file.FileName}”标记为待确认：请人工核对后再合并（禁止自动合并）。");
        }

        return EventProcessOutcome.FlaggedPendingVerification;
    }

    private async Task<EventProcessOutcome> HandleAssetMovedAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (!TryReadLocationChange(envelope, out var assetId, out var oldPath, out var newPath))
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var file = await _local.GetByPlatformAssetIdAsync(assetId.Value, ct);
        if (file is null)
        {
            RaiseNotice($"AssetMoved：本地不存在资产 {assetId}，跳过路径更新。");
            return EventProcessOutcome.SkippedUnknownAsset;
        }

        // R4：本地路径已是新路径 → 自重放，跳过。
        if (string.Equals(file.Path, newPath, StringComparison.OrdinalIgnoreCase))
        {
            return EventProcessOutcome.SkippedAlreadyCurrentPath;
        }

        // R4：本地路径必须与旧路径一致才更新（防自重放/误改）。
        // 旧路径缺失时不做这项校验——不是"放过"，是这条事件没带这个信息（见 TryReadLocationChange）。
        if (!string.IsNullOrEmpty(oldPath)
            && !string.Equals(file.Path, oldPath, StringComparison.OrdinalIgnoreCase))
        {
            RaiseNotice(
                $"AssetMoved 路径不匹配，跳过更新（防误改）：本地 {file.Path}，平台 {oldPath} → {newPath}");
            return EventProcessOutcome.SkippedPathMismatch;
        }

        await _files.UpdatePathAsync(
            file.Id,
            newPath,
            Path.GetFileName(newPath),
            Path.GetExtension(newPath),
            _clock.UtcNowMs(),
            ct);
        return EventProcessOutcome.Applied;
    }

    /// <summary>
    /// 从位置变更事件的载荷里读出「哪个资产、从哪到哪」。
    ///
    /// 必须同时容忍两种形状，它们都真实存在：
    /// <list type="bullet">
    /// <item>资产形状（<c>UpdateAssetLocation</c>）：<c>assetId</c> + <c>oldPath</c> + <c>newPath</c>。</item>
    /// <item>文件形状（v1.2 <c>MoveAssetFile</c>，ADR-012）：<c>fileId</c> + <c>previousPath</c> + <c>newPath</c>，
    /// <b>没有 assetId</b>。</item>
    /// </list>
    ///
    /// ⚠️ 为什么不能只按一种形状 <c>Deserialize&lt;AssetMovedPayload&gt;</c>：文件形状缺
    /// <c>assetId</c>，反序列化直接失败返回 null，于是事件被当成"无需动作"——
    /// 事件到了、游标推进了、本地一个字节没改，日志里也看不出任何异常。
    /// 文件形状的资产身份从信封上的 <see cref="EventEnvelope.AssetId"/> 取（Platform 下发时已填）。
    /// </summary>
    private static bool TryReadLocationChange(
        EventEnvelope envelope,
        out AssetId assetId,
        out string oldPath,
        out string newPath)
    {
        assetId = default!;
        oldPath = string.Empty;
        newPath = string.Empty;

        var payload = envelope.Payload;
        if (payload is null)
        {
            return false;
        }

        // 资产身份：载荷优先，信封兜底（文件形状只有信封上有）。
        if (payload["assetId"]?.GetValue<string>() is { } assetIdText
            && AssetId.TryParse(assetIdText, out var parsedAssetId))
        {
            assetId = parsedAssetId;
        }
        else if (envelope.AssetId is { } envelopeAssetId)
        {
            assetId = envelopeAssetId;
        }
        else
        {
            return false;
        }

        oldPath = ReadString(payload, "oldPath")
            ?? ReadString(payload, "previousPath")
            ?? string.Empty;

        newPath = ReadString(payload, "newPath") ?? string.Empty;

        // 只有文件名、没有完整路径的形状：用已知的一半补齐另一半。
        if (newPath.Length == 0 && payload["newFileName"]?.GetValue<string>() is { Length: > 0 } newFileName
            && oldPath.Length > 0)
        {
            newPath = Path.Combine(Path.GetDirectoryName(oldPath) ?? string.Empty, newFileName);
        }

        if (oldPath.Length == 0 && payload["oldFileName"]?.GetValue<string>() is { Length: > 0 } oldFileName
            && newPath.Length > 0)
        {
            oldPath = Path.Combine(Path.GetDirectoryName(newPath) ?? string.Empty, oldFileName);
        }

        return newPath.Length > 0;
    }

    private static string? ReadString(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0
            ? text
            : null;

    /// <summary>
    /// 版本创建事件：把该版本的内容身份回填到本地。
    /// </summary>
    /// <remarks>
    /// 为什么需要它：Library 原本只等 <c>AssetHashUpdated</c>，而 Platform 1.x **根本没有**
    /// 产生该事件的地方（连"给已有资产补写哈希"的 API 都没有）。于是"哈希一直待计算"永远不结束。
    /// 而 <c>AssetVersionCreated</c> 是真实发生的：它的信封与 <c>Version.ContentSnapshot</c>
    /// 都带内容身份，Computed 时就是可用的 SHA-256。
    /// </remarks>
    private async Task<EventProcessOutcome> HandleAssetVersionCreatedAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (Deserialize<AssetVersionCreatedPayload>(envelope.Payload) is not { } payload)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var content = payload.Version.ContentSnapshot;
        if (content.Status != ContractsHashStatus.Computed || string.IsNullOrEmpty(content.Hash))
        {
            return EventProcessOutcome.HashNotComputed;
        }

        var file = await _local.GetByPlatformAssetIdAsync(payload.AssetId.Value, ct);
        if (file is null)
        {
            return EventProcessOutcome.SkippedUnknownAsset;
        }

        await _files.UpdateHashAsync(
            file.Id,
            content.Hash,
            WENSoundLibrary.Core.Models.HashStatus.Computed,
            _clock.UtcNowMs(),
            _clock.UtcNowMs(),
            ct);

        return EventProcessOutcome.Applied;
    }

    private async Task<EventProcessOutcome> HandleAssetHashUpdatedAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (Deserialize<AssetHashUpdatedPayload>(envelope.Payload) is not { } payload)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        // R5：仅 Status==Computed 更新本地内容指纹（Computed 之前不得用于去重 UI）。
        if (payload.Status != ContractsHashStatus.Computed)
        {
            return EventProcessOutcome.HashNotComputed;
        }

        var file = await _local.GetByPlatformAssetIdAsync(payload.AssetId.Value, ct);
        if (file is null)
        {
            return EventProcessOutcome.SkippedUnknownAsset;
        }

        var hash = PlatformConstants.StripContentIdPrefix(payload.ContentId);
        if (string.IsNullOrEmpty(hash))
        {
            return EventProcessOutcome.HashNotComputed;
        }

        await _files.UpdateHashAsync(
            file.Id, hash, WENSoundLibrary.Core.Models.HashStatus.Computed, _clock.UtcNowMs(), _clock.UtcNowMs(), ct);
        return EventProcessOutcome.Applied;
    }

    private async Task<EventProcessOutcome> HandleAssetDeletedAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (Deserialize<AssetDeletedPayload>(envelope.Payload) is not { } payload)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var file = await _local.GetByPlatformAssetIdAsync(payload.AssetId.Value, ct);
        if (file is not null && _pendingVerification.Remove(file.Id))
        {
            await PersistPendingVerificationAsync(ct);
        }

        return EventProcessOutcome.NoActionRequired;
    }

    private async Task<EventProcessOutcome> HandleTaskProgressAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.TaskId is null || string.IsNullOrEmpty(envelope.TaskId))
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var task = await _store.GetTaskAsync(envelope.TaskId, ct);
        if (task is null)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var status = envelope.EventType == EventType.TaskAccepted
            ? TaskProjectionStatus.Accepted
            : TaskProjectionStatus.Submitted;
        var updated = task with { Status = status, UpdatedAtMs = _clock.UtcNowMs() };
        await _store.UpsertTaskAsync(updated, ct);
        return EventProcessOutcome.Applied;
    }

    private async Task<EventProcessOutcome> HandleTaskCompletedAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (Deserialize<TaskCompletedPayload>(envelope.Payload) is not { } payload)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var taskId = payload.TaskId;
        var task = await _store.GetTaskAsync(taskId, ct);
        if (task is null)
        {
            RaiseNotice($"TaskCompleted：本地不存在任务投影 {taskId}，仅记录不应用。");
            return EventProcessOutcome.SkippedUnknownAsset;
        }

        var result = payload.Result;
        if ((result.Changes.Count == 0 || result.SuccessCount + result.FailureCount + result.SkippedCount == 0)
            && _gateway is not null && _gateway.State == ConnectionStateEx.Connected)
        {
            // Step5 §3.4：结果以 GetTaskResult 拉取为准（事件载荷为空时补拉）。
            try
            {
                var record = await _gateway.CallAsync(client => client.GetTaskAsync(taskId, ct), ct);
                if (record?.Result is not null)
                {
                    result = record.Result;
                }
            }
            catch (Exception ex) when (ex is not PlatformOfflineException)
            {
                RaiseNotice($"TaskCompleted 结果补拉失败（{ex.Message}），使用事件载荷。");
            }
        }

        var completedAt = _clock.UtcNowMs();
        var status = TaskStatusMapper.Map(PlatformTaskStatus.Completed, result);
        var resultJson = JsonSerializer.Serialize(result, JsonDefaults.Wire);

        // 全量投影（状态 + 三类计数 + 结果 JSON 一并落库，避免 UPDATE 遗漏计数列）。
        var updated = task with
        {
            Status = status,
            SuccessCount = result.SuccessCount,
            FailureCount = result.FailureCount,
            SkippedCount = result.SkippedCount,
            ResultJson = resultJson,
            UpdatedAtMs = completedAt,
            CompletedAtMs = completedAt,
        };
        await _store.UpsertTaskAsync(updated, ct);

        await _taskClient.ApplyTaskChangesAsync(task, result, ct);
        return EventProcessOutcome.Applied;
    }

    private async Task<EventProcessOutcome> HandleTaskFailedOrCancelledAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.TaskId is null || string.IsNullOrEmpty(envelope.TaskId))
        {
            return EventProcessOutcome.NoActionRequired;
        }

        var task = await _store.GetTaskAsync(envelope.TaskId, ct);
        if (task is null)
        {
            return EventProcessOutcome.NoActionRequired;
        }

        // R7：LoopGuard 因果链——失败/取消后不做二次自动响应（不自动重建/重试任务）；
        // 本地投影继续更新至终态（记账语义，R2/R3 管辖幂等）。
        if (await ShouldSuppressSecondaryResponseAsync(envelope, ct))
        {
            RaiseNotice($"LoopGuard：因果链 {envelope.CausationId} 已处理，不自动重试任务 {task.Id}。");
            return EventProcessOutcome.LoopGuardSuppressed;
        }

        var status = envelope.EventType == EventType.TaskFailed
            ? TaskProjectionStatus.Failed
            : TaskProjectionStatus.Cancelled;
        string? errorJson = null;
        if (Deserialize<TaskFailedPayload>(envelope.Payload) is { } failed)
        {
            errorJson = JsonSerializer.Serialize(failed.Error, JsonDefaults.Wire);
        }

        var updated = task with
        {
            Status = status,
            ErrorJson = errorJson ?? task.ErrorJson,
            UpdatedAtMs = _clock.UtcNowMs(),
            CompletedAtMs = _clock.UtcNowMs(),
        };
        await _store.UpsertTaskAsync(updated, ct);

        // 明示不做二次自动响应：失败任务留给用户在 UI 决定（“可恢复”状态才允许重试）。
        return EventProcessOutcome.Applied;
    }

    // --------------------------------------------------------------------
    // R7 因果链守卫 + R6 持久化
    // --------------------------------------------------------------------

    /// <summary>
    /// R7：LoopGuard 因果链守卫。同一因果链首次见到返回 false 并登记；
    /// 再次见到（重投/衍生事件）返回 true——调用方必须跳过任何二次自动响应
    /// （自动重试、反向写平台等）。本地幂等投影不受影响。
    /// </summary>
    public async Task<bool> ShouldSuppressSecondaryResponseAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrEmpty(envelope.CausationId))
        {
            return false;
        }

        var key = CausationKey(envelope.CausationId);
        if (await _store.IsEventProcessedAsync(key, ct))
        {
            return true;
        }

        await _store.MarkEventProcessedAsync(key, _clock.UtcNowMs(), ct);
        return false;
    }

    private static string CausationKey(string causationId) => "causation:" + causationId;

    private async Task PersistPendingVerificationAsync(CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(_pendingVerification.ToArray());
        await _settings.SetAsync(PlatformConstants.PendingVerificationSettingsKey, json, ct);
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
        catch (Exception ex)
        {
            _log.Warn("Notice 订阅方异常（隔离）。", ex);
        }
    }

    private static T? Deserialize<T>(JsonObject payload)
    {
        try
        {
            return payload.Deserialize<T>(JsonDefaults.Wire);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
