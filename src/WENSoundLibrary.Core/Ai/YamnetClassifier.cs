namespace WENSoundLibrary.Core.Ai;

/// <summary>
/// 内置音频分类引擎：Google YAMNet（AudioSet 521 类，Apache 2.0）ONNX 版。
///
/// 从 V10 起推理链路统一在 <see cref="OnnxTagClassifier"/>，这里只负责绑定模型与默认路径；
/// 保留这个类是为了让既有调用方与测试不必改签名。
/// </summary>
public sealed class YamnetClassifier : OnnxTagClassifier
{
    public YamnetClassifier(string? modelPathOverride = null, string? labelPathOverride = null)
        : base(
            AiModelCatalog.ById(AiModelCatalog.YamnetId) ?? AiModelCatalog.Default,
            modelPathOverride,
            labelPathOverride)
    {
    }
}

/// <summary>
/// CED-mini（AudioSet 527 类，Apache 2.0，微软 CED 论文实现）。
/// 与 YAMNet 共用解码与映射，差别是输出单帧 527 类、单次最多吃 10 秒。
/// </summary>
public sealed class CedClassifier : OnnxTagClassifier
{
    public CedClassifier(string? modelPathOverride = null, string? labelPathOverride = null)
        : base(
            AiModelCatalog.ById(AiModelCatalog.CedMiniId) ?? AiModelCatalog.Default,
            modelPathOverride,
            labelPathOverride)
    {
    }
}

/// <summary>
/// 可运行时切换的分类器（V10）：包一层当前选中的模型，切换时整体换实现。
///
/// 为什么需要它：<c>AiOrganizeService</c> 在启动时装配，若直接持有某个模型实例，
/// 用户在设置里换模型就得重启软件。这里把"用哪个模型"变成可变状态，
/// 切换后下一次识别立即生效，已加载的模型实例保留复用。
/// </summary>
public sealed class SwitchableClassifier : IAudioClassifier
{
    private readonly object _gate = new();
    private readonly Dictionary<string, IAudioClassifier> _cache = new(StringComparer.OrdinalIgnoreCase);
    private IAudioClassifier _current;
    private AiModelInfo _currentInfo;

    public SwitchableClassifier(string? modelId = null)
    {
        _currentInfo = AiModelCatalog.Normalize(modelId);
        _current = GetOrCreate(_currentInfo);
    }

    /// <summary>当前模型。</summary>
    public AiModelInfo Current => _currentInfo;

    /// <summary>切换到指定模型（未知 id 回落到默认模型）。返回是否真的换了。</summary>
    public bool Select(string? modelId)
    {
        var info = AiModelCatalog.Normalize(modelId);
        lock (_gate)
        {
            if (string.Equals(info.Id, _currentInfo.Id, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            _currentInfo = info;
            _current = GetOrCreate(info);
            return true;
        }
    }

    public bool IsAvailable => _current.IsAvailable;

    public string? UnavailableReason => _current.UnavailableReason;

    public Task<IReadOnlyList<AiPrediction>> ClassifyAsync(string filePath, AiClassifyOptions options, CancellationToken ct)
        => _current.ClassifyAsync(filePath, options, ct);

    private IAudioClassifier GetOrCreate(AiModelInfo info)
    {
        lock (_gate)
        {
            if (!_cache.TryGetValue(info.Id, out var classifier))
            {
                classifier = OnnxTagClassifier.Create(info);
                _cache[info.Id] = classifier;
            }

            return classifier;
        }
    }
}
