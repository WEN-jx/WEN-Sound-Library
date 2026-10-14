using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// Platform 同步服务（Step5 §3.1/§3.2，ARCHITECTURE §7）：
/// <list type="bullet">
/// <item>新文件注册：platform_sync_state=NotRegistered → 入 outbox（kind=RegisterAsset，
/// idempotencyKey="lib-reg-{fileId}-{createdAtMs}"）。在线执行由 <see cref="OutboxWorker"/> 完成。</item>
/// <item>用户元数据投影：轮询 file_user_meta.updated_at_ms 增量（游标持久化在 settings），
/// 逐文件 enqueue UpdateMetadata（idempotencyKey="lib-user-{assetId}-{updatedAtMs}"）。
/// 失败只入重试队列，本地即时生效不等平台。</item>
/// <item>幂等：outbox 唯一键 + SDK 侧 IdempotencyKey 双保险；重复入队被唯一索引拒绝时视为已排程。</item>
/// </list>
/// </summary>
public sealed class PlatformSyncService
{
    private readonly PlatformRepository _outbox;
    private readonly PlatformLocalStore _store;
    private readonly SettingsRepository _settings;
    private readonly MetadataRepository _metadata;
    private readonly LibraryRepository _libraries;
    private readonly AudioFileRepository _files;
    private readonly Clock _clock;

    public PlatformSyncService(
        PlatformRepository outbox,
        PlatformLocalStore store,
        SettingsRepository settings,
        MetadataRepository metadata,
        LibraryRepository libraries,
        AudioFileRepository files,
        Clock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(libraries);
        ArgumentNullException.ThrowIfNull(files);
        _outbox = outbox;
        _store = store;
        _settings = settings;
        _metadata = metadata;
        _libraries = libraries;
        _files = files;
        _clock = clock ?? Clock.System;
    }

    /// <summary>
    /// 把尚未注册的本地文件排入注册发件箱；返回新入队条数（已排程/已在队列中的不计）。
    /// 入队成功即置 platform_sync_state=Queued，避免重启前重复拾取。
    /// </summary>
    public async Task<int> EnqueueRegistrationsAsync(int limit = 200, CancellationToken ct = default)
    {
        var now = _clock.UtcNowMs();
        var files = await _store.ListNotRegisteredAsync(limit, ct);
        var enqueued = 0;
        foreach (var file in files)
        {
            var idempotencyKey = PlatformConstants.RegisterIdempotencyKey(file.Id, file.FirstSeenAtMs);
            var payload = await BuildRegisterPayloadAsync(file, ct);
            var message = new OutboxMessage(
                Id: Ids.NewId(),
                Kind: PlatformConstants.OutboxKindRegisterAsset,
                PayloadJson: PlatformPayloadCodec.Serialize(payload),
                IdempotencyKey: idempotencyKey,
                CreatedAtMs: now,
                Attempts: 0,
                NextAttemptAtMs: now,
                LastError: null,
                Status: OutboxStatus.Pending);

            if (await _outbox.EnqueueAsync(message, ct))
            {
                await _files.UpdatePlatformAsync(file.Id, platformAssetId: null, PlatformSyncState.Queued, now, ct);
                enqueued++;
            }
        }

        return enqueued;
    }

    /// <summary>
    /// 用户元数据投影增量：按 settings 游标拾取变更并逐文件入队 UpdateMetadata；
    /// 返回本次入队条数。入队完成后推进游标（重复入队被拒同样视为已排程，不卡游标）。
    /// </summary>
    public async Task<int> ProjectUserMetadataAsync(int limit = 200, CancellationToken ct = default)
    {
        var cursor = await ReadCursorAsync(ct);
        var now = _clock.UtcNowMs();
        var deltas = await _store.ListUserMetaDeltasAsync(cursor, limit, ct);
        var enqueued = 0;
        var maxUpdatedAt = cursor;

        foreach (var delta in deltas)
        {
            var details = await _metadata.GetDetailsAsync(delta.AudioFileId, ct);
            if (details is null)
            {
                // 本地文件已被删除：游标照常推进，不留死链。
                maxUpdatedAt = Math.Max(maxUpdatedAt, delta.UpdatedAtMs);
                continue;
            }

            var idempotencyKey = PlatformConstants.UserMetaIdempotencyKey(delta.PlatformAssetId, delta.UpdatedAtMs);
            var payload = new UpdateMetadataPayload(
                delta.AudioFileId,
                delta.PlatformAssetId,
                BuildSnapshot(details));
            var message = new OutboxMessage(
                Id: Ids.NewId(),
                Kind: PlatformConstants.OutboxKindUpdateMetadata,
                PayloadJson: PlatformPayloadCodec.Serialize(payload),
                IdempotencyKey: idempotencyKey,
                CreatedAtMs: now,
                Attempts: 0,
                NextAttemptAtMs: now,
                LastError: null,
                Status: OutboxStatus.Pending);

            if (await _outbox.EnqueueAsync(message, ct))
            {
                enqueued++;
            }

            maxUpdatedAt = Math.Max(maxUpdatedAt, delta.UpdatedAtMs);
        }

        if (maxUpdatedAt > cursor)
        {
            await _settings.SetAsync(
                PlatformConstants.UserMetaProjectionCursorKey,
                maxUpdatedAt.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ct);
        }

        return enqueued;
    }

    /// <summary>读取用户元数据投影游标（从未投影过返回 0）。</summary>
    public async Task<long> ReadCursorAsync(CancellationToken ct)
    {
        var raw = await _settings.GetAsync(PlatformConstants.UserMetaProjectionCursorKey, ct);
        return long.TryParse(raw, out var value) ? value : 0L;
    }

    private async Task<RegisterAssetPayload> BuildRegisterPayloadAsync(AudioFile file, CancellationToken ct)
    {
        var details = await _metadata.GetDetailsAsync(file.Id, ct);
        var snapshot = details is null
            ? new UserMetadataSnapshot([], null, null, file.Favorite, null, null)
            : BuildSnapshot(details);

        string? libraryName = null;
        var library = await _libraries.GetByIdAsync(file.LibraryId, ct);
        if (library is not null)
        {
            libraryName = library.Name;
        }

        return new RegisterAssetPayload(
            AudioFileId: file.Id,
            FileName: file.FileName,
            Path: file.Path,
            ContentHash: file.HashStatus == HashStatus.Computed ? file.ContentHash : null,
            LibraryId: file.LibraryId,
            LibraryName: libraryName,
            User: snapshot);
    }

    private static UserMetadataSnapshot BuildSnapshot(AudioFileDetails details) => new(
        Tags: details.Tags.Select(t => t.Name).ToList(),
        CategoryId: details.CategoryId,
        CategoryName: details.CategoryName,
        Favorite: details.Favorite,
        Notes: details.Notes,
        DisplayName: details.DisplayName);
}
