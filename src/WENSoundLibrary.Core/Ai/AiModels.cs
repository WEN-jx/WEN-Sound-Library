namespace WENSoundLibrary.Core.Ai;

using WENSoundLibrary.Core.Models;

/// <summary>单条 AI 识别预测。</summary>
/// <param name="LabelEn">AudioSet 英文标签（yamnet_class_map.display_name）。</param>
/// <param name="LabelZh">中文标签（内置映射；无映射时与英文相同）。</param>
/// <param name="UcsCatId">映射到的内置 UCS 风格分类 ID（见 UcsCatalog）。</param>
/// <param name="Score">0..1 置信度（AudioSet 分数均值）。</param>
public sealed record AiPrediction(
    string LabelEn,
    string LabelZh,
    string UcsCatId,
    float Score);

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
public sealed record AiClassifyOptions(
    float MinScore = 0.25f,
    int MaxLabels = 3,
    /// <summary>UCS 新名的描述来源：true=AI 标签（统一命名格式）；false=沿用原文件名描述。</summary>
    bool UseAiLabelAsDescription = true)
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
