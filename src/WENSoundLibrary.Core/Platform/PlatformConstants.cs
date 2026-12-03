using WEN.Audio.Contracts;
using WENSoundLibrary.Core.Common;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// Platform 接入的全局常量（Step5 §2 + 开发单 Stage 6 A）：
/// 应用身份硬编码一次，UI/测试/持久化键全部引用此处，避免散落字面量。
/// </summary>
public static class PlatformConstants
{
    // ---- 应用身份（SdkOptions，禁止漂移） ----
    public const string ApplicationId = "wen.sound-library";
    public const string DisplayName = "WEN Sound Library";
    public const string AppVersion = "1.0.0";

    /// <summary>Cleaner 应用 ID（OrganizeLibrary 任务的唯一目标；禁止直连 Cleaner，Step5 §6）。</summary>
    public const string CleanerApplicationId = "wen.sound-cleaner";

    /// <summary>
    /// 客户端协议版本（CheckCompatibility 用）。
    ///
    /// 直接取内嵌 SDK 的 <see cref="ProtocolVersions.Current"/>，不再手写字符串：
    /// 升级 vendored SDK 时版本号自动跟随，杜绝「SDK 已是 1.2、这里还写着 1.0」的漂移。
    /// </summary>
    public static string ClientProtocolVersion => ProtocolVersions.Current;

    /// <summary>事件消费者 ID（event_cursor 主键；游标按消费者隔离）。</summary>
    public const string EventConsumerId = "wen.sound-library";

    // ---- app_settings 持久化键 ----
    /// <summary>RegisterApplication 返回的令牌。</summary>
    public const string TokenSettingsKey = "platform.application_token";

    /// <summary>用户元数据投影游标（file_user_meta.updated_at_ms 的最大已处理值）。</summary>
    public const string UserMetaProjectionCursorKey = "platform.user_meta_projection_cursor_ms";

    /// <summary>PendingVerification 资产对应的本地文件 ID 集合（R6，JSON 数组持久化）。</summary>
    public const string PendingVerificationSettingsKey = "platform.pending_verification_file_ids";

    // ---- outbox_messages.kind（整数业务类型；Models.Platform.cs 约定在 Platform 阶段定义） ----
    public const int OutboxKindRegisterAsset = 1;
    public const int OutboxKindUpdateMetadata = 2;

    // ---- 幂等键前缀（Step5 §3.1/§3.2） ----
    public const string RegisterIdempotencyPrefix = "lib-reg-";
    public const string UserMetaIdempotencyPrefix = "lib-user-";
    public const string OrganizeIdempotencyPrefix = "lib-organize-";

    /// <summary>哈希校验任务幂等键前缀（V1 唯一真实可用的 Library→Cleaner 自动协作）。</summary>
    public const string HashIdempotencyPrefix = "lib-hash-";

    /// <summary>构造文件注册幂等键：lib-reg-{fileId}-{createdAtMs}（Step5 §3.1）。</summary>
    public static string RegisterIdempotencyKey(string audioFileId, long createdAtMs)
        => $"{RegisterIdempotencyPrefix}{audioFileId}-{createdAtMs.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>构造用户元数据投影幂等键：lib-user-{assetId}-{updatedAtMs}（Step5 §3.2）。</summary>
    public static string UserMetaIdempotencyKey(string platformAssetId, long updatedAtMs)
        => $"{UserMetaIdempotencyPrefix}{platformAssetId}-{updatedAtMs.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// 构造哈希校验任务幂等键：lib-hash-{fileId}-{createdAtMs}。
    /// 同一文件的同一版本重复提交返回同一任务（宪法 7.3 幂等性）。
    /// </summary>
    public static string HashIdempotencyKey(string audioFileId, long createdAtMs)
        => $"{HashIdempotencyPrefix}{audioFileId}-{createdAtMs.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// 断线重连退避（毫秒）：1s 起步逐次翻倍，封顶 2min（开发单 A：指数退避 1s→2min 封顶，持续尝试）。
    /// attempt 从 0 开始计数。
    /// </summary>
    public static long ComputeReconnectDelayMs(int attempt)
    {
        var shift = Math.Clamp(attempt, 0, 7);
        return Math.Min(1_000L << shift, 120_000L);
    }

    /// <summary>Library 声明的能力集（ARCHITECTURE §7；Step5 §2 示例中的 Publish 不在 V1 范围，见阶段报告偏差说明）。</summary>
    /// <summary>
    /// v1.3/1.4 可扩展能力声明：允许读取 Platform 的本机能力说明书。
    /// 与枚举 Capabilities 是两套（旧枚举没有"读能力目录"这一项），Platform 按"或"合并判断。
    /// </summary>
    public static IReadOnlyList<CapabilityDeclaration> CapabilityDeclarations { get; } =
    [
        new CapabilityDeclaration { Name = CapabilityNames.CapabilityRead },
    ];

    public static IReadOnlyList<Capability> Capabilities { get; } =
    [
        Capability.Scan,
        Capability.Hash,
        Capability.Search,
        Capability.Preview,
        Capability.Tag,
        Capability.AssetManagement,
        Capability.ImportPlace,
    ];

    /// <summary>去掉 ContentId 的 sha256: 前缀（本地 content_hash 存裸 64 位小写 hex，DATA_MODEL §3）。</summary>
    public static string? StripContentIdPrefix(string? contentIdOrHash)
    {
        if (string.IsNullOrWhiteSpace(contentIdOrHash))
        {
            return null;
        }

        var value = contentIdOrHash.Trim();
        const string prefix = "sha256:";
        return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? value[prefix.Length..]
            : value;
    }
}
