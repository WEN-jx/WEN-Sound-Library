namespace WENSoundLibrary.Core.Ai;

using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

/// <summary>
/// V4 内置音频分类引擎：Google YAMNet（AudioSet 521 类，Apache 2.0）ONNX 版。
///
/// - 模型：<c>Ai/Models/yamnet.onnx</c>（mel 前端已烘焙进图内，直接吃 16kHz 单声道波形）；
/// - 标签表：<c>Ai/Models/yamnet_class_map.csv</c>（index, mid, display_name）；
/// - 解码/重采样：NAudio（任意 Core 支持的格式 → 16kHz 单声道 float）；
/// - 推理：Microsoft.ML.OnnxRuntime，纯 CPU，完全离线。
/// </summary>
public sealed class YamnetClassifier : IAudioClassifier
{
    private const int TargetSampleRate = 16000;
    private const double MaxDurationSeconds = 120;

    public static string[] ModelRelativePaths { get; } =
    [
        Path.Combine("Ai", "Models", "yamnet.onnx"),
        Path.Combine("models", "yamnet.onnx"),
    ];

    private static string[] LabelRelativePaths { get; } =
    [
        Path.Combine("Ai", "Models", "yamnet_class_map.csv"),
        Path.Combine("models", "yamnet_class_map.csv"),
    ];

    private readonly object _gate = new();
    private readonly string? _modelPathOverride;
    private readonly string? _labelPathOverride;
    private InferenceSession? _session;
    private string[]? _labels;
    private string? _inputName;
    private string? _unavailableReason;
    private bool _loaded;

    public YamnetClassifier(string? modelPathOverride = null, string? labelPathOverride = null)
    {
        _modelPathOverride = modelPathOverride;
        _labelPathOverride = labelPathOverride;
    }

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
            var waveform = LoadWaveform16kMono(filePath, ct);
            var meanScores = RunInference(waveform);
            return SelectTop(meanScores, options);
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

            var modelPath = _modelPathOverride ?? ResolveExisting(ModelRelativePaths);
            var labelPath = _labelPathOverride ?? ResolveExisting(LabelRelativePaths);
            if (modelPath is null)
            {
                _unavailableReason = $"未找到模型文件 yamnet.onnx（期望位于 {ModelRelativePaths[0]}）";
                _loaded = true;
                return;
            }

            if (labelPath is null)
            {
                _unavailableReason = $"未找到标签表 yamnet_class_map.csv（期望位于 {LabelRelativePaths[0]}）";
                _loaded = true;
                return;
            }

            try
            {
                _session = new InferenceSession(modelPath);
                var inputMeta = _session.InputMetadata.FirstOrDefault();
                _inputName = inputMeta.Key ?? throw new InvalidOperationException("模型没有输入节点");
                _labels = LoadLabels(labelPath);
                _unavailableReason = null;
            }
            catch (Exception ex)
            {
                _session = null;
                _labels = null;
                _unavailableReason = $"初始化 YAMNet 推理引擎失败：{ex.Message}";
            }
            finally
            {
                _loaded = true;
            }
        }
    }

    private static string? ResolveExisting(IReadOnlyList<string> relativeCandidates)
    {
        foreach (var relative in relativeCandidates)
        {
            var candidate = Path.Combine(AppContext.BaseDirectory, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string[] LoadLabels(string csvPath)
    {
        var lines = File.ReadAllLines(csvPath);
        var byIndex = new Dictionary<int, string>();
        foreach (var line in lines)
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
            throw new InvalidOperationException($"标签表为空：{csvPath}");
        }

        var count = byIndex.Keys.Max() + 1;
        var labels = new string[count];
        for (var i = 0; i < count; i++)
        {
            labels[i] = byIndex.TryGetValue(i, out var name) ? name : $"Class {i}";
        }

        return labels;
    }

    private static float[] LoadWaveform16kMono(string filePath, CancellationToken ct)
    {
        using var reader = new AudioFileReader(filePath);
        var rate = reader.WaveFormat.SampleRate;
        var channels = reader.WaveFormat.Channels;
        var maxRaw = (long)(rate * MaxDurationSeconds) * channels;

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
        var output = new List<float>(monoLength * TargetSampleRate / Math.Max(1, rate) + 1024);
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
        var input = new DenseTensor<float>(waveform, [waveform.Length]);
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

        if (scores is null || scores.Dimensions.Length != 2 || scores.Dimensions[1] < labelCount)
        {
            throw new InvalidOperationException("YAMNet 输出形状不符合预期（期望 [frames, 521]）");
        }

        var frames = scores.Dimensions[0];
        var mean = new float[labelCount];
        for (var f = 0; f < frames; f++)
        {
            for (var c = 0; c < labelCount; c++)
            {
                mean[c] += scores[f, c];
            }
        }

        if (frames > 0)
        {
            for (var c = 0; c < labelCount; c++)
            {
                mean[c] /= frames;
            }
        }

        return mean;
    }

    private IReadOnlyList<AiPrediction> SelectTop(float[] meanScores, AiClassifyOptions options)
    {
        var indexed = new List<(int Index, float Score)>(meanScores.Length);
        for (var i = 0; i < meanScores.Length; i++)
        {
            if (meanScores[i] >= options.MinScore)
            {
                indexed.Add((i, meanScores[i]));
            }
        }

        return indexed
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Index)
            .Take(Math.Max(1, options.MaxLabels))
            .Select(x =>
            {
                var label = _labels![x.Index];
                var (category, zh) = AudioSetUcsMapper.Map(label);
                return new AiPrediction(label, zh, category.CatId, x.Score);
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
