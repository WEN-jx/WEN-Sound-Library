namespace WENSoundLibrary.Core.Tags;

using WENSoundLibrary.Core.Models;

// 注意：TagInput 的唯一定义在 Models/Taxonomy.cs（name + 来源，默认 User；AI 建议必须显式标 Ai）。

/// <summary>批量编辑结果：逐项成败 + 汇总；单文件失败不影响其他文件（事务边界 = 每文件原子）。</summary>
public sealed record BatchEditResult(
    int Requested,
    int Succeeded,
    IReadOnlyList<BatchEditFailure> Failures);

public sealed record BatchEditFailure(string AudioFileId, string Error);

public interface IMetadataService
{
    Task<AudioFileDetails?> GetDetailsAsync(string audioFileId, CancellationToken ct);
    Task SetTagsAsync(string audioFileId, IReadOnlyList<TagInput> tags, CancellationToken ct);
    Task SetCategoryAsync(string audioFileId, string? categoryId, CancellationToken ct);
    Task SetDescriptionAsync(string audioFileId, string? description, CancellationToken ct);
    Task SetNotesAsync(string audioFileId, string? notes, CancellationToken ct);
    Task SetFavoriteAsync(string audioFileId, bool favorite, CancellationToken ct);
    Task SetDisplayNameAsync(string audioFileId, string? displayName, CancellationToken ct);
    Task<BatchEditResult> BatchEditAsync(IReadOnlyList<AudioFileFieldEdit> edits, CancellationToken ct);

    /// <summary>
    /// 整批单事务写入（用于库整理等确定性批量操作）：任一文件失败整批回滚。
    /// 与 <see cref="BatchEditAsync"/> 的“逐文件独立、失败继续”语义不同，UI 必须在确认前说明。
    /// </summary>
    Task<BatchEditResult> BatchEditAtomicAsync(IReadOnlyList<AudioFileFieldEdit> edits, CancellationToken ct);

    // 分类管理（自定义分类，开发单 §3.5）
    Task<IReadOnlyList<CategoryRecord>> ListCategoriesAsync(CancellationToken ct);
    Task<string> CreateCategoryAsync(string name, string? ucsCatId, string? parentId, CancellationToken ct);
    Task RenameCategoryAsync(string categoryId, string newName, CancellationToken ct);
    Task DeleteCategoryAsync(string categoryId, CancellationToken ct);
    Task<IReadOnlyList<TagRecord>> ListTagsAsync(CancellationToken ct);
}
