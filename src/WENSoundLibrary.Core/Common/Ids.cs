namespace WENSoundLibrary.Core.Common;

/// <summary>
/// ID 生成纪律（ARCHITECTURE §6）：本地记录 ID 一律 UUIDv7 文本（时间有序，利于索引局部性），
/// 与 Platform Asset ID、Content ID 严格区分，不得互相顶替。
/// </summary>
public static class Ids
{
    /// <summary>生成 UUIDv7 的标准连字符小写文本形式。</summary>
    public static string NewId() => Guid.CreateVersion7().ToString("D");
}
