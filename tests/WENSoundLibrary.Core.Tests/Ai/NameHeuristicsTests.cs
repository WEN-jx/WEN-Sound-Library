using WENSoundLibrary.Core.Ai;

namespace WENSoundLibrary.Core.Tests.Ai;

/// <summary>
/// 名称优先判定（V8）：已有明确类别名的素材保留原名，只有通用名（1234.wav / SFX_001）才识别。
/// </summary>
public sealed class NameHeuristicsTests
{
    [Theory]
    [InlineData("1234.wav")]
    [InlineData("0001.wav")]
    [InlineData("SFX_001.wav")]
    [InlineData("sfx001.wav")]
    [InlineData("Track05.wav")]
    [InlineData("A01.wav")]
    [InlineData("audio_12.wav")]
    [InlineData("未命名.wav")]
    [InlineData("新建 音效.wav")]
    [InlineData("录音 3.wav")]
    [InlineData("take_02.wav")]
    [InlineData("final.wav")]
    public void GenericNames_NeedRecognition(string name)
        => Assert.False(NameHeuristics.HasMeaningfulName(name));

    [Theory]
    [InlineData("雨声_屋檐.wav")]
    [InlineData("刀剑出鞘.wav")]
    [InlineData("Door Slam 01.wav")]
    [InlineData("u104_雨声.wav")]
    [InlineData("GlassBreak_A.wav")]
    [InlineData("ambience-forest-night.wav")]
    [InlineData("bgm.wav")]
    [InlineData("footsteps-gravel.wav")]
    public void NamesWithSemantics_ArePreserved(string name)
        => Assert.True(NameHeuristics.HasMeaningfulName(name));

    [Fact]
    public void DisplayNameWins_WhenDifferentFromFileName()
    {
        // 原始文件名是通用编号，但用户手工改过显示名：以显示名为准。
        Assert.True(NameHeuristics.HasMeaningfulName("1234.wav", "暴雨打在铁皮屋顶"));
        Assert.False(NameHeuristics.HasMeaningfulName("1234.wav", "2345"));
    }

    [Fact]
    public void EmptyOrWhitespace_IsGeneric()
    {
        Assert.False(NameHeuristics.HasMeaningfulName(string.Empty));
        Assert.False(NameHeuristics.HasMeaningfulName("   "));
        Assert.False(NameHeuristics.HasMeaningfulName(".wav"));
    }

    [Fact]
    public void DescribeName_ExplainsDecision()
    {
        Assert.Equal("已有名称", NameHeuristics.DescribeName("雨声.wav"));
        Assert.Equal("通用名（需识别）", NameHeuristics.DescribeName("1234.wav"));
    }
}
