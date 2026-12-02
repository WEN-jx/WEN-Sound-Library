using System.Globalization;
using WENSoundLibrary.Core.Data;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>
/// 界面偏好设置（UI 3.0）。
/// 只保存"影响界面行为"的用户偏好，业务数据一律不进这里。
/// 存储使用工程既有的 app_settings 键值表（0001_initial.sql 已存在），
/// 不新增表、不改动任何既有表结构，因此不影响数据库兼容性。
/// </summary>
public sealed class UiSettings : ObservableObject
{
    private const string KeyDensity = "ui.density";
    private const string KeyShowHints = "ui.showHintBar";
    private const string KeyAuditionOnArrow = "ui.auditionOnArrow";
    private const string KeyAutoCollapseDetail = "ui.autoCollapseDetail";
    private const string KeyHiddenColumns = "ui.hiddenColumns";
    private const string KeyCloseToTray = "ui.closeToTray";
    private const string KeyMinimizeToTray = "ui.minimizeToTray";
    private const string KeyTrayHintShown = "ui.trayHintShown";
    private const string KeyWindowGeometry = "ui.windowGeometry";
    private const string KeyExternalEditor = "ui.externalEditor";

    /// <summary>
    /// 素材列表可隐藏的列（★ 与 显示名 为主列，始终显示）。
    /// Key 为持久化标识，Label 为界面文案。
    /// </summary>
    public static IReadOnlyList<(string Key, string Label)> Columns { get; } =
    [
        ("category", "分类"),
        ("duration", "时长"),
        ("format", "格式"),
        ("samplerate", "采样率"),
        ("channels", "声道"),
        ("bitdepth", "位深"),
        ("bitrate", "码率"),
        ("codec", "编码"),
        ("size", "体积"),
        ("state", "状态"),
        ("tags", "标签"),
    ];

    /// <summary>紧凑 / 标准 / 宽松 三档行高（像素）。</summary>
    private static readonly double[] Densities = [22, 24, 28];

    private readonly SettingsRepository? _repo;
    private bool _loading;
    private int _densityIndex = 1;
    private bool _showHintBar = true;
    private bool _auditionOnArrow = true;
    private bool _autoCollapseDetail = true;
    private string _hiddenColumns = string.Empty;
    private bool _closeToTray = true;
    private bool _minimizeToTray = true;
    private bool _trayHintShown;
    private string _windowGeometry = string.Empty;
    private string _externalEditor = string.Empty;

    public UiSettings(SettingsRepository? repo = null)
    {
        _repo = repo;
    }

    /// <summary>行高档位标签（设置窗口下拉框数据源）。</summary>
    public static IReadOnlyList<string> DensityOptions { get; } = ["紧凑", "标准", "宽松"];

    /// <summary>
    /// 从数据库读取已保存的偏好。读取失败按默认值处理（不阻断启动）。
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_repo is null)
        {
            return;
        }

        _loading = true;
        try
        {
            var all = await _repo.GetAllAsync(ct);

            if (all.TryGetValue(KeyDensity, out var density) &&
                int.TryParse(density, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                index >= 0 && index < Densities.Length)
            {
                _densityIndex = index;
            }

            if (all.TryGetValue(KeyShowHints, out var hints))
            {
                _showHintBar = !string.Equals(hints, "0", StringComparison.Ordinal);
            }

            if (all.TryGetValue(KeyAuditionOnArrow, out var audition))
            {
                _auditionOnArrow = !string.Equals(audition, "0", StringComparison.Ordinal);
            }

            if (all.TryGetValue(KeyAutoCollapseDetail, out var autoCollapse))
            {
                _autoCollapseDetail = !string.Equals(autoCollapse, "0", StringComparison.Ordinal);
            }

            if (all.TryGetValue(KeyHiddenColumns, out var hidden))
            {
                _hiddenColumns = hidden ?? string.Empty;
            }

            if (all.TryGetValue(KeyCloseToTray, out var closeToTray))
            {
                _closeToTray = !string.Equals(closeToTray, "0", StringComparison.Ordinal);
            }

            if (all.TryGetValue(KeyMinimizeToTray, out var minimizeToTray))
            {
                _minimizeToTray = !string.Equals(minimizeToTray, "0", StringComparison.Ordinal);
            }

            if (all.TryGetValue(KeyTrayHintShown, out var trayHint))
            {
                _trayHintShown = string.Equals(trayHint, "1", StringComparison.Ordinal);
            }

            if (all.TryGetValue(KeyWindowGeometry, out var geometry))
            {
                _windowGeometry = geometry ?? string.Empty;
            }

            if (all.TryGetValue(KeyExternalEditor, out var editor))
            {
                _externalEditor = editor ?? string.Empty;
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取界面设置失败");
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(DensityIndex));
        OnPropertyChanged(nameof(RowHeightPx));
        OnPropertyChanged(nameof(ShowHintBar));
        OnPropertyChanged(nameof(AuditionOnArrow));
        OnPropertyChanged(nameof(AutoCollapseDetail));
        OnPropertyChanged(nameof(HiddenColumns));
        OnPropertyChanged(nameof(CloseToTray));
        OnPropertyChanged(nameof(MinimizeToTray));
        OnPropertyChanged(nameof(WindowGeometry));
        OnPropertyChanged(nameof(ExternalEditor));
    }

    /// <summary>行高档位（0 紧凑 / 1 标准 / 2 宽松）。</summary>
    public int DensityIndex
    {
        get => _densityIndex;
        set
        {
            var clamped = Math.Clamp(value, 0, Densities.Length - 1);
            if (!SetProperty(ref _densityIndex, clamped))
            {
                return;
            }

            OnPropertyChanged(nameof(RowHeightPx));
            Persist(KeyDensity, clamped.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>素材列表行高（像素），供列表项样式绑定。</summary>
    public double RowHeightPx => Densities[Math.Clamp(_densityIndex, 0, Densities.Length - 1)];

    /// <summary>是否显示列表上方的快捷键提示条。</summary>
    public bool ShowHintBar
    {
        get => _showHintBar;
        set
        {
            if (SetProperty(ref _showHintBar, value))
            {
                Persist(KeyShowHints, value ? "1" : "0");
            }
        }
    }

    /// <summary>↑/↓ 是否在移动选择的同时自动试听；关闭后仅移动选择不播放。</summary>
    public bool AuditionOnArrow
    {
        get => _auditionOnArrow;
        set
        {
            if (SetProperty(ref _auditionOnArrow, value))
            {
                Persist(KeyAuditionOnArrow, value ? "1" : "0");
            }
        }
    }

    /// <summary>窗口较窄时是否自动收起右侧详情面板（腾出列表空间）。</summary>
    public bool AutoCollapseDetail
    {
        get => _autoCollapseDetail;
        set
        {
            if (SetProperty(ref _autoCollapseDetail, value))
            {
                Persist(KeyAutoCollapseDetail, value ? "1" : "0");
            }
        }
    }

    /// <summary>
    /// 素材列表中"隐藏的列"标识（逗号分隔，例如 "channels,state"）。
    /// 空字符串 = 全部显示。★ 与 显示名 不参与隐藏。
    /// </summary>
    public string HiddenColumns
    {
        get => _hiddenColumns;
        set
        {
            var normalized = value ?? string.Empty;
            if (SetProperty(ref _hiddenColumns, normalized))
            {
                Persist(KeyHiddenColumns, normalized);
            }
        }
    }

    /// <summary>
    /// 点窗口关闭按钮时隐藏到系统托盘继续运行（true，默认），
    /// false = 关闭即退出程序。真正退出请用托盘菜单「退出」或 菜单 →「退出」。
    /// </summary>
    public bool CloseToTray
    {
        get => _closeToTray;
        set
        {
            if (SetProperty(ref _closeToTray, value))
            {
                Persist(KeyCloseToTray, value ? "1" : "0");
            }
        }
    }

    /// <summary>最小化时隐藏到系统托盘（true，默认）；false = 保留任务栏按钮。</summary>
    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set
        {
            if (SetProperty(ref _minimizeToTray, value))
            {
                Persist(KeyMinimizeToTray, value ? "1" : "0");
            }
        }
    }

    /// <summary>是否已提示过「程序仍在后台运行」（只提示一次）。</summary>
    public bool TrayHintShown
    {
        get => _trayHintShown;
        set
        {
            if (SetProperty(ref _trayHintShown, value))
            {
                Persist(KeyTrayHintShown, value ? "1" : "0");
            }
        }
    }

    /// <summary>
    /// 主窗口位置 / 大小（"left,top,width,height,state"，state: 0 普通 / 1 最大化）。
    /// 空 = 首次启动，居中默认尺寸。
    /// </summary>
    public string WindowGeometry
    {
        get => _windowGeometry;
        set
        {
            var normalized = value ?? string.Empty;
            if (SetProperty(ref _windowGeometry, normalized))
            {
                Persist(KeyWindowGeometry, normalized);
            }
        }
    }

    /// <summary>
    /// 外部音频编辑器（Audition / RX / Audacity / Sound Forge…）的可执行文件路径。
    /// 空字符串 = 未指定，此时「用编辑器打开」回落到系统默认程序。
    /// </summary>
    public string ExternalEditor
    {
        get => _externalEditor;
        set
        {
            var normalized = (value ?? string.Empty).Trim();
            if (SetProperty(ref _externalEditor, normalized))
            {
                Persist(KeyExternalEditor, normalized);
            }
        }
    }

    /// <summary>指定列当前是否显示。</summary>
    public bool IsColumnVisible(string key)
        => !HiddenColumns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>设置某列是否显示。</summary>
    public void SetColumnVisible(string key, bool visible)
    {
        var current = HiddenColumns
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var already = current.Contains(key, StringComparer.OrdinalIgnoreCase);
        if (visible && already)
        {
            current.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        }
        else if (!visible && !already)
        {
            current.Add(key);
        }
        else
        {
            return;
        }

        HiddenColumns = string.Join(",", current.OrderBy(k => k, StringComparer.Ordinal));
    }

    /// <summary>恢复默认值。</summary>
    public void ResetToDefaults()
    {
        DensityIndex = 1;
        ShowHintBar = true;
        AuditionOnArrow = true;
        AutoCollapseDetail = true;
        HiddenColumns = string.Empty;
    }

    private void Persist(string key, string value)
    {
        if (_loading || _repo is null)
        {
            return;
        }

        _ = PersistAsync(key, value);
    }

    private async Task PersistAsync(string key, string value)
    {
        try
        {
            await _repo!.SetAsync(key, value, CancellationToken.None);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "保存界面设置失败");
        }
    }
}
