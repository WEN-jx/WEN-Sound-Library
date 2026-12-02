using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using WENSoundLibrary.Core.Audio;

namespace WENSoundLibrary.App.Views.Dialogs;

/// <summary>报告行（失败 / 跳过）。</summary>
public sealed class ProbeReportRow
{
    public required string Kind { get; init; }
    public required string FileName { get; init; }
    public required string Reason { get; init; }
    public required string Path { get; init; }
    public required bool IsSkipped { get; init; }
}

/// <summary>
/// 计算信息报告（V8.1）：把「失败」与「跳过」单独列出来，不打断计算流程。
/// 计算完成时若有未成功项自动弹出（不抢焦点），也可事后从菜单打开。
/// 失败 = 文件存在但容器损坏；跳过 = 非音频 / 资源分叉 / 文件不存在。
/// </summary>
public sealed partial class ProbeReportWindow : Window, INotifyPropertyChanged
{
    private readonly IReadOnlyList<ProbeReportRow> _all;
    private bool _showFailedOnly;
    private bool _showSkippedOnly;
    private bool _suppress;

    public ProbeReportWindow(ProbeComputeReport report, System.Windows.Input.ICommand? cleanUnsupportedCommand = null)
    {
        InitializeComponent();
        CleanUnsupportedCommand = cleanUnsupportedCommand;

        _all = report.Results
            .Where(r => !r.Success)
            .Select(r => new ProbeReportRow
            {
                Kind = r.Skipped ? "跳过" : "失败",
                FileName = System.IO.Path.GetFileName(r.Path ?? string.Empty) is { Length: > 0 } name ? name : r.Id,
                Reason = r.Error ?? "未知原因",
                Path = r.Path ?? string.Empty,
                IsSkipped = r.Skipped,
            })
            .OrderBy(r => r.IsSkipped)
            .ThenBy(r => r.FileName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        // 先把所有绑定源属性算好，再挂 DataContext——否则绑定会在属性还是默认值时就求值，
        // 而这些属性没有变更通知（一次性只读），界面会一直显示空标题 / 隐藏按钮。
        CleanableSkippedCount = _all.Count(r => r.IsSkipped && IsCleanableReason(r.Reason));
        HasCleanableSkipped = CleanableSkippedCount > 0;
        Headline = report.Failed == 0 && report.Skipped == 0
            ? $"计算完成：{report.Computed:N0} 个全部成功。"
            : $"计算完成：成功 {report.Computed:N0} 个，失败 {report.Failed:N0} 个，跳过 {report.Skipped:N0} 个。";
        Legend = "失败 = 文件存在但音频容器损坏 / 截断（如只下载了一半的 WAV）；" +
                 "跳过 = 不是音频（.sfk/.txt/.url 等）、macOS 资源文件（._ 前缀）或磁盘上已不存在。" +
                 (HasCleanableSkipped
                     ? "标为「跳过」的非音频 / 资源分叉记录会一直卡在库里，可点下方「清理垃圾索引…」从索引中移除。"
                     : "跳过项不会改动数据库记录。");
        _footerText = report.Results.Count == 0
            ? "没有需要处理的文件。"
            : "清单可复制或导出 CSV，便于逐个排查。";

        DataContext = this;
        ApplyFilter();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>清理入口（由主窗口注入；为空时不显示按钮，只保留说明文字）。</summary>
    public System.Windows.Input.ICommand? CleanUnsupportedCommand { get; }

    /// <summary>本报告里有多少条跳过项属于「可从索引清理的垃圾记录」（非音频 / 资源分叉）。</summary>
    public int CleanableSkippedCount { get; }

    public bool HasCleanableSkipped { get; }

    public string CleanButtonText => "清理垃圾索引…";

    /// <summary>按钮悬停说明：讲清范围（整个音效库）与本报告的关系。</summary>
    public string CleanButtonTip => CleanableSkippedCount > 0
        ? $"本报告命中 {CleanableSkippedCount:N0} 条非音频 / 资源分叉记录；" +
          "确认框会按当前音效库统计同类记录总数后一并从索引移除（不删除磁盘文件）"
        : "把非音频 / 资源分叉记录从数据库索引中移除；不删除磁盘文件";

    /// <summary>
    /// 只有「非音频扩展名」与「._ 资源分叉」会被清理谓词覆盖；
    /// 「文件不存在」属于磁盘变动，不能当垃圾索引删掉（否则用户重新挂载磁盘就丢了索引）。
    /// </summary>
    private static bool IsCleanableReason(string? reason)
        => reason is not null
           && (reason.Contains("非音频文件", StringComparison.Ordinal)
               || reason.Contains("系统资源文件", StringComparison.Ordinal));

    public string Headline { get; }

    public string Legend { get; }

    private string _footerText = string.Empty;

    public string FooterText
    {
        get => _footerText;
        private set
        {
            _footerText = value;
            OnPropertyChanged();
        }
    }

    public ObservableCollection<ProbeReportRow> Rows { get; } = [];

    public string CountText => $"共 {Rows.Count:N0} 条";

    public bool ShowFailedOnly
    {
        get => _showFailedOnly;
        set
        {
            if (value)
            {
                _showSkippedOnly = false;
                OnPropertyChanged(nameof(ShowSkippedOnly));
            }

            _showFailedOnly = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public bool ShowSkippedOnly
    {
        get => _showSkippedOnly;
        set
        {
            if (value)
            {
                _showFailedOnly = false;
                OnPropertyChanged(nameof(ShowFailedOnly));
            }

            _showSkippedOnly = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    /// <summary>两个都未选中 = 全部未完成项。</summary>
    public bool ShowAll
    {
        get => !_showFailedOnly && !_showSkippedOnly;
        set
        {
            if (!value)
            {
                return;
            }

            _showFailedOnly = false;
            _showSkippedOnly = false;
            OnPropertyChanged(nameof(ShowFailedOnly));
            OnPropertyChanged(nameof(ShowSkippedOnly));
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        if (_suppress)
        {
            return;
        }

        _suppress = true;
        try
        {
            var source = _showFailedOnly
                ? _all.Where(r => !r.IsSkipped)
                : _showSkippedOnly
                    ? _all.Where(r => r.IsSkipped)
                    : _all;

            Rows.Clear();
            foreach (var row in source)
            {
                Rows.Add(row);
            }

            OnPropertyChanged(nameof(CountText));
        }
        finally
        {
            _suppress = false;
        }
    }

    private string BuildText(string separator)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"结果{separator}文件名{separator}原因{separator}路径");
        foreach (var row in Rows)
        {
            sb.AppendLine($"{row.Kind}{separator}{row.FileName}{separator}{row.Reason}{separator}{row.Path}");
        }

        return sb.ToString();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (Rows.Count == 0)
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(BuildText("\t"));
            FooterText = $"已复制 {Rows.Count:N0} 条到剪贴板。";
        }
        catch (Exception ex)
        {
            FooterText = $"复制失败：{ex.Message}";
        }
    }

    private void OnExportCsv(object sender, RoutedEventArgs e)
    {
        if (Rows.Count == 0)
        {
            FooterText = "当前没有可导出的行。";
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出计算报告",
            FileName = $"计算报告-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            DefaultExt = ".csv",
            Filter = "CSV 文件 (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            // 带 BOM，Excel 直接打开不乱码。
            File.WriteAllText(dialog.FileName, BuildText(","), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            FooterText = $"已导出到 {dialog.FileName}";
        }
        catch (Exception ex)
        {
            FooterText = $"导出失败：{ex.Message}";
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>从报告直接进入清理：先关掉报告（避免非模态窗口盖住确认框），再交给主窗口流程。</summary>
    private void OnCleanUnsupported(object sender, RoutedEventArgs e)
    {
        if (CleanUnsupportedCommand is null || !CleanUnsupportedCommand.CanExecute(null))
        {
            FooterText = "清理入口不可用，请从主窗口「菜单 → 清理非音频索引…」执行。";
            return;
        }

        Close();
        CleanUnsupportedCommand.Execute(null);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
