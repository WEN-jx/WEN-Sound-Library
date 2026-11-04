using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Integration.Tests.Utilities;
using Xunit;

namespace WENSoundLibrary.Integration.Tests.Scan;

/// <summary>LibraryScanner 端到端测试：真实临时目录 + 合成 WAV + 真实 SQLite。</summary>
[Trait("Data", "Synthetic")]
public sealed class LibraryScannerIntegrationTests
{
    [Fact]
    public async Task FirstScan_IndexesAllFilesAcrossSubdirectories()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "root", 3, seconds: 0.05);
        TestWavWriter.WriteSeries(Path.Combine(harness.LibraryRoot, "sub"), "sub", 2, seconds: 0.05);

        var report = await ScanAsync(db, library.Id, computeHash: false);

        Assert.True(report.Completed);
        Assert.False(report.Cancelled);
        Assert.Equal(5, report.Added);
        Assert.Equal(5, report.FilesSeen);
        Assert.Equal(0, report.Errors);

        var repo = new AudioFileRepository(db);
        Assert.Equal(5, await repo.CountByLibraryAsync(library.Id, CancellationToken.None));
        var file = await repo.GetByPathAsync(
            Path.Combine(harness.LibraryRoot, "root0000.wav"), CancellationToken.None);
        Assert.NotNull(file);
        Assert.Equal(AudioFileState.Known, file!.State);
        Assert.Equal(ProbeStatus.Ok, file.ProbeStatus);
        Assert.Equal(44100, file.SampleRate);
        Assert.True(file.DurationMs > 0);

        // folders 投影：根 + sub 两个目录
        var folders = new FolderRepository(db);
        var rootLevel = await folders.GetChildrenAsync(library.Id, null, CancellationToken.None);
        Assert.Single(rootLevel);
        Assert.Equal(harness.LibraryRoot, rootLevel[0].Path);
        Assert.Equal(3, rootLevel[0].FileCount);
        var subs = await folders.GetChildrenAsync(library.Id, harness.LibraryRoot, CancellationToken.None);
        Assert.Single(subs);
        Assert.Equal(2, subs[0].FileCount);
        Assert.Equal("sub", subs[0].Name);
    }

    [Fact]
    public async Task OverlappingSubLibrary_IsRejectedOnAdd()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var parent = await AddLibraryAsync(db, harness.LibraryRoot);
        var sub = Path.Combine(harness.LibraryRoot, "sub");
        Directory.CreateDirectory(sub);

        var service = new LibraryService(db);
        var result = await service.AddLibraryAsync(sub, "子库", CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("LIBRARY_OVERLAP", result.Error?.Code);
        Assert.NotNull(parent);
    }

    [Fact]
    public async Task LegacyOverlappingLibrary_ScanCompletesWithoutDuplicateErrors()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var parent = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "root", 2, seconds: 0.05);
        var sub = Path.Combine(harness.LibraryRoot, "sub");
        TestWavWriter.WriteSeries(sub, "sub", 2, seconds: 0.05);

        var parentReport = await ScanAsync(db, parent.Id);
        Assert.Equal(4, parentReport.Added);

        // 模拟旧版本已写入的重叠库记录（新版本在添加时已拒绝这种目录）。
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var nested = new SoundLibrary(Ids.NewId(), "子库", sub, null, false, now, now, null);
        await new LibraryRepository(db).InsertAsync(nested, CancellationToken.None);

        var report = await ScanAsync(db, nested.Id);

        Assert.True(report.Completed);
        Assert.Equal(0, report.Added);
        Assert.Equal(0, report.Errors);

        var repo = new AudioFileRepository(db);
        Assert.Equal(4, await repo.CountByLibraryAsync(parent.Id, CancellationToken.None));
        Assert.Equal(0, await repo.CountByLibraryAsync(nested.Id, CancellationToken.None));
    }

    [Fact]
    public async Task SecondScan_NoChanges_ZeroWritesAndNoMissing()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 10, seconds: 0.05);

        var first = await ScanAsync(db, library.Id);
        Assert.Equal(10, first.Added);

        var second = await ScanAsync(db, library.Id);

        Assert.True(second.Completed);
        Assert.Equal(0, second.Added);
        Assert.Equal(0, second.Updated);
        Assert.Equal(0, second.Missing);
        Assert.Equal(0, second.Errors);

        var repo = new AudioFileRepository(db);
        Assert.Equal(10, await repo.CountByLibraryAsync(library.Id, CancellationToken.None));
        var file = await repo.GetByPathAsync(
            Path.Combine(harness.LibraryRoot, "f0000.wav"), CancellationToken.None);
        Assert.Equal(AudioFileState.Known, file!.State);
        Assert.NotNull(file.LastSeenScanId);
    }

    [Fact]
    public async Task ModifiedFile_ReProbesAndUpdates()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 3, seconds: 0.05);

        _ = await ScanAsync(db, library.Id);

        // 改写文件（换长度 → 签名必变）
        TestWavWriter.Write(Path.Combine(harness.LibraryRoot, "f0000.wav"), seconds: 0.2);
        var report = await ScanAsync(db, library.Id);

        Assert.Equal(1, report.Updated);
        Assert.Equal(0, report.Added);
        Assert.Equal(0, report.Missing);

        var repo = new AudioFileRepository(db);
        var file = await repo.GetByPathAsync(
            Path.Combine(harness.LibraryRoot, "f0000.wav"), CancellationToken.None);
        Assert.Equal(200d, file!.DurationMs!.Value, 1);
        Assert.Equal(AudioFileState.Known, file.State);
    }

    [Fact]
    public async Task DeletedFile_MarkedMissingButRecordRetained()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 4, seconds: 0.05);

        _ = await ScanAsync(db, library.Id);
        var deleted = Path.Combine(harness.LibraryRoot, "f0001.wav");
        File.Delete(deleted);

        var report = await ScanAsync(db, library.Id);

        Assert.Equal(1, report.Missing);
        Assert.Equal(0, report.Added);

        var repo = new AudioFileRepository(db);
        Assert.Equal(4, await repo.CountByLibraryAsync(library.Id, CancellationToken.None)); // 记录不被清理
        var file = await repo.GetByPathAsync(deleted, CancellationToken.None);
        Assert.NotNull(file);
        Assert.Equal(AudioFileState.Missing, file!.State);
        Assert.Equal(50d, file.DurationMs!.Value, 0); // 原探测数据保留
    }

    [Fact]
    public async Task ReappearedFile_RestoredToKnown()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 2, seconds: 0.05);
        _ = await ScanAsync(db, library.Id);

        var target = Path.Combine(harness.LibraryRoot, "f0000.wav");
        File.Delete(target);
        _ = await ScanAsync(db, library.Id);
        var repo = new AudioFileRepository(db);
        Assert.Equal(AudioFileState.Missing, (await repo.GetByPathAsync(target, CancellationToken.None))!.State);

        TestWavWriter.Write(target, seconds: 0.05);
        var report = await ScanAsync(db, library.Id);

        Assert.Equal(0, report.Missing);
        Assert.Equal(0, report.Added); // 同一路径记录复用，不是新行
        Assert.Equal(AudioFileState.Known, (await repo.GetByPathAsync(target, CancellationToken.None))!.State);
    }

    [Fact]
    public async Task OfflineVolume_MarksOfflineVolumeAndKeepsRecords()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 3, seconds: 0.05);
        _ = await ScanAsync(db, library.Id);

        // 卷探测委托返回 false → 卷离线
        var report = await ScanAsync(db, library.Id, volumeOnline: false);

        Assert.True(report.Completed);
        Assert.Equal(3, report.OfflineVolume);
        Assert.Equal(0, report.Missing);
        Assert.Equal("Offline", report.VolumeStateHint);

        var repo = new AudioFileRepository(db);
        Assert.Equal(3, await repo.CountByLibraryAsync(library.Id, CancellationToken.None)); // 绝不清数据
        var file = await repo.GetByPathAsync(
            Path.Combine(harness.LibraryRoot, "f0000.wav"), CancellationToken.None);
        Assert.Equal(AudioFileState.OfflineVolume, file!.State);
        Assert.Equal(50d, file.DurationMs!.Value, 0); // 技术信息原样保留
    }

    [Fact]
    public async Task ComputeHash_RecordsSha256()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        var path = Path.Combine(harness.LibraryRoot, "hashme.wav");
        TestWavWriter.Write(path, seconds: 0.05);

        var report = await ScanAsync(db, library.Id, computeHash: true);

        Assert.Equal(0, report.Errors);
        var repo = new AudioFileRepository(db);
        var file = await repo.GetByPathAsync(path, CancellationToken.None);
        Assert.NotNull(file!.ContentHash);
        Assert.Equal(HashStatus.Computed, file.HashStatus);
        var expected = Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal(expected, file.ContentHash);
    }

    [Fact]
    public async Task ScanErrors_ZeroByteAndNonAudio_ReportedAndScanSurvives()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "ok", 2, seconds: 0.05);
        File.WriteAllBytes(Path.Combine(harness.LibraryRoot, "zero.wav"), Array.Empty<byte>());
        File.WriteAllText(Path.Combine(harness.LibraryRoot, "note.txt"), "not audio");

        var report = await ScanAsync(db, library.Id);

        Assert.True(report.Completed);
        // 2 正常 + 1 探测失败（zero.wav）仍建立记录；note.txt 不是音频，扫描入口即挡掉。
        Assert.Equal(3, report.Added);
        Assert.Equal(1, report.Errors);
        Assert.Contains(report.FileErrors, e => e.Path.EndsWith("zero.wav"));
        Assert.DoesNotContain(report.FileErrors, e => e.Path.EndsWith("note.txt"));

        var repo = new AudioFileRepository(db);
        Assert.Null(await repo.GetByPathAsync(
            Path.Combine(harness.LibraryRoot, "note.txt"), CancellationToken.None));
        var zero = await repo.GetByPathAsync(
            Path.Combine(harness.LibraryRoot, "zero.wav"), CancellationToken.None);
        Assert.Equal(ProbeStatus.Failed, zero!.ProbeStatus);
        Assert.False(string.IsNullOrWhiteSpace(zero.ProbeError));
        var ok = await repo.GetByPathAsync(
            Path.Combine(harness.LibraryRoot, "ok0000.wav"), CancellationToken.None);
        Assert.Equal(ProbeStatus.Ok, ok!.ProbeStatus);
    }

    [Fact]
    public async Task CancelThenResume_CompletesRemainingFiles()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 600, seconds: 0.02);

        var scanner = new LibraryScanner(db);
        var progress = new CancelOnFirstReport();
        using var cts = new CancellationTokenSource();
        progress.CancelRequested += () => cts.Cancel();

        var first = await scanner.ScanAsync(
            new ScanOptions(library.Id), progress, cts.Token);

        Assert.True(first.Cancelled);
        Assert.False(first.Completed);
        Assert.True(first.Added > 0);

        // 取消后部分结果已落盘
        var repo = new AudioFileRepository(db);
        var partial = await repo.CountByLibraryAsync(library.Id, CancellationToken.None);
        Assert.True(partial > 0);
        Assert.True(partial < 600);

        var resumed = await scanner.ResumeAsync(first.SessionId, new NoopProgress(), CancellationToken.None);

        Assert.True(resumed.Completed);
        Assert.Equal(600 - first.Added, resumed.Added);
        Assert.Equal(600, await repo.CountByLibraryAsync(library.Id, CancellationToken.None));
    }

    [Fact]
    public async Task ResumeUnknownSession_Throws()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var scanner = new LibraryScanner(db);

        await Assert.ThrowsAsync<ArgumentException>(
            () => scanner.ResumeAsync("no-such-session", new NoopProgress(), CancellationToken.None));
    }

    [Fact]
    public async Task VerifyLibrary_ReportsOnlineAndMissingCount()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var library = await AddLibraryAsync(db, harness.LibraryRoot);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 3, seconds: 0.05);
        _ = await ScanAsync(db, library.Id);
        File.Delete(Path.Combine(harness.LibraryRoot, "f0002.wav"));
        _ = await ScanAsync(db, library.Id);

        var scanner = new LibraryScanner(db);
        var verify = await scanner.VerifyLibraryAsync(library.Id, CancellationToken.None);

        Assert.True(verify.VolumeOnline);
        Assert.Equal(1, verify.MissingFiles);
    }

    // ---------- 辅助 ----------

    private static async Task<SoundLibrary> AddLibraryAsync(SqliteDatabase db, string root, string name = "测试库")
    {
        var service = new LibraryService(db);
        var result = await service.AddLibraryAsync(root, name, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return result.Value!;
    }

    private static async Task<ScanReport> ScanAsync(
        SqliteDatabase db, string libraryId, bool computeHash = false, bool volumeOnline = true)
    {
        var scanner = new LibraryScanner(db, root => volumeOnline);
        return await scanner.ScanAsync(
            new ScanOptions(libraryId, ComputeHash: computeHash), new NoopProgress(), CancellationToken.None);
    }

    private sealed class NoopProgress : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value)
        {
        }
    }

    private sealed class CancelOnFirstReport : IProgress<ScanProgress>
    {
        public event Action? CancelRequested;

        public void Report(ScanProgress value)
        {
            if (value.FilesSeen > 0)
            {
                CancelRequested?.Invoke();
            }
        }
    }
}
