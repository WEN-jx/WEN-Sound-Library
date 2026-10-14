using System.Text.Json.Nodes;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Platform;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.App.ViewModels.Dialogs;

/// <summary>任务中心行 VM（中文状态 + 可重试标记）。</summary>
public sealed class TaskRow : ObservableObject
{
    public TaskRow(TaskProjection task)
    {
        Task = task;
    }

    public TaskProjection Task { get; }

    public string StatusText => TaskStatusMapper.Describe(Task.Status);
    public bool CanRetry => TaskStatusMapper.IsRecoverable(Task.Status) || Task.Status == TaskProjectionStatus.WaitingSubmit;
    public string Summary =>
        $"输入 {Task.InputCount} 项 · 成功 {Task.SuccessCount} · 失败 {Task.FailureCount} · 跳过 {Task.SkippedCount}" +
        (string.IsNullOrEmpty(Task.WaitingReason) ? string.Empty : $" · {Task.WaitingReason}");
}

/// <summary>
/// 任务中心对话框 VM：列出本地任务投影（中文状态）；新建整理任务需要平台连接（无连接明确提示）；
/// “重试”用于 Recoverable/待整理（经网关重新拉取平台状态并刷新本地投影）。
/// </summary>
public sealed class TaskCenterDialogViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly string _libraryId;
    private readonly IReadOnlyList<string> _fileIds;
    private string _message = string.Empty;

    public TaskCenterDialogViewModel(AppHost host, string libraryId, IReadOnlyList<string> fileIds)
    {
        _host = host;
        _libraryId = libraryId;
        _fileIds = fileIds;
        NewTaskCommand = new RelayCommand(NewTaskAsync);
        RetryCommand = new RelayCommand<TaskRow>(async row => await RetryAsync(row), () => true);
        RefreshCommand = new RelayCommand(RefreshAsync);
    }

    public ObservableCollectionX<TaskRow> Tasks { get; } = new();

    public bool HasSelection => _fileIds.Count > 0;

    public bool PlatformConnected => _host.Gateway.State == ConnectionStateEx.Connected;

    public string OfflineHint => PlatformConnected
        ? string.Empty
        : "Platform 未连接：无法新建整理任务（本地功能不受影响；待整理记录已保留，恢复连接后可重试）。";

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public RelayCommand NewTaskCommand { get; }
    public RelayCommand<TaskRow> RetryCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public event EventHandler? TasksChanged;

    public async Task RefreshAsync()
    {
        var tasks = await _host.PlatformRepo.ListUnfinishedTasksAsync(200, System.Threading.CancellationToken.None);
        Tasks.Clear();
        foreach (var task in tasks.OrderByDescending(t => t.UpdatedAtMs))
        {
            Tasks.Add(new TaskRow(task));
        }

        OnPropertyChanged(nameof(PlatformConnected));
        OnPropertyChanged(nameof(OfflineHint));
        NewTaskCommand.RaiseCanExecuteChanged();
        TasksChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task NewTaskAsync()
    {
        if (_fileIds.Count == 0)
        {
            Message = "未选择任何文件。";
            return;
        }

        if (!PlatformConnected)
        {
            // 原因必须可见，不静默（ARCHITECTURE §5.1）。
            Message = "Platform 未连接，无法提交整理任务：" +
                      "资产注册与任务提交需要平台在线。任务已记录为“待整理”，恢复连接后可在此重试。";
            OnPropertyChanged(nameof(OfflineHint));
            return;
        }

        var parameters = new JsonObject { ["scope"] = _libraryId, ["count"] = _fileIds.Count };
        var correlationId = Guid.NewGuid().ToString("N");
        var idempotencyKey = PlatformConstants.OrganizeIdempotencyPrefix + correlationId;
        var result = await _host.Organize.CreateOrganizeTaskAsync(
            _libraryId, _fileIds, parameters, correlationId, idempotencyKey);

        if (result.IsSuccess && result.Value is { } task)
        {
            Message = $"整理任务已提交（{task.Id}）。";
        }
        else
        {
            Message = $"[{result.Error?.Code}] {result.Error?.Message}";
        }

        await RefreshAsync();
    }

    private async Task RetryAsync(TaskRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (_host.Gateway.State != ConnectionStateEx.Connected)
        {
            Message = "Platform 未连接，无法重试。";
            return;
        }

        try
        {
            var record = await _host.Gateway.CallAsync(
                client => client.GetTaskAsync(row.Task.Id), CancellationToken.None);
            if (record is null)
            {
                Message = $"平台不存在任务 {row.Task.Id}（可能已被清理）。";
                return;
            }

            var mapped = TaskStatusMapper.Map(record.Status, record.Result);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var completedAt = record.CompletedAt is null
                ? (long?)null
                : new DateTimeOffset(record.CompletedAt.Value.UtcDateTime, TimeSpan.Zero).ToUnixTimeMilliseconds();
            await _host.PlatformRepo.UpdateTaskStatusAsync(row.Task.Id, mapped, now, completedAt);
            Message = $"任务 {row.Task.Id} 已刷新为「{TaskStatusMapper.Describe(mapped)}」。";
        }
        catch (PlatformOfflineException)
        {
            Message = "Platform 连接已断开，无法重试。";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "任务重试失败");
            Message = $"重试失败：{ex.Message}";
        }

        await RefreshAsync();
    }
}
