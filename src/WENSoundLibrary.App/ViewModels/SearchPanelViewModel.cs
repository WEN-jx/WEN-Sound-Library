using System.Windows.Threading;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Search;

namespace WENSoundLibrary.App.ViewModels;

/// <summary>可勾选筛选项（格式/采样率/位深）。</summary>
public sealed class CheckOption : ObservableObject
{
    private bool _isChecked;

    public CheckOption(string label, string? value)
    {
        Label = label;
        Value = value;
    }

    public string Label { get; }
    public string? Value { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? Changed;
}

/// <summary>facet 计数展示项。</summary>
public sealed class FacetCount : ObservableObject
{
    public FacetCount(string label, long count)
    {
        Label = label;
        Count = count;
    }

    public string Label { get; }
    public long Count { get; }

    public string Text => $"{Label} ({Count})";
}

/// <summary>
/// 顶部搜索面板：搜索词（300ms 防抖）+ 筛选 chips（格式/时长/采样率/位深/库/收藏）+ 排序 +
/// 结果计数 + facets。组合条件变化经 <see cref="CriteriaChanged"/> 通知 MainViewModel 刷新列表。
/// </summary>
public sealed class SearchPanelViewModel : ObservableObject
{
    private readonly DispatcherTimer _debounce;
    private string _searchText = string.Empty;
    private string _minDurationText = string.Empty;
    private string _maxDurationText = string.Empty;
    private bool _onlyFavorites;
    private string _sortLabel = "文件名 A→Z";
    private long _resultCount;
    private string _synonymHint = string.Empty;

    public SearchPanelViewModel()
    {
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            CriteriaChanged?.Invoke(this, EventArgs.Empty);
        };

        ClearSearchCommand = new RelayCommand(() =>
        {
            SearchText = string.Empty;
            _debounce.Stop();
            CriteriaChanged?.Invoke(this, EventArgs.Empty);
        });

        ResetFiltersCommand = new RelayCommand(ResetFilters);

        Formats =
        [
            new CheckOption("WAV", "wav"),
            new CheckOption("AIFF", "aif,aiff,aifc"),
            new CheckOption("FLAC", "flac"),
            new CheckOption("OGG", "ogg,oga,opus"),
            new CheckOption("M4A", "m4a,m4b,mp4"),
            new CheckOption("MP3", "mp3"),
            new CheckOption("其他", "other"),
        ];
        SampleRates =
        [
            new CheckOption("44100", "44100"),
            new CheckOption("48000", "48000"),
            new CheckOption("88200", "88200"),
            new CheckOption("96000", "96000"),
            new CheckOption("192000", "192000"),
        ];
        BitDepths =
        [
            new CheckOption("16", "16"),
            new CheckOption("24", "24"),
            new CheckOption("32", "32"),
        ];
        Sorts = new Dictionary<string, (AudioSortField Field, bool Desc)>
        {
            ["文件名 A→Z"] = (AudioSortField.Name, false),
            ["文件名 Z→A"] = (AudioSortField.Name, true),
            ["时长 短→长"] = (AudioSortField.DurationMs, false),
            ["时长 长→短"] = (AudioSortField.DurationMs, true),
            ["体积 小→大"] = (AudioSortField.FileSize, false),
            ["体积 大→小"] = (AudioSortField.FileSize, true),
            ["修改时间 新→旧"] = (AudioSortField.ModifiedTimeMs, false),
            ["入库时间 新→旧"] = (AudioSortField.CreatedAtMs, false),
        };
    }

    public List<CheckOption> Formats { get; }
    public List<CheckOption> SampleRates { get; }
    public List<CheckOption> BitDepths { get; }
    public Dictionary<string, (AudioSortField Field, bool Desc)> Sorts { get; }
    public List<string> SortLabels => [.. Sorts.Keys];

    /// <summary>筛选条件变化（含防抖后的搜索词）：通知主 VM 重查。</summary>
    public event EventHandler? CriteriaChanged;

    public RelayCommand ClearSearchCommand { get; }

    /// <summary>一键清空全部筛选条件（搜索词 / 格式 / 采样率 / 位深 / 时长 / 仅收藏）。</summary>
    public RelayCommand ResetFiltersCommand { get; }

    private bool _suspendCriteria;

    private void ResetFilters()
    {
        _suspendCriteria = true;
        try
        {
            SearchText = string.Empty;
            _debounce.Stop();
            foreach (var option in Formats.Concat(SampleRates).Concat(BitDepths))
            {
                option.IsChecked = false;
            }

            MinDurationText = string.Empty;
            MaxDurationText = string.Empty;
            OnlyFavorites = false;
        }
        finally
        {
            _suspendCriteria = false;
        }

        CriteriaChanged?.Invoke(this, EventArgs.Empty);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value))
            {
                return;
            }

            OnPropertyChanged(nameof(SearchIsEmpty));
            _debounce.Stop();
            _debounce.Start();
        }
    }

    /// <summary>搜索框为空（用于显示占位提示文字）。</summary>
    public bool SearchIsEmpty => string.IsNullOrEmpty(_searchText);

    public string MinDurationText
    {
        get => _minDurationText;
        set => SetProperty(ref _minDurationText, value);
    }

    public string MaxDurationText
    {
        get => _maxDurationText;
        set => SetProperty(ref _maxDurationText, value);
    }

    public bool OnlyFavorites
    {
        get => _onlyFavorites;
        set
        {
            if (SetProperty(ref _onlyFavorites, value))
            {
                RaiseCriteria();
            }
        }
    }

    public string SortLabel
    {
        get => _sortLabel;
        set
        {
            if (SetProperty(ref _sortLabel, value))
            {
                RaiseCriteria();
            }
        }
    }

    /// <summary>
    /// 列头点击排序（§5：支持列表排序）：
    /// 首次点击=升序，再次=降序，循环。字段与排序标签一一对应，全部走真实查询。
    /// </summary>
    public void CycleColumnSort(string field)
    {
        var (asc, desc) = field switch
        {
            "duration" => ("时长 短→长", "时长 长→短"),
            "size" => ("体积 小→大", "体积 大→小"),
            _ => ("文件名 A→Z", "文件名 Z→A"),
        };
        SortLabel = SortLabel == asc ? desc : asc;
    }

    public long ResultCount
    {
        get => _resultCount;
        set => SetProperty(ref _resultCount, value);
    }

    /// <summary>
    /// 中文术语自动扩展的提示（"已按英文术语检索：rain、drizzle"）；空串表示没发生扩展，提示行隐藏。
    /// </summary>
    public string SynonymHint
    {
        get => _synonymHint;
        private set
        {
            if (SetProperty(ref _synonymHint, value))
            {
                OnPropertyChanged(nameof(HasSynonymHint));
            }
        }
    }

    public bool HasSynonymHint => _synonymHint.Length > 0;

    /// <summary>
    /// 若本次检索把中文词扩展成了英文术语，就在结果计数下方说明——
    /// 否则用户会以为"结果怎么变多了/不准了"，反而怀疑检索坏了。
    /// </summary>
    public void SetSynonymHint(string? queryText)
    {
        var expansions = SearchTermExpander.Explain(queryText);
        SynonymHint = expansions.Count == 0
            ? string.Empty
            : "已按英文术语检索：" + string.Join(
                "；",
                expansions.Select(x => $"{x.Term} → {string.Join("、", x.Synonyms)}"));
    }

    /// <summary>当前排序字段（列头箭头回填用）。</summary>
    public AudioSortField CurrentSortField =>
        Sorts.TryGetValue(_sortLabel, out var s) ? s.Field : AudioSortField.Name;

    /// <summary>当前是否降序（列头箭头回填用）。</summary>
    public bool CurrentSortDescending => Sorts.TryGetValue(_sortLabel, out var s) && s.Desc;

    public ObservableCollectionX<FacetCount> FormatFacets { get; } = new();
    public ObservableCollectionX<FacetCount> SampleRateFacets { get; } = new();
    public ObservableCollectionX<FacetCount> BitDepthFacets { get; } = new();
    public ObservableCollectionX<FacetCount> TagFacets { get; } = new();

    /// <summary>汇总当前 UI 条件为查询谓词（导航范围与收藏由组合层补齐）。</summary>
    public (string? Text, IReadOnlyList<string>? Formats, double? MinMs, double? MaxMs,
        IReadOnlyList<int>? SampleRates, IReadOnlyList<int>? BitDepths,
        AudioSortField Field, bool Desc, bool OnlyFavorites) BuildCriteria()
    {
        var formats = new List<string>();
        foreach (var option in Formats.Where(f => f.IsChecked))
        {
            // 一个筛选项可以对应多个扩展名（AIFF = .aif/.aiff/.aifc）。
            foreach (var part in (option.Value ?? string.Empty)
                         .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                formats.Add(part);
            }
        }

        var rates = new List<int>();
        foreach (var option in SampleRates)
        {
            if (option.IsChecked && int.TryParse(option.Value, out var rate))
            {
                rates.Add(rate);
            }
        }

        var depths = new List<int>();
        foreach (var option in BitDepths)
        {
            if (option.IsChecked && int.TryParse(option.Value, out var depth))
            {
                depths.Add(depth);
            }
        }

        (AudioSortField Field, bool Desc) sort =
            Sorts.TryGetValue(_sortLabel, out var s) ? s : (AudioSortField.Name, false);

        return (
            string.IsNullOrWhiteSpace(_searchText) ? null : _searchText.Trim(),
            formats.Count > 0 ? formats : null,
            double.TryParse(_minDurationText, out var minSec) ? minSec * 1000 : null,
            double.TryParse(_maxDurationText, out var maxSec) ? maxSec * 1000 : null,
            rates.Count > 0 ? rates : null,
            depths.Count > 0 ? depths : null,
            sort.Field,
            sort.Desc,
            _onlyFavorites);
    }

    public void UpdateFacets(WENSoundLibrary.Core.Search.FacetSummary summary)
    {
        void Fill<T>(ObservableCollectionX<FacetCount> target, IReadOnlyDictionary<T, long> source, Func<T, string> label)
        {
            target.Clear();
            foreach (var (key, count) in source.OrderByDescending(kv => kv.Value).Take(8))
            {
                target.Add(new FacetCount(label(key), count));
            }
        }

        Fill(FormatFacets, summary.Formats, f => f.ToUpperInvariant());
        Fill(SampleRateFacets, summary.SampleRates, r => r.ToString());
        Fill(BitDepthFacets, summary.BitDepths, b => $"{b} bit");
        Fill(TagFacets, summary.Tags, t => t);
    }

    public static SearchPanelViewModel Attach(SearchPanelViewModel vm)
    {
        void Subscribe(CheckOption option) => option.Changed += (_, _) =>
        {
            vm.RaiseCriteria();
        };

        foreach (var option in vm.Formats)
        {
            Subscribe(option);
        }

        foreach (var option in vm.SampleRates)
        {
            Subscribe(option);
        }

        foreach (var option in vm.BitDepths)
        {
            Subscribe(option);
        }

        return vm;
    }

    private void RaiseCriteria()
    {
        if (_suspendCriteria)
        {
            return;
        }

        CriteriaChanged?.Invoke(this, EventArgs.Empty);
    }
}
