using WENSoundLibrary.Core.Organize;
using Xunit;

namespace WENSoundLibrary.Core.Tests.Organize;

/// <summary>UCS 风格命名与文件夹归一化的纯逻辑测试（无数据库、无文件系统）。</summary>
public sealed class UcsNamingTests
{
    [Theory]
    [InlineData("MAGIC CARTOON", "magic-cartoon")]
    [InlineData("MAGIC_CARTOON", "Magic Cartoon")]
    [InlineData("Liquid", "Liquids")]
    [InlineData("Impact SFX", "impacts")]
    public void Similarity_MatchesCaseSeparatorsAndSimplePlurals(string left, string right)
    {
        Assert.True(FolderNameNormalizer.Similarity(left, right) >= 0.86,
            $"{left} 与 {right} 的相似度应达到阈值");
    }

    [Theory]
    [InlineData("MAGIC CARTOON", "MAG")]
    [InlineData("Liquid", "WAT")]
    [InlineData("Foliage", "NAT")]
    [InlineData("Electric", "ELE")]
    [InlineData("Glued Designed", "DES")]
    [InlineData("Others", "MIS")]
    [InlineData("法术巫术仙术", "MAG")]
    public void InferFromText_ReturnsExpectedCategory(string text, string catId)
    {
        var category = UcsCatalog.InferFromText(text);
        Assert.NotNull(category);
        Assert.Equal(catId, category!.CatId);
    }

    [Fact]
    public void InferFromPath_PrefersDeepestFolder()
    {
        var category = UcsCatalog.InferFromPath(
            @"D:\Lib\Separated Designed\MAGIC CARTOON\file.wav");
        Assert.Equal("MAG", category!.CatId);
    }

    [Fact]
    public void BuildDescription_RemovesFolderPrefixAndExtractsVariation()
    {
        var description = UcsNaming.BuildDescription(
            "MAGIC CARTOON Bell, Small, Arpeggio x3.wav", "MAGIC CARTOON", out var variation);

        Assert.Equal("Bell Small Arpeggio", description);
        Assert.Equal(3, variation);
    }

    [Fact]
    public void BuildDescription_ExtractsTrailingNumericVariation()
    {
        var description = UcsNaming.BuildDescription("Water Drip 07.wav", "Water", out var variation);

        Assert.Equal("Drip", description);
        Assert.Equal(7, variation);
    }

    [Fact]
    public void BuildFileName_UsesUcsStyleAndSanitizes()
    {
        var category = UcsCatalog.ByCatId("MAG")!;
        var name = UcsNaming.BuildFileName(category, "Bell Small / Arpeggio", 3);

        Assert.Equal("MAG_Magic_Bell_Small_Arpeggio_03", name);
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain(' ', name);
    }

    [Fact]
    public void BuildSubcategory_KeepsMeaningfulFolderWords()
    {
        var magic = UcsCatalog.ByCatId("MAG")!;
        var water = UcsCatalog.ByCatId("WAT")!;

        Assert.Equal("Cartoon", UcsNaming.BuildSubcategory(magic, "MAGIC CARTOON"));
        Assert.Equal("Energy", UcsNaming.BuildSubcategory(magic, "Magic Energy"));
        Assert.Null(UcsNaming.BuildSubcategory(water, "Liquid"));

        var name = UcsNaming.BuildFileName(magic, "Bell Small", 3, "Cartoon");
        Assert.Equal("MAG_Magic_Cartoon_Bell_Small_03", name);
    }

    [Fact]
    public void ToDisplayName_CleansUppercaseAndNoiseTokens()
    {
        Assert.Equal("Magic Cartoon", FolderNameNormalizer.ToDisplayName("MAGIC_CARTOON"));
        Assert.Equal("Impact", FolderNameNormalizer.ToDisplayName("Impact SFX"));
    }
}
