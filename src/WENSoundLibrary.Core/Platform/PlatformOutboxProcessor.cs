using System.Text.Json;
using WEN.Audio.Contracts;
using ContractsHashStatus = WEN.Audio.Contracts.HashStatus;
using WEN.Audio.SDK;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// 平台发件箱处理器（Step5 §3.1/§3.2 的在线执行体）：
/// <list type="bullet">
/// <item>RegisterAsset：先 <c>SearchAssets(fileName)</c> 反查，按 path 精确匹配 adopted →
/// 直接落 platform_asset_id=Registered；未命中 → <c>CreateAsset(AssetDraft{...})</c>。</item>
/// <item>UpdateMetadata：<c>UpdateMetadata(assetId, user, idempotencyKey)</c> 投影用户确认元数据；
/// 完成后置 platform_sync_state=Projected。</item>
/// </list>
/// 全部经 <see cref="IPlatformGateway.CallAsync"/> 受控调用（未连接抛 PlatformOfflineException，
/// 由 Worker 留在队列；SDK 异常透传，由 Worker 退避/熔断）。
/// </summary>
public sealed class PlatformOutboxProcessor : IOutboxMessageProcessor
{
    private readonly AudioFileRepository _files;
    private readonly IAppLog _log;

    public PlatformOutboxProcessor(AudioFileRepository files, IAppLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
        _log = log ?? NullAppLog.Instance;
    }

    public bool CanExecute(int kind) =>
        kind is PlatformConstants.OutboxKindRegisterAsset or PlatformConstants.OutboxKindUpdateMetadata;

    public async Task ExecuteAsync(OutboxMessage message, IPlatformGateway gateway, CancellationToken ct)
    {
        switch (message.Kind)
        {
            case PlatformConstants.OutboxKindRegisterAsset:
                await ExecuteRegisterAsync(message, gateway, ct);
                break;
            case PlatformConstants.OutboxKindUpdateMetadata:
                await ExecuteUpdateMetadataAsync(message, gateway, ct);
                break;
            default:
                throw new InvalidOperationException(
                    $"PlatformOutboxProcessor 不能处理 kind={message.Kind.ToString(System.Globalization.CultureInfo.InvariantCulture)}。");
        }
    }

    public async Task OnPermanentFailureAsync(OutboxMessage message, CancellationToken ct)
    {
        // 禁止静默：把本地同步状态置 Error，UI 可提示"平台同步失败，可重试"。
        var fileId = ReadAudioFileId(message.PayloadJson);
        if (fileId is null)
        {
            return;
        }

        try
        {
            await _files.UpdatePlatformAsync(
                fileId, platformAssetId: null, PlatformSyncState.Error,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ct);
        }
        catch (Exception ex)
        {
            _log.Warn("永久失败后回写 platform_sync_state=Error 失败（忽略）。", ex);
        }
    }

    /// <summary>从 payload JSON 读取 audioFileId（两种 payload 共有的定位键）。</summary>
    private static string? ReadAudioFileId(string payloadJson)
    {
        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            return document.RootElement.TryGetProperty("audioFileId", out var element)
                ? element.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // --------------------------------------------------------------------
    // RegisterAsset（Step5 §3.1）
    // --------------------------------------------------------------------

    private async Task ExecuteRegisterAsync(OutboxMessage message, IPlatformGateway gateway, CancellationToken ct)
    {
        var payload = PlatformPayloadCodec.Deserialize<RegisterAssetPayload>(message.PayloadJson)
            ?? throw new InvalidOperationException($"RegisterAsset payload 解析失败：{message.IdempotencyKey}");

        var contentHash = PlatformConstants.StripContentIdPrefix(payload.ContentHash);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var asset = await gateway.CallAsync(
            client => AdoptOrCreateAsync(payload, contentHash, client, ct), ct);

        if (asset is null)
        {
            throw new InvalidOperationException(
                $"CreateAsset 未返回资产（file={payload.AudioFileId}）。");
        }

        // ADR-012 文件身份：把「这条资产就在这条路径上」写进平台的 asset_file_map。
        //
        // 为什么必须有这一步：CreateAsset 只写资产快照里的 locations，**不建文件身份**。
        // 没有这一行，别的应用无法按路径反查（GetAssetFileByPath 永远 Found=false），
        // Cleaner 就只能按文件名猜，猜错就把同一条素材认成两条。
        //
        // 为什么失败不推翻注册：资产身份已经拿到手，绑不上只是少了跨应用认领能力；
        // 退回队列重来会把已经成功的注册反复重做。离线仍然抛出（真的没连上，应当重试）。
        try
        {
            await gateway.CallAsync(
                client => client.BindAssetFileAsync(
                    asset.AssetId, payload.Path, contentHash, fileSize: null, ct),
                ct);
        }
        catch (Exception ex) when (ex is not PlatformOfflineException)
        {
            _log.Warn(
                $"登记文件身份失败（file={payload.AudioFileId}，path={payload.Path}）：{ex.Message}。"
                + "资产已注册，但其他应用暂时无法按路径认领它。", ex);
        }

        await _files.UpdatePlatformAsync(payload.AudioFileId, asset.AssetId.Value, PlatformSyncState.Registered, now, ct);
    }

    private static async Task<Asset?> AdoptOrCreateAsync(
        RegisterAssetPayload payload,
        string? contentHash,
        PlatformClient client,
        CancellationToken ct)
    {
        // 1. 反查：SearchAssets(fileName=文件名)，按 path 精确匹配 adopted。
        var page = await client.SearchAssetsAsync(
            new AssetSearchQuery { FileName = payload.FileName, PageSize = 50 }, ct);
        var adopted = MatchAdopted(page, payload.Path);
        if (adopted is not null)
        {
            return adopted;
        }

        // 2. 未命中：CreateAsset（locations + contentHash + user + library refs）。
        var draft = new AssetDraft
        {
            Locations =
            [
                new AssetLocation
                {
                    Path = payload.Path,
                    IsPrimary = true,
                    FileSize = null,
                    State = LocationState.Active,
                },
            ],
            ContentHash = contentHash,
            HashStatus = contentHash is null ? ContractsHashStatus.Pending : ContractsHashStatus.Computed,
            Metadata = new AssetMetadata
            {
                FileName = payload.FileName,
                Extension = System.IO.Path.GetExtension(payload.FileName),
            },
            User = PlatformPayloadCodec.ToUserMetadata(payload.User),
            Libraries =
            [
                new LibraryRef
                {
                    LibraryId = payload.LibraryId,
                    Name = payload.LibraryName,
                    SourceApplicationId = PlatformConstants.ApplicationId,
                },
            ],
            InitialState = AssetState.Available,
        };

        return await client.CreateAssetAsync(draft, ct);
    }

    /// <summary>
    /// 在检索结果中按物理路径精确匹配 adopted 资产（大小写不敏感：Windows 路径语义）。
    /// 无匹配返回 null（调用方走 CreateAsset）。
    /// </summary>
    public static Asset? MatchAdopted(PagedResult<Asset> page, string path)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var asset in page.Items)
        {
            foreach (var location in asset.Locations)
            {
                if (string.Equals(location.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    return asset;
                }
            }
        }

        return null;
    }

    // --------------------------------------------------------------------
    // UpdateMetadata（Step5 §3.2）
    // --------------------------------------------------------------------

    private async Task ExecuteUpdateMetadataAsync(OutboxMessage message, IPlatformGateway gateway, CancellationToken ct)
    {
        var payload = PlatformPayloadCodec.Deserialize<UpdateMetadataPayload>(message.PayloadJson)
            ?? throw new InvalidOperationException($"UpdateMetadata payload 解析失败：{message.IdempotencyKey}");

        if (!AssetId.TryParse(payload.PlatformAssetId, out var assetId))
        {
            throw new InvalidOperationException(
                $"platform_asset_id 非法：{payload.PlatformAssetId}（file={payload.AudioFileId}）");
        }

        var user = PlatformPayloadCodec.ToUserMetadata(payload.User);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await gateway.CallAsync(
            client => client.UpdateMetadataAsync(
                assetId, metadata: null, user: user, idempotencyKey: message.IdempotencyKey, ct),
            ct);

        await _files.UpdatePlatformAsync(
            payload.AudioFileId, payload.PlatformAssetId, PlatformSyncState.Projected, now, ct);
    }
}
