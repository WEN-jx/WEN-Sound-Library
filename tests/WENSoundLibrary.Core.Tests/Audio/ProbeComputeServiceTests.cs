using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Tests.Audio;

/// <summary>
/// ProbeComputeService（V7「计算信息」）：按 id 重算 / 按库补探。
/// 全部使用合成 WAV 落真实临时文件，验证六项元数据一次采全并写回、
/// 缺失文件跳过不写库、onlyMissing 只补缺口行、预取消不写任何数据。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class ProbeComputeServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "wensl-probe-compute-" + Guid.CreateVersion7().ToString("N"));

    private readonly TestDatabase _db;

    public ProbeComputeServiceTests()
    {
        Directory.CreateDirectory(_root);
        _db = TestDatabase.Create();
    }

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private async Task<(AudioFileRepository Repo, ProbeComputeService Service)> OpenAsync()
    {
        var database = await _db.OpenAsync();
        var libraries = new LibraryRepository(database);
        await libraries.InsertAsync(TestData.NewLibrary("lib-1", _root), CancellationToken.None);
        var repo = new AudioFileRepository(database);
        return (repo, new ProbeComputeService(repo, Clock.System));
    }

    /// <summary>写一个合成 WAV 并返回其磁盘信息。</summary>
    private (string Path, long Size) WriteWav(string name, int sampleRate = 44100, int channels = 2, int bits = 16, int frames = 44100)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, SyntheticWav.Build(sampleRate: sampleRate, channels: channels, bits: bits, frames: frames));
        return (path, new FileInfo(path).Length);
    }

    [Fact]
    public async Task ComputeByIdsAsync_ReprobesAndWritesSixFields()
    {
        var (repo, service) = await OpenAsync();
        var (path, size) = WriteWav("tone.wav");

        // 入库时刻意留空：模拟“扫到了但没探出技术信息”的存量行。
        var file = TestData.NewAudioFile("lib-1", "tone.wav") with
        {
            Path = path,
            FileSize = size,
            DurationMs = null,
            SampleRate = null,
            Channels = null,
            BitDepth = null,
            Bitrate = null,
            Codec = null,
            ProbeStatus = ProbeStatus.Failed,
            ProbeError = "上次探测失败",
        };
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var report = await service.ComputeByIdsAsync([file.Id], null, CancellationToken.None);

        Assert.Equal(1, report.Total);
        Assert.Equal(1, report.Computed);
        Assert.Equal(0, report.Failed);
        Assert.Empty(report.Errors);

        var loaded = await repo.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(ProbeStatus.Ok, loaded!.ProbeStatus);
        Assert.Null(loaded.ProbeError);
        Assert.InRange(loaded.DurationMs!.Value, 990, 1010); // 44100 帧 @44.1k ≈ 1s
        Assert.Equal(44100, loaded.SampleRate);
        Assert.Equal(2, loaded.Channels);
        Assert.Equal(16, loaded.BitDepth);
        Assert.Equal(1411200, loaded.Bitrate); // 44100 × 2 × 16（bit/s）
        Assert.Equal("pcm", loaded.Codec); // 存储为小写，UI 展示时大写

        // 每文件结果随报告返回，供 UI 就地刷新列表行。
        var row = Assert.Single(report.Results);
        Assert.True(row.Success);
        Assert.Equal(44100, row.SampleRate);
    }

    [Fact]
    public async Task ComputeByIdsAsync_UnsupportedFormat_WritesFailedWithReason()
    {
        var (repo, service) = await OpenAsync();
        var path = Path.Combine(_root, "broken.wav");
        File.WriteAllBytes(path, "RIFFxxxxWAVE"u8.ToArray());

        var file = TestData.NewAudioFile("lib-1", "broken.wav") with { Path = path, FileSize = 12 };
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var report = await service.ComputeByIdsAsync([file.Id], null, CancellationToken.None);

        Assert.Equal(0, report.Computed);
        Assert.Equal(1, report.Failed);
        var error = Assert.Single(report.Errors);
        Assert.Contains(path, error.Path);

        var loaded = await repo.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(ProbeStatus.Failed, loaded!.ProbeStatus);
        Assert.False(string.IsNullOrWhiteSpace(loaded.ProbeError));
    }

    [Fact]
    public async Task ComputeByIdsAsync_MissingFileOnDisk_SkippedWithoutWrite()
    {
        var (repo, service) = await OpenAsync();

        // 记录在库、磁盘上已不存在：必须跳过（不写库），旧值原样保留。
        var file = TestData.NewAudioFile("lib-1", "gone.wav") with
        {
            Path = Path.Combine(_root, "gone.wav"),
            DurationMs = 5000,
            ProbeStatus = ProbeStatus.Ok,
        };
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var report = await service.ComputeByIdsAsync([file.Id], null, CancellationToken.None);

        Assert.Equal(0, report.Computed);
        Assert.Equal(0, report.Failed);
        Assert.Equal(1, report.Skipped);
        Assert.Contains("不存在", report.Errors[0].Error);

        var loaded = await repo.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(5000, loaded!.DurationMs); // 旧值未被清掉
        Assert.Equal(ProbeStatus.Ok, loaded.ProbeStatus);
    }

    [Fact]
    public async Task ComputeByLibraryAsync_OnlyMissing_ReprobesGapRowsOnly()
    {
        var (repo, service) = await OpenAsync();
        var (gapA, sizeA) = WriteWav("gap-a.wav");
        var (gapB, sizeB) = WriteWav("gap-b.wav", sampleRate: 48000, channels: 1, bits: 24, frames: 48000);

        var complete = TestData.NewAudioFile("lib-1", "complete.wav") with
        {
            Path = Path.Combine(_root, "complete.wav"), // 磁盘不存在，但不应被补探
            DurationMs = 777,
            ProbeStatus = ProbeStatus.Ok,
        };
        var gapRowA = TestData.NewAudioFile("lib-1", "gap-a.wav") with
        {
            Path = gapA, FileSize = sizeA, DurationMs = null, ProbeStatus = ProbeStatus.Failed, ProbeError = "旧版不支持",
        };
        var gapRowB = TestData.NewAudioFile("lib-1", "gap-b.wav") with
        {
            Path = gapB, FileSize = sizeB, DurationMs = null, SampleRate = null, ProbeStatus = ProbeStatus.Ok,
        };
        await repo.InsertBatchAsync([complete, gapRowA, gapRowB], CancellationToken.None);

        var report = await service.ComputeByLibraryAsync("lib-1", onlyMissing: true, null, CancellationToken.None);

        Assert.Equal(2, report.Total);
        Assert.Equal(2, report.Computed);

        // 完整行未被触碰（时长标记值原样保留）。
        var loadedComplete = await repo.GetByIdAsync(complete.Id, CancellationToken.None);
        Assert.Equal(777, loadedComplete!.DurationMs);

        // 缺口行补探成功，各自拿到真实参数。
        var loadedA = await repo.GetByIdAsync(gapRowA.Id, CancellationToken.None);
        Assert.Equal(44100, loadedA!.SampleRate);
        Assert.Equal(16, loadedA.BitDepth);
        Assert.Equal(ProbeStatus.Ok, loadedA.ProbeStatus);

        var loadedB = await repo.GetByIdAsync(gapRowB.Id, CancellationToken.None);
        Assert.Equal(48000, loadedB!.SampleRate);
        Assert.Equal(1, loadedB.Channels);
        Assert.Equal(24, loadedB.BitDepth);
    }

    [Fact]
    public async Task ComputeByLibraryAsync_All_ReprobesEveryRow()
    {
        var (repo, service) = await OpenAsync();
        var (pathA, sizeA) = WriteWav("a.wav");
        var (pathB, sizeB) = WriteWav("b.wav", sampleRate: 48000, channels: 2, bits: 24, frames: 48000);

        var rowA = TestData.NewAudioFile("lib-1", "a.wav") with { Path = pathA, FileSize = sizeA };
        var rowB = TestData.NewAudioFile("lib-1", "b.wav") with { Path = pathB, FileSize = sizeB };
        await repo.InsertBatchAsync([rowA, rowB], CancellationToken.None);

        var report = await service.ComputeByLibraryAsync("lib-1", onlyMissing: false, null, CancellationToken.None);

        Assert.Equal(2, report.Total);
        Assert.Equal(2, report.Computed);
        Assert.Equal(0, report.Failed);

        var loadedB = await repo.GetByIdAsync(rowB.Id, CancellationToken.None);
        Assert.Equal(48000, loadedB!.SampleRate);
        Assert.Equal(24, loadedB.BitDepth);
        Assert.InRange(loadedB.DurationMs!.Value, 990, 1010);
    }

    [Fact]
    public async Task ComputeByIdsAsync_ProgressReportsDoneAndTotal()
    {
        var (repo, service) = await OpenAsync();
        var (pathA, sizeA) = WriteWav("p1.wav");
        var (pathB, sizeB) = WriteWav("p2.wav");

        var rowA = TestData.NewAudioFile("lib-1", "p1.wav") with { Path = pathA, FileSize = sizeA };
        var rowB = TestData.NewAudioFile("lib-1", "p2.wav") with { Path = pathB, FileSize = sizeB };
        await repo.InsertBatchAsync([rowA, rowB], CancellationToken.None);

        var seen = new List<ProbeComputeProgress>();
        var progress = new Progress<ProbeComputeProgress>(seen.Add);

        await service.ComputeByIdsAsync([rowA.Id, rowB.Id], progress, CancellationToken.None);

        Assert.Contains(seen, p => p.Done == 2 && p.Total == 2); // 最后一条必须报到 100%
    }

    [Fact]
    public async Task ComputeByIdsAsync_PreCancelled_WritesNothing()
    {
        var (repo, service) = await OpenAsync();
        var (path, size) = WriteWav("cancel.wav");
        var file = TestData.NewAudioFile("lib-1", "cancel.wav") with
        {
            Path = path, FileSize = size, DurationMs = null, ProbeStatus = ProbeStatus.Failed,
        };
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var report = await service.ComputeByIdsAsync([file.Id], null, new CancellationToken(canceled: true));

        Assert.Equal(0, report.Computed);
        var loaded = await repo.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Null(loaded!.DurationMs); // 一个字段都没写
        Assert.Equal(ProbeStatus.Failed, loaded.ProbeStatus);
    }

    [Fact]
    public async Task ComputeByIdsAsync_EmptyIds_ReturnsEmptyReport()
    {
        var (_, service) = await OpenAsync();

        var report = await service.ComputeByIdsAsync([], null, CancellationToken.None);

        Assert.Equal(0, report.Total);
        Assert.Equal(0, report.Computed);
        Assert.Empty(report.Results);
        Assert.Empty(report.Errors);
    }

    [Fact]
    public async Task ComputeByIdsAsync_NonAudioIndex_SkippedNotFailed()
    {
        var (repo, service) = await OpenAsync();

        // 旧版扫描误入库的 .sfk（Sound Forge 波形缓存）：真实存在、但不是音频容器。
        var sfkPath = Path.Combine(_root, "hit.sfk");
        File.WriteAllBytes(sfkPath, [0x00, 0x01, 0x02, 0x03]);
        var file = TestData.NewAudioFile("lib-1", "hit.sfk") with
        {
            Path = sfkPath,
            FileSize = 4,
            ProbeStatus = ProbeStatus.Failed,
            ProbeError = "旧版遗留",
        };
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var report = await service.ComputeByIdsAsync([file.Id], null, CancellationToken.None);

        Assert.Equal(0, report.Computed);
        Assert.Equal(0, report.Failed);   // 关键的“不再误报失败”
        Assert.Equal(1, report.Skipped);
        Assert.Empty(report.Errors);
        Assert.True(report.Results[0].Skipped);

        // 跳过不写库：原记录原样保留。
        var loaded = await repo.GetByIdAsync(file.Id, CancellationToken.None);
        Assert.Equal(ProbeStatus.Failed, loaded!.ProbeStatus);
        Assert.Equal("旧版遗留", loaded.ProbeError);
    }

    [Fact]
    public async Task ComputeByIdsAsync_MacResourceFork_SkippedNotFailed()
    {
        var (repo, service) = await OpenAsync();

        // macOS AppleDouble：._xxx.wav 与音频同扩展名，内容却是元数据。
        var path = Path.Combine(_root, "._door.wav");
        File.WriteAllBytes(path, [0x00, 0x05, 0x16, 0x07]);
        var file = TestData.NewAudioFile("lib-1", "._door.wav") with
        {
            Path = path, FileSize = 4, ProbeStatus = ProbeStatus.Failed,
        };
        await repo.InsertBatchAsync([file], CancellationToken.None);

        var report = await service.ComputeByIdsAsync([file.Id], null, CancellationToken.None);

        Assert.Equal(1, report.Skipped);
        Assert.Equal(0, report.Failed);
        Assert.Contains("资源文件", report.Results[0].Error);
    }

    [Fact]
    public async Task ComputeByIdsAsync_MixedBatch_SeparatesSuccessFailureSkip()
    {
        var (repo, service) = await OpenAsync();
        var (goodPath, goodSize) = WriteWav("good.wav");
        var badPath = Path.Combine(_root, "bad.wav");
        File.WriteAllBytes(badPath, [0x49, 0x44, 0x33, 0x03]); // ID3 头，不是 RIFF
        var txtPath = Path.Combine(_root, "readme.txt");
        File.WriteAllText(txtPath, "not audio");

        var good = TestData.NewAudioFile("lib-1", "good.wav") with { Path = goodPath, FileSize = goodSize, DurationMs = null, ProbeStatus = ProbeStatus.Failed };
        var bad = TestData.NewAudioFile("lib-1", "bad.wav") with { Path = badPath, FileSize = 4, DurationMs = null, ProbeStatus = ProbeStatus.Failed };
        var txt = TestData.NewAudioFile("lib-1", "readme.txt") with { Path = txtPath, FileSize = 11, ProbeStatus = ProbeStatus.Failed };
        await repo.InsertBatchAsync([good, bad, txt], CancellationToken.None);

        var report = await service.ComputeByIdsAsync([good.Id, bad.Id, txt.Id], null, CancellationToken.None);

        Assert.Equal(3, report.Total);
        Assert.Equal(1, report.Computed);
        Assert.Equal(1, report.Failed);
        Assert.Equal(1, report.Skipped);
    }
}
