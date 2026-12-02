namespace WENSoundLibrary.Core.Ai;

using WENSoundLibrary.Core.Models;

/// <summary>单条 AI 识别预测。</summary>
/// <param name="LabelEn">AudioSet 英文标签（yamnet_class_map.display_name）。</param>
/// <param name="LabelZh">中文标签（内置映射；无映射时与英文相同）。</param>
/// <param name="UcsCatId">UCS CatID：优先官方表（如 <c>WATRFlow</c>），官方表不可用时回退内置分类代码（如 <c>WAT</c>）。</param>
/// <param name="Score">0..1 置信度（AudioSet 分数均值）。</param>
/// <param name="SoundClass">两级分类结论（一级声音家族 + 二级 UCS 大类/子类）；V4 老调用方可能为 null。</param>
public sealed record AiPrediction(
    string LabelEn,
    string LabelZh,
    string UcsCatId,
    float Score,
    AiSoundClass? SoundClass = null)
{
    /// <summary>一级分类（环境声/音效/人声/动物/音乐/机械与交通）。</summary>
    public string FamilyZh => SoundClass?.FamilyZh ?? "未识别";

    /// <summary>二级分类展示（如 <c>水 · 水流</c>）。</summary>
    public string PathLabel => SoundClass?.PathLabel ?? "—";
}

/// <summary>单个文件的 AI 识别结果。</summary>
public sealed record AiFileClassification(
    string AudioFileId,
    string Path,
    string FileName,
    string Extension,
    string? DisplayName,
    IReadOnlyList<AiPrediction> Predictions,
    string? Error = null)
{
    public bool HasError => !string.IsNullOrEmpty(Error);

    public AiPrediction? Top => Predictions.Count > 0 ? Predictions[0] : null;
}

/// <summary>识别进度（用于 UI 进度显示）。</summary>
public sealed record AiProgress(int Done, int Total, string CurrentName);

/// <summary>AI 识别选项。</summary>
/// <param name="MinScore">标签的最低置信度（0..1），低于该值丢弃。</param>
/// <param name="MaxLabels">每个文件保留的候选标签数。</param>
/// <param name="UseAiLabelAsDescription">true=新名描述取 AI 标签；false=沿用原文件名描述。</param>
/// <param name="CreatorId">UCS 四段式的 CreatorID（署名，默认 WEN）。</param>
/// <param name="PreserveNamedFiles">
/// true（默认）= 文件名已有明确语义时保留原名、不跑模型，只识别 `1234.wav` 这类通用名；
/// false = 全部重新识别（旧行为）。
/// </param>
public sealed record AiClassifyOptions(
    float MinScore = 0.25f,
    int MaxLabels = 3,
    /// <summary>UCS 新名的描述来源：true=AI 标签（统一命名格式）；false=沿用原文件名描述。</summary>
    bool UseAiLabelAsDescription = true,
    /// <summary>UCS 四段式的 CreatorID：录音师/声音设计师/厂牌缩写。</summary>
    string CreatorId = "WEN",
    /// <summary>已有明确名称的素材保留原名、不参与识别（V8 默认开启）。</summary>
    bool PreserveNamedFiles = true)
{
    public static AiClassifyOptions Default { get; } = new();
}

/// <summary>
/// 音频分类引擎（V4：YAMNet ONNX，AudioSet 521 类）。
/// 实现必须完全离线、纯 CPU 推理，不引入 Python。
/// </summary>
public interface IAudioClassifier
{
    /// <summary>模型与标签表是否就绪（未就绪时 UnavailableReason 说明原因）。</summary>
    bool IsAvailable { get; }

    string? UnavailableReason { get; }

    /// <summary>识别单个音频文件，按置信度降序返回 Top-K 预测（无命中返回空列表）。</summary>
    Task<IReadOnlyList<AiPrediction>> ClassifyAsync(string filePath, AiClassifyOptions options, CancellationToken ct);
}
