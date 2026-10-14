using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Integration.Tests.Utilities;
using Xunit;

namespace WENSoundLibrary.Integration.Tests.Scan;

/// <summary>LibraryService 端到端测试（真实临时目录 + 真实 SQLite）。</summary>
[Trait("Data", "Synthetic")]
public sealed class LibraryServiceIntegrationTests
{
    [Fact]
    public async Task AddLibrary_ValidatesAndPersists()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);

        var result = await service.AddLibraryAsync(harness.LibraryRoot, "音效库A");

        Assert.True(result.IsSuccess, result.Error?.ToString());
        var library = result.Value!;
        Assert.Equal("音效库A", library.Name);
        Assert.Equal(harness.LibraryRoot, library.RootPath);
        Assert.False(library.IsRemoved);
        Assert.NotNull(library.VolumeId);
    }

    [Fact]
    public async Task AddLibrary_NullName_DefaultsToDirectoryName()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);

        var result = await service.AddLibraryAsync(harness.LibraryRoot, null);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal("library", result.Value!.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddLibrary_EmptyPath_Fails(string rootPath)
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);

        var result = await service.AddLibraryAsync(rootPath);

        Assert.True(result.IsFailure);
        Assert.Equal("LIBRARY_PATH_EMPTY", result.Error!.Code);
    }

    [Fact]
    public async Task AddLibrary_NonExistentDirectory_Fails()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);

        var result = await service.AddLibraryAsync(Path.Combine(harness.Root, "no-such-dir"));

        Assert.True(result.IsFailure);
        Assert.Equal("LIBRARY_PATH_NOT_FOUND", result.Error!.Code);
    }

    [Fact]
    public async Task AddLibrary_DuplicateRoot_Fails()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);
        _ = await service.AddLibraryAsync(harness.LibraryRoot);

        var again = await service.AddLibraryAsync(harness.LibraryRoot + Path.DirectorySeparatorChar);

        Assert.True(again.IsFailure);
        Assert.Equal("LIBRARY_DUPLICATE", again.Error!.Code);
    }

    [Fact]
    public async Task RemoveLibrary_SoftDeletesAndReAddRestoresSameRecord()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);
        var added = await service.AddLibraryAsync(harness.LibraryRoot);

        var removed = await service.RemoveLibraryAsync(added.Value!.Id);

        Assert.True(removed.IsSuccess, removed.Error?.ToString());
        Assert.Empty(await service.ListLibrariesAsync(CancellationToken.None)); // 列表不再出现

        // 重新添加同一根路径 → 恢复同一记录（重新连接语义）
        var restored = await service.AddLibraryAsync(harness.LibraryRoot);
        Assert.True(restored.IsSuccess, restored.Error?.ToString());
        Assert.Equal(added.Value!.Id, restored.Value!.Id);
        Assert.False(restored.Value!.IsRemoved);

        var repo = new LibraryRepository(db);
        var persisted = await repo.GetByIdAsync(added.Value!.Id, CancellationToken.None);
        Assert.False(persisted!.IsRemoved);
    }

    [Fact]
    public async Task RemoveLibrary_UnknownId_Fails()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);

        var result = await service.RemoveLibraryAsync("no-such-library");

        Assert.True(result.IsFailure);
        Assert.Equal("LIBRARY_NOT_FOUND", result.Error!.Code);
    }

    [Fact]
    public async Task GetVolumeStatus_OnlineLibrary_ReportsOnlineAndMissingCount()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db);
        var added = await service.AddLibraryAsync(harness.LibraryRoot);
        var scanner = new LibraryScanner(db);
        TestWavWriter.WriteSeries(harness.LibraryRoot, "f", 3, seconds: 0.05);
        _ = await scanner.ScanAsync(
            new ScanOptions(added.Value!.Id), new NoopProgress(), CancellationToken.None);
        File.Delete(Path.Combine(harness.LibraryRoot, "f0000.wav"));
        _ = await scanner.ScanAsync(
            new ScanOptions(added.Value!.Id), new NoopProgress(), CancellationToken.None);

        var status = await service.GetVolumeStatusAsync(added.Value!.Id);

        Assert.True(status.IsSuccess, status.Error?.ToString());
        Assert.True(status.Value!.VolumeOnline);
        Assert.Equal(1, status.Value!.MissingFiles);
    }

    [Fact]
    public async Task GetVolumeStatus_OfflineVolume_ReportsOffline()
    {
        using var harness = ScanTestHarness.Create();
        await using var db = await harness.OpenDatabaseAsync();
        var service = new LibraryService(db, root => false);
        var added = await service.AddLibraryAsync(harness.LibraryRoot);

        var status = await service.GetVolumeStatusAsync(added.Value!.Id);

        Assert.True(status.IsSuccess, status.Error?.ToString());
        Assert.False(status.Value!.VolumeOnline);
    }

    private sealed class NoopProgress : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value)
        {
        }
    }
}
