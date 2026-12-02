namespace WENSoundLibrary.Core.Ai;

using System.IO;
using System.Text.Json;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

/// <summary>
/// 通用 ONNX 音频打标器（V10）：吃 16kHz 单声道波形，吐 AudioSet 标签 + UCS 两级分类。
///
/// 两个内置模型（<see cref="AiModelCatalog"/>）的差别被收敛到三处配置：
/// 输入张量形状、单次最长时长、标签表格式；解码/重采样/聚合/映射共用同一套代码，
/// 避免"换模型就复制一遍推理链路"。
/// </summary>
public class OnnxTagClassifier : IAudioClassifier
{
    private const int TargetSampleRate = 16000;

    private readonly AiModelInfo _info;
    private readonly string? _modelPathOverride;
    private readonly string? _labelPathOverride;
    private readonly object _gate = new();
    private InferenceSession? _session;
    private string[]? _labels;
    private string? _inputName;
    private string? _unavailableReason;
    private bool _loaded;

    protected OnnxTagClassifier(AiModelInfo info, string? modelPathOverride = null, string? labelPathOverride = null)
    {
        _info = info ?? throw new ArgumentNullException(nameof(info));
        _modelPathOverride = modelPathOverride;
        _labelPathOverride = labelPathOverride;
    }

    /// <summary>当前使用的模型描述。</summary>
    public AiModelInfo Model => _info;

    public bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return _unavailableReason is null;
        }
    }

    public string? UnavailableReason
    {
        get
        {
            EnsureLoaded();
            return _unavailableReason;
        }
    }

    public static OnnxTagClassifier Create(AiModelInfo info) => new(info);

    public Task<IReadOnlyList<AiPrediction>> ClassifyAsync(string filePath, AiClassifyOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run(() =>
        {
            EnsureLoaded();
            if (_session is null || _labels is null || _inputName is null)
            {
                throw new InvalidOperationException($"AI 分类引擎不可用：{_unavailableReason ?? "未知原因"}");
            }

            ct.ThrowIfCancellationRequested();
            var waveform = LoadWaveform(filePath, _info.MaxSeconds, ct);
            var peakScores = RunInference(waveform);
            return SelectTop(peakScores, options);
        }, ct);
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        lock (_gate)
        {
            if (_loaded)
            {
                return;
            }

            var modelPath = _modelPathOverride ?? ResolveExisting(_info.ModelRelativePath);
            var labelPath = _labelPathOverride ?? ResolveExisting(_info.LabelsRelativePath);
            if (modelPath is null)
            {
                _unavailableReason = $"未找到模型文件 {Path.GetFileName(_info.ModelRelativePath)}（期望位于 {_info.ModelRelativePath}）";
                _loaded = true;
                return;
            }

            if (labelPath is null)
            {
                _unavailableReason = $"未找到标签表 {Path.GetFileName(_info.LabelsRelativePath)}（期望位于 {_info.LabelsRelativePath}）";
                _loaded = true;
                return;
            }

            try
            {
                _session = new InferenceSession(modelPath);
                var inputMeta = _session.InputMetadata.FirstOrDefault();
                _inputName = inputMeta.Key ?? throw new InvalidOperationException("模型没有输入节点");
                _labels = LoadLabels(labelPath, _info.ClassCount);
                _unavailableReason = null;
            }
            catch (Exception ex)
            {
                _session = null;
                _labels = null;
                _unavailableReason = $"初始化「{_info.Name}」推理引擎失败：{ex.Message}";
            }
            finally
            {
                _loaded = true;
            }
        }
    }

    private static string? ResolveExisting(string relative)
    {
        var candidate = Path.Combine(AppContext.BaseDirectory, relative);
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>标签表：.csv 走 YAMNet 的 index,mid,display_name；.json 走 CED 的字符串数组。</summary>
    internal static string[] LoadLabels(string path, int expectedCount)
    {
        var labels = Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)
            ? LoadJsonLabels(path)
            : LoadYamnetCsv(path);

        if (labels.Length == 0)
        {
            throw new InvalidOperationException($"标签表为空：{path}");
        }

        // 标签数与模型输出维度不一致时，说明模型/标签表配错了——早报错，别等推理时越界。
        if (expectedCount > 0 && labels.Length != expectedCount)
        {
            throw new InvalidOperationException(
                $"标签表有 {labels.Length} 个类别，与模型的 {expectedCount} 个输出不匹配：{path}");
        }

        return labels;
    }

    private static string[] LoadJsonLabels(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"标签表应为字符串数组：{path}");
        }

        return doc.RootElement.EnumerateArray()
            .Select(x => x.GetString() ?? string.Empty)
            .ToArray();
    }

    private static string[] LoadYamnetCsv(string csvPath)
    {
        var byIndex = new Dictionary<int, string>();
        foreach (var line in File.ReadAllLines(csvPath))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var first = line.IndexOf(',');
            if (first <= 0)
            {
                continue;
            }

            if (!int.TryParse(line[..first], out var index))
            {
                continue; // header
            }

            var second = line.IndexOf(',', first + 1);
            if (second < 0)
            {
                continue;
            }

            var name = line[(second + 1)..].Trim();
            if (name.StartsWith('"') && name.EndsWith('"') && name.Length >= 2)
            {
                name = name[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
            }

            byIndex[index] = name;
        }

        if (byIndex.Count == 0)
        {
            return [];
        }

        var count = byIndex.Keys.Max() + 1;
        var labels = new string[count];
        for (var i = 0; i < count; i++)
        {
            labels[i] = byIndex.TryGetValue(i, out var name) ? name : $"Class {i}";
        }

        return labels;
    }

    /// <summary>解码任意受支持格式 → 16kHz 单声道 float（最多 <paramref name="maxSeconds"/> 秒）。</summary>
    internal static float[] LoadWaveform(string filePath, double maxSeconds, CancellationToken ct)
    {
        using var reader = new AudioFileReader(filePath);
        var rate = reader.WaveFormat.SampleRate;
        var channels = reader.WaveFormat.Channels;
        var maxRaw = (long)(rate * Math.Max(1, maxSeconds)) * channels;

        var buffer = new float[65536];
        var raw = new List<float>((int)Math.Min(maxRaw, int.MaxValue / 2));
        while (raw.Count < maxRaw)
        {
            ct.ThrowIfCancellationRequested();
            var read = reader.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            var take = (int)Math.Min(read, maxRaw - raw.Count);
            raw.AddRange(buffer.AsSpan(0, take).ToArray());
        }

        // 下混为单声道（多声道取平均）。
        var monoLength = channels > 1 ? raw.Count / channels : raw.Count;
        var mono = new float[monoLength];
        for (var i = 0; i < monoLength; i++)
        {
            if (channels == 1)
            {
                mono[i] = raw[i];
                continue;
            }

            var sum = 0f;
            for (var c = 0; c < channels; c++)
            {
                sum += raw[(i * channels) + c];
            }

            mono[i] = sum / channels;
        }

        // 重采样到 16kHz。
        if (rate == TargetSampleRate)
        {
            return Clamp(mono);
        }

        var source = new FloatArraySampleProvider(mono, WaveFormat.CreateIeeeFloatWaveFormat(rate, 1));
        var resampler = new WdlResamplingSampleProvider(source, TargetSampleRate);
        // 注意：monoLength * 16000 在常见长度下会溢出 int（5 秒 44.1kHz 即 3.5e9），
        // 必须用 long 计算再夹到合法容量，否则 new List<float>(负数) 直接抛 ArgumentOutOfRangeException。
        var estimatedOutput = (long)monoLength * TargetSampleRate / Math.Max(1, rate);
        var output = new List<float>((int)Math.Min(estimatedOutput, int.MaxValue / 4) + 1024);
        var chunk = new float[TargetSampleRate];
        int got;
        while ((got = resampler.Read(chunk, 0, chunk.Length)) > 0)
        {
            output.AddRange(chunk.AsSpan(0, got).ToArray());
        }

        return Clamp(output.ToArray());
    }

    private static float[] Clamp(float[] waveform)
    {
        for (var i = 0; i < waveform.Length; i++)
        {
            waveform[i] = Math.Clamp(waveform[i], -1f, 1f);
        }

        return waveform;
    }

    private float[] RunInference(float[] waveform)
    {
        var session = _session!;
        var inputName = _inputName!;
        var labelCount = _labels!.Length;

        // 极短素材（几十毫秒的点击、翻页声）不足以铺满一个 STFT 窗，部分导出图会直接报维度错误。
        // 补零到 0.5 秒：对判断没有影响（补的是静音），但避免整批识别因为一条短素材失败。
        const int MinSamples = 8000;
        if (waveform.Length < MinSamples)
        {
            var padded = new float[MinSamples];
            Array.Copy(waveform, padded, waveform.Length);
            waveform = padded;
        }

        // CED 系列的导出图要求 [batch, N]，YAMNet 要一维 [N]。
        var input = _info.BatchedInput
            ? new DenseTensor<float>(waveform, [1, waveform.Length])
            : new DenseTensor<float>(waveform, [waveform.Length]);

        using var results = session.Run([NamedOnnxValue.CreateFromTensor(inputName, input)]);

        Tensor<float>? scores = null;
        foreach (var value in results)
        {
            if (value is DisposableNamedOnnxValue named && named.Value is Tensor<float> tensor)
            {
                scores = tensor;
                break;
            }
        }

        if (scores is null || scores.Dimensions.Length != 2 || scores.Dimensions[^1] < labelCount)
        {
            var dims = scores is null ? "null" : string.Join(",", scores.Dimensions.ToArray());
            throw new InvalidOperationException(
                $"「{_info.Name}」输出形状不符合预期（期望 [frames, {labelCount}]，实际 [{dims}]）");
        }

        var frames = scores.Dimensions[0];

        // 单帧输出（CED 已把时间维池化掉）直接用。
        if (frames <= 1)
        {
            var single = new float[labelCount];
            for (var c = 0; c < labelCount; c++)
            {
                single[c] = scores[0, c];
            }

            return single;
        }

        // 音效库关心的是“这段音频里出现了什么事件”，而不是“整段平均像什么”。
        // 用全帧均值时，敲门/水滴/玻璃碎这类瞬态音效只有一两帧有能量，
        // 会被大量静音帧稀释，结果被判成 Silence（实测 ESC-50 上近半数瞬态音效误判）。
        // 因此改为“每类取得分最高的前 K 帧求均值”（峰值保持 + 少量平滑，抗单帧噪声）。
        var keepFrames = Math.Clamp((int)Math.Ceiling(frames * 0.2), 1, 8);
        var peak = new float[labelCount];
        var column = new float[frames];
        for (var c = 0; c < labelCount; c++)
        {
            for (var f = 0; f < frames; f++)
            {
                column[f] = scores[f, c];
            }

            Array.Sort(column); // 升序
            var take = Math.Min(keepFrames, frames);
            var sum = 0f;
            for (var i = 0; i < take; i++)
            {
                sum += column[frames - 1 - i];
            }

            peak[c] = sum / take;
        }

        return peak;
    }

    private IReadOnlyList<AiPrediction> SelectTop(float[] peakScores, AiClassifyOptions options)
    {
        // Silence 不是“事件”，而是“这段里没有事件”。峰值聚合下它在静音帧恒为 1.0，
        // 参与排序会把敲门、玻璃碎这类瞬态音效永远压在后面。
        // 因此：先把它排除出候选，只有当没有任何事件类超过阈值时，才兜底返回 Silence。
        var indexed = new List<(int Index, float Score)>(peakScores.Length);
        var silenceIndex = -1;
        var silenceScore = 0f;
        for (var i = 0; i < peakScores.Length; i++)
        {
            if (string.Equals(_labels![i], "Silence", StringComparison.OrdinalIgnoreCase))
            {
                silenceIndex = i;
                silenceScore = peakScores[i];
                continue;
            }

            if (peakScores[i] >= options.MinScore)
            {
                indexed.Add((i, peakScores[i]));
            }
        }

        if (indexed.Count == 0 && silenceIndex >= 0)
        {
            indexed.Add((silenceIndex, silenceScore));
        }

        return indexed
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Index)
            .Take(Math.Max(1, options.MaxLabels))
            .Select(x =>
            {
                var label = _labels![x.Index];
                var (category, zh) = AudioSetUcsMapper.Map(label);
                // V5：在 V4 的内置分类之上再解析 UCS 官方两级分类（大类关键词 → 子类）。
                var soundClass = UcsResolver.Resolve(label, zh, category.CatId);
                return new AiPrediction(label, zh, soundClass.CatId, x.Score, soundClass);
            })
            .ToList();
    }

    private sealed class FloatArraySampleProvider(float[] data, WaveFormat format) : ISampleProvider
    {
        private int _position;

        public WaveFormat WaveFormat { get; } = format;

        public int Read(float[] buffer, int offset, int count)
        {
            var available = data.Length - _position;
            var toCopy = Math.Min(count, available);
            if (toCopy <= 0)
            {
                return 0;
            }

            Array.Copy(data, _position, buffer, offset, toCopy);
            _position += toCopy;
            return toCopy;
        }
    }
}
