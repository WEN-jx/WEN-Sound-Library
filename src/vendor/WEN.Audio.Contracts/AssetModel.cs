using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WEN.Audio.Contracts;

/// <summary>资产内容身份（宪法 4.2）。</summary>
public sealed record ContentIdentity
{
    /// <summary>64 位小写十六进制 SHA-256；未计算时为 null。</summary>
    public string? Hash { get; init; }

    public HashAlgorithm Algorithm { get; init; } = HashAlgorithm.Sha256;

    public HashStatus Status { get; init; } = HashStatus.Pending;

    public DateTimeOffset? ComputedAt { get; init; }

    /// <summary>规范 Content ID：sha256:&lt;hex&gt;；未计算时为空字符串（线格式输出，未计算时按 null 省略）。</summary>
    public string? ContentId =>
        Status == HashStatus.Computed && !string.IsNullOrEmpty(Hash)
            ? $"{WEN.Audio.Contracts.ContentId.Scheme}:{Hash}"
            : null;

    public static ContentIdentity Pending() => new();

    public static ContentIdentity Computed(string sha256Hex, DateTimeOffset? computedAt = null) =>
        new()
        {
            Hash = sha256Hex.Trim().ToLowerInvariant(),
            Status = HashStatus.Computed,
            ComputedAt = computedAt ?? DateTimeOffset.UtcNow,
        };
}

/// <summary>资产的一个物理位置。路径不是身份（宪法 4.4）。</summary>
public sealed record AssetLocation
{
    /// <summary>完整物理路径（Windows 长路径兼容）。</summary>
    public required string Path { get; init; }

    /// <summary>卷标识（驱动器字母/卷 GUID），用于离线盘判定。</summary>
    public string? VolumeId { get; init; }

    public LocationState State { get; init; } = LocationState.Active;

    public DateTimeOffset FirstSeen { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset LastVerified { get; init; } = DateTimeOffset.UtcNow;

    public bool IsPrimary { get; init; }

    public long? FileSize { get; init; }

    public DateTimeOffset? ModifiedTime { get; init; }
}

/// <summary>资产版本（宪法 4.3）。</summary>
public sealed record AssetVersion
{
    public required string VersionId { get; init; }

    public required AssetId AssetId { get; init; }

    public int VersionNumber { get; init; } = 1;

    public VersionChangeReason ChangeReason { get; init; } = VersionChangeReason.Initial;

    /// <summary>该版本时刻的内容身份快照。</summary>
    public required ContentIdentity ContentSnapshot { get; init; }

    /// <summary>派生资产的来源资产（宪法 1.4 Source Asset ID）。</summary>
    public AssetId? SourceAssetId { get; init; }

    public string? ProcessingTool { get; init; }

    public DateTimeOffset? ProcessedAt { get; init; }

    public JsonObject? ProcessingParameters { get; init; }

    public string? OperationId { get; init; }

    public string? TaskId { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>资产关系（宪法 5：AssetRelationship）。</summary>
public sealed record AssetRelationship
{
    public required string RelationshipId { get; init; }

    public required AssetId FromAssetId { get; init; }

    public required AssetId ToAssetId { get; init; }

    public required RelationshipKind Kind { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public string? TaskId { get; init; }
}

/// <summary>公共资产对象（宪法 4/5 的核心模型）。</summary>
public sealed record Asset
{
    public required AssetId AssetId { get; init; }

    public ContentIdentity Content { get; init; } = ContentIdentity.Pending();

    public IReadOnlyList<AssetLocation> Locations { get; init; } = [];

    public AssetState State { get; init; } = AssetState.Available;

    /// <summary>派生资产来源（不得覆盖原始身份）。</summary>
    public AssetId? SourceAssetId { get; init; }

    public AssetId? ParentAssetId { get; init; }

    public AssetVersion? CurrentVersion { get; init; }

    public IReadOnlyList<AssetRelationship> Relationships { get; init; } = [];

    public AssetMetadata Metadata { get; init; } = new();

    public UserMetadata User { get; init; } = new();

    /// <summary>归属的库引用（Cleaner 的 LibraryId 映射为库引用）。</summary>
    public IReadOnlyList<LibraryRef> Libraries { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>未知/扩展字段保留原文（ADR-010：禁止静默丢弃）。</summary>
    public IReadOnlyDictionary<string, JsonElement>? Extensions { get; init; }

    [JsonIgnore]
    public string? PrimaryPath => Locations.FirstOrDefault(l => l.IsPrimary)?.Path
        ?? Locations.FirstOrDefault()?.Path;
}

/// <summary>库引用：Cleaner Libraries 表的公共映射（Platform 不复制库业务数据）。</summary>
public sealed record LibraryRef
{
    /// <summary>外部系统中的库 ID（如 Cleaner 的 Libraries.Id 文本化，或库根路径哈希）。</summary>
    public required string LibraryId { get; init; }

    /// <summary>库名称（缓存展示用，权威数据仍在来源应用）。</summary>
    public string? Name { get; init; }

    /// <summary>来源应用 ID。</summary>
    public string? SourceApplicationId { get; init; }
}

/// <summary>文件夹引用（公共面；物理组织归 Cleaner）。</summary>
public sealed record FolderRef
{
    public required string FolderId { get; init; }

    public required string Path { get; init; }

    public string? LibraryId { get; init; }

    public string? ParentFolderId { get; init; }
}

/// <summary>资产检索查询（公共 API）。</summary>
public sealed record AssetSearchQuery
{
    public string? Text { get; init; }               // 文件名/描述/标签模糊
    public string? FileName { get; init; }           // 文件名模糊（LIKE）
    public string? ContentId { get; init; }
    public AssetId? AssetId { get; init; }
    public IReadOnlyList<AssetState>? States { get; init; }
    public IReadOnlyList<string>? LibraryIds { get; init; }
    public string? Tag { get; init; }
    public string? CategoryId { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

/// <summary>分页结果。</summary>
public sealed record PagedResult<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public required int TotalCount { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
}

/// <summary>资产创建输入（CreateAsset 参数）。</summary>
public sealed record AssetDraft
{
    public IReadOnlyList<AssetLocation> Locations { get; init; } = [];
    public string? ContentHash { get; init; }
    public HashStatus HashStatus { get; init; } = HashStatus.Pending;
    public AssetMetadata? Metadata { get; init; }
    public UserMetadata? User { get; init; }
    public AssetId? SourceAssetId { get; init; }
    public IReadOnlyList<LibraryRef>? Libraries { get; init; }
    public AssetState InitialState { get; init; } = AssetState.Available;
}

/// <summary>ResolveAsset 结果：身份 → 当前位置解析（ADR-001 借鉴点）。</summary>
public sealed record AssetLocationResolveResult
{
    public required AssetId AssetId { get; init; }
    public required AssetState State { get; init; }
    public string? ContentId { get; init; }
    public IReadOnlyList<AssetLocation> Locations { get; init; } = [];
    public string? PrimaryPath { get; init; }
}
