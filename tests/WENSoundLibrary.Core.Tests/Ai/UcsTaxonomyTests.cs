namespace WENSoundLibrary.Core.Tests.Ai;

using WENSoundLibrary.Core.Ai;
using WENSoundLibrary.Core.Organize;

/// <summary>
/// V5 两级分类（声音家族 → UCS 大类/子类）与 UCS 四段式命名的回归测试。
/// 这些断言是“分类质量”的合同：改关键词表或匹配算法时，任何一条挂掉都说明识别会变差。
/// </summary>
public class UcsTaxonomyTests
{
    [Fact]
    public void OfficialCatalog_LoadsFullUcsList()
    {
        Assert.True(UcsOfficialCatalog.IsAvailable, UcsOfficialCatalog.LoadError);
        Assert.Equal("8.2.1", UcsOfficialCatalog.Version);
        Assert.Equal(752, UcsOfficialCatalog.Count);
        Assert.Null(UcsOfficialCatalog.LoadError);
    }

    [Fact]
    public void OfficialCatalog_CatIdsAreUniqueAndWellFormed()
    {
        var ids = UcsOfficialCatalog.All.Select(e => e.CatId).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        // UCS 规定 CatID 不得含下划线/空格（下划线是文件名分隔符）。
        Assert.All(ids, id =>
        {
            Assert.DoesNotContain('_', id);
            Assert.DoesNotContain(' ', id);
            Assert.False(string.IsNullOrWhiteSpace(id));
        });
    }

    [Fact]
    public void OfficialCatalog_EveryEntryHasChineseNames()
    {
        Assert.All(UcsOfficialCatalog.All, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.CategoryZh));
            Assert.False(string.IsNullOrWhiteSpace(e.SubZh));
            Assert.False(string.IsNullOrWhiteSpace(e.CategoryEn));
        });
    }

    /// <summary>一级分类：环境声 / 音效 / 人声 / 动物 / 音乐 / 机械与交通。</summary>
    [Theory]
    [InlineData("Wind", "风声", SoundFamily.Ambience, "WIND")]
    [InlineData("Water", "水声", SoundFamily.Ambience, "WATER")]
    [InlineData("Rain", "雨声", SoundFamily.Ambience, "RAIN")]
    [InlineData("Thunder", "雷声", SoundFamily.Ambience, "WEATHER")]
    [InlineData("Door", "门", SoundFamily.Sfx, "DOORS")]
    [InlineData("Glass", "玻璃", SoundFamily.Sfx, "GLASS")]
    [InlineData("Explosion", "爆炸", SoundFamily.Sfx, "EXPLOSIONS")]
    [InlineData("Dog", "狗", SoundFamily.Animal, "ANIMALS")]
    [InlineData("Bird", "鸟", SoundFamily.Animal, "BIRDS")]
    [InlineData("Piano", "钢琴", SoundFamily.Music, "MUSICAL")]
    [InlineData("Car", "汽车", SoundFamily.Mechanical, "VEHICLES")]
    [InlineData("Laughter", "笑声", SoundFamily.Voice, "HUMAN")]
    public void Resolver_MapsLabelToFamilyAndUcsCategory(
        string labelEn, string labelZh, SoundFamily expectedFamily, string expectedCategory)
    {
        var result = UcsResolver.Resolve(labelEn, labelZh, "MIS");

        Assert.Equal(expectedFamily, result.Family);
        Assert.Equal(SoundTaxonomy.ZhName(expectedFamily), result.FamilyZh);
        Assert.True(result.IsOfficial, $"应命中 UCS 官方表，实际 CatID={result.CatId}");
        Assert.Equal(expectedCategory, UcsOfficialCatalog.ByCatId(result.CatId)!.CategoryEn);
    }

    /// <summary>二级分类：必须落到 UCS 官方子类（CatID = 大类缩写 + 子类缩写）。</summary>
    [Theory]
    [InlineData("Waterfall", "瀑布", "WATRFall")]
    [InlineData("Drip", "水滴", "WATRDrip")]
    [InlineData("Pour", "倾倒", "WATRPour")]
    [InlineData("Thunder", "雷声", "THUN")]
    [InlineData("Snare drum", "军鼓", "MUSCPerc")]
    [InlineData("Car", "汽车", "VEHCar")]
    [InlineData("Dog", "狗", "ANMLDog")]
    [InlineData("Horse", "马", "ANMLHors")]
    public void Resolver_PicksSpecificUcsSubcategory(string labelEn, string labelZh, string expectedCatId)
    {
        var result = UcsResolver.Resolve(labelEn, labelZh, "MIS");

        Assert.True(result.IsOfficial);
        Assert.Equal(expectedCatId, result.CatId);
        Assert.False(string.IsNullOrWhiteSpace(result.SubZh));
    }

    /// <summary>
    /// 泛化标签不得被"更具体但更错误"的子类抢走：
    /// Door 应该落在"门 · 其它"，而不是被某个子类同义词里的"门"字拽到"特殊材料门"。
    /// </summary>
    [Theory]
    [InlineData("Door", "门")]
    [InlineData("Fire", "火焰")]
    [InlineData("Gunshot, gunfire", "枪声")]
    public void Resolver_GenericLabelFallsBackToGenericSubcategory(string labelEn, string labelZh)
    {
        var result = UcsResolver.Resolve(labelEn, labelZh, "MIS");

        Assert.True(result.IsOfficial);
        var entry = UcsOfficialCatalog.ByCatId(result.CatId)!;
        var isGeneric = entry.SubEn is "MISC" or "GENERAL" or "OTHER";
        Assert.True(isGeneric, $"{labelEn} 落到了 {entry.CatId}（{entry.SubZh}），应为 MISC/GENERAL");
    }

    /// <summary>一级分类必须覆盖 UCS 全部 82 个大类（不允许出现"未识别"）。</summary>
    [Fact]
    public void Taxonomy_CoversEveryUcsCategory()
    {
        var categories = UcsOfficialCatalog.All.Select(e => e.CategoryEn).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var category in categories)
        {
            var family = SoundTaxonomy.OfCategory(category);
            Assert.NotEqual(SoundFamily.Unknown, family);
            Assert.False(string.IsNullOrWhiteSpace(SoundTaxonomy.ZhName(family)));
        }
    }

    [Fact]
    public void Resolver_UnknownLabelFallsBackToProjectCategory()
    {
        // 标签完全无法判定大类时，用 V4 的内置分类兜底（WAT → WATER）。
        var result = UcsResolver.Resolve("zzz-not-a-sound", null, "WAT");

        Assert.Equal(SoundFamily.Ambience, result.Family);
        Assert.Equal("WATER", UcsOfficialCatalog.ByCatId(result.CatId)?.CategoryEn);
        Assert.StartsWith("WATR", result.CatId);
    }

    [Fact]
    public void Resolver_NeverThrowsOnEmptyInput()
    {
        var result = UcsResolver.Resolve(null, null, null);

        Assert.Equal(SoundFamily.Unknown, result.Family);
        Assert.Equal("未识别", result.FamilyZh);
        Assert.False(string.IsNullOrWhiteSpace(result.CatId));
    }

    /// <summary>UCS 四段式：CatID_FXName_CreatorID_SourceID，变体序号在 FXName 末尾。</summary>
    [Fact]
    public void Naming_BuildsOfficialFourBlockUcsName()
    {
        var name = UcsNaming.BuildUcsFileName("WATRFlow", "溪流 水声", "WEN", "WEN Sound Library", 3);

        Assert.Equal("WATRFlow_溪流 水声 03_WEN_WEN Sound Library", name);
        // 四段 + FXName 内不得再出现下划线
        Assert.Equal(4, name.Split('_').Length);
    }

    [Fact]
    public void Naming_SanitizesUnderscoresAndInvalidChars()
    {
        var name = UcsNaming.BuildUcsFileName("DOORWood", "creak_slow:interior", "TC", "Lib", 1);

        Assert.Equal("DOORWood_creak slow interior 01_TC_Lib", name);
        Assert.Equal(4, name.Split('_').Length);
    }

    [Fact]
    public void Naming_UsesDefaultsWhenBlocksMissing()
    {
        var name = UcsNaming.BuildUcsFileName("", "", null, null, 0);

        Assert.StartsWith("MIS_", name);
        Assert.EndsWith("_WEN_Library", name);
        Assert.Contains(" 01_", name);
    }
}
