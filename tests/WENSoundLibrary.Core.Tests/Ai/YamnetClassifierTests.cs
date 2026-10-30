namespace WENSoundLibrary.Core.Tests;

using WENSoundLibrary.Core.Ai;
using NAudio.Wave;

/// <summary>
/// YAMNet ONNX 推理冒烟测试（真模型 + 真 ONNX Runtime CPU 推理）：
/// 模型文件缺失时跳过；正弦波/白噪声必须产出合法预测（标签 + 0..1 置信度 + UCS 分类）。
/// </summary>
[Trait("Ai", "Onnx")]
public sealed class YamnetClassifierTests
{
    private static YamnetClassifier CreateClassifier()
    {
        // 测试输出目录应包含 Ai/Models（由 Core 的 Content 拷贝传递）。
        return new YamnetClassifier();
    }

    [Fact]
    public async Task ClassifyAsync_SineWave_ReturnsValidPredictions()
    {
        var classifier = CreateClassifier();
        if (!classifier.IsAvailable)
        {
            // 模型文件缺失时跳过（不视为失败）。
            return;
        }
        Assert.Null(classifier.UnavailableReason);

        var wavPath = Path.Combine(Path.GetTempPath(), $"yamnet-test-{Guid.NewGuid():N}.wav");
        try
        {
            WriteWav(wavPath, GenerateSine(440, seconds: 3));
            var predictions = await classifier.ClassifyAsync(wavPath, AiClassifyOptions.Default, CancellationToken.None);

            Assert.NotEmpty(predictions);
            Assert.All(predictions, p =>
            {
                Assert.False(string.IsNullOrWhiteSpace(p.LabelEn));
                Assert.False(string.IsNullOrWhiteSpace(p.UcsCatId));
                Assert.InRange(p.Score, 0f, 1f);
            });
            // 置信度降序。
            for (var i = 1; i < predictions.Count; i++)
            {
                Assert.True(predictions[i - 1].Score >= predictions[i].Score);
            }
        }
        finally
        {
            TryDelete(wavPath);
        }
    }

    [Fact]
    public async Task ClassifyAsync_WhiteNoise_ReturnsPredictionsWithinThreshold()
    {
        var classifier = CreateClassifier();
        if (!classifier.IsAvailable)
        {
            // 模型文件缺失时跳过（不视为失败）。
            return;
        }

        var wavPath = Path.Combine(Path.GetTempPath(), $"yamnet-noise-{Guid.NewGuid():N}.wav");
        try
        {
            WriteWav(wavPath, GenerateWhiteNoise(seconds: 2));
            var predictions = await classifier.ClassifyAsync(
                wavPath, new AiClassifyOptions(MinScore: 0.05f, MaxLabels: 3, UseAiLabelAsDescription: true),
                CancellationToken.None);

            Assert.NotEmpty(predictions);
            Assert.All(predictions, p => Assert.InRange(p.Score, 0.05f, 1f));
        }
        finally
        {
            TryDelete(wavPath);
        }
    }

    private static float[] GenerateSine(double frequency, double seconds)
    {
        var samples = (int)(16000 * seconds);
        var data = new float[samples];
        for (var i = 0; i < samples; i++)
        {
            data[i] = 0.6f * (float)Math.Sin(2 * Math.PI * frequency * i / 16000.0);
        }

        return data;
    }

    private static float[] GenerateWhiteNoise(double seconds)
    {
        var samples = (int)(16000 * seconds);
        var data = new float[samples];
        var random = new Random(20261030);
        for (var i = 0; i < samples; i++)
        {
            data[i] = (float)((random.NextDouble() * 2) - 1) * 0.5f;
        }

        return data;
    }

    private static void WriteWav(string path, float[] samples)
    {
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(16000, 1));
        writer.WriteSamples(samples, 0, samples.Length);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 临时文件清理失败不影响测试结果。
        }
    }
}
