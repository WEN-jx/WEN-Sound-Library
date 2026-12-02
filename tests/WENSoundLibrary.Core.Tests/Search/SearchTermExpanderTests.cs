namespace WENSoundLibrary.Core.Tests.Search;

using WENSoundLibrary.Core.Search;
using Xunit;

/// <summary>
/// 中文术语 → 英文同义词扩展（UCS 官方词典，离线）。
/// 目的：素材文件名多为英文时，输入中文也能命中；同时保证英文查询与词典未命中时行为不变。
/// </summary>
public sealed class SearchTermExpanderTests
{
    [Fact]
    public void ChineseTerm_Rain_ExpandsToEnglishSynonyms()
    {
        var synonyms = SearchTermExpander.SynonymsOf("雨");

        Assert.NotEmpty(synonyms);
        Assert.Contains("rain", synonyms, StringComparer.OrdinalIgnoreCase);
        // 上限保护：不能把"雨"扩成整页水文术语。
        Assert.True(synonyms.Count <= 6, $"扩展词过多：{string.Join(", ", synonyms)}");
    }

    [Fact]
    public void ChineseTerm_Door_ExpandsToDoorFamily()
    {
        var synonyms = SearchTermExpander.SynonymsOf("门");

        Assert.NotEmpty(synonyms);
        Assert.Contains(synonyms, x =>
            x.Contains("door", StringComparison.OrdinalIgnoreCase)
            || x.Contains("gate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EnglishTerm_IsNotExpanded()
    {
        Assert.Empty(SearchTermExpander.SynonymsOf("rain"));
        Assert.Empty(SearchTermExpander.SynonymsOf("Door Slam 01"));
    }

    [Fact]
    public void UnknownChineseTerm_ReturnsEmpty()
    {
        // 词典里没有的词不猜，"甲乙丙"这类无意义输入不应被扩展。
        Assert.Empty(SearchTermExpander.SynonymsOf("甲乙丙丁"));
    }

    [Fact]
    public void BuildOrExpression_QuotesChineseAndKeepsEnglishBare()
    {
        var expression = SearchTermExpander.BuildOrExpression("雨");

        Assert.NotNull(expression);
        Assert.StartsWith("(", expression);
        Assert.Contains("\"雨\"", expression);
        Assert.Contains(" OR ", expression);
    }

    [Fact]
    public void Parse_ChineseWord_ProducesOrGroup()
    {
        var filter = SearchTextParser.Parse("雨");

        Assert.NotNull(filter.MatchExpression);
        Assert.Contains("OR", filter.MatchExpression);
        Assert.Contains("rain", filter.MatchExpression, StringComparison.OrdinalIgnoreCase);
        Assert.Null(filter.LikePattern);
    }

    [Fact]
    public void Parse_EnglishWord_StaysPlain()
    {
        var filter = SearchTextParser.Parse("rain");

        Assert.Equal("rain", filter.MatchExpression);
    }

    [Fact]
    public void Parse_MixedTerms_KeepsAndSemantics()
    {
        // "雨" 扩展成 OR 组后仍是 AND 连接："雨 门" = (雨 OR rain…) AND (门 OR door…)
        var filter = SearchTextParser.Parse("雨 门");

        Assert.NotNull(filter.MatchExpression);
        Assert.Contains(") (", filter.MatchExpression);
    }

    [Fact]
    public void Parse_QuotedPhrase_IsNotExpanded()
    {
        // 引号短语是精确检索，用户明确要求"就要这个字面"，不做扩展。
        var filter = SearchTextParser.Parse("\"雨声\"");

        Assert.Equal("\"雨声\"", filter.MatchExpression);
    }
}
