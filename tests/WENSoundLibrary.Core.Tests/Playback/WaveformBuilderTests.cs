using WENSoundLibrary.Core.Playback;
using WENSoundLibrary.Core.Tests.Playback.Utilities;

namespace WENSoundLibrary.Core.Tests.Playback;

/// <summary>WaveformBuilder 测试：合成 16 位正弦 WAV（SYNTHETIC DATA）。</summary>
[Trait("Data", "Synthetic")]
public sealed class WaveformBuilderTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "wensl-waveform-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch { /* 临时目录清理失败不影响测试结论 */ }
    }

    [Fact]
    public async Task BuildAsync_With16BitSineWav_ReturnsExactWidthPeaksWithinUnitRange()
    {
        var path = SyntheticWavFile.Create(_dir, seconds: 0.5, channels: 2);
        var builder = new WaveformBuilder();
        const int width = 256;

        var data = await builder.BuildAsync(path, width, CancellationToken.None);

        Assert.Equal(width, data.Peaks.Count);
        Assert.Equal(path, data.Path);
        Assert.Equal(44100, data.SampleRate);
        ToleranceAssert.Close(TimeSpan.FromSeconds(0.5), data.Duration, 50);
        foreach (var peak in data.Peaks)
        {
            Assert.InRange(peak.Min, -1.0001f, 1.0001f);
            Assert.InRange(peak.Max, -1.0001f, 1.0001f);
            Assert.True(peak.Min <= peak.Max);
        }
        // 正弦波：全局 min≈-1、max≈+1
        var globalMin = data.Peaks.Min(p => p.Min);
        var globalMax = data.Peaks.Max(p => p.Max);
        Assert.InRange(globalMin, -1.0f, -0.9f);
        Assert.InRange(globalMax, 0.9f, 1.0f);
    }

    [Fact]
    public async Task BuildAsync_CalledTwiceWithSameKey_ReturnsCachedInstanceWithoutRereading()
    {
        var path = SyntheticWavFile.Create(_dir);
        var builder = new WaveformBuilder();

        var first = await builder.BuildAsync(path, 128, CancellationToken.None);
        // 改写文件内容后（构造同键）：命中缓存必须返回同一实例，不发磁盘 I/O
        var second = await builder.BuildAsync(path, 128, CancellationToken.None);

        Assert.Same(first, second);
        Assert.Equal(1, builder.CachedEntryCount);
    }

    [Fact]
    public async Task BuildAsync_WithDifferentWidth_ProducesSeparateCacheEntries()
    {
        var path = SyntheticWavFile.Create(_dir);
        var builder = new WaveformBuilder();

        await builder.BuildAsync(path, 64, CancellationToken.None);
        await builder.BuildAsync(path, 128, CancellationToken.None);

        Assert.Equal(2, builder.CachedEntryCount);
    }

    [Fact]
    public async Task BuildAsync_WithManyDistinctKeys_KeepsAtMostThirtyTwoEntries()
    {
        var path = SyntheticWavFile.Create(_dir);
        var builder = new WaveformBuilder();

        for (var width = 1; width <= 40; width++)
        {
            await builder.BuildAsync(path, width, CancellationToken.None);
        }

        Assert.Equal(32, builder.CachedEntryCount);
    }

    [Fact]
    public async Task BuildAsync_WithMissingFile_ThrowsExceptionContainingPath()
    {
        var builder = new WaveformBuilder();
        var missing = Path.Combine(_dir, "missing.wav");

        var ex = await Assert.ThrowsAsync<FileNotFoundException>(
            () => builder.BuildAsync(missing, 128, CancellationToken.None));
        Assert.Contains(missing, ex.Message);
    }

    [Fact]
    public async Task BuildAsync_WithUndecodableFile_ThrowsInvalidDataContainingPath()
    {
        var corrupt = SyntheticWavFile.CreateCorrupt(_dir);
        var builder = new WaveformBuilder();

        var ex = await Assert.ThrowsAsync<InvalidDataException>(
            () => builder.BuildAsync(corrupt, 128, CancellationToken.None));
        Assert.Contains(corrupt, ex.Message);
    }

    [Fact]
    public async Task BuildAsync_WithNonPositiveWidth_ThrowsArgumentOutOfRange()
    {
        var path = SyntheticWavFile.Create(_dir);
        var builder = new WaveformBuilder();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => builder.BuildAsync(path, 0, CancellationToken.None));
    }

    [Fact]
    public async Task BuildAsync_WithCanceledToken_ThrowsOperationCanceled()
    {
        var path = SyntheticWavFile.Create(_dir);
        var builder = new WaveformBuilder();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => builder.BuildAsync(path, 128, new CancellationToken(canceled: true)));
    }
}
