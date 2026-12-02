using System.IO;
using System.Windows;
using System.Windows.Threading;
using WENSoundLibrary.Core;
using WENSoundLibrary.Core.Ai;
using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Backup;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Import;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Organize;
using WENSoundLibrary.Core.Platform;
using WENSoundLibrary.Core.Playback;
using WENSoundLibrary.Core.Rename;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Core.Search;
using WENSoundLibrary.Core.Tags;
using WENSoundLibrary.App.Infrastructure;

namespace WENSoundLibrary.App;

/// <summary>
/// 服务装配（Infrastructure/AppHost.cs）：
/// DB 路径（默认 %LOCALAPPDATA%\WEN Sound Library\data\library.db，目录自动建；
/// 构造函数可选 dataRootOverride：命令行测试部署或用户在设置里改过的位置，
/// 由 <see cref="DataRootLocator"/> 解析后传入，不传时与默认行为一致）、
/// 打开+迁移、全部服务实例、启动 OutboxWorker/Platform（尽力而为，失败不阻止启动）。
/// </summary>
public sealed class AppHost : IDisposable
{
    public const string RootFolderName = "WEN Sound Library";

    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly FileLog _log;

    public AppHost(string? dataRootOverride = null)
    {
        // 数据根目录：默认 %LOCALAPPDATA%\WEN Sound Library（正式路径）；
        // dataRootOverride 仅用于独立测试部署（如桌面测试版经 --data-root= 传入），
        // 不传时行为与历史版本完全一致。
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var root = string.IsNullOrWhiteSpace(dataRootOverride)
            ? Path.Combine(localAppData, RootFolderName)
            : Path.GetFullPath(dataRootOverride);
        RootDirectory = root;
        DataDirectory = Path.Combine(RootDirectory, "data");
        LogsDirectory = Path.Combine(RootDirectory, "logs");
        DatabasePath = Path.Combine(DataDirectory, "library.db");
        _log = new FileLog(LogsDirectory);
    }

    // ---- 路径 ----
    public string RootDirectory { get; }
    public string DataDirectory { get; }
    public string LogsDirectory { get; }
    public string DatabasePath { get; }

    // ---- 基础设施 ----
    public IAppLog Log => _log;
    public Clock Clock { get; } = Clock.System;
    public ServiceProvider Services { get; } = new();

    // ---- 数据库 ----
    public IDatabase Database { get; private set; } = null!;
    public SqliteDatabase Sqlite { get; private set; } = null!;

    // ---- 仓储 ----
    public SettingsRepository SettingsRepo { get; private set; } = null!;
    public LibraryRepository LibraryRepo { get; private set; } = null!;
    public AudioFileRepository AudioFileRepo { get; private set; } = null!;
    public FolderRepository FolderRepo { get; private set; } = null!;
    public HistoryRepository HistoryRepo { get; private set; } = null!;
    public PlatformRepository PlatformRepo { get; private set; } = null!;
    public PlatformLocalStore LocalStore { get; private set; } = null!;
    public MetadataRepository MetadataRepo { get; private set; } = null!;

    // ---- 服务 ----
    public LibraryService LibraryService { get; private set; } = null!;
    public ILibraryScanner Scanner { get; private set; } = null!;
    public SoundCleanerImporter CleanerImporter { get; private set; } = null!;
    public IAudioSearchService Search { get; private set; } = null!;
    public IMetadataService Metadata { get; private set; } = null!;
    public IRenameEngine Rename { get; private set; } = null!;
    public LibraryOrganizer Organizer { get; private set; } = null!;

    /// <summary>AI 识别 + 一键 UCS 分类/重命名（V4；模型缺失时自动降级为文件名推断）。</summary>
    public AiOrganizeService AiOrganizer { get; private set; } = null!;

    /// <summary>AI 模型选择器（V10）：设置里换模型后立即生效，不用重启。</summary>
    public SwitchableClassifier AiClassifier { get; private set; } = null!;

    /// <summary>技术信息重算（V7：按勾选/按库补探，只读文件头写回六项元数据）。</summary>
    public ProbeComputeService ProbeCompute { get; private set; } = null!;
    public IBackupService Backup { get; private set; } = null!;
    public IPlaybackEngine Player { get; private set; } = null!;
    public IWaveformBuilder Waveforms { get; } = new WaveformBuilder();
    public PlatformGateway Gateway { get; private set; } = null!;
    public PlatformSyncService Sync { get; private set; } = null!;
    public OutboxWorker OutboxWorker { get; private set; } = null!;
    public OrganizeTaskClient Organize { get; private set; } = null!;
    public EventProcessor Events { get; private set; } = null!;

    public event EventHandler<ConnectionStateEx>? PlatformStateChanged;
    public event EventHandler<string>? PlatformNotice;

    /// <summary>InitializeAsync 是否已成功完成（退出流程据此决定是否走关闭钩子）。</summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// 初始化：建目录 → 打开 DB → 迁移 → 装配服务 → 启动 Platform/OutboxWorker（尽力而为）。
    /// 启动即迁移；Platform 不可用只置状态，绝不阻止启动。
    /// </summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);

        Sqlite = await SqliteDatabase.OpenAsync(DatabasePath, ResolveMigrationsDirectory(), ct);
        Database = Sqlite;

        SettingsRepo = new SettingsRepository(Database);
        LibraryRepo = new LibraryRepository(Database);
        AudioFileRepo = new AudioFileRepository(Database);
        FolderRepo = new FolderRepository(Database);
        HistoryRepo = new HistoryRepository(Database);
        PlatformRepo = new PlatformRepository(Database);
        LocalStore = new PlatformLocalStore(Database);
        MetadataRepo = new MetadataRepository(Database);

        LibraryService = new LibraryService(Database);
        Scanner = new LibraryScanner(Database);
        CleanerImporter = new SoundCleanerImporter(Database, Clock);
        Search = new AudioSearchService(Database, _log);
        Metadata = new MetadataService(Database, Clock, _log);
        Rename = new RenameEngine(Database, Clock, _log);
        Organizer = new LibraryOrganizer(Database, Metadata, LibraryService, Rename);
        // V10：按用户上次选择的模型装配（默认 CED-mini；设置里可切回 YAMNet 或以后的模型）。
        var savedModelId = await SettingsRepo.GetAsync(AiSettingKeys.Model, ct);
        AiClassifier = new SwitchableClassifier(savedModelId);
        AiOrganizer = new AiOrganizeService(Database, AiClassifier, Organizer);
        ProbeCompute = new ProbeComputeService(AudioFileRepo, Clock);
        Backup = new BackupService(Database, Clock);
        Player = new NAudioPlaybackEngine();

        Gateway = new PlatformGateway(SettingsRepo, Clock, _log);
        Organize = new OrganizeTaskClient(Gateway, PlatformRepo, LocalStore, AudioFileRepo, Database, Clock);
        Events = new EventProcessor(PlatformRepo, LocalStore, SettingsRepo, Organize, AudioFileRepo, Gateway, Clock, _log);
        var outboxProcessor = new PlatformOutboxProcessor(AudioFileRepo, _log);
        OutboxWorker = new OutboxWorker(Gateway, PlatformRepo, outboxProcessor, Clock, _log);
        Sync = new PlatformSyncService(PlatformRepo, LocalStore, SettingsRepo, MetadataRepo, LibraryRepo, AudioFileRepo, Clock);

        Gateway.StateChanged += (_, state) => Dispatch(() => PlatformStateChanged?.Invoke(this, state));
        Gateway.Notice += (_, notice) => Dispatch(() => PlatformNotice?.Invoke(this, notice));
        Organize.Notice += (_, notice) => Dispatch(() => PlatformNotice?.Invoke(this, notice));
        Events.Notice += (_, notice) => Dispatch(() => PlatformNotice?.Invoke(this, notice));

        Services.RegisterInstance<IDatabase>(Database);
        Services.RegisterInstance(SettingsRepo);
        Services.RegisterInstance(LibraryRepo);
        Services.RegisterInstance(AudioFileRepo);
        Services.RegisterInstance(FolderRepo);
        Services.RegisterInstance(HistoryRepo);
        Services.RegisterInstance(PlatformRepo);
        Services.RegisterInstance(LocalStore);
        Services.RegisterInstance(MetadataRepo);
        Services.RegisterInstance(LibraryService);
        Services.RegisterInstance(Scanner);
        Services.RegisterInstance(CleanerImporter);
        Services.RegisterInstance(Search);
        Services.RegisterInstance(Metadata);
        Services.RegisterInstance(Rename);
        Services.RegisterInstance(Organizer);
        Services.RegisterInstance(AiOrganizer);
        Services.RegisterInstance(ProbeCompute);
        Services.RegisterInstance(Backup);
        Services.RegisterInstance(Player);
        Services.RegisterInstance(Waveforms);
        Services.RegisterInstance(Gateway);
        Services.RegisterInstance(Sync);
        Services.RegisterInstance(OutboxWorker);
        Services.RegisterInstance(Organize);
        Services.RegisterInstance(Events);

        await StartPlatformBestEffortAsync(ct);
    }

    /// <summary>
    /// 切换 AI 模型并持久化（V10）。切换后下一次识别即用新模型，无需重启。
    /// </summary>
    /// <returns>true = 确实换成了另一个模型。</returns>
    public async Task<bool> SelectAiModelAsync(string modelId, CancellationToken ct = default)
    {
        var changed = AiClassifier.Select(modelId);
        await SettingsRepo.SetAsync(AiSettingKeys.Model, AiClassifier.Current.Id, ct);
        return changed;
    }

    private async Task StartPlatformBestEffortAsync(CancellationToken ct)
    {        try
        {
            // StartAsync 铁律：失败不抛，只置 Unavailable。但 SDK 直连可能长时间无响应：
            // App 侧再加一道 10s 兜底超时，绝不阻塞启动（本地功能不受影响）。
            await Gateway.StartAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), ct);

            try { await Events.LoadStateAsync(ct); } catch (Exception ex) { _log.Warn("EventProcessor.LoadStateAsync 失败（忽略）。", ex); }
            try { await Events.SubscribeAsync(ct); } catch (Exception ex) { _log.Warn("事件流订阅失败（忽略，断线由 SDK 补投）。", ex); }
        }
        catch (Exception ex)
        {
            _log.Warn("Platform 启动失败（本地功能不受影响）。", ex);
        }

        _ = Task.Run(() => OutboxWorker.RunAsync(_lifetimeCts.Token), _lifetimeCts.Token);

        try
        {
            var enqueued = await Sync.EnqueueRegistrationsAsync(ct: ct);
            if (enqueued > 0)
            {
                _log.Info($"已入队平台注册消息 {enqueued} 条。");
            }
        }
        catch (Exception ex)
        {
            _log.Warn("平台注册入队失败（队列保持本地待发）。", ex);
        }

        Initialized = true;
    }

    /// <summary>从 App 输出目录向上定位 Core 迁移目录（开发/发布两态兼容）。</summary>
    private static string ResolveMigrationsDirectory()
    {
        var candidates = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        foreach (var start in candidates)
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                var nested = Path.Combine(dir.FullName, "src", "WENSoundLibrary.Core", "Data", "Migrations");
                if (Directory.Exists(nested))
                {
                    return nested;
                }

                var flat = Path.Combine(dir.FullName, "Data", "Migrations");
                if (Directory.Exists(flat))
                {
                    return flat;
                }

                dir = dir.Parent;
            }
        }

        throw new AppError("MIGRATION_DIR_MISSING", "未能定位迁移目录（Data/Migrations）。", AppContext.BaseDirectory);
    }

    private void Dispatch(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try { dispatcher.Invoke(action); }
        catch (TaskCanceledException) { /* 关闭中 */ }
    }

    public async Task ShutdownAsync()
    {
        try { _lifetimeCts.Cancel(); } catch { }
        try { await Gateway.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        try { Player.Dispose(); } catch { }
        Services.Dispose();
        try { await Sqlite.DisposeAsync(); } catch { }
        _log.Dispose();
    }

    public void Dispose()
    {
        _lifetimeCts.Dispose();
    }
}
