using System.Text.Json;
using System.Text.Json.Nodes;

namespace WEN.Audio.Contracts;

/// <summary>BWF (Broadcast Wave) 元数据子集。</summary>
public sealed record BwfMetadata
{
    public string? Description { get; init; }
    public string? Originator { get; init; }
    public string? OriginatorReference { get; init; }
    public string? OriginationDate { get; init; }
    public string? OriginationTime { get; init; }
    public string? CodingHistory { get; init; }
    public IReadOnlyDictionary<string, string>? Extra { get; init; }
}

/// <summary>扩展元数据字段（带来源标记，宪法 5.1/5.2：未知字段不许删除）。</summary>
public sealed record MetadataField
{
    public required string Key { get; init; }
    public required JsonElement Value { get; init; }
    public required MetadataSource Source { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>技术 + 描述性元数据（公共面，宪法 5.2）。</summary>
public sealed record AssetMetadata
{
    public string? FileName { get; init; }
    public string? Extension { get; init; }
    public long? FileSize { get; init; }
    public double? DurationSeconds { get; init; }
    public int? SampleRate { get; init; }
    public int? BitDepth { get; init; }
    public int? Channels { get; init; }
    public int? Bitrate { get; init; }
    public string? Codec { get; init; }
    public string? Description { get; init; }
    public string? Language { get; init; }
    public string? RecordingInformation { get; init; }
    public string? Source { get; init; }
    public string? Copyright { get; init; }
    public BwfMetadata? Bwf { get; init; }

    /// <summary>文件内嵌元数据原文（不认识的字段保留）。</summary>
    public JsonObject? Embedded { get; init; }

    /// <summary>扩展字段（带来源标记）。</summary>
    public IReadOnlyList<MetadataField> Fields { get; init; } = [];
}

/// <summary>标签（带来源）。</summary>
public sealed record Tag
{
    public required string Name { get; init; }
    public required MetadataSource Source { get; init; }
}

/// <summary>分类（WEN 内部分类 + UCS CatID 可选，ADR-003）。</summary>
public sealed record Category
{
    public string? CategoryId { get; init; }
    public string? Name { get; init; }

    /// <summary>UCS CatID（可选，不强制）。</summary>
    public string? UcsCatId { get; init; }

    public required MetadataSource Source { get; init; }

    /// <summary>建议者（AI 模型名/导入源），仅 Source != User 时有效。</summary>
    public string? SuggestedBy { get; init; }
}

/// <summary>用户维护的元数据（Library 所有权，宪法 2.3）。</summary>
public sealed record UserMetadata
{
    public IReadOnlyList<Tag> Tags { get; init; } = [];
    public Category? Category { get; init; }
    public bool Favorite { get; init; }
    public string? Notes { get; init; }
    public string? DisplayName { get; init; }
    public IReadOnlyList<string> CollectionIds { get; init; } = [];
}

/// <summary>用户收藏夹/集合。</summary>
public sealed record Collection
{
    public required string CollectionId { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}
