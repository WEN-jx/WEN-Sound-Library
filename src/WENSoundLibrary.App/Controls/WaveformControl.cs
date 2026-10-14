using System.Windows;
using System.Windows.Media;

namespace WENSoundLibrary.App.Controls;

/// <summary>
/// 波形控件（自定义 FrameworkElement）：渲染 <see cref="WENSoundLibrary.Core.Playback.WaveformData"/>
/// 峰值（每像素列一根 min/max 竖条）+ 播放进度覆盖线。
/// 渲染与解码分离：数据由 PlayerViewModel 异步构建后经 <see cref="SetWaveform"/> 灌入；
/// 构建失败时保持空态（外层显示时长文本即可）。
/// </summary>
public sealed class WaveformControl : FrameworkElement
{
    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(
        nameof(Peaks), typeof(IReadOnlyList<(float Min, float Max)>), typeof(WaveformControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(WaveformControl),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly System.Windows.Media.Pen WavePen = new(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3F, 0x8E, 0xD0)), 1d);
    private static readonly System.Windows.Media.Pen ProgressPen = new(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB0, 0x3A)), 1.5d);
    private static readonly System.Windows.Media.Pen CenterPen = new(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x55, 0x55, 0x55)), 1d);
    private static readonly System.Windows.Media.Pen FramePen = new(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x33, 0x33, 0x33)), 1d);

    static WaveformControl()
    {
        WavePen.Freeze();
        ProgressPen.Freeze();
        CenterPen.Freeze();
        FramePen.Freeze();
    }

    public IReadOnlyList<(float Min, float Max)>? Peaks
    {
        get => (IReadOnlyList<(float Min, float Max)>?)GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    /// <summary>播放进度 0..1。</summary>
    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, Math.Clamp(value, 0d, 1d));
    }

    public void SetWaveform(WENSoundLibrary.Core.Playback.WaveformData? data)
    {
        if (data is null)
        {
            Peaks = null;
            return;
        }

        var peaks = new (float Min, float Max)[data.Peaks.Count];
        for (var i = 0; i < data.Peaks.Count; i++)
        {
            peaks[i] = (data.Peaks[i].Min, data.Peaks[i].Max);
        }

        Peaks = peaks;
        Progress = 0;
    }

    public void Clear()
    {
        Peaks = null;
        Progress = 0;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        dc.DrawRectangle(null, FramePen, new Rect(0, 0, w, h));
        var mid = h / 2d;
        dc.DrawLine(CenterPen, new System.Windows.Point(0, mid), new System.Windows.Point(w, mid));

        var peaks = Peaks;
        if (peaks is not null && peaks.Count > 0)
        {
            // 横轴按像素列映射（列数不足时用 1px 间距，避免过密）。
            var columns = Math.Min(peaks.Count, (int)w);
            var barW = Math.Max(1d, w / (double)columns);
            var amp = (h / 2d) * 0.92d;
            for (var i = 0; i < columns; i++)
            {
                var peak = peaks[(int)((long)i * peaks.Count / columns)];
                var top = mid - Math.Clamp(peak.Max, 0f, 1f) * amp;
                var bottom = mid - Math.Clamp(peak.Min, -1f, 0f) * amp;
                if (bottom <= top)
                {
                    bottom = top + 0.5;
                }

                var x = i * barW;
                dc.DrawRectangle(WavePen.Brush, null, new Rect(x, top, Math.Max(1d, barW - 0.5), bottom - top));
            }

            if (Progress > 0)
            {
                var px = Progress * w;
                dc.DrawLine(ProgressPen, new System.Windows.Point(px, 1), new System.Windows.Point(px, h - 1));
            }
        }
    }
}
