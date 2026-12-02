namespace WENSoundLibrary.Core.Ai;

/// <summary>
/// 内置音频分类模型描述（V10）。
///
/// 每个模型 = 一个 ONNX 文件 + 一份标签表。两者都直接吃 16kHz 单声道波形
/// （mel 前端已经烘焙进计算图），因此换模型不需要改解码链路。
/// 差别只在三处：输入张量形状（[N] 还是 [1,N]）、单次可喂的最长时长、标签表格式。
/// </summary>
/// <param name="Id">持久化标识（写进 app_settings，改名会让用户的选择失效）。</param>
/// <param name="Name">界面显示名。</param>
/// <param name="Summary">一句话说明：类别数 / 特点 / 适用场景。</param>
/// <param name="ModelRelativePath">相对应用根目录的 ONNX 路径。</param>
/// <param name="LabelsRelativePath">相对应用根目录的标签表路径（.csv 或 .json）。</param>
/// <param name="BatchedInput">true = 输入按 [1, N] 送（CED 系列）；false = [N]（YAMNet）。</param>
/// <param name="MaxSeconds">单次推理能吃的时长上限；超长文件只取开头这一段。</param>
/// <param name="ClassCount">标签数（用于设置页展示与自检）。</param>
/// <param name="Note">设置页里的补充说明（来源、速度、许可）。</param>
public sealed record AiModelInfo(
    string Id,
    string Name,
    string Summary,
    string ModelRelativePath,
    string LabelsRelativePath,
    bool BatchedInput,
    double MaxSeconds,
    int ClassCount,
    string Note);

/// <summary>
/// 可用的分类模型清单。
///
/// 为什么保留两个：YAMNet 是老牌轻量模型（521 类），速度快但 AudioSet mAP 只有 0.306；
/// CED-mini 是 2023 年的 AudioSet 强模型（527 类，mAP 0.454），同尺寸下判断明显更准，
/// 但对超过 10 秒的输入要截断。让用户按自己的库（短音效 vs 长环境声）和机器性能选。
/// </summary>
public static class AiModelCatalog
{
    public const string YamnetId = "yamnet";
    public const string CedMiniId = "ced-mini";

    /// <summary>默认模型：优先更准的那个。</summary>
    public const string DefaultId = CedMiniId;

    public static IReadOnlyList<AiModelInfo> All { get; } =
    [
        new AiModelInfo(
            CedMiniId,
            "CED-mini（推荐）",
            "AudioSet 527 类 · 判断更准 · 单次最多 10 秒",
            Path.Combine("Ai", "Models", "ced", "ced-mini.onnx"),
            Path.Combine("Ai", "Models", "ced", "labels.json"),
            BatchedInput: true,
            MaxSeconds: 10,
            ClassCount: 527,
            Note: "mAP 0.454（YAMNet 0.306）。短音效首选；超过 10 秒的素材只识别开头 10 秒。"),

        new AiModelInfo(
            YamnetId,
            "YAMNet（快 / 长素材）",
            "AudioSet 521 类 · 轻量稳定 · 可吃 120 秒",
            Path.Combine("Ai", "Models", "yamnet.onnx"),
            Path.Combine("Ai", "Models", "yamnet_class_map.csv"),
            BatchedInput: false,
            MaxSeconds: 120,
            ClassCount: 521,
            Note: "Google 老牌模型，速度略快；对超过 10 秒的环境声更友好，但类别判断偏粗。"),
    ];

    public static AiModelInfo Default =>
        ById(DefaultId) ?? All[0];

    /// <summary>按 id 取模型；大小写不敏感，未知 id 返回 null。</summary>
    public static AiModelInfo? ById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        foreach (var model in All)
        {
            if (string.Equals(model.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return model;
            }
        }

        return null;
    }

    /// <summary>把持久化的 id 收敛成合法值（空/未知 → 默认模型）。</summary>
    public static AiModelInfo Normalize(string? id) => ById(id) ?? Default;

    /// <summary>按 id 创建分类器；未知 id 回落到默认模型。</summary>
    public static IAudioClassifier Create(string? id) => OnnxTagClassifier.Create(Normalize(id));
}
