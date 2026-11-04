namespace WENSoundLibrary.Core.Ai;

/// <summary>声音一级分类（用户视角的“这到底算什么”）。</summary>
public enum SoundFamily
{
    /// <summary>未知（识别失败/无命中）。</summary>
    Unknown = 0,

    /// <summary>环境声：环境底噪、天气、风、雨、水、火、植被等持续型自然/空间声。</summary>
    Ambience = 1,

    /// <summary>音效：点状事件型声音（门、玻璃、金属、脚步、撞击、枪、爆炸、UI…）。</summary>
    Sfx = 2,

    /// <summary>人声：人、人群、语音。</summary>
    Voice = 3,

    /// <summary>动物：动物、鸟类、生物、翅膀。</summary>
    Animal = 4,

    /// <summary>音乐：乐器与乐句。</summary>
    Music = 5,

    /// <summary>机械与交通：机器、马达、车辆、飞机、船、火车、钟表、设备通讯。</summary>
    Mechanical = 6,
}

/// <summary>
/// 两级分类体系：一级按“声音家族”回答「它是环境声还是音效」，
/// 二级直接使用 UCS 官方大类/子类（如「水 · 水流」「风 · 阵风」）。
///
/// 一级只在 UCS 的 82 个大类上做归类，不引入第二套自造分类；
/// 二级完整沿用 UCS CatID，保证与业界素材库互通。
/// </summary>
public static class SoundTaxonomy
{
    /// <summary>UCS 大类（英文）→ 声音家族。</summary>
    private static readonly Dictionary<string, SoundFamily> CategoryFamily =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // ---- 环境声 ----
            ["AMBIENCE"] = SoundFamily.Ambience,
            ["WEATHER"] = SoundFamily.Ambience,
            ["WIND"] = SoundFamily.Ambience,
            ["RAIN"] = SoundFamily.Ambience,
            ["SNOW"] = SoundFamily.Ambience,
            ["WATER"] = SoundFamily.Ambience,
            ["LIQUID & MUD"] = SoundFamily.Ambience,
            ["FIRE"] = SoundFamily.Ambience,
            ["ICE"] = SoundFamily.Ambience,
            ["GEOTHERMAL"] = SoundFamily.Ambience,
            ["NATURAL DISASTER"] = SoundFamily.Ambience,
            ["VEGETATION"] = SoundFamily.Ambience,
            ["DIRT & SAND"] = SoundFamily.Ambience,

            // ---- 人声 ----
            ["HUMAN"] = SoundFamily.Voice,
            ["VOICES"] = SoundFamily.Voice,
            ["CROWDS"] = SoundFamily.Voice,
            ["FARTS"] = SoundFamily.Voice,

            // ---- 动物 ----
            ["ANIMALS"] = SoundFamily.Animal,
            ["BIRDS"] = SoundFamily.Animal,
            ["CREATURES"] = SoundFamily.Animal,
            ["WINGS"] = SoundFamily.Animal,

            // ---- 音乐 ----
            ["MUSICAL"] = SoundFamily.Music,

            // ---- 机械与交通 ----
            ["MACHINES"] = SoundFamily.Mechanical,
            ["MECHANICAL"] = SoundFamily.Mechanical,
            ["MOTORS"] = SoundFamily.Mechanical,
            ["ROBOTS"] = SoundFamily.Mechanical,
            ["VEHICLES"] = SoundFamily.Mechanical,
            ["AIRCRAFT"] = SoundFamily.Mechanical,
            ["BOATS"] = SoundFamily.Mechanical,
            ["TRAINS"] = SoundFamily.Mechanical,
            ["CLOCKS"] = SoundFamily.Mechanical,
            ["COMMUNICATIONS"] = SoundFamily.Mechanical,
            ["COMPUTERS"] = SoundFamily.Mechanical,
            ["EQUIPMENT"] = SoundFamily.Mechanical,
        };

    /// <summary>一级中文名（界面与标签统一用它）。</summary>
    public static string ZhName(SoundFamily family) => family switch
    {
        SoundFamily.Ambience => "环境声",
        SoundFamily.Sfx => "音效",
        SoundFamily.Voice => "人声",
        SoundFamily.Animal => "动物",
        SoundFamily.Music => "音乐",
        SoundFamily.Mechanical => "机械与交通",
        _ => "未识别",
    };

    /// <summary>由 UCS 大类推导一级分类；未列出的大类一律归“音效”（事件型 SFX 占绝大多数）。</summary>
    public static SoundFamily OfCategory(string? categoryEn)
    {
        if (string.IsNullOrWhiteSpace(categoryEn))
        {
            return SoundFamily.Unknown;
        }

        return CategoryFamily.TryGetValue(categoryEn.Trim(), out var family)
            ? family
            : SoundFamily.Sfx;
    }

    public static SoundFamily OfEntry(UcsOfficialEntry? entry)
        => entry is null ? SoundFamily.Unknown : OfCategory(entry.CategoryEn);

    /// <summary>有序枚举，供界面下拉/图例使用。</summary>
    public static IReadOnlyList<SoundFamily> All { get; } =
    [
        SoundFamily.Ambience,
        SoundFamily.Sfx,
        SoundFamily.Voice,
        SoundFamily.Animal,
        SoundFamily.Music,
        SoundFamily.Mechanical,
    ];
}
