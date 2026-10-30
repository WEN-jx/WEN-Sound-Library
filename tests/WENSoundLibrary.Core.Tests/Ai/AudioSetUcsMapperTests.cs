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
}
