namespace WENSoundLibrary.Core.Tests.Playback.Utilities;

/// <summary>TimeSpan 近似断言（xunit 2.9.3 的容差重载解析歧义，统一走显式差值）。</summary>
internal static class ToleranceAssert
{
    public static void Close(TimeSpan expected, TimeSpan actual, double toleranceMs)
    {
        var diffMs = Math.Abs((actual - expected).TotalMilliseconds);
        Assert.True(diffMs <= toleranceMs,
            $"期望 {expected}，实际 {actual}，偏差 {diffMs:F2}ms 超过容差 {toleranceMs}ms");
    }
}
