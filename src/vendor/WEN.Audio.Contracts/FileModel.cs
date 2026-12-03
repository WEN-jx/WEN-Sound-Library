namespace WEN.Audio.Contracts;

/// <summary>
/// 资产与物理文件的映射记录（ADR-012）。存于 Platform 的 asset_file_map 表，
/// 不复制应用的 files 表，也不改变 Cleaner / Library 的现有表结构。
/// 一条记录 = 一个文件曾经/当前位于某条路径这一事实。
/// </summary>
public sealed record AssetFileRecord
{
    /// <summary>物理文件身份。移动/重命名后保持不变。</summary>
    public required FileId FileId { get; init; }

    /// <summary>所属逻辑资产。一个资产可以有多个文件（多副本），因此这里是 N:1。</summary>
    public required AssetId AssetId { get; init; }

    /// <summary>本条位置记录的身份。迁移后产生新值，旧值保留为历史行。</summary>
    public required LocationId LocationId { get; init; }

    /// <summary>物理路径。仅作定位用途，不作为身份。</summary>
    public required string Path { get; init; }

    public AssetFileState State { get; init; } = AssetFileState.Active;

    /// <summary>字节级内容哈希（sha256:hex）。未知时为 null，不代表"无变化"。</summary>
    public string? ContentHash { get; init; }

    public long? FileSize { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>绑定请求：把一个物理路径登记到某个资产下（幂等）。</summary>
public sealed record AssetFileBindRequest
{
    public required AssetId AssetId { get; init; }

    public required string Path { get; init; }

    public string? ContentHash { get; init; }

    public long? FileSize { get; init; }
}

/// <summary>迁移/重命名请求：保持 FileId，只改变当前位置。</summary>
public sealed record AssetFileMoveRequest
{
    public required FileId FileId { get; init; }

    public required string NewPath { get; init; }

    public string? ContentHash { get; init; }

    public long? FileSize { get; init; }

    public string? OperationId { get; init; }

    /// <summary>
    /// 是否仅改名（目录不变）。<c>null</c>（默认）= 由平台按新旧路径的目录是否相同自行判定；
    /// 显式传值则以调用方为准。决定发出 <c>AssetRenamed</c> 还是 <c>AssetMoved</c>。
    /// </summary>
    public bool? IsRename { get; init; }
}

/// <summary>按路径反查结果。Found=false 表示该路径尚未在 Platform 登记。</summary>
public sealed record AssetFileLookup
{
    public bool Found { get; init; }

    public AssetFileRecord? File { get; init; }
}

/// <summary>标记文件状态（缺失 / 卷离线）。身份与历史位置不变，不产生资产删除语义。</summary>
public sealed record AssetFileStateRequest
{
    public required FileId FileId { get; init; }

    public required AssetFileState State { get; init; }
}
