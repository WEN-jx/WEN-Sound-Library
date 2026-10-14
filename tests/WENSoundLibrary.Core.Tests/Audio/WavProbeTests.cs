using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Tests.Audio;

/// <summary>WAV 探测器单元测试（合成数据）。</summary>
[Trait("Data", "Synthetic")]
public sealed class WavProbeTests : IDisposable
{
    private readonly string _root = SyntheticWav.TempPath("wav");

    public WavProbeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private string Write(byte[] bytes, string name = "a.wav")
    {
        var path = Path.Combine(_root, name);
        SyntheticWav.Write(path, bytes);
        return path;
    }

    [Fact]
    public void Probe_Cbr16Stereo_ReturnsFormatAndDerivedFields()
    {
        var path = Write(SyntheticWav.Build(sampleRate: 44100, channels: 2, bits: 16, frames: 44100));

        var result = new WavProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal(AudioFormat.Wav, result.Format);
        Assert.Equal(44100, result.SampleRate);
        Assert.Equal(2, result.Channels);
        Assert.Equal(16, result.BitDepth);
        Assert.Equal(1411200, result.Bitrate); // 44100*2*2*8
        Assert.Equal("pcm", result.Codec);
        Assert.Equal(1000d, result.DurationMs!.Value, 3);
    }

    [Fact]
    public void Probe_24BitMono_ReportsBitDepth24AndHalfBitrate()
    {
        var path = Write(SyntheticWav.Build(sampleRate: 48000, channels: 1, bits: 24, frames: 48000));

        var result = new WavProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal(24, result.BitDepth);
        Assert.Equal(1, result.Channels);
        Assert.Equal(1152000, result.Bitrate); // 48000*1*3*8
        Assert.Equal(1000d, result.DurationMs!.Value, 3);
    }

    [Fact]
    public void Probe_32BitFloat_ReportsBitDepth32()
    {
        var path = Write(SyntheticWav.Build(sampleRate: 44100, channels: 2, bits: 32, frames: 22050));

        var result = new WavProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal(32, result.BitDepth);
        Assert.Equal(500d, result.DurationMs!.Value, 3);
    }

    [Fact]
    public void Probe_ListInfo_ParsesEmbeddedMetadataJson()
    {
        var path = Write(SyntheticWav.Build(listInfo: true, infoTitle: "SYNTHETIC TITLE"));

        var result = new WavProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.EmbeddedMetaJson);
        Assert.Contains("SYNTHETIC TITLE", result.EmbeddedMetaJson);
    }

    [Fact]
    public void Probe_Bext_ParsesDescription()
    {
        var path = Write(SyntheticWav.Build(bext: true));

        var result = new WavProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Contains("SYNTHETIC-DESC", result.EmbeddedMetaJson);
    }

    [Fact]
    public void Probe_MissingDataChunk_EstimatesDurationByByteRate()
    {
        // fmt 之后附加 5000 字节（非 data 块）→ 无 data 块时必须按 byteRate 给出正估算。
        var bytes = SyntheticWav.Build(frames: 100, includeData: false)
            .Concat(new byte[5000]).ToArray();
        var path = Write(bytes);

        var result = new WavProbe().Probe(path, bytes.Length);

        Assert.True(result.Success, result.Error);
        Assert.True(result.DurationMs > 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(43)]
    public void Probe_TruncatedFile_FailsWithReason(int keepBytes)
    {
        var bytes = SyntheticWav.Build(frames: 1000);
        var path = Write(bytes.AsSpan(0, keepBytes).ToArray());

        var result = new WavProbe().Probe(path, keepBytes);

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Equal(AudioFormat.Wav, result.Format);
    }

    [Fact]
    public void Probe_BadMagic_FailsWithReason()
    {
        var bytes = SyntheticWav.Build();
        bytes[0] = (byte)'X';
        bytes[1] = (byte)'Y';
        var path = Write(bytes);

        var result = new WavProbe().Probe(path, bytes.Length);

        Assert.False(result.Success);
        Assert.Contains("RIFF", result.Error);
    }

    [Fact]
    public void Probe_MissingFmtChunk_FailsWithReason()
    {
        var path = Write(SyntheticWav.Build(includeFmt: false));

        var result = new WavProbe().Probe(path, new FileInfo(path).Length);

        Assert.False(result.Success);
        Assert.Contains("fmt", result.Error);
    }

    [Fact]
    public void Dispatcher_UnknownExtension_FailsAsOtherFormat()
    {
        var path = Write(SyntheticWav.Build(), "note.txt");

        var result = ProbeDispatcher.ProbeFile(path, new FileInfo(path).Length);

        Assert.False(result.Success);
        Assert.Equal(AudioFormat.Other, result.Format);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Dispatcher_UppercaseWavExtension_DispatchesCaseInsensitive()
    {
        var path = Write(SyntheticWav.Build(), "SHOUT.WAV");

        var result = ProbeDispatcher.ProbeFile(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal(AudioFormat.Wav, result.Format);
    }
}
