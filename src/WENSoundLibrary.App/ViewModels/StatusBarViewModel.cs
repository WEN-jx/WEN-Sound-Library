using System.Windows.Threading;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Import;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.App.ViewModels;

/// <summary>
/// 状态栏 VM：Platform 连接状态 + Notice 提示 + 扫描进度 + 任务/发件箱摘要计数。
/// </summary>
public sealed class StatusBarViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _refreshTimer;
    private string _notice = "就绪";
    private string _scanText = string.Empty;
    private double _scanFraction;
    private bool _scanning;
    private long _pendingOutbox;
    private string _taskSummary = "--";

    public StatusBarViewModel(AppHost host)
    {
        _host = host;
        AppReports.Bind(message => Show(message));

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _refreshTimer.Tick += async (_, _) => await RefreshCountsAsync();
        _refreshTimer.Start();
    }

    public string PlatformStateText { get; private set; } = DescribeState(ConnectionStateEx.Disconnected);

    public string Notice
    {
        get => _notice;
        private set => SetProperty(ref _notice, value);
    }

    public string ScanText
    {
        get => _scanText;
        private set => SetProperty(ref _scanText, value);
    }

    public double ScanFraction
    {
        get => _scanFraction;
        private set => SetProperty(ref _scanFraction, value);
    }

    public bool Scanning
    {
        get => _scanning;
        private set => SetProperty(ref _scanning, value);
    }

    public long PendingOutbox
    {
        get => _pendingOutbox;
        private set => SetProperty(ref _pendingOutbox, value);
    }

    public string TaskSummary
    {
        get => _taskSummary;
        private set => SetProperty(ref _taskSummary, value);
    }

    public void Show(string message)
    {
        Notice = $"{DateTime.Now:HH:mm:ss}  {message}";
    }

    public void UpdatePlatformState(ConnectionStateEx state)
    {
        PlatformStateText = DescribeState(state);
        OnPropertyChanged(nameof(PlatformStateText));
    }

    public void ShowPlatformNotice(string notice) => Show(notice);

    public void StartScan(string libraryName)
    {
        Scanning = true;
        ScanFraction = 0;
        ScanText = $"正在后台扫描「{libraryName}」（界面可继续操作）…";
    }

    public void UpdateScan(WENSoundLibrary.Core.Scan.ScanProgress progress)
    {
        ScanFraction = Math.Clamp(progress.Fraction, 0, 1);
        ScanText = $"扫描中：已见 {progress.FilesSeen}，新增 {progress.Added}，更新 {progress.Updated}，缺失 {progress.Missing}";
    }

    public void EndScan(WENSoundLibrary.Core.Scan.ScanReport report)
    {
        Scanning = false;
        ScanFraction = 1;
        var state = report.OfflineVolume > 0 ? "（卷离线）" : string.Empty;
        ScanText = $"扫描完成{state}：新增 {report.Added}，更新 {report.Updated}，缺失 {report.Missing}，错误 {report.Errors}";
    }

    public void CancelScan()
    {
        Scanning = false;
        ScanText = "扫描已取消";
    }

    // ---- 技术信息重算（V7：与扫描共用同一条进度展示，取消也复用 CancelScanCommand）----

    public void StartCompute(int total, string scopeLabel)
    {
        Scanning = true;
        ScanFraction = 0;
        ScanText = total > 0
            ? $"正在计算技术信息（{scopeLabel}，共 {total:N0} 个文件，界面可继续操作）…"
            : $"正在计算技术信息（{scopeLabel}）…";
    }

    public void UpdateCompute(WENSoundLibrary.Core.Audio.ProbeComputeProgress progress)
    {
        ScanFraction = progress.Total <= 0 ? 0 : Math.Clamp((double)progress.Done / progress.Total, 0, 1);
        ScanText = progress.Total <= 0
            ? $"计算中：{progress.Done:N0} 个文件"
            : $"计算中：{progress.Done:N0}/{progress.Total:N0}";
    }

    public void EndCompute(WENSoundLibrary.Core.Audio.ProbeComputeReport report)
    {
        Scanning = false;
        ScanFraction = 1;
        ScanText = report.Skipped > 0
            ? $"计算完成：成功 {report.Computed:N0}，失败 {report.Failed:N0}，跳过非音频 {report.Skipped:N0}"
            : $"计算完成：成功 {report.Computed:N0}，失败 {report.Failed:N0}";
    }

    public void CancelCompute()
    {
        Scanning = false;
        ScanText = "计算已取消";
    }

    public void StartImport(int libraryCount)
    {
        Scanning = true;
        ScanFraction = 0;
        ScanText = $"正在从 Sound Cleaner 导入（{libraryCount} 个库）…";
    }

    public void UpdateImport(SoundCleanerImportProgress progress)
    {
        ScanFraction = progress.FilesTotal <= 0
            ? 0
            : Math.Clamp((double)progress.FilesDone / progress.FilesTotal, 0d, 1d);
        ScanText =
            $"导入中：{progress.LibraryName} {progress.FilesDone:N0}/{progress.FilesTotal:N0}，" +
            $"新增 {progress.FilesImported:N0}，跳过 {progress.FilesSkipped:N0}，失败 {progress.FilesFailed:N0}";
    }

    public void EndImport(SoundCleanerImportReport report)
    {
        Scanning = false;
        ScanFraction = 1;
        ScanText =
            $"Sound Cleaner 导入完成：新增 {report.FilesImported:N0}，" +
            $"跳过 {report.FilesSkipped:N0}，失败 {report.FilesFailed:N0}";
    }

    public void CancelImport()
    {
        Scanning = false;
        ScanText = "Sound Cleaner 导入已取消";
    }

    public void FailImport(string message)
    {
        Scanning = false;
        ScanText = $"Sound Cleaner 导入失败：{message}";
    }

    private async Task RefreshCountsAsync()
    {
        try
        {
            // 状态栏每 4 秒刷新一次。数据库是全局单连接，后台扫描/导入可能在同一个连接上
            // 执行长事务；如果这里在 UI 线程直接查询，扫描收尾重建 folders 时会把界面挂住。
            // 因此查询放到线程池，UI 线程只接收结果并更新属性。
            var (pending, tasks, state) = await Task.Run(async () =>
            {
                var p = await _host.PlatformRepo.CountPendingAsync(System.Threading.CancellationToken.None);
                var t = await _host.PlatformRepo.ListUnfinishedTasksAsync(100, System.Threading.CancellationToken.None);
                return (p, t, _host.Gateway.State);
            });
            PendingOutbox = pending;
            var counts = new Dictionary<TaskProjectionStatus, int>();
            foreach (var task in tasks)
            {
                counts.TryGetValue(task.Status, out var n);
                counts[task.Status] = n + 1;
            }

            TaskSummary = tasks.Count == 0
                ? "无进行中任务"
                : string.Join("，", counts.Select(kv => $"{WENSoundLibrary.Core.Platform.TaskStatusMapper.Describe(kv.Key)} {kv.Value}"));
            PlatformStateText = DescribeState(state);
            OnPropertyChanged(nameof(PlatformStateText));
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "刷新任务计数失败");
        }
    }

    private static string DescribeState(ConnectionStateEx state) => state switch
    {
        ConnectionStateEx.Connected => "Platform：已连接",
        ConnectionStateEx.Connecting => "Platform：连接中…",
        ConnectionStateEx.Reconnecting => "Platform：重连中…",
        ConnectionStateEx.Unavailable => "Platform：不可用（本地功能不受影响）",
        _ => "Platform：未连接",
    };
}
