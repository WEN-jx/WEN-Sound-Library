namespace WENSoundLibrary.Core.Tests;

using WENSoundLibrary.Core.Ai;

/// <summary>
/// AudioSet 521 类 → 内置 UCS 分类映射测试：用户关心的高频音效类别必须命中预期分类，
/// 未收录标签回退不抛异常。
/// </summary>
public sealed class AudioSetUcsMapperTests
{
    [Theory]
    [InlineData("Wind", "AIR")]
    [InlineData("Rustling leaves", "NAT")]
    [InlineData("Water", "WAT")]
    [InlineData("Splash, splatter", "WAT")]
    [InlineData("Walk, footsteps", "FOL")]
    [InlineData("Whoosh, swoosh, swish", "SFX")]
    [InlineData("Thump, thud", "IMP")]
    [InlineData("Smash, crash", "DSH")]
    [InlineData("Drum", "MUS")]
    [InlineData("Gunshot, gunfire", "WPN")]
    [InlineData("Explosion", "EXP")]
    [InlineData("Thunder", "WEA")]
    [InlineData("Rain", "WEA")]
    [InlineData("Car", "VEH")]
    [InlineData("Train", "TRA")]
    [InlineData("Bark", "ANM")]
    [InlineData("Speech", "VOX")]
    [InlineData("Crowd", "CRO")]
    public void Map_CommonEffectClasses_ReturnsExpectedCategory(string labelEn, string expectedCatId)
    {
        var (category, zh) = AudioSetUcsMapper.Map(labelEn);

        Assert.Equal(expectedCatId, category.CatId, ignoreCase: true);
        Assert.False(string.IsNullOrWhiteSpace(zh));
    }

    [Fact]
    public void Map_UnknownLabel_FallsBackWithoutThrowing()
    {
        var (category, zh) = AudioSetUcsMapper.Map("Totally Unknown Class Xyz");

        Assert.False(string.IsNullOrWhiteSpace(category.CatId));
        Assert.False(string.IsNullOrWhiteSpace(zh));
    }

    [Fact]
    public void Map_NullOrEmpty_ReturnsFallback()
    {
        var (category, zh) = AudioSetUcsMapper.Map(null);

        Assert.False(string.IsNullOrWhiteSpace(category.CatId));
        Assert.False(string.IsNullOrWhiteSpace(zh));
    }

    [Fact]
    public void Map_ChineseLabel_IsDistinctFromEnglishForCommonClasses()
    {
        var (category, zh) = AudioSetUcsMapper.Map("Wind");

        Assert.Equal("AIR", category.CatId, ignoreCase: true);
        Assert.Equal("风声", zh);
    }

    /// <summary>
    /// 全量覆盖：AudioSet 521 类必须逐条命中显式映射（有中文名、分类可解析），
    /// 不允许静默回退成英文标签兜底——否则中文界面上会出现 "Walk, footsteps" 这种英文分类名。
    /// </summary>
    [Fact]
    public void Map_AllAudioSetLabels_AreExplicitlyMappedWithChineseName()
    {
        var csvPath = Path.Combine(AppContext.BaseDirectory, "Ai", "Models", "yamnet_class_map.csv");
        if (!File.Exists(csvPath))
        {
            return; // 模型/标签表未随测试输出分发时跳过
        }

        var labels = File.ReadAllLines(csvPath)
            .Skip(1)
            .Select(line =>
            {
                // CSV 形如：index,mid,"display name"（名称里可能带逗号，故取第二个逗号之后的整段再去引号）。
                var first = line.IndexOf(',');
                var second = first < 0 ? -1 : line.IndexOf(',', first + 1);
                if (second < 0)
                {
                    return null;
                }

                var name = line[(second + 1)..].Trim();
                if (name.Length >= 2 && name.StartsWith('"') && name.EndsWith('"'))
                {
                    name = name[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
                }

                return name;
            })
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .ToList();

        Assert.Equal(521, labels.Count);

        var unmapped = new List<string>();
        foreach (var label in labels)
        {
            var (category, zh) = AudioSetUcsMapper.Map(label);
            var hasChinese = !string.Equals(zh, label, StringComparison.Ordinal) && zh.Any(ch => ch > 0x2E80);
            if (!hasChinese || string.IsNullOrWhiteSpace(category.CatId))
            {
                unmapped.Add(label);
            }
        }

        Assert.True(unmapped.Count == 0, $"未显式映射的标签 {unmapped.Count} 个：{string.Join(" | ", unmapped)}");
    }
}
