namespace WENSoundLibrary.Core.Ai;

using WENSoundLibrary.Core.Organize;

/// <summary>
/// 单个文件的最终“两级分类”结论。
/// </summary>
/// <param name="Family">一级：声音家族（环境声/音效/人声/动物/音乐/机械与交通）。</param>
/// <param name="FamilyZh">一级中文名，可直接写进标签与界面。</param>
/// <param name="CatId">UCS CatID（官方，如 <c>WATRFlow</c>）；官方表不可用时回退为内置分类代码（如 <c>WAT</c>）。</param>
/// <param name="CategoryZh">UCS 大类中文名（水/风/门…）。</param>
/// <param name="SubZh">UCS 子类中文名（水流/阵风/关门…）。</param>
/// <param name="IsOfficial">true 表示 CatID 来自 UCS 8.2.1 官方表。</param>
public sealed record AiSoundClass(
    SoundFamily Family,
    string FamilyZh,
    string CatId,
    string CategoryZh,
    string SubZh,
    bool IsOfficial)
{
    /// <summary>二级展示文本：<c>水 · 水流</c>。</summary>
    public string PathLabel => string.IsNullOrWhiteSpace(CategoryZh)
        ? SubZh
        : string.Equals(CategoryZh, SubZh, StringComparison.Ordinal) ? SubZh : $"{CategoryZh} · {SubZh}";

    /// <summary>写进 file_tags 的标签（一级 + 二级）。</summary>
    public IReadOnlyList<string> Tags()
    {
        var tags = new List<string>(2) { FamilyZh };
        if (!string.IsNullOrWhiteSpace(SubZh) &&
            !string.Equals(SubZh, FamilyZh, StringComparison.Ordinal))
        {
            tags.Add(SubZh);
        }

        return tags;
    }

    public static AiSoundClass Unknown { get; } = new(
        SoundFamily.Unknown, "未识别", "MIS", "其他", "其他", IsOfficial: false);
}

/// <summary>
/// AudioSet 标签 → UCS 两级分类的解析器（V5）。
///
/// 三段式：
/// 1) <b>大类</b>：用 UCS 82 个大类的关键词表把标签锁定到一个大类；
/// 2) <b>子类</b>：只在该大类内部挑子类（中文名精确命中优先，其次同义词，最后收敛到 GENERAL/MISC）；
/// 3) <b>兜底</b>：大类没命中时，用 V4 已人工校对的 521 条 AudioSet→内置分类表映射到 UCS 大类。
///
/// 之所以不用「全库同义词直接搜索」：UCS 同义词含大量跨类通用词，
/// 直接搜会把「Water」判成魔法元素、「Fire」判成紧急环境，实测不可用。
/// </summary>
public static class UcsResolver
{
    /// <summary>内置分类（V4 的 34 个 3 字母代码）→ UCS 大类，仅作兜底路径。</summary>
    private static readonly Dictionary<string, string> ProjectCategoryToUcs =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["AIR"] = "AIR",
            ["AMB"] = "AMBIENCE",
            ["ANM"] = "ANIMALS",
            ["BLD"] = "OBJECTS",
            ["COM"] = "COMMUNICATIONS",
            ["CRO"] = "CROWDS",
            ["DES"] = "DESIGNED",
            ["DSH"] = "DESTRUCTION",
            ["ELE"] = "ELECTRICITY",
            ["EXP"] = "EXPLOSIONS",
            ["FIR"] = "FIRE",
            ["FOL"] = "FOLEY",
            ["GAM"] = "GAMES",
            ["HUM"] = "HUMAN",
            ["IMP"] = "OBJECTS",
            ["MAG"] = "MAGIC",
            ["MEC"] = "MECHANICAL",
            ["MED"] = "EQUIPMENT",
            ["MIS"] = "OBJECTS",
            ["MUS"] = "MUSICAL",
            ["NAT"] = "VEGETATION",
            ["OCE"] = "WATER",
            ["OFF"] = "COMPUTERS",
            ["SCI"] = "SCIFI",
            ["SFX"] = "DESIGNED",
            ["SPT"] = "SPORTS",
            ["TRA"] = "VEHICLES",
            ["UI"] = "USER INTERFACE",
            ["VEH"] = "VEHICLES",
            ["VOX"] = "VOICES",
            ["WAT"] = "WATER",
            ["WEA"] = "WEATHER",
            ["WPN"] = "WEAPONS",
        };

    /// <summary>解析单条 AudioSet 标签。任何参数缺失都返回可用的降级结果，不抛异常。</summary>
    public static AiSoundClass Resolve(string? labelEn, string? labelZh, string? projectCatId)
    {
        var category = UcsOfficialCatalog.MatchCategory(labelEn, labelZh);

        if (category is null && !string.IsNullOrWhiteSpace(projectCatId))
        {
            ProjectCategoryToUcs.TryGetValue(projectCatId.Trim(), out category);
        }

        if (category is not null)
        {
            var entry = UcsOfficialCatalog.MatchSubcategory(category, labelEn, labelZh);
            if (entry is not null)
            {
                var family = SoundTaxonomy.OfCategory(entry.CategoryEn);
                return new AiSoundClass(
                    family,
                    SoundTaxonomy.ZhName(family),
                    entry.CatId,
                    entry.CategoryZh,
                    entry.SubZh,
                    // CatID 只要是官方表里的条目就算官方命名，大类是否走了兜底不影响这一点。
                    UcsOfficialCatalog.ByCatId(entry.CatId) is not null);
            }
        }

        return Fallback(projectCatId, labelZh);
    }

    /// <summary>UCS 不可用时的降级：用内置 34 类分类给出可用的一级+二级。</summary>
    private static AiSoundClass Fallback(string? projectCatId, string? labelZh)
    {
        var category = UcsCatalog.ByCatId(projectCatId);
        if (category is null)
        {
            return AiSoundClass.Unknown;
        }

        ProjectCategoryToUcs.TryGetValue(category.CatId, out var ucsCategory);
        var family = ucsCategory is null
            ? SoundFamily.Unknown
            : SoundTaxonomy.OfCategory(ucsCategory);

        var subZh = string.IsNullOrWhiteSpace(labelZh) ? category.ChineseName : labelZh!.Trim();
        return new AiSoundClass(
            family,
            SoundTaxonomy.ZhName(family),
            category.CatId,
            category.ChineseName,
            subZh,
            IsOfficial: false);
    }
}
