namespace WENSoundLibrary.Core.Models;

/// <summary>分类（categories 表；种子分类 is_custom=0，用户自定义 is_custom=1）。</summary>
public sealed record CategoryRecord(
    string Id,
    string Name,
    string? UcsCatId,
    string? ParentId,
    bool IsCustom,
    int SortOrder,
    long CreatedAtMs);

/// <summary>
/// 标签（tags 表）。<see cref="Source"/> 仅在标签隶属于某个文件时来自 file_tags.source；
/// 单独列举标签字典时无意义（为 MetaSource.User）。
/// </summary>
public sealed record TagRecord(
    string Id,
    string Name,
    string NormalizedName,
    MetaSource Source,
    long CreatedAtMs);

/// <summary>标签写入指令：Name 为展示名，仓储按 NormalizedName=Name.Trim().ToLowerInvariant() 归一匹配。</summary>
public sealed record TagInput(string Name, MetaSource Source = MetaSource.User);
