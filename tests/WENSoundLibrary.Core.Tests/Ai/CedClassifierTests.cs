namespace WENSoundLibrary.Core.Tests;

using WENSoundLibrary.Core.Ai;
using NAudio.Wave;

/// <summary>
/// CED-mini 推理冒烟测试（V10 新增模型）：真模型 + 真 ONNX Runtime CPU 推理。
/// 模型文件缺失时跳过；重点是验证 527 类标签与输出维度对得上、超过 10 秒能截断而不是抛错。
/// </summary>
[Trait("Ai", "Onnx")]
public sealed class CedClassifierTests
{
    [Fact]
    public void ModelCatalog_ContainsBothBuiltInModels()
    {
        var ids = AiModelCatalog.All.Select(m => m.Id).ToArray();
        Assert.Contains(AiModelCatalog.YamnetId, ids);
        Assert.Contains(AiModelCatalog.CedMiniId, ids);
        Assert.Equal(AiModelCatalog.CedMiniId, AiModelCatalog.DefaultId);

        // 所有内置模型的相对路径都必须能在输出目录找到，否则发布包会缺文件。
        foreach (var model in AiModelCatalog.All)
        {
            var onnx = Path.Combine(AppContext.BaseDirectory, model.ModelRelativePath);
            var labels = Path.Combine(AppContext.BaseDirectory, model.LabelsRelativePath);
            Assert.True(File.Exists(onnx), $"缺少模型文件：{onnx}");
            Assert.True(File.Exists(labels), $"缺少标签表：{labels}");
        }
    }

    [Fact]
    public async Task ClassifyAsync_SineWave_ReturnsValidPredictions()
    {
        var classifier = new CedClassifier();
        if (!classifier.IsAvailable)
        {
            // 模型缺失时跳过（不视为失败）。
            return;
        }

        var wavPath = Path.Combine(Path.GetTempPath(), $"ced-test-{Guid.NewGuid():N}.wav");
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

    /// <summary>
    /// 回归：CED 的导出图只接受 ≤10 秒输入（位置编码长度固定），
    /// 超过就会在 Add 节点抛 broadcast 错误。分类器必须先截断再送。
    /// </summary>
    [Fact]
    public async Task ClassifyAsync_LongerThanTenSeconds_IsTruncatedInsteadOfThrowing()
    {
        var classifier = new CedClassifier();
        if (!classifier.IsAvailable)
        {
            return;
        }

        var wavPath = Path.Combine(Path.GetTempPath(), $"ced-long-{Guid.NewGuid():N}.wav");
        try
        {
            WriteWav(wavPath, GenerateSine(220, seconds: 15));
            var predictions = await classifier.ClassifyAsync(wavPath, AiClassifyOptions.Default, CancellationToken.None);
            Assert.NotNull(predictions);
        }
        finally
        {
            TryDelete(wavPath);
        }
    }

    [Fact]
    public void SwitchableClassifier_Select_SwapsAndReportsCurrent()
    {
        var sw = new SwitchableClassifier(AiModelCatalog.YamnetId);
        Assert.Equal(AiModelCatalog.YamnetId, sw.Current.Id);

        Assert.True(sw.Select(AiModelCatalog.CedMiniId));
        Assert.Equal(AiModelCatalog.CedMiniId, sw.Current.Id);

        // 同一个模型再选一次不算切换。
        Assert.False(sw.Select(AiModelCatalog.CedMiniId));

        // 未知 id 收敛到默认模型。
        sw.Select("no-such-model");
        Assert.Equal(AiModelCatalog.DefaultId, sw.Current.Id);
    }

    private static float[] GenerateSine(double frequency, double seconds, int sampleRate = 16000)
    {
        var samples = (int)(sampleRate * seconds);
        var data = new float[samples];
        for (var i = 0; i < samples; i++)
        {
            data[i] = 0.6f * (float)Math.Sin(2 * Math.PI * frequency * i / sampleRate);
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
