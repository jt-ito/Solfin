using Emby.Server.Implementations.Library.Search;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Library;

public class SearchMatchingTests
{
    private const string Aliases = "# comment\nAttack on Titan = AoT, Shingeki no Kyojin\nOne-Punch Man, OPM";

    [Theory]
    [InlineData("aot", new[] { "attack on titan", "shingeki no kyojin" })]
    [InlineData("shingeki no kyojin", new[] { "attack on titan", "aot" })]
    [InlineData("opm", new[] { "one punch man" })]
    public void GetAliasTerms_NameInAGroup_ReturnsTheOthers(string query, string[] expected)
    {
        Assert.Equal(expected, SearchMatching.GetAliasTerms(Aliases, query));
    }

    [Theory]
    [InlineData("naruto")]
    [InlineData("attack")]
    [InlineData("comment")]
    public void GetAliasTerms_NameInNoGroup_ReturnsNothing(string query)
    {
        Assert.Empty(SearchMatching.GetAliasTerms(Aliases, query));
    }

    [Fact]
    public void GetAliasTerms_NoAliases_ReturnsNothing()
    {
        Assert.Empty(SearchMatching.GetAliasTerms(null, "aot"));
        Assert.Empty(SearchMatching.GetAliasTerms(string.Empty, "aot"));
    }

    [Theory]
    [InlineData("atack on titan", "attack on titan", true)]
    [InlineData("shingeki no kyojn", "shingeki no kyojin", true)]
    [InlineData("attack tit", "attack on titan", true)]
    [InlineData("titan attack", "attack on titan", true)]
    [InlineData("naruto", "attack on titan", false)]
    [InlineData("cat", "car", false)]
    [InlineData("attack on titan season", "attack on titan", false)]
    public void IsFuzzyMatch_ComparesWordByWord(string query, string title, bool expected)
    {
        Assert.Equal(expected, SearchMatching.IsFuzzyMatch(query, title));
    }

    [Theory]
    [InlineData("attack on titan", "attack on titan", 0)]
    [InlineData("attack tit", "attack on titan", 0)]
    [InlineData("atack on titan", "attack on titan", 1)]
    [InlineData("atack on titn", "attack on titan", 2)]
    [InlineData("nigth", "night", 1)]
    [InlineData("shadwo", "shadow", 1)]
    public void GetFuzzyDistance_CountsTheTyposOfEveryWord(string query, string title, int expected)
    {
        Assert.Equal(expected, SearchMatching.GetFuzzyDistance(SearchMatching.SplitWords(query), SearchMatching.SplitWords(title)));
    }

    [Theory]
    [InlineData("naruto", "attack on titan")]
    [InlineData("attack on naruto", "attack on titan")]
    [InlineData("cat", "car")]
    public void GetFuzzyDistance_AWordIsNotThere_IsNull(string query, string title)
    {
        Assert.Null(SearchMatching.GetFuzzyDistance(SearchMatching.SplitWords(query), SearchMatching.SplitWords(title)));
    }

    [Fact]
    public void GetFuzzyDistance_NothingToCompare_IsNull()
    {
        Assert.Null(SearchMatching.GetFuzzyDistance([], SearchMatching.SplitWords("attack on titan")));
        Assert.Null(SearchMatching.GetFuzzyDistance(SearchMatching.SplitWords("attack"), []));
    }
}
